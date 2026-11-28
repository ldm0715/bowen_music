using System.Buffers;
using Bowen.Core.Audio;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Bowen.WinUI.Recognition;

/// <summary>
/// 本地音视频文件解码器：使用 Windows Media Foundation 将常见格式解码并重采样为
/// 8000 Hz / 单声道 / 16-bit signed PCM little-endian 裸字节片段。
/// </summary>
public sealed class AudioFileDecoder
{
    public static readonly string[] SupportedExtensions =
    [
        ".mp3", ".flac", ".wav", ".m4a", ".aac", ".wma", ".mp4", ".mkv", ".mov", ".webm",
    ];

    /// <summary>
    /// 按 <see cref="PcmAudioConverter.BuildSampleWindows"/> 的计划从本地文件提取多个非静音 8kHz PCM 片段。
    /// 若整文件皆静音返回空列表。
    /// </summary>
    public Task<IReadOnlyList<byte[]>> ExtractSampleClipsAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return Task.Run<IReadOnlyList<byte[]>>(() => ExtractSampleClips(filePath, cancellationToken), cancellationToken);
    }

    private static List<byte[]> ExtractSampleClips(string filePath, CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("找不到指定的音频文件。", filePath);
        }

        using var reader = new MediaFoundationReader(filePath);
        var duration = reader.TotalTime;
        var windows = PcmAudioConverter.BuildSampleWindows(duration);
        var clips = new List<byte[]>(windows.Count);

        foreach (var window in windows)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pcm = ReadWindowAsPcm8kMono16(reader, window, cancellationToken);
            if (pcm.Length < PcmAudioConverter.BytesPerSecond)
            {
                continue;
            }

            if (!PcmAudioConverter.IsSilentPcm16(pcm))
            {
                clips.Add(pcm);
                continue;
            }

            // 命中静音窗时，尝试往后顺延 8 秒再抽一次，避免恰好落在间奏或空白处。
            var shiftedStart = window.Start + TimeSpan.FromSeconds(PcmAudioConverter.FileWindowSeconds);
            if (duration > TimeSpan.Zero && shiftedStart + TimeSpan.FromSeconds(2) < duration)
            {
                var shiftedDuration = TimeSpan.FromSeconds(
                    Math.Min(window.Duration.TotalSeconds, (duration - shiftedStart).TotalSeconds));
                var shiftedPcm = ReadWindowAsPcm8kMono16(
                    reader,
                    new AudioSampleWindow(shiftedStart, shiftedDuration),
                    cancellationToken);

                if (shiftedPcm.Length >= PcmAudioConverter.BytesPerSecond && !PcmAudioConverter.IsSilentPcm16(shiftedPcm))
                {
                    clips.Add(shiftedPcm);
                }
            }
        }

        return clips;
    }

    private static byte[] ReadWindowAsPcm8kMono16(
        MediaFoundationReader reader,
        AudioSampleWindow window,
        CancellationToken cancellationToken)
    {
        if (reader.CanSeek)
        {
            reader.CurrentTime = window.Start;
        }

        ISampleProvider provider = reader.ToSampleProvider();
        if (provider.WaveFormat.Channels > 1)
        {
            provider = new MultiChannelToMonoSampleProvider(provider);
        }

        if (provider.WaveFormat.SampleRate != PcmAudioConverter.TargetSampleRate)
        {
            provider = new WdlResamplingSampleProvider(provider, PcmAudioConverter.TargetSampleRate);
        }

        var targetSamples = Math.Max(
            PcmAudioConverter.TargetSampleRate,
            (int)Math.Ceiling(window.Duration.TotalSeconds * PcmAudioConverter.TargetSampleRate));
        var targetBytes = targetSamples * 2;

        using var output = new MemoryStream(targetBytes);
        var floatBuf = ArrayPool<float>.Shared.Rent(4096);
        var pcmBuf = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            var remainingSamples = targetSamples;
            while (remainingSamples > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var toRead = Math.Min(floatBuf.Length, remainingSamples);
                var read = provider.Read(floatBuf, 0, toRead);
                if (read <= 0)
                {
                    break;
                }

                var written = PcmAudioConverter.FloatToPcm16Le(floatBuf.AsSpan(0, read), pcmBuf.AsSpan(0, read * 2));
                output.Write(pcmBuf, 0, written);
                remainingSamples -= read;
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(floatBuf);
            ArrayPool<byte>.Shared.Return(pcmBuf);
        }

        return output.ToArray();
    }

    private sealed class MultiChannelToMonoSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly int _channels;
        private float[] _sourceBuffer = [];

        public MultiChannelToMonoSampleProvider(ISampleProvider source)
        {
            _source = source;
            _channels = source.WaveFormat.Channels;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            var needed = count * _channels;
            if (_sourceBuffer.Length < needed)
            {
                _sourceBuffer = new float[needed];
            }

            var read = _source.Read(_sourceBuffer, 0, needed);
            if (read <= 0)
            {
                return 0;
            }

            return PcmAudioConverter.MixToMono(
                _sourceBuffer.AsSpan(0, read),
                _channels,
                buffer.AsSpan(offset, count));
        }
    }
}
