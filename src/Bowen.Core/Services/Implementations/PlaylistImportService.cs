using System.Globalization;
using Bowen.Core.Api;
using Bowen.Core.Api.Paging;
using Bowen.Core.Services.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bowen.Core.Services.Implementations;

/// <summary>
/// 波点歌单导入服务实现。
/// 采用客户端直导方案：通过已实测的波点歌单详情与曲目接口拉取全量曲目，
/// 新建自建歌单后经 <see cref="PlaylistMusicWriter"/> 写入，并通过上传接口同步原歌单封面。
/// </summary>
public sealed class PlaylistImportService : IPlaylistImportService, IDisposable
{
    private const int TrackPageSize = 100;
    private const int MaxTrackPages = 200;
    private const int PublicPlaylistSource = 4;
    private const int AccountPlaylistSource = 5;
    private const int MaxCoverDownloadBytes = 10 * 1024 * 1024;
    private const int MaxServerImportPollAttempts = 45;
    private static readonly TimeSpan CoverDownloadTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultServerPollInterval = TimeSpan.FromSeconds(2);

    private readonly IBodianApi _api;
    private readonly HttpClient? _coverHttp;
    private readonly TimeSpan _serverPollInterval;
    private readonly ILogger<PlaylistImportService> _logger;

    public PlaylistImportService(
        IBodianApi api,
        HttpMessageHandler? coverHandler = null,
        ILogger<PlaylistImportService>? logger = null,
        TimeSpan? serverPollInterval = null)
    {
        ArgumentNullException.ThrowIfNull(api);

        _api = api;
        _coverHttp = coverHandler is null
            ? null
            : new HttpClient(coverHandler, disposeHandler: false) { Timeout = CoverDownloadTimeout };
        _serverPollInterval = serverPollInterval ?? DefaultServerPollInterval;
        _logger = logger ?? NullLogger<PlaylistImportService>.Instance;
    }

    public void Dispose() => _coverHttp?.Dispose();

