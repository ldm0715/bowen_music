using Bowen.Core.Api;
using Bowen.Core.Api.Paging;
using Bowen.Core.Models;
using Bowen.Core.Services;
using Bowen.Core.Services.Abstractions;
using Bowen.WinUI.Playback;
using Bowen.WinUI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bowen.WinUI.ViewModels;

/// <summary>
/// 歌手详情页。
/// </summary>
/// <remarks>
/// <para>
/// <b>三个页签各有自己的数据</b>，且都按需加载：歌曲进页面就拉，
/// 专辑与介绍要等用户切过去 —— 大多数人只看歌曲，没必要为一次点击付三个请求。
/// </para>
/// <para>
/// <b>详情是补的，不是必须的</b>：导航过来时只有 id、名字与头像（从曲目行进来时连计数都没有），
/// 别名、粉丝数、简介都要靠 <c>service/artist/{id}</c> 单独取一次。
/// 取不到就退回传进来的那份，页面照常可用。
/// </para>
/// </remarks>
public sealed partial class ArtistDetailViewModel : ObservableObject
{
    /// <summary>页签名。顺序与下标的含义绑死在 <see cref="SelectedTab"/> 上，改这里要一并改分支。</summary>
    private static readonly string[] TabHeaders = ["歌曲", "专辑", "介绍"];

    /// <summary>简介折叠态预览最多截取的字符数，保证填满 5 行同时避免对上万字生平全文排版。</summary>
    internal const int IntroPreviewMaxLength = 400;

    /// <summary>折叠态最多展示的行数，与 XAML 中预览 TextBlock 的 MaxLines 保持一致。</summary>
    internal const int IntroCollapsedMaxLines = 5;

    /// <summary>预览被 <see cref="IntroPreviewMaxLength"/> 截断过，展开后一定还有正文。</summary>
    private bool _introPreviewTruncated;

    private readonly IBodianApi _api;
    private readonly PlaybackCoordinator _coordinator;
    private readonly BodianSession _session;
    private readonly IClipboardService _clipboard;
    private readonly INoticeSink _notice;
    private readonly IFollowedArtistsService _follows;
    private readonly ILogger<ArtistDetailViewModel> _logger;

    private bool _infoRequested;
    private bool _similarRequested;

    public ArtistDetailViewModel(
        IBodianApi api,
        PlaybackCoordinator coordinator,
        BodianSession session,
        IClipboardService clipboard,
        Artist artist,
        INoticeSink notice,
        IFollowedArtistsService follows,
        ILogger<ArtistDetailViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(artist);
        ArgumentNullException.ThrowIfNull(notice);
        ArgumentNullException.ThrowIfNull(follows);

        _api = api;
        _coordinator = coordinator;
        _session = session;
        _clipboard = clipboard;
        _notice = notice;
        _follows = follows;
        _logger = logger ?? NullLogger<ArtistDetailViewModel>.Instance;

        Artist = artist;

        // ★ 两条都是 1 基（不是 search 那种 0 基）。
        //   写成 ZeroBased 时首屏照样正常 —— 服务端把 pn=0 当成第 1 页，不报错 ——
        //   但游标推进后发的是 pn=1，拿回来的还是第 1 页，追加进去正好翻倍。
        // 两条各传自己的单位：曲目是「首」，专辑是「张」（与 Formats.AlbumTotal 一致）。
        Tracks = new((cursor, token) => api.GetArtistTracksAsync(artist.Id, cursor, token),
            _logger, "歌手歌曲", "暂无歌曲", PagingConvention.OneBased, countUnit: "首");
        Albums = new((cursor, token) => api.GetArtistAlbumsAsync(artist.Id, cursor, token),
            _logger, "歌手专辑", "暂无专辑", PagingConvention.OneBased, countUnit: "张",
            keySelector: static album => album.Id);
    }

    /// <summary>歌手。<b>详情拉回来后会整体换掉</b>，头部那几个绑定要写成 OneWay。</summary>
    [ObservableProperty]
    public partial Artist Artist { get; set; }

