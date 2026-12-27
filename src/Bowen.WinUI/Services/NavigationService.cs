using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Bowen.Core.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Bowen.WinUI.Services;

/// <inheritdoc cref="INavigationService" />
/// <remarks>
/// 这一层只做三件事：把页面内容换进宿主、按固定顺序通知页面、广播
/// <see cref="Navigated"/>。<b>栈的语义全在
/// <see cref="Bowen.Core.Navigation.NavigationStack{T}"/> 里</b>，本类不自己判等、
/// 不自己截断 —— 那些是能单测的部分，不该埋在需要 UI 线程才能跑起来的代码里。
/// </remarks>
public sealed class NavigationService : INavigationService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<NavigationService> _logger;
    private readonly bool _diagnostics = Environment.GetEnvironmentVariable("BODIAN_LYRICS_DIAGNOSTICS") == "1";

    private readonly NavigationStack<Page> _stack;
    /// <summary>
    /// 无参根页缓存的上限，取侧栏根页的总数。
    /// </summary>
    /// <remarks>
    /// 上限小于侧栏根页数时，用户依次点侧栏就会不断丢弃、重建最重的那几页（排行榜、发现页）。
    /// 实测轮流点侧栏时原生内存每轮都在上涨，而托管侧没有对象存活；重建根页是最可疑的来源，
    /// 但调大上限后的效果尚未验证，见 <c>docs/browse-memory.md</c>。
    /// 最小化、隐藏到托盘和换账号时缓存照旧清空，常驻的最多就是这几页。
    /// </remarks>
    private const int MaxCachedRootPages = 8;
    private const int RetainedDepth = 2;

    private readonly Dictionary<Type, Page> _rootPages = [];
    private readonly LinkedList<Type> _rootRecency = new();

    private ContentControl? _host;
    private Grid _shellPages = null!;
    private ContentControl? _shownHost;
    private Func<Page, ContentControl>? _selectHost;
    private Func<Page, Page, Task>? _beforeNavigate;
    private Page? _pendingPage;
    private float _pendingX;
    private float _pendingY;
    private bool _departing;
    private CoverTransitionAnimator.NavigationCover? _pendingCover;

    /// <summary>当前真正挂在宿主上的页面。用来判断「这次到底变没变」。</summary>
    private Page? _shown;

    public NavigationService(IServiceProvider services, ILogger<NavigationService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        _logger = logger ?? NullLogger<NavigationService>.Instance;

        // 身份：带参根页自己声明（每个自建歌单详情各是一个根），其余按类型判等 ——
        // 「发现」「我喜欢的」这类无参根页一种只有一个实例。
        _stack = new NavigationStack<Page>(
            page => page is INavigationIdentity identified
                ? identified.NavigationIdentity
                : page.GetType());
    }

    public event EventHandler<Page>? Navigated;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool CanGoBack => _stack.CanGoBack;

    public Page? Current => _stack.Current;

    public Page? ShellPage { get; private set; }

    public Page? Root => _stack.Root;

    public void Attach(ContentControl host, Func<Page, ContentControl>? selectHost = null,
        Func<Page, Page, Task>? beforeNavigate = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _shellPages = new Grid();
        host.Content = _shellPages;
        _selectHost = selectHost;
        _beforeNavigate = beforeNavigate;
    }

    internal TPage GetDetail<TPage, TModel>(TModel model, Func<TModel, TPage> create)
        where TPage : Page
    {
        // 详情页拥有自己的 OneTime x:Bind 数据源。重新绑定旧页面会留下旧曲目集合，
        // 离屏时清空原生列表也会破坏该绑定；每次进入新详情保持独立页面和数据源。
        return create(model);
    }

    public void ReleaseCachedPages()
    {
        _rootPages.Clear();
        _rootRecency.Clear();
        if (_host is not null) PruneShellPages(clear: true);
    }

    public void SettleShellUnderImmersive()
    {
        if (_host is null || _shown is null || ReferenceEquals(_shownHost, _host)) return;

        // 退出沉浸时落回的是栈里最近的一张常规页。外壳宿主里现在放着的可能不是它：
        // 「歌词页 → 专辑页 → 返回歌词页」之后，留下的仍是那张专辑页。
        var landing = _stack.History.LastOrDefault(
            page => ReferenceEquals(_selectHost?.Invoke(page) ?? _host, _host));
        if (landing is null || ReferenceEquals(ShellPage, landing)) return;

        var retained = SwitchShellPage(landing);
        Notify(landing, leaving: false);
        _ = ScrollMemory.RestoreAsync(landing, retained);
    }

    public void Navigate<TPage>() where TPage : Page =>
        Show(_stack.Push(_stack.Current is TPage current && current is not INavigationIdentity
            ? current : _services.GetRequiredService<TPage>()));

    public void Navigate(Page page)
    {
        ArgumentNullException.ThrowIfNull(page);

        Show(_stack.Push(page));
    }

    public void NavigateRoot<TPage>() where TPage : Page
    {
        // 先找当前返回栈里的已有无参页面；不要先构造一个 XAML 页面再被栈丢弃。
        var existing = _stack.Current is TPage current && current is not INavigationIdentity ? current
            : _stack.History.OfType<TPage>().FirstOrDefault(page => page is not INavigationIdentity);
        var type = typeof(TPage);
        if (existing is null && _rootPages.TryGetValue(type, out var cached)) existing = (TPage)cached;
        var page = existing ?? _services.GetRequiredService<TPage>();
        if (page is not INavigationIdentity)
        {
            _rootPages[type] = page;
            _rootRecency.Remove(type);
            _rootRecency.AddFirst(type);
            if (_rootPages.Count > MaxCachedRootPages && _rootRecency.Last is { } oldest)
            {
                _rootPages.Remove(oldest.Value);
                _rootRecency.RemoveLast();
            }
        }
        Show(_stack.NavigateRoot(page), 0, 20);
    }

    public void NavigateRoot(Page page) => Show(_stack.NavigateRoot(page), 0, 20);

    public void Reset<TPage>() where TPage : Page
    {
        // 登录/登出重置时清缓存，避免旧账号数据被复用。
        ReleaseCachedPages();
        Show(_stack.Reset(_services.GetRequiredService<TPage>()), 0, 20);
    }

    public void GoBack()
    {
        // 栈空时 GoBack 返回 null，这里自然什么都不做。
        if (_stack.GoBack() is { } page)
        {
            Show(page, -28, 0);
        }
    }

    /// <summary>
    /// 把某一页显示出来。
    /// </summary>
    /// <remarks>
    /// <b>页面没变就跳过页面生命周期</b>：重复点同一个侧栏项、<c>Navigate</c> 到当前页，都会走到这里
    /// 而目标与已在显示的是同一个实例。跳过意味着既不做内容赋值，也不发
    /// <see cref="INavigationAware.OnNavigatedFrom"/> / <see cref="INavigationAware.OnNavigatedTo"/>
    /// —— 后者会让页面白白重取一次数据。
    /// </remarks>
    public void GoBackTo(Func<Page, bool> destination)
    {
        // 栈里可以跳过歌词页，但宿主只切一次，不调用中间页的进场/离场动画。
        if (_stack.GoBackTo(destination) is { } page) Show(page, -28, 0);
    }

    private void Show(Page next, float x = 28, float y = 0)
    {
        _pendingPage = next;
        _pendingX = x;
        _pendingY = y;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanGoBack)));
        // 返回栈立即前进，视觉离场只跑一次；连点返回或直接选页时提交最后的目标。
        if (_departing)
        {
            // ★ 这次导航被挂起，等离场动画结束再提交。
            //   离场若**永远不结束**，导航就永远不来（表现为「点什么都没反应」），
            //   而那时静默是查不出来的 —— 这条日志就是唯一线索。
            _logger.LogWarning("离场未结束，导航到 {Page} 先挂起", next.GetType().Name);
            _pendingCover = null;
            return;
        }
        if (ReferenceEquals(_shown, next))
        {
            _pendingPage = null;
            if (!_stack.CanGoBack) PruneShellPages(clear: true);
            return;
        }
        _pendingCover = CoverTransitionAnimator.Current?.PrepareNavigation(_shown, next, x < 0);
        if (_shown is not null && _beforeNavigate is not null)
        {
            var departure = _beforeNavigate(_shown, next);
            if (!departure.IsCompletedSuccessfully)
            {
                _departing = true;
                _ = CompleteDepartureAsync(departure);
                return;
            }
        }
        CommitPending();
    }

    private async Task CompleteDepartureAsync(Task departure)
    {
        try { await departure; }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "页面离场动画失败，直接完成导航");
        }
        finally { _departing = false; }
        // 窗口已经关闭时，不再挂载页面或重新开启播放。
        if (_host is not { IsLoaded: true })
        {
            _logger.LogWarning("离场结束但宿主未就绪，丢弃挂起的导航 {Page}", _pendingPage?.GetType().Name);
            _pendingPage = null;
            return;
        }
        CommitPending();
    }

    private void CommitPending()
    {
        if (_pendingPage is not { } next) return;
        var x = _pendingX;
        var y = _pendingY;
        _pendingPage = null;
        var sharedCover = _pendingCover;
        _pendingCover = null;
        if (ReferenceEquals(_shown, next))
        {
            // 离场途中又回到原页：离场动画已经把页面淡出，但页面从未真正离场，
            // 不能重跑生命周期。只还原被动画改掉的视觉状态，否则会留下白屏。
            if (next is INavigationRestoreAware restoreAware)
            {
                _logger.LogInformation("离场途中回到 {Page}，还原离场动画状态", next.GetType().Name);
                restoreAware.OnNavigationRestored();
            }
            Navigated?.Invoke(this, next);
            return;
        }
        ShowCore(next, x, y, sharedCover);
    }

    private void ShowCore(Page next, float x, float y, CoverTransitionAnimator.NavigationCover? sharedCover)
    {
        var started = Stopwatch.GetTimestamp();
        if (ReferenceEquals(_shown, next))
        {
            return;
        }

        if (_host is null)
        {
            // 抛明确的异常，而不是等 NullReferenceException —— 这个错误信息直接指出该怎么修。
            throw new InvalidOperationException(
                $"导航到 {next.GetType().Name} 之前必须先调用 {nameof(Attach)}(ContentControl)。");
        }

        // ★ 沉浸页（歌词 / MV）是盖在常规页上的浮层，不是常规页的替代品：
        //   进沉浸页时常规页仍留在 PageHost 里，收起时它也没离开过可视树。
        //   这两步不发页面生命周期、也不做滚动位置的藏 / 放 —— 否则「收起歌词」会被
        //   目标页当成一次新的进入，把数据重新加载一遍（典型是「最近播放」跳回第一行），
        //   而重新放一遍滚动位置会先把列表隐藏再淡入，表现成整块界面闪一下。
        var nextHost = _selectHost?.Invoke(next) ?? _host;
        var shownWasShell = ReferenceEquals(_shownHost, _host);
        var nextIsShell = ReferenceEquals(nextHost, _host);
        var arrivingWasMounted = nextIsShell && ReferenceEquals(ShellPage, next);
        if (_shown is not null) AppMotion.Reset(_shown);
        if (!shownWasShell && _shownHost is not null)
        {
            Notify(_shown, leaving: true);
            _shownHost.Content = null;
        }

        var retained = false;
        _shownHost = nextHost;
        if (nextIsShell)
        {
            if (!arrivingWasMounted) retained = SwitchShellPage(next);
            else PruneShellPages(clear: false);
        }
        else nextHost.Content = next;
        _shown = next;
        PageLifetimeDiagnostics.Track(next);
        // 换页会让列表从顶上重来；把上一轮的滚动位置放回去，返回才有「原位置」。
        // 收起沉浸页时页面根本没离树，偏移一直在，再「藏住 → 落位 → 淡入」只会闪一下。
        var scrollRestore = arrivingWasMounted ? Task.CompletedTask : ScrollMemory.RestoreAsync(next, retained);
        // 收起沉浸页时，外壳已经在退场动画期间显示。
        if (ReferenceEquals(_shownHost, _host) && !arrivingWasMounted)
            _ = AppMotion.EnterAsync(next, sharedCover is null ? x : 0, sharedCover is null ? y : 0);

        if (!arrivingWasMounted) Notify(next, leaving: false);
        Navigated?.Invoke(this, next);
        if (sharedCover is not null) _ = PlaySharedCoverAsync(scrollRestore, sharedCover);
        if (_diagnostics) _logger.LogInformation("页面切换 {Page}，复用已挂载页面 {Retained}，UI 处理 {Elapsed:F2} ms",
            next.GetType().Name, retained, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    /// <summary>播放共享封面的往返动画。</summary>
    /// <remarks>
    /// <b>必须先等滚动位置落位。</b> 返回的落点是原来那张卡片，
    /// 列表还在顶上时那张卡片不在视口里：要么等不到（整段动画被跳过），
    /// 要么量到的是列表顶部对应的坐标（封面飞到半路停下）。
    /// </remarks>
    private static async Task PlaySharedCoverAsync(Task scrollRestore, CoverTransitionAnimator.NavigationCover cover)
    {
        await scrollRestore;
        if (CoverTransitionAnimator.Current is { } animator) await animator.PlayNavigationAsync(cover);
    }

    /// <summary>保留最近两层浏览页面的控件树，返回时直接恢复显示。</summary>
    private bool SwitchShellPage(Page next)
    {
        if (ShellPage is { } outgoing)
        {
            // 已弹出的详情页无需再扫描滚动容器。
            if (_stack.ContainsInstance(outgoing) || _rootPages.ContainsValue(outgoing))
                ScrollMemory.Capture(outgoing);
            else ScrollMemory.Discard(outgoing);
            Notify(outgoing, leaving: true);
        }

        var retained = _shellPages.Children.Contains(next);
        ShellPage = next;
        PruneShellPages(clear: false);
        if (retained) next.Visibility = Visibility.Visible;
        else _shellPages.Children.Add(next);
        Controls.PlayingBars.RefreshVisibility();
        return retained;
    }

    private void PruneShellPages(bool clear)
    {
        for (var i = _shellPages.Children.Count - 1; i >= 0; i--)
        {
            var page = (Page)_shellPages.Children[i];
            if (ReferenceEquals(page, ShellPage)) continue;
            if (!clear && _stack.IsRecentHistory(page, RetainedDepth)
                && page is not (Views.MusicRecognizePage or Views.SettingsPage or Views.LoginPage))
            {
                page.Visibility = Visibility.Collapsed;
                continue;
            }

            _shellPages.Children.RemoveAt(i);
            page.Visibility = Visibility.Visible;
        }
    }

    private static void Notify(Page? page, bool leaving)
    {
        if (page is not INavigationAware aware)
        {
            return;
        }

        if (leaving)
        {
            aware.OnNavigatedFrom();
        }
        else
        {
            aware.OnNavigatedTo();
        }
    }
}
