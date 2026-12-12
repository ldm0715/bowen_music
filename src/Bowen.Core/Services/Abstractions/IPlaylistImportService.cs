using Bowen.Core.Models;

namespace Bowen.Core.Services.Abstractions;

/// <summary>
/// 歌单导入阶段。
/// </summary>
public enum PlaylistImportStage
{
    /// <summary>正在拉取原歌单曲目列表。</summary>
    FetchingTracks,

    /// <summary>正在创建目标自建歌单。</summary>
    CreatingPlaylist,

    /// <summary>正在将曲目写入目标歌单。</summary>
    AddingTracks,

    /// <summary>正在向波点服务端提交外部歌单导入任务。</summary>
    SubmittingServerTask,

    /// <summary>波点服务端正在解析外部歌单并匹配曲目。</summary>
    WaitingServerTask,
}

/// <summary>
/// 导入过程中的实时进度。
/// </summary>
/// <param name="Stage">当前阶段。</param>
/// <param name="Done">当前阶段已完成条数。</param>
/// <param name="Total">当前阶段总条数；未知时为 0。</param>
public readonly record struct PlaylistImportProgress(PlaylistImportStage Stage, int Done, int Total);

/// <summary>
/// 解析波点歌单链接后得到的预览信息。
/// </summary>
public sealed record PlaylistImportPreview
{
    /// <summary>解析出的原始链接参数。</summary>
    public required BodianPlaylistLink Link { get; init; }

    /// <summary>实际可用于读取该歌单的 source 参数。</summary>
    public required int EffectiveSource { get; init; }

    /// <summary>歌单名称。</summary>
    public required string Name { get; init; }

    /// <summary>歌单封面。</summary>
    public Uri? CoverImage { get; init; }

    /// <summary>服务端返回的原始封面字符串，用于导入后回写封面。</summary>
    public string CoverRawUrl { get; init; } = "";

    /// <summary>创建者名称，拿不到时为空串。</summary>
    public string CreatorName { get; init; } = "";

    /// <summary>歌单曲目数。</summary>
    public int MusicCount { get; init; }

    /// <summary>歌单简介。</summary>
    public string Description { get; init; } = "";

    /// <summary>原歌单标签 ID 列表。</summary>
    public IReadOnlyList<int> CategoryIds { get; init; } = [];

    /// <summary>是否成功拿到歌单详情元数据（false 表示仅从曲目接口回退得到或外部服务端导入）。</summary>
    public bool HasMetadata { get; init; }

    /// <summary>是否走波点服务端异步外部导入（QQ 音乐歌单）。</summary>
    public bool UsesServerImport => Link.UsesServerImport;
}

/// <summary>
/// 歌单预览结果。
/// </summary>
public sealed record PlaylistImportPreviewResult
{
    /// <summary>是否预览成功。</summary>
    public bool IsSuccess => Preview is not null && ErrorMessage is null;

    /// <summary>本地链接校验结果。</summary>
    public required BodianPlaylistLinkParseResult ParseResult { get; init; }

    /// <summary>预览成功时的歌单信息。</summary>
    public PlaylistImportPreview? Preview { get; init; }

    /// <summary>失败原因说明。</summary>
    public string? ErrorMessage { get; init; }

    public static PlaylistImportPreviewResult Success(
        BodianPlaylistLinkParseResult parseResult,
        PlaylistImportPreview preview)
    {
        return new PlaylistImportPreviewResult
        {
            ParseResult = parseResult,
            Preview = preview,
        };
    }

    public static PlaylistImportPreviewResult Fail(
        BodianPlaylistLinkParseResult parseResult,
        string errorMessage)
    {
        return new PlaylistImportPreviewResult
        {
            ParseResult = parseResult,
            ErrorMessage = errorMessage,
        };
    }
}

/// <summary>
/// 波点歌单导入结果。
/// </summary>
public sealed record PlaylistImportResult
{
    /// <summary>新建出来的目标歌单 ID。</summary>
    public required long NewPlaylistId { get; init; }

    /// <summary>新建出来的目标歌单名称。</summary>
    public required string PlaylistName { get; init; }

    /// <summary>是否设为隐私歌单。</summary>
    public required bool IsPrivate { get; init; }

    /// <summary>原歌单读取到的有效曲目总数。</summary>
    public required int TotalTracks { get; init; }

    /// <summary>成功写入目标歌单的曲目数。</summary>
    public required int AddedTracks { get; init; }

    /// <summary>写入失败的曲目数。</summary>
    public required int FailedTracks { get; init; }

    /// <summary>是否在写入阶段被用户取消。</summary>
    public required bool Canceled { get; init; }

    /// <summary>最后一次失败时服务端返回的说明。</summary>
    public string? FailureReason { get; init; }

    /// <summary>同步到目标歌单后实际生效的封面地址。</summary>
    public Uri? CoverImage { get; init; }

    /// <summary>是否已提交到波点服务端队列但等待超时，服务端仍在后台导入中。</summary>
    public bool QueuedInBackground { get; init; }

    /// <summary>新建的目标歌单模型，便于直接插入侧栏列表。</summary>
    public Playlist ToCreatedPlaylist(Uri? fallbackCoverImage = null) => new()
    {
        Id = NewPlaylistId,
        Name = PlaylistName,
        MusicCount = AddedTracks,
        CoverImage = CoverImage ?? fallbackCoverImage,
        IsPrivate = IsPrivate,
    };
}

/// <summary>
/// 波点歌单导入服务：负责链接校验、预览歌单与直导为当前账号的自建歌单。
/// </summary>
public interface IPlaylistImportService
{
    /// <summary>
    /// 校验链接并拉取波点歌单预览信息。
    /// 链接格式不正确、非波点链接或非歌单链接时立即返回失败，不发网络请求。
    /// </summary>
    Task<PlaylistImportPreviewResult> PreviewAsync(
        string rawInput,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 将已预览的波点歌单导入为当前账号的自建歌单。
    /// </summary>
    Task<PlaylistImportResult> ImportAsync(
        PlaylistImportPreview preview,
        string targetName,
        bool isPrivate,
        IProgress<PlaylistImportProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
