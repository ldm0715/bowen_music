using System.Buffers;
using System.Runtime.InteropServices;
using Bowen.Core.Audio;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Bowen.WinUI.Recognition;

/// <summary>实时识曲的音频输入源。</summary>
public enum LiveCaptureSource
{
    /// <summary>Windows 默认音频输出设备回环（系统音频内录）。</summary>
    SystemLoopback,

    /// <summary>Windows 默认音频输入设备（麦克风）。</summary>
    Microphone,
}

/// <summary>
/// 基于 WASAPI 的实时识曲采集器：把系统音频内录或麦克风采集实时重采样为
/// 8000 Hz / 单声道 / 16-bit signed PCM little-endian，缓存在内存中供每 3 秒上报一次。
/// </summary>
public sealed class WasapiRecognizeCapture : IDisposable
{
    private static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly ILogger<WasapiRecognizeCapture> _logger;
    private readonly object _gate = new();

    private WasapiCapture? _capture;
    private MemoryStream? _pcmBuffer;
    private int _sourceChannels;
    private int _sourceSampleRate;
    private bool _sourceIsFloat;
    private int _sourceBitsPerSample;
    private BufferedWaveProvider? _resampleInput;
    private WdlResamplingSampleProvider? _resampler;
    private float _currentLevel;
    private bool _hasNonSilentAudio;
    private bool _stopped;
    private Exception? _fatalError;

    public WasapiRecognizeCapture(ILogger<WasapiRecognizeCapture>? logger = null)
    {
        _logger = logger ?? NullLogger<WasapiRecognizeCapture>.Instance;
    }

    /// <summary>最近一帧的归一化音频能量（0.0..1.0），用于 UI 律动展示。</summary>
    public float CurrentLevel => Volatile.Read(ref _currentLevel);

    /// <summary>本次采集是否已收到有效非静音音频。</summary>
    public bool HasNonSilentAudio => Volatile.Read(ref _hasNonSilentAudio);

    /// <summary>采集线程异常中断时记录的错误。</summary>
    public Exception? FatalError => Volatile.Read(ref _fatalError);

    /// <summary>当前已累计的 8kHz Mono s16le 字节数。</summary>
    public int CapturedBytes
    {
        get
        {
            lock (_gate)
            {
                return (int)(_pcmBuffer?.Length ?? 0);
            }
        }
    }

    /// <summary>启动实时采集。设备不可用或权限被拒时抛出异常。</summary>
    public void Start(LiveCaptureSource source)
    {
        lock (_gate)
        {
            StopLocked();

            WasapiCapture capture = source == LiveCaptureSource.SystemLoopback
                ? new WasapiLoopbackCapture()
                : CreateMicrophoneCapture();

            var format = capture.WaveFormat;
            _sourceSampleRate = format.SampleRate;
            _sourceChannels = format.Channels;
            _sourceBitsPerSample = format.BitsPerSample;
            _sourceIsFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
                || (format is WaveFormatExtensible ext && ext.SubFormat == IeeeFloatSubFormat);

            var monoFloatFormat = WaveFormat.CreateIeeeFloatWaveFormat(_sourceSampleRate, 1);
            _resampleInput = new BufferedWaveProvider(monoFloatFormat)
            {
                DiscardOnBufferOverflow = true,
                ReadFully = false,
                BufferDuration = TimeSpan.FromSeconds(4),
            };
            _resampler = _sourceSampleRate == PcmAudioConverter.TargetSampleRate
                ? null
                : new WdlResamplingSampleProvider(_resampleInput.ToSampleProvider(), PcmAudioConverter.TargetSampleRate);

            _pcmBuffer = new MemoryStream(PcmAudioConverter.MaxCaptureBytes);
            _currentLevel = 0f;
            _hasNonSilentAudio = false;
            _fatalError = null;
            _stopped = false;
            _capture = capture;

            capture.DataAvailable += OnDataAvailable;
            capture.RecordingStopped += OnRecordingStopped;

            try
            {
                capture.StartRecording();
                _logger.LogInformation(
                    "识曲采集已启动：source={Source}，{SampleRate} Hz，{Channels} ch，{Bits} bit (float={IsFloat})",
                    source,
                    _sourceSampleRate,
                    _sourceChannels,
                    _sourceBitsPerSample,
                    _sourceIsFloat);
            }
            catch
            {
                StopLocked();
                throw;
            }
        }
    }

