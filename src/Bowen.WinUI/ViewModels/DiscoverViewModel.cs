using System.Collections.ObjectModel;
using Bowen.Core.Api;
using Bowen.Core.Diagnostics;
using Bowen.Core.Models;
using Bowen.Core.Models.Home;
using Bowen.WinUI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bowen.WinUI.ViewModels;

/// <summary>
/// 发现页。
/// </summary>
/// <remarks>
/// <para>
/// <b>两段式：先拿布局，再逐个拿内容。</b> <c>service/home/index</c> 只返回模块清单
/// （实测 12 个），每个模块的内容要单独请求一次。所以打开这一页的请求数
/// **等于加载了几个模块**，不是 1。
/// </para>
/// <para>
/// <b>分批懒加载，不一次拉全。</b> 首屏只拉 <see cref="InitialBatch"/> 个，
/// 滚到底再拉下一批。一次并发 12 个请求是把第三方服务当压测，本项目不这么做。
/// </para>
/// <para>
/// <b>单个模块失败不影响其他模块。</b> 一个模块的请求出错只记日志、跳过它 ——
/// 发现页是一堆并列的内容，一个模块挂掉不该让整页空白。
/// </para>
/// </remarks>
public sealed partial class DiscoverViewModel : ObservableObject
{
    /// <summary>首屏拉几个模块。</summary>
    private const int InitialBatch = 4;

    /// <summary>之后每批拉几个。</summary>
    private const int BatchSize = 3;

    private readonly IBodianApi _api;
    private readonly ITrackBatchActions _trackActions;
    private readonly INoticeSink _notices;
    private readonly ILogger<DiscoverViewModel> _logger;

    /// <summary>布局里本项目支持渲染的模块，按服务端给的顺序。</summary>
    private IReadOnlyList<HomeModule> _supported = [];

    /// <summary>已经取过内容的模块数（在 <see cref="_supported"/> 里的下标）。</summary>
    private int _consumed;
    private bool _layoutLoaded;

    /// <summary>加载中又来了重载请求（常见于切号）：等当前批次结束再跑，不能直接丢掉。</summary>
    private bool _reloadPending;

    /// <summary>每个标题对应的模块与内容；刷新时就地换掉用。</summary>
    private readonly Dictionary<ListSectionHeader, LoadedModule> _loaded = [];

    /// <summary>正在刷新的标题。按钮的可用性看它。</summary>
    private readonly HashSet<ListSectionHeader> _refreshing = [];

    /// <summary>正在整组加入播放队列的标题。</summary>
    private readonly HashSet<ListSectionHeader> _queueing = [];

    /// <summary>
    /// 一个标题已经取到的东西。
    /// </summary>
    /// <remarks>
    /// 不挂在 <see cref="ListSectionHeader"/> 上：XAML 的类型信息生成器会为数据类型的
    /// <b>每个公开属性</b>生成 <c>new 该类型()</c>，而 <see cref="HomeModule"/> 是
    /// 只有一个位置构造函数的 record，公开它会让整个项目编不过（同 <c>TrackRow.Source</c> 那处）。
    /// </remarks>
    private sealed record LoadedModule(HomeModule Module, HomeFeed Feed);

    public DiscoverViewModel(
        IBodianApi api,
        ITrackBatchActions trackActions,
        INoticeSink notices,
        ILogger<DiscoverViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(trackActions);
        ArgumentNullException.ThrowIfNull(notices);

        _api = api;
        _trackActions = trackActions;
        _notices = notices;
        _logger = logger ?? NullLogger<DiscoverViewModel>.Instance;
    }