    /// <summary>介绍按行拆开的段落，展开时交给虚拟化列表逐段排版。</summary>
    /// <remarks>
    /// <b>必须把两个可见性属性一起通知。</b> 预览块与展开列表的显隐由
    /// <see cref="ShowIntroCollapsed"/> / <see cref="ShowIntroExpanded"/> 决定，它们既依赖
    /// <see cref="CanExpandIntro"/> 也依赖「有没有简介」。只通知前者的话，从「无简介」变成
    /// 「有简介」而 <see cref="CanExpandIntro"/> 恰好没变（短简介就是这种情况）时，
    /// 预览块收不到通知，会一直停在隐藏态 —— 整段介绍连带「暂无介绍」一起消失。
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIntro))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyIntro))]
    [NotifyPropertyChangedFor(nameof(ShowIntroCollapsed))]
    [NotifyPropertyChangedFor(nameof(ShowIntroExpanded))]
    public partial IReadOnlyList<string> IntroLines { get; private set; } = [];

    /// <summary>介绍折叠态的短预览文案，防止上万字文本直接进入单 TextBlock 排版。</summary>
    [ObservableProperty]
    public partial string IntroPreview { get; private set; } = "";

    /// <summary>简介是否足够长，需要折叠与展开开关。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowIntroCollapsed))]
    [NotifyPropertyChangedFor(nameof(ShowIntroExpanded))]
    public partial bool CanExpandIntro { get; private set; }

    /// <summary>介绍是否已展开全文，默认收起以便直接露出下方相似歌手。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowIntroCollapsed))]
    [NotifyPropertyChangedFor(nameof(ShowIntroExpanded))]
    [NotifyPropertyChangedFor(nameof(IntroToggleLabel))]
    public partial bool IsIntroExpanded { get; private set; }

    /// <summary>相似歌手推荐列表（切到「介绍」页签时按需加载一次）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSimilarArtists))]
    public partial IReadOnlyList<Artist> SimilarArtists { get; private set; } = [];

    public bool HasIntro => IntroLines.Count > 0;

    public bool ShowEmptyIntro => !HasIntro;

    public bool ShowIntroCollapsed => HasIntro && (!CanExpandIntro || !IsIntroExpanded);

    public bool ShowIntroExpanded => HasIntro && CanExpandIntro && IsIntroExpanded;

    public string IntroToggleLabel => IsIntroExpanded ? "收起" : "展开全部";

    public bool HasSimilarArtists => SimilarArtists.Count > 0;

    public IReadOnlyList<string> Tabs => TabHeaders;

    partial void OnArtistChanged(Artist value)
    {
        var (lines, preview, previewTruncated) = BuildIntroState(value.Description);
        _introPreviewTruncated = previewTruncated;
        IsIntroExpanded = false;

        // 视图量出实际溢出之前先给一个保守值：预览被截断、或原文本身超过五行，
        // 展开后一定有新内容。其余情况（预览就是全文、且可能五行内排完）先不显示按钮，
        // 等页面按当前宽度量完再通过 UpdateIntroOverflow 修正。
        CanExpandIntro = previewTruncated || lines.Count > IntroCollapsedMaxLines;

        // 最后再更新文案：页面在收到 IntroPreview 通知后实测溢出，
        // 这时 _introPreviewTruncated 与初始 CanExpandIntro 都已经就位，结果不会被覆盖。
        IntroLines = lines;
        IntroPreview = preview;
    }

    /// <summary>
    /// 页面量完「折叠预览在当前宽度下是否真的溢出」之后回报。
    /// </summary>
    /// <remarks>
    /// <b>为什么不能只看字数</b>：字数多不等于没显示完 —— 一段 300 字的介绍在宽窗口里
    /// 五行就排完了，再显示「展开全部」点开也没有新内容。反过来，窄窗口里 300 字
    /// 可能已经溢出，必须保留按钮。所以最终判据由视图实测，这里只负责合并两个
    /// 视图算不出来的条件：预览被 400 字截断、以及展开状态下按钮必须留着（否则收不回去）。
    /// </remarks>
    public void UpdateIntroOverflow(bool overflows)
    {
        CanExpandIntro = _introPreviewTruncated || IsIntroExpanded || overflows;
    }

    [RelayCommand]
    private void ToggleIntroExpanded()
    {
        if (CanExpandIntro)
        {
            IsIntroExpanded = !IsIntroExpanded;
        }
    }

    private static (IReadOnlyList<string> Lines, string Preview, bool PreviewTruncated) BuildIntroState(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return ([], "", false);
        }

        var normalized = description.ReplaceLineEndings("\n").Trim();
        var rawLines = normalized.Split('\n');
        var lines = new string[rawLines.Length];
        for (var index = 0; index < rawLines.Length; index++)
        {
            // 空行留一个空格：TextBlock 的空文本量出来高度是 0，会把原来的空行吃掉。
            lines[index] = rawLines[index].Length == 0 ? " " : rawLines[index];
        }

        var previewTruncated = normalized.Length > IntroPreviewMaxLength;
        var preview = previewTruncated
            ? string.Concat(normalized.AsSpan(0, IntroPreviewMaxLength).TrimEnd(), "…")
            : normalized;

        return (lines, preview, previewTruncated);
    }

    /// <summary>当前页签的下标，与 <see cref="Tabs"/> 一一对应。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSongsTab))]
    [NotifyPropertyChangedFor(nameof(IsAlbumsTab))]
    [NotifyPropertyChangedFor(nameof(IsIntroTab))]
    public partial int SelectedTab { get; set; }

    // 三块内容都留在可视树上，只切可见性。
    // 用 Visibility 而不是换内容：换内容会让已经加载好的列表在来回切页签时重建，
    // 滚动位置与已加载的页全丢。三块都是惰性的，留着不花代价。
    public bool IsSongsTab => SelectedTab == 0;

    public bool IsAlbumsTab => SelectedTab == 1;

    public bool IsIntroTab => SelectedTab == 2;

    public PagedList<Track> Tracks { get; }

    public PagedList<Album> Albums { get; }

    /// <summary>页面进入时调一次：歌手信息、歌曲列表与关注态。</summary>
    public async Task EnsureLoadedAsync(CancellationToken cancellationToken = default)
    {
        await LoadInfoAsync(cancellationToken).ConfigureAwait(true);
        await Tracks.EnsureLoadedAsync(cancellationToken).ConfigureAwait(true);
        await LoadFollowStateAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>换号后只重问关注态；歌手内容与歌曲列表不重拉。</summary>
    public Task RefreshAccountStateAsync(CancellationToken cancellationToken = default)
        => LoadFollowStateAsync(cancellationToken);

    /// <summary>点播：加到队尾并立即播放它。要一次排进整个列表，走工具栏的「全部加入播放列表」。</summary>
    public async Task PlayAsync(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);

        await _coordinator.EnqueueAndPlayAsync(track).ConfigureAwait(true);
    }

    /// <summary>
    /// 这个歌手当前是否已被我关注。
    /// </summary>
    /// <remarks>
    /// <c>null</c> = 还没判定出来（未登录或读取失败），按钮按「未关注」显示。
    /// 歌手详情**没有 follow 字段**，判据是 <c>service/collect/7/list</c> 的本地集合，
    /// 见 <c>reverse/findings/13-collect-playlist-follow-artist.md</c> §4.3。
    /// </remarks>
    [ObservableProperty]
    public partial bool? IsFollowed { get; set; }

    /// <summary>关注/取关正在进行。<b>挡住重复点击</b> —— 服务端把 <c>op</c> 当一次设置，重发会打架。</summary>
    [ObservableProperty]
    public partial bool IsFollowBusy { get; set; }

    /// <summary>
    /// 关注 / 取消关注，并就地更新按钮状态。
    /// </summary>
    /// <remarks>
    /// <b>确认弹窗不在这里</b>：那是界面决策，且 <c>XamlRoot</c> 拿不到 ViewModel 里来。
    /// 取关由页面在调用前先确认，见 <c>ArtistDetailPage.OnFollowClick</c>。
    /// </remarks>
    public async Task SetFollowedAsync(bool followed, CancellationToken cancellationToken = default)
    {
        if (IsFollowBusy)
        {
            return;
        }

        IsFollowBusy = true;
        try
        {
            var outcome = await _follows.SetFollowedAsync(Artist.Id, followed, cancellationToken)
                .ConfigureAwait(true);

            switch (outcome)
            {
                case FollowedArtistOutcome.Succeeded:
                    IsFollowed = followed;
                    _notice.Show(followed ? "已关注" : "已取消关注", NoticeSeverity.Success);
                    break;

                case FollowedArtistOutcome.NotAuthenticated:
                    _notice.Show("登录后可以关注", NoticeSeverity.Error);
                    break;

                case FollowedArtistOutcome.AlreadyPending:
                    break;

                default:
                    _notice.Show(followed ? "关注失败" : "取消关注失败", NoticeSeverity.Error);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "歌手 {ArtistId} {Operation}失败", Artist.Id, followed ? "关注" : "取消关注");
            _notice.Show(followed ? "关注失败" : "取消关注失败", NoticeSeverity.Error);
        }
        finally
        {
            IsFollowBusy = false;
        }
    }

    /// <summary>
    /// 复制歌手分享链接。
    /// </summary>
    /// <remarks>
    /// <b>不做上报</b>，与专辑分享一致：<c>shareSource=1</c> 虽然已实测就是歌手，
    /// 但这一轮只做复制链接，所以服务端的分享数不会 +1。
    /// 复制失败吞掉异常只提示 —— 剪贴板拿不到不该让页面炸掉。
    /// </remarks>
    [RelayCommand]
    private void Share()
    {
        try
        {
            _clipboard.SetText(ShareLinks.BuildArtistLink(Artist.Id, _session.Uid));
            _notice.Show("链接已复制", NoticeSeverity.Success);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "复制歌手 {ArtistId} 分享链接失败", Artist.Id);
            _notice.Show("复制链接失败", NoticeSeverity.Error);
        }
    }

    /// <summary>
    /// 切页签时按需加载对应的那一块。
    /// </summary>
    /// <remarks>
    /// 出错不往外抛：<see cref="PagedList{T}"/> 自己会把失败写进状态文案与重试按钮，
    /// 信息那一路也一样（拿不到只是少几行字），都不该让页面炸掉。
    /// </remarks>
    partial void OnSelectedTabChanged(int value)
    {
        switch (value)
        {
            case 1:
                _ = Albums.EnsureLoadedAsync();
                break;

            case 2:
                _ = LoadInfoAsync(CancellationToken.None);
                _ = LoadSimilarArtistsAsync(CancellationToken.None);
                break;
        }
    }

    /// <summary>
    /// 取歌手信息（别名 / 粉丝数 / 简介 / 两个计数）。
    /// </summary>
    /// <remarks>
    /// <b>只请求一次</b>，失败之后不再重试 —— 切页签会反复调到这里，
    /// 每次都重发的话，一个取不到的歌手会在每次切页时都发一次请求。
    /// </remarks>
    private async Task LoadInfoAsync(CancellationToken cancellationToken)
    {
        if (_infoRequested)
        {
            return;
        }

        _infoRequested = true;

        try
        {
            var info = await _api.GetArtistInfoAsync(Artist.Id, cancellationToken).ConfigureAwait(true);

            if (info is not null)
            {
                Artist = info;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "加载歌手 {ArtistId} 详情失败", Artist.Id);
        }
    }

    /// <summary>按需加载相似歌手推荐，仅请求一次，失败时保持空列表隐藏该区块。</summary>
    public async Task LoadSimilarArtistsAsync(CancellationToken cancellationToken = default)
    {
        if (_similarRequested)
        {
            return;
        }

        _similarRequested = true;

        try
        {
            var similar = await _api.GetSimilarArtistsAsync(Artist.Id, cancellationToken).ConfigureAwait(true);
            SimilarArtists = similar;
        }
        catch (OperationCanceledException)
        {
            _similarRequested = false;
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "加载歌手 {ArtistId} 相似歌手失败", Artist.Id);
        }
    }

    /// <summary>
    /// 取这个歌手的关注态（来自 <see cref="IFollowedArtistsService"/> 的会话级本地集合）。
    /// </summary>
    /// <remarks>
    /// <b>每次都问一次</b>，不是「只问一次」：关注态可能在别处被改，
    /// 而那个服务自己带缓存与失效规则，反复问不会多发请求。拿不到就保持 <c>null</c>。
    /// </remarks>
    private async Task LoadFollowStateAsync(CancellationToken cancellationToken)
    {
        try
        {
            IsFollowed = await _follows.IsFollowedAsync(Artist.Id, cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "加载歌手 {ArtistId} 关注状态失败", Artist.Id);
            IsFollowed = null;
        }
    }
}