    private static WasapiCapture CreateMicrophoneCapture()
    {
        using var enumerator = new MMDeviceEnumerator();
        MMDevice? device;
        try
        {
            device = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException("未检测到可用的麦克风设备。", ex);
        }

        return new WasapiCapture(device);
    }

    /// <summary>拷贝一份当前累计的 8kHz / Mono / s16le 裸 PCM 快照。</summary>
    public byte[] SnapshotPcm()
    {
        lock (_gate)
        {
            if (_pcmBuffer is null || _pcmBuffer.Length == 0)
            {
                return [];
            }

            return _pcmBuffer.ToArray();
        }
    }

    public void Stop()
    {
        WasapiCapture? toRelease;
        lock (_gate)
        {
            toRelease = DetachCaptureLocked();
        }

        // 在锁外释放，避免 RecordingStopped 回调死锁。
        ReleaseCapture(toRelease);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0)
        {
            return;
        }

        lock (_gate)
        {
            if (_stopped || _capture is null || !ReferenceEquals(sender, _capture) || _pcmBuffer is null)
            {
                return;
            }

            if (_pcmBuffer.Length >= PcmAudioConverter.MaxCaptureBytes)
            {
                return;
            }

            var bytesPerSample = Math.Max(1, _sourceBitsPerSample / 8);
            var frameBytes = bytesPerSample * _sourceChannels;
            var frameCount = e.BytesRecorded / frameBytes;
            if (frameCount <= 0)
            {
                return;
            }

            var mono = ArrayPool<float>.Shared.Rent(frameCount);
            try
            {
                ConvertChunkToMonoFloat(e.Buffer.AsSpan(0, frameCount * frameBytes), mono.AsSpan(0, frameCount));

                var rms = PcmAudioConverter.ComputeRms(mono.AsSpan(0, frameCount));
                Volatile.Write(ref _currentLevel, Math.Clamp(rms * 4.5f, 0f, 1f));
                if (rms >= PcmAudioConverter.SilenceRmsThreshold)
                {
                    Volatile.Write(ref _hasNonSilentAudio, true);
                }

                if (_resampler is null)
                {
                    AppendFloatSamplesAsPcm16(mono.AsSpan(0, frameCount));
                }
                else if (_resampleInput is not null)
                {
                    var floatBytes = MemoryMarshal.AsBytes(mono.AsSpan(0, frameCount));
                    _resampleInput.AddSamples(floatBytes.ToArray(), 0, floatBytes.Length);

                    var outBuf = ArrayPool<float>.Shared.Rent(4096);
                    try
                    {
                        while (true)
                        {
                            var read = _resampler.Read(outBuf, 0, outBuf.Length);
                            if (read <= 0)
                            {
                                break;
                            }

                            AppendFloatSamplesAsPcm16(outBuf.AsSpan(0, read));
                            if (_pcmBuffer.Length >= PcmAudioConverter.MaxCaptureBytes)
                            {
                                break;
                            }
                        }
                    }
                    finally
                    {
                        ArrayPool<float>.Shared.Return(outBuf);
                    }
                }
            }
            finally
            {
                ArrayPool<float>.Shared.Return(mono);
            }
        }
    }

    private void ConvertChunkToMonoFloat(ReadOnlySpan<byte> rawBytes, Span<float> monoDestination)
    {
        var channels = _sourceChannels;
        var frameCount = monoDestination.Length;

        if (_sourceIsFloat && _sourceBitsPerSample == 32)
        {
            var floats = MemoryMarshal.Cast<byte, float>(rawBytes);
            PcmAudioConverter.MixToMono(floats, channels, monoDestination);
            return;
        }

        if (_sourceBitsPerSample == 16)
        {
            var shorts = MemoryMarshal.Cast<byte, short>(rawBytes);
            var invChannels = 1f / (channels * 32768f);
            for (var f = 0; f < frameCount; f++)
            {
                var sum = 0f;
                var idx = f * channels;
                for (var c = 0; c < channels; c++)
                {
                    sum += shorts[idx + c];
                }

                monoDestination[f] = sum * invChannels;
            }

            return;
        }

        if (_sourceBitsPerSample == 24)
        {
            var invChannels = 1f / (channels * 8388608f);
            for (var f = 0; f < frameCount; f++)
            {
                var sum = 0f;
                for (var c = 0; c < channels; c++)
                {
                    var offset = (f * channels + c) * 3;
                    int sample = rawBytes[offset] | (rawBytes[offset + 1] << 8) | ((sbyte)rawBytes[offset + 2] << 16);
                    sum += sample;
                }

                monoDestination[f] = sum * invChannels;
            }

            return;
        }

        if (_sourceBitsPerSample == 32)
        {
            var ints = MemoryMarshal.Cast<byte, int>(rawBytes);
            var invChannels = 1f / (channels * 2147483648f);
            for (var f = 0; f < frameCount; f++)
            {
                var sum = 0f;
                var idx = f * channels;
                for (var c = 0; c < channels; c++)
                {
                    sum += ints[idx + c];
                }

                monoDestination[f] = sum * invChannels;
            }

            return;
        }

        monoDestination.Clear();
    }

    private void AppendFloatSamplesAsPcm16(ReadOnlySpan<float> samples)
    {
        if (_pcmBuffer is null || samples.IsEmpty)
        {
            return;
        }

        var remainingBytes = PcmAudioConverter.MaxCaptureBytes - (int)_pcmBuffer.Length;
        if (remainingBytes <= 0)
        {
            return;
        }

        var maxSamples = Math.Min(samples.Length, remainingBytes / 2);
        if (maxSamples <= 0)
        {
            return;
        }

        var byteCount = maxSamples * 2;
        var rented = ArrayPool<byte>.Shared.Rent(byteCount);
        try
        {
            var written = PcmAudioConverter.FloatToPcm16Le(samples[..maxSamples], rented.AsSpan(0, byteCount));
            _pcmBuffer.Write(rented, 0, written);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        Volatile.Write(ref _currentLevel, 0f);
        if (e.Exception is not null)
        {
            Volatile.Write(ref _fatalError, e.Exception);
            _logger.LogWarning(e.Exception, "识曲采集意外停止");
        }
    }

    private WasapiCapture? DetachCaptureLocked()
    {
        _stopped = true;
        Volatile.Write(ref _currentLevel, 0f);
        var capture = _capture;
        _capture = null;
        _resampleInput = null;
        _resampler = null;
        return capture;
    }

    private void StopLocked()
    {
        var capture = DetachCaptureLocked();
        ReleaseCapture(capture);
        _pcmBuffer?.Dispose();
        _pcmBuffer = null;
    }

    private void ReleaseCapture(WasapiCapture? capture)
    {
        if (capture is null)
        {
            return;
        }

        capture.DataAvailable -= OnDataAvailable;
        capture.RecordingStopped -= OnRecordingStopped;
        try { capture.StopRecording(); } catch { }
        try { capture.Dispose(); }
        catch (Exception ex) { _logger.LogDebug(ex, "释放识曲采集器失败"); }
    }

    public void Dispose()
    {
        Stop();
        lock (_gate)
        {
            _pcmBuffer?.Dispose();
            _pcmBuffer = null;
        }
    }
}
