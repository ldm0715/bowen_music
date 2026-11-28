using System.Buffers.Binary;

namespace Bowen.Core.Audio;

/// <summary>
/// 文件抽样的时间窗口（起点与时长）。
/// </summary>
public readonly record struct AudioSampleWindow(TimeSpan Start, TimeSpan Duration);

/// <summary>
/// 听歌识曲专用的音频预处理纯算法（无平台依赖，可独立单测）。
/// </summary>
public static class PcmAudioConverter
{
    /// <summary>服务端要求的采样率（Hz）。</summary>
    public const int TargetSampleRate = 8000;

    /// <summary>服务端要求的声道数（单声道）。</summary>
    public const int TargetChannels = 1;

    /// <summary>服务端要求的采样位深（16-bit signed PCM）。</summary>
    public const int TargetBitsPerSample = 16;

    /// <summary>每秒 8kHz / Mono / s16le 对应的字节数。</summary>
    public const int BytesPerSecond = TargetSampleRate * TargetChannels * (TargetBitsPerSample / 8);

    /// <summary>单次实时录音上限时长（秒）。</summary>
    public const int MaxCaptureSeconds = 15;

    /// <summary>单次实时录音上限字节数（15 秒 = 240,000 字节）。</summary>
    public const int MaxCaptureBytes = BytesPerSecond * MaxCaptureSeconds;

    /// <summary>长文件单段抽样时长（秒）。</summary>
    public const int FileWindowSeconds = 8;

    /// <summary>判定片段为有效音频（非纯静音）的默认归一化 RMS 阈值。</summary>
    public const float SilenceRmsThreshold = 0.002f;

    /// <summary>
    /// 将交错多声道 float 样本混为单声道，并写入 <paramref name="destination"/>。
    /// 返回写入的单声道帧数。
    /// </summary>
    public static int MixToMono(ReadOnlySpan<float> interleaved, int channels, Span<float> destination)
    {
        if (channels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channels), channels, "声道数必须是正数");
        }

        var frameCount = interleaved.Length / channels;
        if (destination.Length < frameCount)
        {
            throw new ArgumentException("目标缓冲区长度不足。", nameof(destination));
        }

        if (channels == 1)
        {
            interleaved[..frameCount].CopyTo(destination);
            return frameCount;
        }

        var invChannels = 1f / channels;
        for (var frame = 0; frame < frameCount; frame++)
        {
            var sum = 0f;
            var baseIndex = frame * channels;
            for (var ch = 0; ch < channels; ch++)
            {
                sum += interleaved[baseIndex + ch];
            }

            destination[frame] = sum * invChannels;
        }

        return frameCount;
    }

    /// <summary>
    /// 将归一化单声道 float（[-1, 1]）量化为 16-bit signed PCM little-endian 字节。
    /// 返回写入的字节数（<c>samples.Length * 2</c>）。
    /// </summary>
    public static int FloatToPcm16Le(ReadOnlySpan<float> samples, Span<byte> destination)
    {
        var byteCount = samples.Length * 2;
        if (destination.Length < byteCount)
        {
            throw new ArgumentException("目标缓冲区长度不足。", nameof(destination));
        }

        for (var i = 0; i < samples.Length; i++)
        {
            var clamped = Math.Clamp(samples[i], -1f, 1f);
            var pcm = clamped >= 1f
                ? short.MaxValue
                : clamped <= -1f
                    ? short.MinValue
                    : (short)MathF.Round(clamped * 32767f);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(i * 2, 2), pcm);
        }

        return byteCount;
    }

    /// <summary>
    /// 计算归一化 float 样本的 RMS 能量（范围 [0, 1]）。
    /// </summary>
    public static float ComputeRms(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return 0f;
        }

        double sumSquares = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            double v = Math.Clamp(samples[i], -1f, 1f);
            sumSquares += v * v;
        }

        return (float)Math.Sqrt(sumSquares / samples.Length);
    }

    /// <summary>
    /// 计算 s16le 裸 PCM 字节的归一化 RMS 能量（范围 [0, 1]）。
    /// </summary>
    public static float ComputePcm16Rms(ReadOnlySpan<byte> pcm16Le)
    {
        var sampleCount = pcm16Le.Length / 2;
        if (sampleCount == 0)
        {
            return 0f;
        }

        double sumSquares = 0;
        for (var i = 0; i < sampleCount; i++)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16Le.Slice(i * 2, 2));
            var normalized = sample / 32768.0;
            sumSquares += normalized * normalized;
        }

        return (float)Math.Sqrt(sumSquares / sampleCount);
    }

    /// <summary>判断一段 s16le PCM 是否可视为纯静音。</summary>
    public static bool IsSilentPcm16(ReadOnlySpan<byte> pcm16Le, float threshold = SilenceRmsThreshold)
        => ComputePcm16Rms(pcm16Le) < threshold;

    /// <summary>
    /// 为本地音频文件生成识曲抽样窗口计划：
    /// 时长 ≤ 15 秒整段抽样 1 次；超过 15 秒时按 40% / 65% / 20% 依次抽取 8 秒片段以避开长前奏。
    /// </summary>
    public static IReadOnlyList<AudioSampleWindow> BuildSampleWindows(TimeSpan totalDuration)
    {
        if (totalDuration <= TimeSpan.Zero)
        {
            return [new AudioSampleWindow(TimeSpan.Zero, TimeSpan.FromSeconds(FileWindowSeconds))];
        }

        if (totalDuration <= TimeSpan.FromSeconds(MaxCaptureSeconds))
        {
            return [new AudioSampleWindow(TimeSpan.Zero, totalDuration)];
        }

        var window = TimeSpan.FromSeconds(FileWindowSeconds);
        var maxStart = totalDuration - window;
        double[] ratios = [0.40, 0.65, 0.20];
        var result = new List<AudioSampleWindow>(ratios.Length);

        foreach (var ratio in ratios)
        {
            var startSeconds = Math.Clamp(totalDuration.TotalSeconds * ratio, 0, maxStart.TotalSeconds);
            var start = TimeSpan.FromSeconds(Math.Floor(startSeconds));
            if (result.All(w => Math.Abs((w.Start - start).TotalSeconds) >= 2.0))
            {
                result.Add(new AudioSampleWindow(start, window));
            }
        }

        return result;
    }
}
