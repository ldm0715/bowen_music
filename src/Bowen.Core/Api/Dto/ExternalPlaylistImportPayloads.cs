using System.Text.Json.Serialization;

namespace Bowen.Core.Api.Dto;

/// <summary>
/// <c>playlist/import/list</c> 外部歌单导入任务列表响应。
/// </summary>
internal sealed record ExternalPlaylistImportListPayload
{
    [JsonPropertyName("importNow")] public int ImportNow { get; init; }

    [JsonPropertyName("importDone")] public int ImportDone { get; init; }

    [JsonPropertyName("importNowList")] public List<ExternalPlaylistImportItemDto>? ImportNowList { get; init; }

    [JsonPropertyName("importDoneList")] public List<ExternalPlaylistImportItemDto>? ImportDoneList { get; init; }
}

/// <summary>
/// 外部歌单导入单条任务记录。
/// </summary>
internal sealed record ExternalPlaylistImportItemDto
{
    [JsonPropertyName("id")] public long Id { get; init; }

    [JsonPropertyName("pic")] public string? Pic { get; init; }

    [JsonPropertyName("name")] public string? Name { get; init; }

    [JsonPropertyName("total")] public int Total { get; init; }

    [JsonPropertyName("errMsg")] public string? ErrMsg { get; init; }

    [JsonPropertyName("taskId")] public string? TaskId { get; init; }

    [JsonPropertyName("repeatable")] public int Repeatable { get; init; }

    [JsonPropertyName("importType")] public int ImportType { get; init; }

    [JsonPropertyName("playListId")] public long PlayListId { get; init; }

    [JsonPropertyName("sourceType")] public int SourceType { get; init; }
}
