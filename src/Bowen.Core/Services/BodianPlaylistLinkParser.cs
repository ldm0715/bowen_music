using System.Globalization;
using System.Text.RegularExpressions;

namespace Bowen.Core.Services;

/// <summary>
/// 支持导入的歌单来源平台。
/// </summary>
public enum PlaylistImportPlatform
{
    /// <summary>波点音乐（客户端直导）。</summary>
    Bodian = 0,

    /// <summary>酷我音乐（与波点同源，source=4 客户端直导）。</summary>
    Kuwo = 1,

    /// <summary>QQ 音乐（走波点服务端外部歌单导入接口）。</summary>
    QqMusic = 2,
}

/// <summary>
/// 歌单链接解析失败原因。
/// </summary>
public enum BodianPlaylistLinkError
{
    /// <summary>解析成功。</summary>
    None = 0,

    /// <summary>输入为空白。</summary>
    EmptyInput,

    /// <summary>未找到有效链接或链接格式不正确。</summary>
    InvalidLink,

    /// <summary>链接有效，但不属于支持的平台（波点 / 酷我 / QQ 音乐）。</summary>
    NotBodianLink,

    /// <summary>属于支持的平台，但不是歌单链接。</summary>
    NotPlaylistLink,

    /// <summary>是歌单链接，但缺少有效的歌单 ID。</summary>
    MissingPlaylistId,
}

/// <summary>
/// 解析后的歌单链接参数。
/// </summary>
public sealed record BodianPlaylistLink
{
    /// <summary>识别出的来源平台。</summary>
    public PlaylistImportPlatform Platform { get; init; } = PlaylistImportPlatform.Bodian;

    /// <summary>歌单 ID（数字 ID，部分 QQ 音乐短链暂无法离线解析 ID 时为 0）。</summary>
    public required long PlaylistId { get; init; }

    /// <summary>歌单来源参数，波点缺省与酷我固定为 4；QQ 音乐外部导入不使用该值。</summary>
    public required int Source { get; init; }

    /// <summary>提取出的原始链接字符串。</summary>
    public required string NormalizedUrl { get; init; }

    /// <summary>歌单拥有者 ID，链接未携带时为 null。</summary>
    public long? OwnerId { get; init; }

    /// <summary>链接中是否显式携带了正整数 source 参数。</summary>
    public bool HasExplicitSource { get; init; }

    /// <summary>平台中文显示名。</summary>
    public string PlatformDisplayName => Platform switch
    {
        PlaylistImportPlatform.Bodian => "波点",
        PlaylistImportPlatform.Kuwo => "酷我",
        PlaylistImportPlatform.QqMusic => "QQ音乐",
        _ => "波点",
    };

    /// <summary>是否走波点服务端外部导入（QQ 音乐），而非客户端直导（波点 / 酷我）。</summary>
    public bool UsesServerImport => Platform == PlaylistImportPlatform.QqMusic;
}

/// <summary>
/// 歌单链接解析与三级校验结果。
/// </summary>
public sealed record BodianPlaylistLinkParseResult
{
    /// <summary>是否解析成功。</summary>
    public bool IsSuccess => Error == BodianPlaylistLinkError.None && Link is not null;

    /// <summary>错误分类。</summary>
    public BodianPlaylistLinkError Error { get; init; }

    /// <summary>面向用户的错误说明。</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>成功时返回解析结果。</summary>
    public BodianPlaylistLink? Link { get; init; }

    /// <summary>当识别为支持平台的其他类型链接时记录其类型名称，例如歌曲、专辑、歌手。</summary>
    public string? DetectedLinkKind { get; init; }

    public static BodianPlaylistLinkParseResult Success(BodianPlaylistLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        return new BodianPlaylistLinkParseResult
        {
            Error = BodianPlaylistLinkError.None,
            Link = link,
        };
    }

    public static BodianPlaylistLinkParseResult Fail(
        BodianPlaylistLinkError error,
        string errorMessage,
        string? detectedLinkKind = null)
    {
        return new BodianPlaylistLinkParseResult
        {
            Error = error,
            ErrorMessage = errorMessage,
            DetectedLinkKind = detectedLinkKind,
        };
    }
}

