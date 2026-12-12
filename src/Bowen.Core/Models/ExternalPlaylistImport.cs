namespace Bowen.Core.Models;

/// <summary>
/// 外部歌单服务端导入任务列表快照。
/// </summary>
public sealed record ExternalPlaylistImportSnapshot
{
    /// <summary>进行中的任务列表。</summary>
    public IReadOnlyList<ExternalPlaylistImportTask> InProgress { get; init; } = [];

    /// <summary>已完成的任务列表。</summary>
    public IReadOnlyList<ExternalPlaylistImportTask> Completed { get; init; } = [];
}

/// <summary>
/// 外部歌单服务端导入的单条任务记录。
/// </summary>
public sealed record ExternalPlaylistImportTask
{
    /// <summary>任务主键 ID。</summary>
    public required long Id { get; init; }

    /// <summary>任务显示名称；完成后即为服务端创建的歌单名。</summary>
    public string Name { get; init; } = "";

    /// <summary>封面地址。</summary>
    public Uri? CoverImage { get; init; }

    /// <summary>导入完成后服务端生成的自建歌单 ID；进行中时为 0。</summary>
    public long PlaylistId { get; init; }

    /// <summary>导入成功的曲目数。</summary>
    public int Total { get; init; }

    /// <summary>失败说明；为空表示无错误。</summary>
    public string ErrorMessage { get; init; } = "";

    /// <summary>是否允许重试。</summary>
    public bool Repeatable { get; init; }
}