    /// <summary>已经取到内容的模块，按服务端给的顺序。</summary>
    public ObservableCollection<HomeFeed> Feeds { get; } = [];
    public ObservableCollection<object> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEnd))]
    [NotifyPropertyChangedFor(nameof(ShowRetry))]
    [NotifyPropertyChangedFor(nameof(ShowInitialLoading))]
    [NotifyPropertyChangedFor(nameof(ShowLoadingMore))]
    [NotifyPropertyChangedFor(nameof(ShowInitialError))]
    public partial bool IsBusy { get; set; }

    /// <summary>还没取完的模块还有没有。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEnd))]
    [NotifyPropertyChangedFor(nameof(ShowRetry))]
    public partial bool HasMore { get; set; }

    /// <summary>上一次加载失败了。页脚据此让出「重试」入口。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEnd))]
    [NotifyPropertyChangedFor(nameof(ShowRetry))]
    [NotifyPropertyChangedFor(nameof(ShowInitialError))]
    public partial bool LoadFailed { get; set; }

    /// <summary>结构化的失败信息。首屏加载失败时由统一错误页展示。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInitialError))]
    public partial LoadErrorInfo? Error { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    /// <summary>首屏为空且正在加载。页面据此显示居中加载视图。</summary>
    public bool ShowInitialLoading => IsBusy && Feeds.Count == 0;

    /// <summary>已有内容、正在加载下一批。列表页脚据此显示「正在加载更多…」。</summary>
    public bool ShowLoadingMore => IsBusy && Feeds.Count > 0;

    /// <summary>首屏为空且加载失败。页面据此显示居中错误页。</summary>
    public bool ShowInitialError => LoadFailed && !IsBusy && Feeds.Count == 0 && Error is not null;

    /// <summary>已经取完，且列表非空。页脚据此显示「没有更多了哦~」。</summary>
    public bool ShowEnd => Feeds.Count > 0 && !HasMore && !IsBusy && !LoadFailed;

    /// <summary>翻页失败，且确实还有下一批可拉。页脚据此显示「重试」。</summary>
    public bool ShowRetry => LoadFailed && HasMore && !IsBusy;

    /// <summary>首次进入时调。<b>已经加载过就什么都不做</b>（滚回来的位置与已取的内容都要留住）。</summary>
    public Task EnsureLoadedAsync(CancellationToken cancellationToken = default) =>
        _layoutLoaded ? Task.CompletedTask : LoadLayoutAsync(cancellationToken);

    /// <summary>滚到底时调，取下一批。</summary>
    /// <remarks>
    /// 这里必须自己吞异常：自动翻页触发得频繁，异常一旦逃到 UI 线程就是闪退。
    /// 「重新加载」是失败后重取这一批的入口。
    /// </remarks>
    [RelayCommand]
    public async Task LoadMoreAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy || !HasMore)
        {
            return;
        }

        LoadFailed = false;
        Error = null;

        try
        {
            await LoadBatchAsync(BatchSize, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "发现页加载下一批失败");
            Error = LoadErrorInfo.FromException(ex);
            StatusText = "";
            LoadFailed = true;
        }
    }

    /// <summary>重新加载：布局也重新拿。</summary>
    /// <remarks>
    /// <b>忙的时候不能直接丢掉。</b> 切号通知可能在自动翻页或首屏加载期间到达；直接 return
    /// 会让发现页停在旧账号的内容上。这里记一个待办，当前批次结束再跑。
    /// </remarks>
    [RelayCommand]
    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("发现页重载请求：IsBusy={IsBusy}，已有 {Count} 个模块", IsBusy, Feeds.Count);

        if (IsBusy)
        {
            _reloadPending = true;
            return;
        }

        _reloadPending = false;
        _layoutLoaded = false;
        _consumed = 0;
        LoadFailed = false;
        Error = null;
        Feeds.Clear();
        Rows.Clear();
        _loaded.Clear();

        await LoadLayoutAsync(cancellationToken).ConfigureAwait(true);
        RunPendingReload();
    }

    /// <summary>当前批次结束后补跑被推迟的重载。</summary>
    private void RunPendingReload()
    {
        if (!_reloadPending || IsBusy)
        {
            return;
        }

        _reloadPending = false;
        _ = ReloadAsync();
    }

    private async Task LoadLayoutAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        LoadFailed = false;
        Error = null;
        StatusText = "";

        try
        {
            var modules = await _api.GetHomeModulesAsync(cancellationToken).ConfigureAwait(true);

            // 不支持的类型直接滤掉：它们的形状本项目没有实现，留着只会得到一排空标题。
            _supported = [.. modules.Where(module => module.IsSupported)];
            _consumed = 0;
            _layoutLoaded = true;

            await LoadBatchCoreAsync(InitialBatch, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "加载发现页布局失败");
            Error = LoadErrorInfo.FromException(ex);
            StatusText = "";
            LoadFailed = true;
            _layoutLoaded = false;
        }
        finally
        {
            IsBusy = false;
            RunPendingReload();
        }
    }

    /// <summary>取接下来 <paramref name="count"/> 个模块的内容。</summary>
    private async Task LoadBatchAsync(int count, CancellationToken cancellationToken)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;

        try
        {
            await LoadBatchCoreAsync(count, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
            RunPendingReload();
        }
    }

    private async Task LoadBatchCoreAsync(int count, CancellationToken cancellationToken)
    {
        var end = Math.Min(_consumed + count, _supported.Count);
        Exception? lastBatchError = null;

        for (var i = _consumed; i < end; i++)
        {
            var module = _supported[i];

            try
            {
                // 顺序请求，不并发 —— 一批只有两三个，顺序发对服务端更友好，
                // 而且能保证界面上的顺序与服务端给的布局一致。
                if (await _api.GetHomeModuleAsync(module, cancellationToken).ConfigureAwait(true) is { } feed)
                {
                    var header = new ListSectionHeader { Title = feed.Title };

                    // 只有这两个单曲推荐模块能刷新：重调一次同一个接口就换一批。
                    if (SupportsRefresh(module))
                    {
                        header.RefreshCommand = new AsyncRelayCommand(
                            () => RefreshModuleAsync(header),
                            () => !_refreshing.Contains(header));
                        // 整组都是可播曲目，给出一个「全部加入播放列表」的入口。
                        // 刷新期间禁用：这一组马上会被整批换掉，此时加入拿到的可能是旧数据。
                        header.QueueAllCommand = new AsyncRelayCommand(
                            () => QueueModuleAsync(header),
                            () => !_queueing.Contains(header) && !_refreshing.Contains(header));
                    }

                    _loaded[header] = new LoadedModule(module, feed);
                    Feeds.Add(feed);
                    if (Feeds.Count == 1)
                    {
                        OnPropertyChanged(nameof(ShowInitialLoading));
                        OnPropertyChanged(nameof(ShowLoadingMore));
                    }
                    Rows.Add(header);
                    foreach (var section in feed.Sections) Rows.Add(section);
                }
            }
            catch (Exception ex)
            {
                // 单个模块失败只跳过它：发现页是一堆并列内容，一个挂掉不该让整页空白。
                lastBatchError = ex;
                _logger.LogWarning(ex, "发现页模块 {Id}（{Name}）加载失败，跳过", module.Id, module.Name);
            }
        }

        _consumed = end;
        HasMore = _consumed < _supported.Count;

        if (Feeds.Count == 0 && lastBatchError is not null)
        {
            Error = LoadErrorInfo.FromException(lastBatchError);
            LoadFailed = true;
            _layoutLoaded = false;
            StatusText = "";
        }
        else
        {
            // 「（滚动加载）」已去掉 —— 理由同 PagedList 里那一处。
            StatusText = Feeds.Count == 0 ? "这次没有取到内容。" : $"{Feeds.Count} 个模块";
        }
    }

    /// <summary>这两个模块的内容重取一次就换一批，所以给它们挂刷新按钮。</summary>
    private static bool SupportsRefresh(HomeModule module) => module.Type is 3 or 10;

    /// <summary>重取一个模块，就地把它的卡片区换成新的一批。</summary>
    /// <remarks>
    /// <b>刷新用的就是同一个接口</b>：<c>service/home/module?moduleId=N</c> 没有「换一批」参数，
    /// 重调一次就是刷新。失败时保持原内容不动 —— 手上有数据，一次网络抖动不该把它清掉。
    /// </remarks>
    private async Task RefreshModuleAsync(ListSectionHeader header)
    {
        if (!_loaded.TryGetValue(header, out var loaded) || !_refreshing.Add(header))
        {
            return;
        }

        header.RefreshCommand?.NotifyCanExecuteChanged();
        header.QueueAllCommand?.NotifyCanExecuteChanged();
        StatusText = $"正在刷新「{header.Title}」…";

        try
        {
            if (await _api.GetHomeModuleAsync(loaded.Module, CancellationToken.None).ConfigureAwait(true) is not { } feed)
            {
                return;
            }

            ReplaceModule(header, loaded, feed);
            StatusText = $"已刷新「{header.Title}」";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "发现页模块 {Id}（{Name}）刷新失败", loaded.Module.Id, loaded.Module.Name);
            var info = LoadErrorInfo.FromException(ex);
            StatusText = $"刷新失败：{info.BriefText}";
            _notices.Show($"刷新「{header.Title}」失败：{info.Title}", NoticeSeverity.Error);
        }
        finally
        {
            _refreshing.Remove(header);
            header.RefreshCommand?.NotifyCanExecuteChanged();
            header.QueueAllCommand?.NotifyCanExecuteChanged();
        }
    }

    /// <summary>把这一组的曲目整批加入播放队列。</summary>
    /// <remarks>
    /// <b>加的是当前界面上的这一组</b>：这两个模块的内容一次取完、没有翻页，
    /// 所以就是模块的全部曲目。队列原本为空时由底层直接开播。
    /// 刷新过之后命令读到的也是新的一组。
    /// </remarks>
    private async Task QueueModuleAsync(ListSectionHeader header)
    {
        // 刷新期间不做加入：这一组下半程会被整批换掉。
        if (_refreshing.Contains(header) || !_loaded.TryGetValue(header, out var loaded)
            || !_queueing.Add(header))
        {
            return;
        }

        header.QueueAllCommand?.NotifyCanExecuteChanged();

        try
        {
            var tracks = TracksOf(loaded.Feed);
            if (tracks.Count == 0)
            {
                _notices.Show("这个模块暂时没有可加入的曲目");
                return;
            }

            var added = await _trackActions.AddToQueueAsync(tracks).ConfigureAwait(true);
            _notices.Show(
                added > 0 ? $"已加入 {added} 首到播放队列" : "这些歌都已在播放队列里",
                added > 0 ? NoticeSeverity.Success : NoticeSeverity.Informational);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "发现页模块 {Id}（{Name}）加入播放队列失败", loaded.Module.Id, loaded.Module.Name);
            _notices.Show("加入播放队列失败，请稍后再试", NoticeSeverity.Error);
        }
        finally
        {
            _queueing.Remove(header);
            header.QueueAllCommand?.NotifyCanExecuteChanged();
        }
    }

    /// <summary>一组内容里的全部可播曲目，按显示顺序。</summary>
    private static IReadOnlyList<Track> TracksOf(HomeFeed feed) =>
        [.. feed.Sections.SelectMany(section => section.Cards)
            .Select(card => card.Track)
            .OfType<Track>()];

    /// <summary>把标题后面那一组内容换成新的。<b>标题对象本身不换</b> —— 命令挂在它身上。</summary>
    private void ReplaceModule(ListSectionHeader header, LoadedModule old, HomeFeed feed)
    {
        var feedIndex = Feeds.IndexOf(old.Feed);
        if (feedIndex >= 0)
        {
            Feeds[feedIndex] = feed;
        }

        _loaded[header] = old with { Feed = feed };

        var index = Rows.IndexOf(header);
        if (index < 0)
        {
            return;
        }

        // 标题之后、下一个标题之前，都是这一组的卡片区。
        while (index + 1 < Rows.Count && Rows[index + 1] is HomeSection)
        {
            Rows.RemoveAt(index + 1);
        }

        for (var i = 0; i < feed.Sections.Count; i++)
        {
            Rows.Insert(index + 1 + i, feed.Sections[i]);
        }
    }
}
