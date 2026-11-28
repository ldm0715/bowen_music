using System.Text.Json.Serialization;

namespace Bowen.Core.Api.Dto;

/// <summary>
/// <c>service/music_match/v2/discern</c> 的响应数据。
/// </summary>
/// <remarks>
/// 命中时 <c>musicList</c> 包含完整标准 <see cref="TrackDto"/>；未命中时返回空数组。
/// </remarks>
internal sealed record MusicRecognizePayload
{
    [JsonPropertyName("musicList")] public TrackDto[]? MusicList { get; init; }
}
