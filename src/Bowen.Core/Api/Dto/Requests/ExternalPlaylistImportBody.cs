using System.Text.Json.Serialization;

namespace Bowen.Core.Api.Dto.Requests;

/// <summary>
/// <c>playlist/import/qq/music</c> 外部歌单导入提交请求体。
/// </summary>
/// <remarks>
/// 2026-12-12 实测通过（桌面头 + 桌面签名）：<c>taskType = 3</c> 为链接导入，
/// <c>urls</c> 传入外部歌单链接列表，服务端异步匹配并创建自建歌单。
/// </remarks>
internal sealed record ExternalPlaylistImportBody
{
    /// <summary>任务类型：1=文本 / 2=图片 / 3=链接。</summary>
    [JsonPropertyName("taskType")] public required int TaskType { get; init; }

    [JsonPropertyName("texts")] public string Texts { get; init; } = "";

    [JsonPropertyName("pics")] public List<string> Pics { get; init; } = [];

    [JsonPropertyName("urls")] public required List<string> Urls { get; init; }
}