    public async Task<PlaylistImportPreviewResult> PreviewAsync(
        string rawInput,
        CancellationToken cancellationToken = default)
    {
        var parseResult = BodianPlaylistLinkParser.Parse(rawInput);
        if (!parseResult.IsSuccess || parseResult.Link is null)
        {
            return PlaylistImportPreviewResult.Fail(
                parseResult,
                parseResult.ErrorMessage ?? "波点歌单链接无效。");
        }

        var link = parseResult.Link;

        // QQ 音乐歌单走波点服务端异步匹配，无需也不支持通过波点 playlist/info 接口离线预览。
        if (link.UsesServerImport)
        {
            var displayName = link.PlaylistId > 0
                ? string.Create(CultureInfo.InvariantCulture, $"QQ音乐歌单 {link.PlaylistId}")
                : "QQ音乐歌单";

            return PlaylistImportPreviewResult.Success(
                parseResult,
                new PlaylistImportPreview
                {
                    Link = link,
                    EffectiveSource = 0,
                    Name = displayName,
                    HasMetadata = false,
                });
        }

        var candidateSources = BuildCandidateSources(link);

        // 先查歌单详情接口；若服务端在某个 source 下返回空对象，尝试候选来源。
        foreach (var source in candidateSources)
        {
            var info = await _api.GetPlaylistInfoAsync(link.PlaylistId, source, cancellationToken).ConfigureAwait(false);
            if (info is not null)
            {
                var resolvedName = string.IsNullOrWhiteSpace(info.Name)
                    ? BuildFallbackPlaylistName(link.PlaylistId)
                    : info.Name.Trim();

                return PlaylistImportPreviewResult.Success(
                    parseResult,
                    new PlaylistImportPreview
                    {
                        Link = link,
                        EffectiveSource = source,
                        Name = resolvedName,
                        CoverImage = info.CoverImage,
                        CoverRawUrl = info.CoverRawUrl,
                        CreatorName = info.CreatorName,
                        MusicCount = info.MusicCount,
                        Description = info.Description,
                        CategoryIds = [.. info.Categories
                            .Select(c => c.Id)
                            .Where(id => id is > 0 and <= int.MaxValue)
                            .Select(id => (int)id)],
                        HasMetadata = true,
                    });
            }
        }

        // 部分来源下 info 可能回空对象但曲目列表可读，拉第一页做兜底验证。
        foreach (var source in candidateSources)
        {
            try
            {
                var cursor = new PagedCursor(PagingConvention.OneBased, pageSize: 20);
                var firstPage = await _api
                    .GetPlaylistTracksAsync(link.PlaylistId, source, cursor, cancellationToken)
                    .ConfigureAwait(false);

                if (firstPage.Items.Count > 0 || (firstPage.Total ?? 0) > 0)
                {
                    var count = firstPage.Total is > 0 ? firstPage.Total.Value : firstPage.Items.Count;
                    var fallbackCover = firstPage.Items.FirstOrDefault(t => t.CoverImage is not null)?.CoverImage;

                    return PlaylistImportPreviewResult.Success(
                        parseResult,
                        new PlaylistImportPreview
                        {
                            Link = link,
                            EffectiveSource = source,
                            Name = BuildFallbackPlaylistName(link.PlaylistId),
                            CoverImage = fallbackCover,
                            MusicCount = count,
                            HasMetadata = false,
                        });
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (BodianNotSignedInException)
            {
                // 账号歌单来源在未登录时会触发登录检查，跳过后继续尝试其余候选来源。
            }
            catch (Exception ex)
            {
                _logger.LogDebug(
                    ex,
                    "通过曲目列表兜底验证歌单失败：playlistId={PlaylistId} source={Source}",
                    link.PlaylistId,
                    source);
            }
        }

        return PlaylistImportPreviewResult.Fail(
            parseResult,
            $"未找到该{link.PlatformDisplayName}歌单，可能已被删除或为私密歌单。");
    }

    public async Task<PlaylistImportResult> ImportAsync(
        PlaylistImportPreview preview,
        string targetName,
        bool isPrivate,
        IProgress<PlaylistImportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(targetName);

        if (preview.UsesServerImport)
        {
            return await ImportViaServerAsync(preview, targetName.Trim(), progress, cancellationToken)
                .ConfigureAwait(false);
        }

        var trimmedName = targetName.Trim();
        if (trimmedName.Length == 0)
        {
            throw new ArgumentException("歌单名不能为空。", nameof(targetName));
        }

        // 阶段 1：分页读取原歌单全量曲目，保序去重。
        var musicIds = await FetchAllTrackIdsAsync(
            preview.Link.PlaylistId,
            preview.EffectiveSource,
            preview.MusicCount,
            progress,
            cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        // 阶段 2：新建目标自建歌单。
        progress?.Report(new PlaylistImportProgress(PlaylistImportStage.CreatingPlaylist, 0, musicIds.Count));
        var newPlaylistId = await _api
            .CreatePlaylistAsync(trimmedName, isPrivate, cancellationToken)
            .ConfigureAwait(false);

        _logger.LogInformation(
            "导入波点歌单：源歌单 {SourceId}（source={Source}）共 {TrackCount} 首，已新建目标歌单 {NewId}「{Name}」",
            preview.Link.PlaylistId,
            preview.EffectiveSource,
            musicIds.Count,
            newPlaylistId,
            trimmedName);

        if (musicIds.Count == 0)
        {
            var syncedEmptyCover = await TryCopyMetadataAsync(newPlaylistId, trimmedName, preview, cancellationToken).ConfigureAwait(false);

            return new PlaylistImportResult
            {
                NewPlaylistId = newPlaylistId,
                PlaylistName = trimmedName,
                IsPrivate = isPrivate,
                TotalTracks = 0,
                AddedTracks = 0,
                FailedTracks = 0,
                Canceled = false,
                CoverImage = syncedEmptyCover,
            };
        }

        // 阶段 3：复用统一写入器逐批写入曲目并上报进度。
        var writeProgress = progress is null
            ? null
            : new Progress<BatchProgress>(p =>
                progress.Report(new PlaylistImportProgress(PlaylistImportStage.AddingTracks, p.Done, p.Total)));

        progress?.Report(new PlaylistImportProgress(PlaylistImportStage.AddingTracks, 0, musicIds.Count));

        var writeResult = await PlaylistMusicWriter.WriteAsync(
            musicIds,
            (batch, ct) => _api.AddPlaylistMusicAsync(newPlaylistId, batch, ct),
            _logger,
            writeProgress,
            cancellationToken).ConfigureAwait(false);

        // 曲目写完后再补一次封面上传 + PUT 同步原歌单封面/简介/标签，
        // 避免加歌过程中被服务端覆盖成首曲封面，且服务端只认上传到波点图床后的封面地址。
        Uri? syncedCover = null;
        if (!writeResult.Canceled)
        {
            syncedCover = await TryCopyMetadataAsync(newPlaylistId, trimmedName, preview, cancellationToken).ConfigureAwait(false);
        }

        return new PlaylistImportResult
        {
            NewPlaylistId = newPlaylistId,
            PlaylistName = trimmedName,
            IsPrivate = isPrivate,
            TotalTracks = musicIds.Count,
            AddedTracks = writeResult.Succeeded,
            FailedTracks = writeResult.Failed,
            Canceled = writeResult.Canceled,
            FailureReason = writeResult.FailureReason,
            CoverImage = syncedCover,
        };
    }

    private async Task<PlaylistImportResult> ImportViaServerAsync(
        PlaylistImportPreview preview,
        string optionalTargetName,
        IProgress<PlaylistImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new PlaylistImportProgress(PlaylistImportStage.SubmittingServerTask, 0, 0));

        // 提交前先记录已有任务 ID，便于轮询时识别本次新生成的任务。
        var baseline = await _api.GetExternalPlaylistImportsAsync(cancellationToken).ConfigureAwait(false);
        var existingTaskIds = new HashSet<long>();
        foreach (var item in baseline.InProgress) existingTaskIds.Add(item.Id);
        foreach (var item in baseline.Completed) existingTaskIds.Add(item.Id);

        await _api.SubmitExternalPlaylistImportAsync(preview.Link.NormalizedUrl, cancellationToken).ConfigureAwait(false);

        progress?.Report(new PlaylistImportProgress(PlaylistImportStage.WaitingServerTask, 0, 0));

        long? trackedTaskId = null;

        for (var attempt = 0; attempt < MaxServerImportPollAttempts; attempt++)
        {
            if (_serverPollInterval > TimeSpan.Zero)
            {
                await Task.Delay(_serverPollInterval, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();

            var snapshot = await _api.GetExternalPlaylistImportsAsync(cancellationToken).ConfigureAwait(false);

            // 检查本次任务是否已出现在已完成列表。
            var done = trackedTaskId.HasValue
                ? snapshot.Completed.FirstOrDefault(t => t.Id == trackedTaskId.Value)
                : snapshot.Completed.FirstOrDefault(t => !existingTaskIds.Contains(t.Id));

            if (done is not null)
            {
                if (done.PlaylistId <= 0)
                {
                    var err = string.IsNullOrWhiteSpace(done.ErrorMessage)
                        ? "服务端未能导入该 QQ音乐歌单，请确认歌单为公开状态。"
                        : done.ErrorMessage;
                    throw new InvalidOperationException(err);
                }

                var finalName = string.IsNullOrWhiteSpace(done.Name)
                    ? (string.IsNullOrWhiteSpace(optionalTargetName) ? preview.Name : optionalTargetName)
                    : done.Name.Trim();

                return new PlaylistImportResult
                {
                    NewPlaylistId = done.PlaylistId,
                    PlaylistName = finalName,
                    IsPrivate = false,
                    TotalTracks = done.Total,
                    AddedTracks = done.Total,
                    FailedTracks = 0,
                    Canceled = false,
                    CoverImage = done.CoverImage,
                };
            }

            // 检查进行中列表：记录任务 ID，若服务端填了 errMsg 则视为导入失败。
            var running = trackedTaskId.HasValue
                ? snapshot.InProgress.FirstOrDefault(t => t.Id == trackedTaskId.Value)
                : snapshot.InProgress.FirstOrDefault(t => !existingTaskIds.Contains(t.Id));

            if (running is not null)
            {
                trackedTaskId ??= running.Id;
                if (!string.IsNullOrWhiteSpace(running.ErrorMessage))
                {
                    throw new InvalidOperationException(running.ErrorMessage);
                }
            }
        }

        // 超时但服务端已受理，提示用户稍后刷新侧栏即可。
        return new PlaylistImportResult
        {
            NewPlaylistId = 0,
            PlaylistName = string.IsNullOrWhiteSpace(optionalTargetName) ? preview.Name : optionalTargetName,
            IsPrivate = false,
            TotalTracks = 0,
            AddedTracks = 0,
            FailedTracks = 0,
            Canceled = false,
            QueuedInBackground = true,
        };
    }

    private async Task<List<long>> FetchAllTrackIdsAsync(
        long playlistId,
        int source,
        int estimatedTotal,
        IProgress<PlaylistImportProgress>? progress,
        CancellationToken cancellationToken)
    {
        var cursor = new PagedCursor(PagingConvention.OneBased, pageSize: TrackPageSize);
        var seen = new HashSet<long>();
        var result = new List<long>();
        var knownTotal = Math.Max(0, estimatedTotal);

        progress?.Report(new PlaylistImportProgress(PlaylistImportStage.FetchingTracks, 0, knownTotal));

        for (var pageIndex = 0; pageIndex < MaxTrackPages && !cursor.Exhausted; pageIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var page = await _api
                .GetPlaylistTracksAsync(playlistId, source, cursor, cancellationToken)
                .ConfigureAwait(false);

            if (page.Total is > 0 && page.Total.Value > knownTotal)
            {
                knownTotal = page.Total.Value;
            }

            foreach (var track in page.Items)
            {
                if (track.Id > 0 && seen.Add(track.Id))
                {
                    result.Add(track.Id);
                }
            }

            progress?.Report(new PlaylistImportProgress(PlaylistImportStage.FetchingTracks, result.Count, knownTotal));

            if (page.Items.Count == 0)
            {
                break;
            }
        }

        return result;
    }

    private async Task<Uri?> TryCopyMetadataAsync(
        long newPlaylistId,
        string targetName,
        PlaylistImportPreview preview,
        CancellationToken cancellationToken)
    {
        if (!preview.HasMetadata)
        {
            return null;
        }

        var hasCover = preview.CoverImage is not null || !string.IsNullOrWhiteSpace(preview.CoverRawUrl);
        var hasDescription = !string.IsNullOrWhiteSpace(preview.Description);
        var hasCategories = preview.CategoryIds.Count > 0;
        if (!hasCover && !hasDescription && !hasCategories)
        {
            return null;
        }

        var picForUpdate = preview.CoverRawUrl;
        var uploadedCoverUrl = await TryReuploadCoverAsync(newPlaylistId, preview.CoverImage, cancellationToken)
            .ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(uploadedCoverUrl))
        {
            picForUpdate = uploadedCoverUrl;
        }

        try
        {
            await _api.UpdatePlaylistAsync(
                newPlaylistId,
                targetName,
                preview.Description,
                picForUpdate,
                preview.CategoryIds,
                cancellationToken).ConfigureAwait(false);

            return HttpUrl.TryParse(picForUpdate) ?? preview.CoverImage;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 元数据同步失败不应中断导入流程（歌单已创建，曲目已写入）。
            _logger.LogWarning(
                ex,
                "同步导入歌单封面或简介失败：playlistId={PlaylistId}",
                newPlaylistId);
            return null;
        }
    }

    private async Task<string?> TryReuploadCoverAsync(
        long newPlaylistId,
        Uri? coverImage,
        CancellationToken cancellationToken)
    {
        if (coverImage is null || _coverHttp is null)
        {
            return null;
        }

        if (coverImage.Scheme != Uri.UriSchemeHttp && coverImage.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        try
        {
            using var response = await _coverHttp
                .GetAsync(coverImage, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug(
                    "下载原歌单封面失败：status={Status} playlistId={PlaylistId}",
                    (int)response.StatusCode,
                    newPlaylistId);
                return null;
            }

            if (response.Content.Headers.ContentLength is > MaxCoverDownloadBytes)
            {
                _logger.LogDebug("原歌单封面超过大小上限，跳过上传：playlistId={PlaylistId}", newPlaylistId);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxCoverDownloadBytes)
                {
                    _logger.LogDebug("原歌单封面流超过大小上限，跳过上传：playlistId={PlaylistId}", newPlaylistId);
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }

            if (buffer.Length == 0)
            {
                return null;
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            var (fileName, contentType) = ResolveCoverFileInfo(mediaType, coverImage);

            return await _api
                .UploadPlaylistCoverAsync(newPlaylistId, buffer.ToArray(), fileName, contentType, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "转存原歌单封面失败，回退使用原始封面地址：playlistId={PlaylistId}",
                newPlaylistId);
            return null;
        }
    }

    private static (string FileName, string ContentType) ResolveCoverFileInfo(string? mediaType, Uri coverUri)
    {
        if (!string.IsNullOrWhiteSpace(mediaType))
        {
            if (mediaType.Equals("image/png", StringComparison.OrdinalIgnoreCase))
            {
                return ("cover.png", "image/png");
            }

            if (mediaType.Equals("image/webp", StringComparison.OrdinalIgnoreCase))
            {
                return ("cover.webp", "image/webp");
            }

            if (mediaType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase)
                || mediaType.Equals("image/jpg", StringComparison.OrdinalIgnoreCase))
            {
                return ("cover.jpg", "image/jpeg");
            }
        }

        var path = coverUri.AbsolutePath;
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            return ("cover.png", "image/png");
        }

        if (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
        {
            return ("cover.webp", "image/webp");
        }

        return ("cover.jpg", "image/jpeg");
    }

    private static List<int> BuildCandidateSources(BodianPlaylistLink link)
    {
        // 酷我公开歌单与波点 source=4 同源，不需要再试账号歌单 source=5。
        if (link.Platform == PlaylistImportPlatform.Kuwo)
        {
            return [PublicPlaylistSource];
        }

        var sources = new List<int> { link.Source };

        if (link.Source != PublicPlaylistSource)
        {
            sources.Add(PublicPlaylistSource);
        }

        if (link.Source != AccountPlaylistSource)
        {
            sources.Add(AccountPlaylistSource);
        }

        return sources;
    }

    private static string BuildFallbackPlaylistName(long playlistId) =>
        string.Create(CultureInfo.InvariantCulture, $"波点歌单 {playlistId}");
}