/// <summary>
/// 波点 / 酷我 / QQ 音乐歌单分享链接提取与三级校验器。
/// </summary>
/// <remarks>
/// 严格依次判断：链接格式是否正确、是否属于支持平台（波点 / 酷我 / QQ 音乐）、是否为歌单链接。
/// </remarks>
public static partial class BodianPlaylistLinkParser
{
    /// <summary>官方公开歌单默认 source 值。</summary>
    public const int DefaultPlaylistSource = 4;

    private static readonly string[] BodianDedicatedHosts =
    [
        "bodian-oia.kuwo.cn",
        "bodian.kuwo.cn",
        "ab-bodian.kuwo.cn",
        "bd-api.kuwo.cn",
    ];

    private const string H5KuwoHost = "h5app.kuwo.cn";

    /// <summary>
    /// 从原始输入文本中提取并校验歌单链接。
    /// 支持直接粘贴 URL，或粘贴包含分享文案的整段文本。
    /// </summary>
    public static BodianPlaylistLinkParseResult Parse(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.EmptyInput,
                "请粘贴波点、酷我或 QQ音乐歌单分享链接。");
        }

        var candidate = ExtractCandidateUrl(rawInput);
        if (candidate is null)
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.InvalidLink,
                "未识别到有效链接，请粘贴完整的歌单分享链接。");
        }

        if (!TryParseSupportedUri(candidate, out var uri, out var isBodianScheme))
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.InvalidLink,
                "链接格式不正确，请检查是否复制完整。");
        }

        if (isBodianScheme)
        {
            return ParseBodianAppScheme(uri, candidate);
        }

        if (IsBodianWebUri(uri))
        {
            return ParseBodianWebUri(uri, candidate);
        }

        if (IsKuwoWebUri(uri))
        {
            return ParseKuwoWebUri(uri, candidate);
        }

        if (IsQqMusicWebUri(uri))
        {
            return ParseQqMusicWebUri(uri, candidate);
        }

        return BodianPlaylistLinkParseResult.Fail(
            BodianPlaylistLinkError.NotBodianLink,
            "暂不支持该平台链接，目前支持导入波点、酷我和 QQ音乐歌单。");
    }

    private static string? ExtractCandidateUrl(string rawInput)
    {
        var match = UrlCandidateRegex().Match(rawInput);
        if (match.Success)
        {
            return TrimTrailingPunctuation(match.Value);
        }

        var trimmed = rawInput.Trim();
        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            var firstToken = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
            return TrimTrailingPunctuation(firstToken);
        }

        return null;
    }

    private static string TrimTrailingPunctuation(string value)
    {
        return value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}', '"', '\'', '>', '。', '，', '；', '：', '！', '？', '）', '】', '》', '”', '’');
    }

    private static bool TryParseSupportedUri(string candidate, out Uri uri, out bool isBodianScheme)
    {
        isBodianScheme = false;

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) || parsed is null)
        {
            uri = null!;
            return false;
        }

        if (parsed.Scheme.Equals("bodianmusic", StringComparison.OrdinalIgnoreCase)
            || parsed.Scheme.Equals("bodian.kuwo.cn", StringComparison.OrdinalIgnoreCase))
        {
            uri = parsed;
            isBodianScheme = true;
            return true;
        }

        if (!parsed.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            uri = null!;
            return false;
        }

        if (string.IsNullOrWhiteSpace(parsed.Host)
            || !parsed.Host.Contains('.', StringComparison.Ordinal)
            || parsed.Host.StartsWith('.')
            || parsed.Host.EndsWith('.'))
        {
            uri = null!;
            return false;
        }

        uri = parsed;
        return true;
    }

    private static bool IsBodianWebUri(Uri uri)
    {
        var host = uri.Host;

        foreach (var dedicated in BodianDedicatedHosts)
        {
            if (host.Equals(dedicated, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (host.Equals(H5KuwoHost, StringComparison.OrdinalIgnoreCase))
        {
            var path = uri.AbsolutePath;
            return path.StartsWith("/m/bodian/", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/m/bodian", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/m/uat_bodian", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static bool IsKuwoWebUri(Uri uri)
    {
        var host = uri.Host;
        if (host.Equals("kuwo.cn", StringComparison.OrdinalIgnoreCase)
            || host.Equals("www.kuwo.cn", StringComparison.OrdinalIgnoreCase)
            || host.Equals("m.kuwo.cn", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (host.Equals(H5KuwoHost, StringComparison.OrdinalIgnoreCase))
        {
            var path = uri.AbsolutePath;
            return !path.StartsWith("/m/bodian", StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith("/m/uat_bodian", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static bool IsQqMusicWebUri(Uri uri)
    {
        var host = uri.Host;
        return host.Equals("y.qq.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".y.qq.com", StringComparison.OrdinalIgnoreCase);
    }

    private static BodianPlaylistLinkParseResult ParseBodianWebUri(Uri uri, string originalCandidate)
    {
        var path = uri.AbsolutePath;
        var fileName = ExtractFileName(path);
        var query = ParseQueryParameters(uri);

        if (fileName.Equals("collection.html", StringComparison.OrdinalIgnoreCase))
        {
            return BuildBodianPlaylistResult(query, originalCandidate, allowSongListParam: false);
        }

        if (uri.Host.Equals("bodian-oia.kuwo.cn", StringComparison.OrdinalIgnoreCase)
            && fileName.Equals("download.html", StringComparison.OrdinalIgnoreCase))
        {
            return ParseDownloadOrSchemeQuery(query, originalCandidate);
        }

        var kind = IdentifyNonPlaylistHtmlKind(fileName);
        if (kind is not null)
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.NotPlaylistLink,
                $"这是波点{kind}链接，不是歌单链接。",
                detectedLinkKind: kind);
        }

        return BodianPlaylistLinkParseResult.Fail(
            BodianPlaylistLinkError.NotPlaylistLink,
            "这是波点音乐链接，但不是歌单链接。");
    }

    private static BodianPlaylistLinkParseResult ParseKuwoWebUri(Uri uri, string originalCandidate)
    {
        var path = uri.AbsolutePath;
        var query = ParseQueryParameters(uri);

        // 酷我常见歌单路径：
        // - https://m.kuwo.cn/newh5app/playlist_detail/3693226479
        // - https://www.kuwo.cn/playlist_detail/3693226479
        // - https://m.kuwo.cn/newh5app/playlist_detail?pid=3693226479
        var pathMatch = KuwoPlaylistPathRegex().Match(path);
        if (pathMatch.Success)
        {
            var rawId = pathMatch.Groups["id"].Value;
            if (string.IsNullOrEmpty(rawId))
            {
                query.TryGetValue("pid", out rawId);
                if (string.IsNullOrWhiteSpace(rawId))
                {
                    query.TryGetValue("id", out rawId);
                }
            }

            if (string.IsNullOrWhiteSpace(rawId)
                || !long.TryParse(rawId.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var playlistId)
                || playlistId <= 0)
            {
                return BodianPlaylistLinkParseResult.Fail(
                    BodianPlaylistLinkError.MissingPlaylistId,
                    "酷我歌单链接缺少有效的歌单 ID，请重新复制分享链接。");
            }

            return BodianPlaylistLinkParseResult.Success(new BodianPlaylistLink
            {
                Platform = PlaylistImportPlatform.Kuwo,
                PlaylistId = playlistId,
                Source = DefaultPlaylistSource,
                NormalizedUrl = originalCandidate,
                HasExplicitSource = false,
            });
        }

        var kind = IdentifyKuwoNonPlaylistKind(path);
        if (kind is not null)
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.NotPlaylistLink,
                $"这是酷我{kind}链接，不是歌单链接。",
                detectedLinkKind: kind);
        }

        return BodianPlaylistLinkParseResult.Fail(
            BodianPlaylistLinkError.NotPlaylistLink,
            "这是酷我音乐链接，但不是歌单链接。");
    }

    private static BodianPlaylistLinkParseResult ParseQqMusicWebUri(Uri uri, string originalCandidate)
    {
        var path = uri.AbsolutePath;
        var fileName = ExtractFileName(path);
        var query = ParseQueryParameters(uri);

        // QQ 音乐常见歌单链接：
        // - https://i2.y.qq.com/n3/other/pages/details/playlist.html?...&id=7526057833
        // - https://c6.y.qq.com/base/fcgi-bin/u?__=... （短链，无显式页面名）
        // - https://i.y.qq.com/n2/m/share/details/taoge.html?id=7526057833
        // - https://y.qq.com/n/ryqq/playlist/7526057833
        // - https://y.qq.com/n/yqq/playlist/7526057833.html
        if (fileName.Equals("playlist.html", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("taoge.html", StringComparison.OrdinalIgnoreCase))
        {
            return BuildQqPlaylistResultFromQuery(query, originalCandidate);
        }

        var pathMatch = QqPlaylistPathRegex().Match(path);
        if (pathMatch.Success)
        {
            var rawId = pathMatch.Groups["id"].Value;
            if (string.IsNullOrWhiteSpace(rawId)
                || !long.TryParse(rawId.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var playlistId)
                || playlistId <= 0)
            {
                return BodianPlaylistLinkParseResult.Fail(
                    BodianPlaylistLinkError.MissingPlaylistId,
                    "QQ音乐歌单链接缺少有效的歌单 ID，请重新复制分享链接。");
            }

            return BodianPlaylistLinkParseResult.Success(new BodianPlaylistLink
            {
                Platform = PlaylistImportPlatform.QqMusic,
                PlaylistId = playlistId,
                Source = 0,
                NormalizedUrl = originalCandidate,
            });
        }

        // QQ 音乐分享短链（如 c6.y.qq.com/base/fcgi-bin/u?__=...）无法离线展开，但服务端支持解析。
        if (path.Equals("/base/fcgi-bin/u", StringComparison.OrdinalIgnoreCase)
            && query.TryGetValue("__", out var shortCode)
            && !string.IsNullOrWhiteSpace(shortCode))
        {
            return BodianPlaylistLinkParseResult.Success(new BodianPlaylistLink
            {
                Platform = PlaylistImportPlatform.QqMusic,
                PlaylistId = 0,
                Source = 0,
                NormalizedUrl = originalCandidate,
            });
        }

        var kind = IdentifyQqNonPlaylistKind(path, fileName);
        if (kind is not null)
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.NotPlaylistLink,
                $"这是 QQ音乐{kind}链接，不是歌单链接。",
                detectedLinkKind: kind);
        }

        return BodianPlaylistLinkParseResult.Fail(
            BodianPlaylistLinkError.NotPlaylistLink,
            "这是 QQ音乐链接，但不是歌单链接。");
    }

    private static BodianPlaylistLinkParseResult BuildQqPlaylistResultFromQuery(
        Dictionary<string, string> query,
        string originalCandidate)
    {
        string? rawId = null;
        if (query.TryGetValue("id", out var id))
        {
            rawId = id;
        }
        else if (query.TryGetValue("disstid", out var disstid))
        {
            rawId = disstid;
        }
        else if (query.TryGetValue("tid", out var tid))
        {
            rawId = tid;
        }

        if (string.IsNullOrWhiteSpace(rawId)
            || !long.TryParse(rawId.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var playlistId)
            || playlistId <= 0)
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.MissingPlaylistId,
                "QQ音乐歌单链接缺少有效的歌单 ID，请重新复制分享链接。");
        }

        return BodianPlaylistLinkParseResult.Success(new BodianPlaylistLink
        {
            Platform = PlaylistImportPlatform.QqMusic,
            PlaylistId = playlistId,
            Source = 0,
            NormalizedUrl = originalCandidate,
        });
    }

    private static BodianPlaylistLinkParseResult ParseBodianAppScheme(Uri uri, string originalCandidate)
    {
        var query = ParseQueryParameters(uri);
        return ParseDownloadOrSchemeQuery(query, originalCandidate);
    }

    private static BodianPlaylistLinkParseResult ParseDownloadOrSchemeQuery(
        Dictionary<string, string> query,
        string originalCandidate)
    {
        if (query.ContainsKey("playlistId") || query.ContainsKey("songlist"))
        {
            return BuildBodianPlaylistResult(query, originalCandidate, allowSongListParam: true);
        }

        if (query.TryGetValue("pageName", out var pageName))
        {
            if (pageName.Equals("songlist", StringComparison.OrdinalIgnoreCase)
                || pageName.Equals("playlist", StringComparison.OrdinalIgnoreCase))
            {
                return BuildBodianPlaylistResult(query, originalCandidate, allowSongListParam: true);
            }

            var pageKind = IdentifySchemePageKind(pageName);
            if (pageKind is not null)
            {
                return BodianPlaylistLinkParseResult.Fail(
                    BodianPlaylistLinkError.NotPlaylistLink,
                    $"这是波点{pageKind}链接，不是歌单链接。",
                    detectedLinkKind: pageKind);
            }
        }

        if (query.ContainsKey("musicId") || query.ContainsKey("music"))
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.NotPlaylistLink,
                "这是波点歌曲链接，不是歌单链接。",
                detectedLinkKind: "歌曲");
        }

        if (query.ContainsKey("album") || query.ContainsKey("albumid"))
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.NotPlaylistLink,
                "这是波点专辑链接，不是歌单链接。",
                detectedLinkKind: "专辑");
        }

        if (query.ContainsKey("singer") || query.ContainsKey("singerId"))
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.NotPlaylistLink,
                "这是波点歌手链接，不是歌单链接。",
                detectedLinkKind: "歌手");
        }

        return BodianPlaylistLinkParseResult.Fail(
            BodianPlaylistLinkError.NotPlaylistLink,
            "这是波点音乐链接，但不是歌单链接。");
    }

    private static BodianPlaylistLinkParseResult BuildBodianPlaylistResult(
        Dictionary<string, string> query,
        string originalCandidate,
        bool allowSongListParam)
    {
        string? rawId = null;
        if (query.TryGetValue("playlistId", out var pid))
        {
            rawId = pid;
        }
        else if (allowSongListParam && query.TryGetValue("songlist", out var songlistId))
        {
            rawId = songlistId;
        }
        else if (allowSongListParam && query.TryGetValue("sId", out var sid))
        {
            rawId = sid;
        }

        if (string.IsNullOrWhiteSpace(rawId)
            || !long.TryParse(rawId.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var playlistId)
            || playlistId <= 0)
        {
            return BodianPlaylistLinkParseResult.Fail(
                BodianPlaylistLinkError.MissingPlaylistId,
                "波点歌单链接缺少有效的歌单 ID，请重新复制分享链接。");
        }

        var source = DefaultPlaylistSource;
        var hasExplicitSource = false;

        if (query.TryGetValue("source", out var rawSource) && !string.IsNullOrWhiteSpace(rawSource))
        {
            if (!int.TryParse(rawSource.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedSource)
                || parsedSource <= 0)
            {
                return BodianPlaylistLinkParseResult.Fail(
                    BodianPlaylistLinkError.InvalidLink,
                    "波点歌单链接中的 source 参数格式不正确。");
            }

            source = parsedSource;
            hasExplicitSource = true;
        }

        long? ownerId = null;
        if (query.TryGetValue("ownerId", out var rawOwner)
            && long.TryParse(rawOwner.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedOwner)
            && parsedOwner > 0)
        {
            ownerId = parsedOwner;
        }

        return BodianPlaylistLinkParseResult.Success(new BodianPlaylistLink
        {
            Platform = PlaylistImportPlatform.Bodian,
            PlaylistId = playlistId,
            Source = source,
            NormalizedUrl = originalCandidate,
            OwnerId = ownerId,
            HasExplicitSource = hasExplicitSource,
        });
    }

    private static string ExtractFileName(string absolutePath)
    {
        var trimmed = absolutePath.TrimEnd('/');
        var lastSlash = trimmed.LastIndexOf('/');
        return lastSlash >= 0 ? trimmed[(lastSlash + 1)..] : trimmed;
    }

    private static string? IdentifyNonPlaylistHtmlKind(string fileName)
    {
        if (fileName.Equals("playMusic.html", StringComparison.OrdinalIgnoreCase)) return "歌曲";
        if (fileName.Equals("album.html", StringComparison.OrdinalIgnoreCase)) return "专辑";
        if (fileName.Equals("singer.html", StringComparison.OrdinalIgnoreCase)) return "歌手";
        if (fileName.Equals("rank.html", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("rank_search.html", StringComparison.OrdinalIgnoreCase)) return "榜单";
        if (fileName.Equals("play.html", StringComparison.OrdinalIgnoreCase)) return "MV";
        if (fileName.Equals("topic.html", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("topicRes.html", StringComparison.OrdinalIgnoreCase)) return "话题";
        if (fileName.Equals("index.html", StringComparison.OrdinalIgnoreCase)) return "主页";
        if (fileName.Equals("invite.html", StringComparison.OrdinalIgnoreCase)) return "一起听邀请";
        if (fileName.Equals("voiceroomSharepage.html", StringComparison.OrdinalIgnoreCase)) return "语音房";
        if (fileName.Equals("wallComment.html", StringComparison.OrdinalIgnoreCase)) return "评论";
        return null;
    }

    private static string? IdentifyKuwoNonPlaylistKind(string path)
    {
        if (path.Contains("/play_detail/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/yinyue/", StringComparison.OrdinalIgnoreCase)) return "歌曲";
        if (path.Contains("/album_detail/", StringComparison.OrdinalIgnoreCase)) return "专辑";
        if (path.Contains("/singer_detail/", StringComparison.OrdinalIgnoreCase)) return "歌手";
        if (path.Contains("/mvplay/", StringComparison.OrdinalIgnoreCase)) return "MV";
        if (path.Contains("/rankList", StringComparison.OrdinalIgnoreCase)) return "榜单";
        return null;
    }

    private static string? IdentifyQqNonPlaylistKind(string path, string fileName)
    {
        if (fileName.Equals("song.html", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/songDetail/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/song/", StringComparison.OrdinalIgnoreCase)) return "歌曲";
        if (fileName.Equals("album.html", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/albumDetail/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/album/", StringComparison.OrdinalIgnoreCase)) return "专辑";
        if (fileName.Equals("singer.html", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/singer/", StringComparison.OrdinalIgnoreCase)) return "歌手";
        if (fileName.Equals("toplist.html", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/toplist/", StringComparison.OrdinalIgnoreCase)) return "榜单";
        if (fileName.Equals("mv.html", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/mv/", StringComparison.OrdinalIgnoreCase)) return "MV";
        return null;
    }

    private static string? IdentifySchemePageKind(string pageName)
    {
        if (pageName.Equals("playMv", StringComparison.OrdinalIgnoreCase)) return "MV";
        if (pageName.Equals("bdpersonal", StringComparison.OrdinalIgnoreCase)) return "个人主页";
        if (pageName.Equals("album", StringComparison.OrdinalIgnoreCase)) return "专辑";
        if (pageName.Equals("singer", StringComparison.OrdinalIgnoreCase)) return "歌手";
        return null;
    }

    private static Dictionary<string, string> ParseQueryParameters(Uri uri)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        AppendQuerySegment(result, uri.Query);

        if (!string.IsNullOrEmpty(uri.Fragment))
        {
            var qIndex = uri.Fragment.IndexOf('?', StringComparison.Ordinal);
            if (qIndex >= 0 && qIndex + 1 < uri.Fragment.Length)
            {
                AppendQuerySegment(result, uri.Fragment[qIndex..]);
            }
        }

        return result;
    }

    private static void AppendQuerySegment(Dictionary<string, string> target, string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return;
        }

        var span = query.AsSpan();
        if (span[0] == '?')
        {
            span = span[1..];
        }

        while (!span.IsEmpty)
        {
            var ampIndex = span.IndexOf('&');
            ReadOnlySpan<char> pair;
            if (ampIndex < 0)
            {
                pair = span;
                span = ReadOnlySpan<char>.Empty;
            }
            else
            {
                pair = span[..ampIndex];
                span = span[(ampIndex + 1)..];
            }

            if (pair.IsEmpty)
            {
                continue;
            }

            var eqIndex = pair.IndexOf('=');
            string key;
            string value;
            if (eqIndex < 0)
            {
                key = UnescapeSafe(pair.ToString());
                value = "";
            }
            else
            {
                key = UnescapeSafe(pair[..eqIndex].ToString());
                value = UnescapeSafe(pair[(eqIndex + 1)..].ToString());
            }

            if (!string.IsNullOrEmpty(key) && !target.ContainsKey(key))
            {
                target[key] = value;
            }
        }
    }

    private static string UnescapeSafe(string raw)
    {
        try
        {
            return Uri.UnescapeDataString(raw.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return raw;
        }
    }

    [GeneratedRegex(@"(?:https?|bodian\.kuwo\.cn|bodianmusic)://[A-Za-z0-9\-._~:/?#\[\]@!$&()*+,;=%]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlCandidateRegex();

    [GeneratedRegex(@"/(?:newh5app/)?playlist_detail(?:/(?<id>[^/?#]+))?/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KuwoPlaylistPathRegex();

    [GeneratedRegex(@"/n/(?:ryqq|yqq)/playlist/(?<id>[^/?#.]+)(?:\.html)?/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QqPlaylistPathRegex();
}
