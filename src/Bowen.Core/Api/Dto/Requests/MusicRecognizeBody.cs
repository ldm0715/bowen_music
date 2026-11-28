using System.Text.Json.Serialization;

namespace Bowen.Core.Api.Dto.Requests;

/// <summary>
/// <c>service/music_match/v2/discern</c> 的请求体。
/// </summary>
/// <remarks>
/// 字段顺序与固定常量对齐安卓 5.9.8 <c>QQListenPostProcess::syncProcess</c>，
/// 音频需为 8000 Hz、单声道、16-bit signed PCM little-endian 裸字节的 Base64。
/// </remarks>
internal sealed record MusicRecognizeBody
{
    [JsonPropertyName("type")] public required string Type { get; init; }

    [JsonPropertyName("libFlag")] public string LibFlag { get; init; } = "1";

    [JsonPropertyName("format")] public string Format { get; init; } = "pcm";

    [JsonPropertyName("os")] public string Os { get; init; } = "1";

    [JsonPropertyName("trait")] public required string Trait { get; init; }
}
