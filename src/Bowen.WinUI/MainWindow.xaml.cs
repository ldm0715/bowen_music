using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using Bowen.Core.Api;
using Bowen.Core.Media;
using Bowen.Core.Models;
using Bowen.Core.Services.Abstractions;
using Bowen.WinUI.Controls;
using Bowen.WinUI.Services;
using Bowen.WinUI.ViewModels;
using Bowen.WinUI.Views;
using H.NotifyIcon.Core;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using WinRT;

namespace Bowen.WinUI;

/// <summary>
/// 主窗口外壳：顶部自定义标题栏、左侧导航、右侧内容区、底部常驻播放条。
/// </summary>
/// <remarks>
/// <para>
/// 宿主是 <see cref="ContentControl"/> 而不是 <c>Frame</c> —— 返回栈要挂回「原来那个页面实例」，
/// 而 <c>Frame.Content</c> 不接受重复挂载同一个实例。理由见 <c>INavigationService</c> 的说明。
/// </para>
/// <para>
/// 侧栏只高亮当前常规页面对应的入口。进入无对应入口的页面时清空选中，返回时恢复。
/// </para>
/// </remarks>
public sealed partial class MainWindow : Window, IPlaylistLibrarySink, IWindowHandleProvider
{
    /// <summary>侧栏项的标记。固定项与紧凑栏那颗歌单图标都靠它分发，见 <see cref="OnItemInvoked"/>。</summary>
    private const string DiscoverTag = "discover";

    private const string BangsTag = "bangs";

    private const string LibraryTag = "library";

    private const string FavoritesTag = "favorites";

    private const string RecentTag = "recent";

    private const string CollectedAlbumsTag = "collected-albums";

    private const string CollectedPlaylistsTag = "collected-playlists";

    private const string FollowedArtistsTag = "followed-artists";

    private const string AudioMemoryTag = "audio-memory";

    /// <summary>紧凑栏里那颗「创建的歌单」图标。点它弹歌单列表，不换页。</summary>
    private const string PlaylistsRailTag = "playlists-rail";

    /// <summary>自建歌单详情使用的 source。</summary>
    private const int SidebarPlaylistSource = 5;

    /// <summary>收藏歌单详情在 sourceType 缺失时的兜底 source。</summary>
    private const int CollectedPlaylistSource = 4;

    /// <summary>页脚行自身的下边距（模板里 FooterContentBorder 的 Margin 0,0,0,4）。</summary>
    private const double PaneFooterBottomMargin = 4;

    /// <summary>
    /// 段高再让出的余量，见 <see cref="SyncPlaylistSectionHeight"/>。
    /// </summary>
    /// <remarks>
    /// 量的是最后一项容器的 <c>ActualHeight</c>，**它不含该项的下外边距**
    /// （<c>NavigationViewItemButtonMargin</c> 下 2），所以算出来的底边比菜单内容的真实高度
    /// 短几像素。照直写进去，星号行就会比内容矮那几像素 → 菜单区溢出 → 上半截冒出一条滚动条。
    /// 让出这一点余量，代价是面板底部留几像素空白（看不见），换菜单区永不溢出。
    /// </remarks>
    private const double PlaylistSectionSlack = 8;

    /// <summary>
    /// 「创建的歌单」这一段的高度下限（标题 + 两行）。
    /// </summary>
    /// <remarks>
    /// 见 <see cref="SyncPlaylistSectionHeight"/>：窗口压到最小（957×793）时，
    /// 面板里放不下固定项 + 这一段，此时把这一段保到下限，代价是菜单区自己出现滚动条。
    /// 这是唯一的取舍点，改这一个常量就能换。
    /// </remarks>
    private const double MinPlaylistSectionHeight = 132;

    private readonly INavigationService _navigation;
    private readonly IBodianLogin _login;

    /// <summary>
    /// 登录对话框的视图模型。
    /// </summary>
    /// <remarks>
    /// <b>一个实例反复用</b>：它是可重入的（<c>StartAsync</c> 一进来先掐掉上一轮轮询），
    /// 而每次打开都新建对话框本身就是为了保证「屏幕上那个」是新的。
    /// </remarks>
    private readonly LoginViewModel _loginViewModel;

    private readonly SidebarViewModel _sidebar;
    private readonly SidebarShortcutsViewModel _sidebarShortcuts;
    private readonly IPlaylistImportService _playlistImport;
    private readonly ShellBackgroundViewModel _shellBackground;
    private readonly IWindowPlacementStore _placement;
    private readonly WindowRenderActivity _renderActivity;
    private readonly Func<Playlist, int, PlaylistDetailPage> _playlistDetailFactory;
    private readonly Func<Artist, ArtistDetailPage> _artistFactory;
    private PlayQueuePanel? _queuePanel;
    private bool _sidebarCustomizeOpen;

    /// <summary>
    /// 上一次算高度时的两个输入。**没有它就会死循环**：见 <see cref="SyncPlaylistSectionHeight"/>。
    /// </summary>
    private double _lastNavHeight = double.NaN;
    private double _lastAnchorBottom = double.NaN;

    /// <summary>收起态下那颗图标开关的浮层是否开着。</summary>
    private bool _playlistsPaneOpen;
    private OverlappedPresenter? _lyricsRestorePresenter;
    private NativeMethods.WindowPlacement _lyricsRestorePlacement;
    private bool _lyricsFullscreen;
    private bool _closed;
    private FrameworkElement? _lyricsTitleBar;
    private bool _immersiveVisible;
    private MicaController? _micaController;
    private SystemBackdropConfiguration? _micaConfiguration;
    private bool _lyricsMicaRequested;
    private SolidColorBrush? _shellSolidBrush;
    private bool _isChangingLyricsPresenter;
    private bool _isNavigatingBack;
    private bool _lyricsChromeVisible = true;
    private OverlappedPresenter? _hiddenCaptionPresenter;
    private bool _captionRestoreBorder;
    private bool _captionRestoreTitleBar;
    /// <summary>上一次记录的窗口状态；最大化 / 还原切换后要重挂标题栏拖拽区。</summary>
    private OverlappedPresenterState _lastWindowState;
    private (bool Dark, Color Foreground)? _captionPalette;
    /// <summary>当前挂着拖拽区校验监听的标题栏元素。</summary>
    private FrameworkElement? _dragRegionTitleBar;

    /// <summary>
    /// 用户已经明确要求退出（托盘菜单的「退出」）。
    /// </summary>
    /// <remarks>
    /// 见 <see cref="TrayCloseDecision"/>：这是唯一能放行主窗口关闭的东西，
    /// 不置位就永远关不成窗口。
    /// </remarks>
    private bool _exitRequested;

    private bool _captionRefreshPending;
    private nint _captionInputWindow;

    /// <summary>
    /// 本次托盘命令要求收起菜单（目前只有「设置」）。
    /// </summary>
    /// <remarks>
    /// 菜单默认在点击后保持打开（连续切歌、连开两个窗口开关是它的用途）。
    /// 「设置」要落到主窗口的设置页，菜单浮在上面挡着不是要的效果 ——
    /// 命令自己置位，<see cref="OnTrayMenuContentTapped"/> 在执行前清零。
    /// </remarks>
    private bool _dismissTrayMenu;

    /// <summary>通知条当前是否处于显示态（含正在播入场动画）。</summary>
    private bool _notificationShown;

    /// <summary>
    /// 通知条的工作序号。
    /// </summary>
    /// <remarks>
    /// 收起要推迟一拍再执行：排队的下一条会在同一次调用里紧跟着把 <c>Current</c> 设回来
    /// （<see cref="NotificationViewModel.Dismiss"/> → <c>Advance</c>），
    /// 不并掉这一对，换条时通知条会先淡出再淡入闪一下。
    /// </remarks>
    private int _notificationVersion;

    /// <summary>系统正在注销或关机。由 <see cref="OnSessionWatchMessage"/> 置位。</summary>
    private bool _sessionEnding;

    /// <summary>
    /// 会话结束监视用的子类回调。
    /// </summary>
    /// <remarks>
    /// <b>必须存字段</b>：原生侧只拿着这个委托的指针，被 GC 回收就是野指针。
    /// 同一个坑见 <c>Controls/TransparentBackdrop</c>。
    /// </remarks>
    private NativeMethods.SubclassProc? _sessionWatchProc;

    /// <summary>应用内快捷键的持有者。加速器按它的键位表装，见 <see cref="ConfigureShortcuts"/>。</summary>
    private readonly IShortcutService _shortcuts;

    /// <summary>
    /// 检查更新。
    /// </summary>
    /// <remarks>
    /// <b>外壳持有它是因为两件事只有外壳做得了</b>：对话框要挂在 <see cref="ShellRoot"/> 的
    /// <c>XamlRoot</c> 上，而「装之前先退出应用」要走 <see cref="ExitApp"/> 那条既有的收尾链。
    /// <see cref="UpdateViewModel"/> 因此只对外发事件、不反向依赖外壳，避免 DI 成环。
    /// </remarks>
    private readonly UpdateViewModel _updates;

    /// <summary>
    /// 当前交给托盘库的那个图标对象。**只用来在退出时释放**，不能拿来再设一次 ——
    /// 库换图时会把这个对象 Dispose 掉，见 <see cref="ApplyTrayIcon"/>。
    /// </summary>
    private System.Drawing.Icon? _trayIcon;

    /// <summary>上面那个图标是深色版还是浅色版。null = 还没设过。</summary>
    private bool? _trayIconDark;

    private bool _themeChromeUpdateQueued;

    private readonly CoverDropAnimation? _coverMotion;
    private readonly CoverTransitionAnimator? _coverTransitions;
    private readonly ThemeTransitionAnimator? _themeTransitions;
    private bool _nextImmersiveEntryFromImmersive;
    private int _immersiveMotionVersion;
    private float _immersiveEntryY;
    private bool _backFocusPending;
    private double _preferredSidebarWidth;
    private double _sidebarResizeStartWidth;
    private bool _sidebarResizing;
    private bool _sidebarResizeFrameHooked;
    private double? _pendingSidebarResizeWidth;

    /// <summary>侧栏拖拽调宽时至少为右侧主内容区保留的逻辑像素宽度。</summary>
    private const double MinContentWidthForSidebarResize = 480;

    /// <summary>拖拽过程中的最小宽度步进，避免高频微小位移反复触发布局。</summary>
    private const double SidebarResizeDragStep = 2;

    public MainWindow(
        INavigationService navigation,
        IBodianLogin login,
        LoginViewModel loginViewModel,
        PlayerViewModel playerViewModel,
        LyricsViewModel lyricsViewModel,
        DesktopLyricsViewModel desktopLyrics,
        AudioEffectsViewModel audioEffects,
        MiniPlayerViewModel miniPlayer,
        PlayQueueViewModel queueViewModel,
        AccountViewModel account,
        SidebarViewModel sidebar,
        SidebarShortcutsViewModel sidebarShortcuts,
        IPlaylistImportService playlistImport,
        SearchViewModel search,
        ThemeViewModel theme,
        ShellBackgroundViewModel shellBackground,
        IShortcutService shortcuts,
        IWindowPlacementStore placement,
        Func<Playlist, int, PlaylistDetailPage> playlistDetailFactory,
        Func<Artist, ArtistDetailPage> artistFactory,
        Func<Track, MvPage> mvFactory,
        TrackActionsService trackActions,
        NotificationViewModel notifications,
        UpdateViewModel updates,
        Playback.PlaybackCoordinator playback)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(loginViewModel);
        ArgumentNullException.ThrowIfNull(playerViewModel);
        ArgumentNullException.ThrowIfNull(lyricsViewModel);
        ArgumentNullException.ThrowIfNull(desktopLyrics);
        ArgumentNullException.ThrowIfNull(audioEffects);
        ArgumentNullException.ThrowIfNull(miniPlayer);
        ArgumentNullException.ThrowIfNull(queueViewModel);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(sidebar);
        ArgumentNullException.ThrowIfNull(sidebarShortcuts);
        ArgumentNullException.ThrowIfNull(playlistImport);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(shellBackground);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(playlistDetailFactory);
        ArgumentNullException.ThrowIfNull(artistFactory);
        ArgumentNullException.ThrowIfNull(trackActions);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(updates);
        ArgumentNullException.ThrowIfNull(shortcuts);

        _navigation = navigation;
        _updates = updates;
        _login = login;
        _loginViewModel = loginViewModel;
        _sidebar = sidebar;
        _sidebarShortcuts = sidebarShortcuts;
        _playlistImport = playlistImport;
        _placement = placement;
        _shortcuts = shortcuts;
        _playlistDetailFactory = playlistDetailFactory;
        _artistFactory = artistFactory;

        Player = playerViewModel;
        Notifications = notifications;
        Queue = queueViewModel;
        MiniPlayer = miniPlayer;
        DesktopLyrics = desktopLyrics;
        Effects = audioEffects;
        Account = account;
        Search = search;
        Theme = theme;
        _shellBackground = shellBackground;

        InitializeComponent();

        ShortcutBar.Bind(_sidebarShortcuts);
        _sidebarShortcuts.ShortcutsChanged += (_, _) =>
        {
            SyncSelection();
            SyncPlaylistSectionHeight();
        };
        _sidebar.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(SidebarViewModel.ActiveTab) or nameof(SidebarViewModel.ActiveError))
            {
                SyncPlaylistTabStyles();
                PaneErrorView.Visibility = _sidebar.ActiveError is null ? Visibility.Collapsed : Visibility.Visible;
            }
        };
        SyncPlaylistTabStyles();

        // 通知条的显隐由代码播动画，不走 Visibility 绑定（见 ShowNotificationBarAsync / HideNotificationBarAsync）。
        Notifications.PropertyChanged += OnNotificationChanged;

        SearchBox.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnSearchPointerPressed), true);
        ShellRoot.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnShellPointerPressed), true);
        ShellRoot.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnShellKeyDown), true);
        ShellRoot.GotFocus += OnShellGotFocus;
        ShellRoot.SizeChanged += (_, _) =>
        {
            if (SearchPanel.Visibility == Visibility.Visible) PositionSearchPanel();
            QueuePane.Width = Math.Max(0, Math.Min(QueuePaneWidth, ShellRoot.ActualWidth - 32));
            UpdateNotificationBarLayout();
            ApplySidebarWidth(_preferredSidebarWidth, persist: false, recomputeDragRegions: false);

            // 换到别的缩放档的显示器时窗口尺寸会变，这里顺带重量一次右侧留白。
            // 排到下一帧：拖动缩放期间非客户区区域要等松手重放后才更新，同步算会拿到旧坐标。
            QueueTitleBarInsetCompensation();
        };
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) DismissSearchUi();
            else if (_captionRefreshPending) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, RefreshCaptionHover);
        };

        // 先同步保存的档位，再订阅选择事件，避免初始化时把设置改成第一个选项。
        SyncThemeSelection();
        ThemeOptions.SelectionChanged += OnThemeSelectionChanged;

        MiniPlayer.PropertyChanged += OnMiniPlayerPropertyChanged;
        UpdateMiniPlayerButtonState();

        // 曲目列表靠这个知道「哪一行在播」。
        //
        // ★ 为什么走 App 资源而不是给 6 个页面各传一份：TrackListView 是 XAML 实例化的，
        //   构造函数必须无参，拿不到 DI 容器。显式传就要改 6 份 XAML + 6 个 ViewModel，
        //   而这里放一份引用就够了。控件侧仍保留一个 NowPlaying 依赖属性，
        //   显式指定时优先 —— 见 TrackListView.NowPlaying 的说明。
        Application.Current.Resources["BowenNowPlaying"] = playerViewModel;

        // 曲目行「更多」菜单的装配点。同一个理由：行内控件是 XAML 实例化的，
        // 构造函数拿不到容器，显式传就要改 9 份宿主 XAML 与它们的 ViewModel。
        Application.Current.Resources["BowenTrackActions"] = trackActions;

        ApplyWindowPlacement();
        ConfigureTitleBar();
        ConfigureShortcuts();
        _renderActivity = new WindowRenderActivity(WinRT.Interop.WindowNative.GetWindowHandle(this), DispatcherQueue,
            Application.Current.Resources["BowenLoggerFactory"] as ILoggerFactory);
        _renderActivity.Changed += (_, _) =>
        {
            _windowVisible = _renderActivity.IsVisible;
            if (_renderActivity.IsMinimized || !_windowVisible) ReleaseBackgroundCaches();
            UpdateShellResourceState();
            RenderingStateChanged?.Invoke(this, EventArgs.Empty);
        };
        VisibilityChanged += (_, args) =>
        {
            _windowVisible = args.Visible;
            if (!args.Visible) ReleaseBackgroundCaches();
            UpdateShellResourceState();
        };
        _renderActivity.InteractionChanged += (_, _) =>
        {
            WindowViewport.IsInteractive = _renderActivity.IsInteractive;
            if (!_renderActivity.IsInteractive)
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (IsMinimized || _immersiveVisible) return;
                    AppTitleBar.RecomputeDragRegions();
                    // 松手后 WindowRenderActivity 已重放窗口位置，非客户区区域此时才是最终值。
                    UpdateTitleBarRightInsetCompensation();
                });
        };
        _shellBackground.PropertyChanged += OnShellBackgroundChanged;
        _shellBackground.UpdateTheme(CurrentAmbientTheme);
        _shellBackground.SolidColorChanged += (_, _) => ApplyWindowBackdrop();
        ApplyWindowBackdrop();
        Closed += (_, _) =>
        {
            _closed = true;
            DetachSidebarResizeFrame();
            _immersiveMotionVersion++;
            AppMotion.Reset(ImmersiveHost);
            CloseQueue(immediate: true);
            HidePlaylistsPane(immediate: true);
            _coverMotion?.Dispose();
            _coverTransitions?.Dispose();
            Theme.Transition = null;
            _themeTransitions?.Dispose();
            MiniPlayer.PropertyChanged -= OnMiniPlayerPropertyChanged;
            _renderActivity.Dispose();
            UnwatchSessionEnd();
            DisposeTray();

            // 当前那张托盘图标要显式放掉（换图时库会释放上一张，最后一张归我们）。
            _trayIcon?.Dispose();
            _trayIcon = null;
            _trayIconDark = null;

            _micaController?.Dispose();
            _micaController = null;

            SaveWindowPlacement();
        };

        // 关闭到托盘。**必须挂在 AppWindow 上而不是 Window 上**，理由见 OnAppWindowClosing。
        AppWindow.Closing += OnAppWindowClosing;

        // 换显示器时 DPI 会变，最小尺寸是物理像素，必须跟着重算。
        AppWindow.Changed += OnAppWindowChanged;
        WatchSessionEnd();

        // 歌词页与 MV 页都是全窗沉浸，进 ImmersiveHost；其余进常规的 PageHost。
        _navigation.Attach(PageHost, page => page is LyricsPage or MvPage ? ImmersiveHost : PageHost,
            AnimateBeforeNavigationAsync);
        _navigation.Navigated += OnNavigated;

        var playerBar = new PlayerBar(playerViewModel, lyricsViewModel, desktopLyrics, audioEffects, navigation);
        playerBar.PlaylistRequested += (_, _) => ToggleQueue();

        // MV 页要带曲目构造，工厂只有这里拿得到 —— 播放条只抛事件。
        playerBar.MvRequested += (_, track) => navigation.Navigate(mvFactory(track));

        // 第二行的歌手名与专辑名。歌手不能走页面工厂 —— 合唱曲目要先解析出全部歌手、
        // 多位就弹选择框，那套降级逻辑在 TrackActionsViewModel 里（与曲目行「查看歌手」同一份）。
        playerBar.ArtistRequested += async (_, track) => await ArtistPickerDialog.ShowPickerAsync(
            trackActions.Create(track), ShellRoot.XamlRoot, ShellRoot.ActualTheme);
        playerBar.AlbumRequested += (_, track) => trackActions.Create(track).OpenAlbum();
        PlayerHost.Content = playerBar;
        _themeTransitions = new ThemeTransitionAnimator(ShellRoot, ThemeTransitionVeil, () => !IsRenderingSuspended);
        Theme.Transition = _themeTransitions.ChangeAsync;
        _coverTransitions = new CoverTransitionAnimator(ShellRoot, CoverMotionOverlay);
        _coverMotion = new CoverDropAnimation(_coverTransitions, playerBar.CoverAnimationTarget, playback);

        // 抽屉的滑入滑出走 AppMotion（Translation 独立于布局），先打开通道。
        ElementCompositionPreview.SetIsTranslationEnabled(QueuePane, true);
        ElementCompositionPreview.SetIsTranslationEnabled(PlaylistsPane, true);

        _login.AccountChanged += OnAccountChanged;
        playback.ScopeSwitched += OnQueueScopeSwitched;

        // 检查更新只对外发事件，两条接线都在这儿（见 _updates 的说明）。
        _updates.UpdateFound += OnUpdateFound;
        _updates.ExitRequested += OnUpdateExitRequested;

        PageHost.Loaded += OnHostLoaded;

        // 首帧直接恢复已保存的侧栏展开宽度，避免打开后先以默认值渲染再跳宽。
        _preferredSidebarWidth = _sidebarShortcuts.GetSidebarWidth();
        ApplySidebarWidth(_preferredSidebarWidth, persist: false, recomputeDragRegions: false);

        SidebarResizer.ResizeStarted += OnSidebarResizeStarted;
        SidebarResizer.ResizeDelta += OnSidebarResizeDelta;
        SidebarResizer.ResizeCompleted += OnSidebarResizeCompleted;
        SidebarResizer.ResetRequested += OnSidebarResizeResetRequested;

        // 收起 / 展开侧栏时，「创建的歌单」在「面板里的列表」与「轨上一颗图标」之间切换。
        Nav.RegisterPropertyChangedCallback(
            NavigationView.IsPaneOpenProperty, (_, _) => UpdateSidebarPaneMode());
        Nav.Loaded += OnNavLoaded;

        // 这一段的高度跟着窗口尺寸与菜单内容走。挂在 LayoutUpdated 而不是 SizeChanged：
        // 菜单项的高度也会变（字体、DPI、主题），都从这一条通道过；方法内部有收敛判据。
        Nav.LayoutUpdated += (_, _) => SyncPlaylistSectionHeight();
    }

    /// <summary>给 <c>x:Bind</c> 用。</summary>
    public PlayerViewModel Player { get; }

    /// <summary>播放条上方那条浮层通知。全应用唯一的短提示出口。</summary>
    public NotificationViewModel Notifications { get; }

    /// <summary>右侧播放队列抽屉的状态；<c>QueueOverlay</c> 的显隐由代码配合侧滑动画接管。</summary>
    public PlayQueueViewModel Queue { get; }

    /// <summary>标题栏那颗小窗按钮的开关。</summary>
    public MiniPlayerViewModel MiniPlayer { get; }

    /// <summary>
    /// 桌面歌词窗的开关。
    /// </summary>
    /// <remarks>
    /// 主窗口自己不用它（播放条那颗按钮是自带的），托盘菜单那一项要绑它的
    /// <c>IsEnabled</c> 与 <c>ToggleCommand</c>，所以必须暴露成公开属性给 <c>x:Bind</c>。
    /// </remarks>
    public DesktopLyricsViewModel DesktopLyrics { get; }

    /// <summary>音效面板的数据源。播放条与歌词页共用同一个单例。</summary>
    public AudioEffectsViewModel Effects { get; }

    /// <summary>标题栏账号入口的数据源。</summary>
    public AccountViewModel Account { get; }

    /// <summary>顶部搜索框的数据源。<b>与搜索页是同一个实例</b>，所以框里的词与结果永远一致。</summary>
    public SearchViewModel Search { get; }

    /// <summary>外观切换。绑在根 <c>Grid</c> 的 <c>RequestedTheme</c> 上。</summary>
    public ThemeViewModel Theme { get; }

    // Window.Content 是外层 ResponsiveViewport；实际应用主题设置在 ShellRoot。
    internal FrameworkElement ThemeRoot => ShellRoot;

    /// <summary>替换系统标题栏；不改变窗口的尺寸、位置或保存的窗口矩形。</summary>
    private void ConfigureTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppTitleBar.AutoRefreshDragRegions = false;
        SetTitleBar(AppTitleBar);
        WatchTitleBarDragRegion(AppTitleBar);

        // 任务栏与 Alt-Tab 上显示的名字。标题栏本身是自绘的，看不到它，但系统那几处会读。
        Title = AppIdentity.DisplayName;

        // 窗口 / 任务栏图标。exe 自己那份由 csproj 的 ApplicationIcon 给，但 unpackaged
        // 应用没有包身份，运行时再显式设一次最稳（缺文件就跳过，不至于启动不了）。
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Ripple.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);

            // 托盘图标走 Icon 而不是 IconSource：后者要先渲染 ImageSource 再转 ICO，
            // 而 BitmapImage 是异步解码的，那一刻还没加载出来，转出来是一张全透明的图。
            // Icon 直接读 .ico 文件，没有中间环节。见 MainWindow.xaml 里那段注释。
            ApplyTrayIcon();

            // Explorer 崩溃重启后系统会广播 TaskbarCreated，库那一路重建不可靠，自己再补一次。
            Tray.TrayIcon.MessageWindow.TaskbarCreated += (_, _) => DispatcherQueue.TryEnqueue(OnTaskbarCreated);

            // 效率面板要贴在托盘图标正上方；库自己的处理器按光标定位，这里在它之后改窗口位置。
            Tray.TrayIcon.MessageWindow.MouseEventReceived += OnTrayMouseEvent;
        }

        ShellRoot.ActualThemeChanged += (_, _) =>
        {
            Theme.UpdateActualTheme(ShellRoot.ActualTheme);
            QueueThemeChromeUpdate();

            // 纯色背景的明暗与预设色块跟随主题；外壳层按新主题重绘一次。
            _shellBackground.UpdateTheme(CurrentAmbientTheme);
            ApplyWindowBackdrop();
        };

        // 启动时 ShellRoot.ActualTheme 已经是具体值；同步一次，托盘面板才有可绑的主题。
        Theme.UpdateActualTheme(ShellRoot.ActualTheme);
        AppTitleBar.RegisterPropertyChangedCallback(Control.ForegroundProperty, (_, _) => QueueThemeChromeUpdate());
        UpdateCaptionButtonColors();

        // 右侧那截多留的空白要按实际 DPI 量，见方法上的说明。
        UpdateTitleBarRightInsetCompensation();
    }

    /// <summary>原生窗口按钮共用透明背景，并随实际主题更新前景色。</summary>
    /// <summary>
    /// 把标题栏右侧那截多留的空白抵消掉，让按钮组贴近窗口三按钮。
    /// </summary>
    /// <remarks>
    /// <para>
    /// WinUI 的 <c>TitleBar</c> 模板最后一列（右侧留白）由控件代码直接从
    /// <c>AppWindow.TitleBar.RightInset</c> 赋值，而那个值在部分 DPI 下返回的是**物理像素**、
    /// 却被当成 DIP 用了，于是 100% 之外每个缩放档都会多留一截
    /// （microsoft-ui-xaml#10344）。125% 下就是标题栏中间那块看着不舒服的空白。
    /// </para>
    /// <para>
    /// <b>只量按钮组宽度，不信它的绝对位置。</b> 用
    /// <see cref="InputNonClientPointerSource.GetRegionRects"/> 取系统窗口三按钮的真实矩形，
    /// 把宽度换算成 DIP 后从窗口右边缘反推目标位置。绝对 x 在拖动缩放、进出沉浸页 /
    /// 全屏恢复后都可能还是旧值，拿它算会把按钮组推到系统按钮上面。
    /// </para>
    /// <para>
    /// 算的是「相对自然位置要挪多少」，每次重算都幂等：先把当前外边距加回去得到
    /// 未施加补偿时的位置，再算目标位置与它的差。右侧留白可能偏大（正常情况，往右拉），
    /// 也可能在进出沉浸页后变得偏小甚至归零（此时自然位置已经压到系统按钮上，必须往左推）。
    /// 两侧都留出三倍按钮组宽度的余量，超过就当作坐标异常放弃本次计算。
    /// </para>
    /// </remarks>
    private void QueueTitleBarInsetCompensation()
    {
        if (_closed || _titleBarInsetCompensationQueued) return;
        _titleBarInsetCompensationQueued = true;
        if (!DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _titleBarInsetCompensationQueued = false;
            if (_closed) return;
            UpdateTitleBarRightInsetCompensation();
        })) _titleBarInsetCompensationQueued = false;
    }

    /// <summary>右侧留白补偿是否已排队。</summary>
    private bool _titleBarInsetCompensationQueued;

    private void UpdateTitleBarRightInsetCompensation()
    {
        // 交互缩放期间 WM_WINDOWPOSCHANGED 被推迟重放，系统三按钮区域还是旧窗口的坐标，
        // 拿它算会把按钮组整组推出窗口。等松手后的那次重算。
        if (_closed || _renderActivity is { IsInteractive: true })
        {
            return;
        }

        if (ShellRoot.XamlRoot is not { } xamlRoot
            || ShellRoot.ActualWidth <= 0
            || TitleBarRightHeader.ActualWidth <= 0)
        {
            return;
        }

        if (CaptionButtonsSpan(AppWindow.Id) is not { } captionSpan)
        {
            return;
        }

        var scale = xamlRoot.RasterizationScale;
        if (scale <= 0)
        {
            return;
        }

        // 区域矩形是物理像素。按钮组宽度不随窗口缩放变化，绝对位置则会过期，所以只用宽度。
        var captionWidth = (captionSpan.Right - captionSpan.Left) / scale;
        if (captionWidth < 90 || captionWidth > 300)
        {
            return;
        }

        // 目标：右边缘落在窗口右端退掉按钮组宽度和 TitleBarRightGap 的位置。
        var targetEdge = ShellRoot.ActualWidth - captionWidth - TitleBarRightGap;

        var current = TitleBarRightHeader.Margin.Right;
        var edge = TitleBarRightHeader
            .TransformToVisual(ShellRoot)
            .TransformPoint(new Point(TitleBarRightHeader.ActualWidth, 0)).X;

        // 把当前外边距加回去 = 没施加补偿时它会落在哪里。
        var naturalEdge = edge + current;

        // 负 margin 往右拉，正 margin 往左推。两个方向都可能需要。
        var delta = naturalEdge - targetEdge;
        var limit = captionWidth * 3;
        if (Math.Abs(delta) > limit)
        {
            return;
        }

        TitleBarRightHeader.Margin = new Thickness(0, 0, delta, 0);
    }

    /// <summary>按钮组与系统窗口三按钮之间保留的间距。</summary>
    private const double TitleBarRightGap = 8;

    /// <summary>
    /// 系统窗口三按钮所占的横向范围（物理像素，相对窗口）。
    /// </summary>
    /// <remarks>
    /// 拿不到时返回 <c>null</c>：窗口还没建好、或者系统还没把区域报上来。
    /// 这时候保持现状比乱挪安全。
    /// </remarks>
    private static (double Left, double Right)? CaptionButtonsSpan(Microsoft.UI.WindowId windowId)
    {
        try
        {
            var source = InputNonClientPointerSource.GetForWindowId(windowId);
            double left = double.MaxValue;
            double right = double.MinValue;

            foreach (var kind in CaptionButtonKinds)
            {
                foreach (var rect in source.GetRegionRects(kind))
                {
                    left = Math.Min(left, rect.X);
                    right = Math.Max(right, rect.X + rect.Width);
                }
            }

            return left == double.MaxValue ? null : (left, right);
        }
        catch (Exception)
        {
            // 这个 API 在窗口还没进 compositor 时会抛，直接当作「暂时拿不到」。
            return null;
        }
    }

    private static readonly NonClientRegionKind[] CaptionButtonKinds =
    [
        NonClientRegionKind.Minimize,
        NonClientRegionKind.Maximize,
        NonClientRegionKind.Close,
    ];

    /// <summary>
    /// 托盘图标跟随实际主题在深浅两版之间切。
    /// </summary>
    /// <remarks>
    /// 托盘图标由 shell 绘制，**不会自动跟应用主题走**，只能自己换。跟着的是
    /// <see cref="ShellRoot"/> 的实际主题 —— 也就是「设置 → 外观」那一档；那一档选
    /// 「跟随系统」时它才等于 Windows 的主题。Windows 单独改深浅不会直接动这颗图标。
    /// </remarks>
    private void QueueThemeChromeUpdate()
    {
        if (_closed || _themeChromeUpdateQueued) return;
        _themeChromeUpdateQueued = true;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _themeChromeUpdateQueued = false;
            if (_closed) return;
            UpdateCaptionButtonColors();
            ApplyTrayIcon();
        })) _themeChromeUpdateQueued = false;
    }

    /// <summary>
    /// 把当前主题对应的那张图标交给托盘。force = 换一张新对象（Explorer 重启后要这么走）。
    /// </summary>
    /// <remarks>
    /// <b>每次都新建，绝不缓存复用。</b> 库的 <c>Icon</c> 属性变更回调里写着
    /// <c>oldValue?.Dispose()</c> —— 交出去的上一个对象归库所有，会被它释放。
    /// 留一份引用、下次再交回去，就是一张 handle 已被毁掉的空图：托盘上位置对、图没有，
    /// 而且此后连换主题都没反应（见 <see cref="OnTaskbarCreated"/>）。
    /// </remarks>
    private void ApplyTrayIcon(bool force = false)
    {
        var dark = ShellRoot.ActualTheme == ElementTheme.Dark;
        if (!force && _trayIconDark == dark) return;
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", dark ? "Ripple.ico" : "RippleLight.ico");
            if (!File.Exists(path)) return;
            _trayIcon = new System.Drawing.Icon(path);
            Tray.Icon = _trayIcon;
            _trayIconDark = dark;
        }
        catch (Exception exception)
        {
            // 图标读不出来不该影响启动：托盘顶着一个默认图标，其余功能照常。
            Debug.WriteLine($"托盘图标加载失败：{exception.Message}");
        }
    }

    /// <summary>
    /// Explorer 崩溃/重启后把图标重新挂上去。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 库自己会处理 <c>TaskbarCreated</c>（<c>TrayIcon.TryRemove()</c> 再 <c>Create()</c>），
    /// 但那条路只把**它手里那个 HICON 句柄**再交一次。句柄可能早就没了（要么被它自己换图时
    /// Dispose，要么被那张 <c>System.Drawing.Icon</c> 释放），于是托盘上留下的是一块空白；
    /// 更麻烦的是重建失败时 <c>IsCreated</c> 停在 false，此后 <c>UpdateIcon</c> 只会把句柄存下来、
    /// 不再发 NIM_ADD —— 表现就是「从此怎么切主题图标都不变」。
    /// </para>
    /// <para>
    /// 所以等库那一路先跑完，这里再自己补一次：换一张新建的图标（走 NIM_MODIFY），
    /// 然后 <c>ForceCreate</c> 兜住重建失败那一支。它的默认参数会顺手打开效率模式
    /// （给「藏在托盘里的小工具」用的），必须显式传 false。
    /// </para>
    /// </remarks>
    private void OnTaskbarCreated()
    {
        if (_closed) return;
        ApplyTrayIcon(force: true);
        Tray.ForceCreate(enablesEfficiencyMode: false);
    }

    private void UpdateCaptionButtonColors()
    {
        var titleBar = AppWindow.TitleBar;
        var isDark = _immersiveVisible || ShellRoot.ActualTheme == ElementTheme.Dark;
        var foreground = _immersiveVisible ? Colors.White : AppTitleBar.Foreground is SolidColorBrush brush
            ? brush.Color
            : isDark ? Colors.White : Colors.Black;
        if (_captionPalette is { } palette && palette.Dark == isDark && palette.Foreground == foreground) return;
        _captionPalette = (isDark, foreground);
        var hoverBackground = isDark
            ? Color.FromArgb(24, 255, 255, 255)
            : Color.FromArgb(16, 0, 0, 0);

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonInactiveForegroundColor = isDark
            ? Color.FromArgb(153, 255, 255, 255)
            : Color.FromArgb(153, 0, 0, 0);
        titleBar.ButtonHoverBackgroundColor = hoverBackground;
        titleBar.ButtonHoverForegroundColor = foreground;
        titleBar.ButtonPressedBackgroundColor = hoverBackground;
        titleBar.ButtonPressedForegroundColor = foreground;
    }

    /// <summary>
    /// 装应用内快捷键。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 加速器挂在 <see cref="ShellRoot"/> 上：挂在这里等于「整窗口生效」，而 shell 根是
    /// 全树唯一的稳定祖先。（<c>KeyboardAccelerator</c> 挂在 <c>Window</c> 上不被支持。）
    /// </para>
    /// <para>
    /// XAML 那边的 <c>KeyboardAcceleratorPlacementMode="Hidden"</c> 是必须的：不设的话，
    /// WinUI 会把加速器的提示塞进子树里所有自带提示的控件，出现「悬停播放条却显示空格」——
    /// 与歌词页那三颗加速器同一条理由。
    /// </para>
    /// <para>
    /// <b>Esc 不走这里。</b> 它不在 <see cref="ShortcutKey"/> 枚举里，仍由
    /// <see cref="OnShellKeyDown"/> 那条优先级链独占（歌单浮层 → 队列抽屉 → 搜索面板）。
    /// </para>
    /// </remarks>
    private void ConfigureShortcuts()
    {
        RebuildShortcutAccelerators();
        _shortcuts.Changed += (_, _) => RebuildShortcutAccelerators();
    }

    private void RebuildShortcutAccelerators()
    {
        ShellRoot.KeyboardAccelerators.Clear();

        foreach (var binding in _shortcuts.Bindings)
        {
            var accelerator = new KeyboardAccelerator
            {
                // 枚举值就是 Win32 虚拟键码，与 VirtualKey 同一套，见 ShortcutKey 的说明。
                Key = (Windows.System.VirtualKey)(int)binding.Key,
                Modifiers = ToVirtualKeyModifiers(binding.Modifiers),
            };

            accelerator.Invoked += OnShortcutInvoked;
            ShellRoot.KeyboardAccelerators.Add(accelerator);
        }
    }

    private void OnShortcutInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        // ① 输入类控件聚焦时一律不接管。
        //    ★ 不只是「别用空格切歌」—— 更要紧的是 Ctrl+←/→ 在文本框里是「按词移动光标」，
        //      接管了就把搜索框的正常编辑破坏了。
        if (IsTextInputFocused())
        {
            args.Handled = false;
            return;
        }

        // ② 沉浸态（歌词页 / MV 页）下的**裸键**交给页面自己 —— 那两页各有自己的空格与 F11。
        //    带修饰键的手势它们没占用，照常生效。显式判而不是赌框架的派发顺序。
        if (_immersiveVisible && sender.Modifiers == Windows.System.VirtualKeyModifiers.None)
        {
            args.Handled = false;
            return;
        }

        if (_shortcuts.Match((ShortcutKey)(int)sender.Key, ToShortcutModifiers(sender.Modifiers)) is { } action)
        {
            _shortcuts.Invoke(action);
            args.Handled = true;
        }
    }

    /// <remarks>
    /// 覆盖 <c>AutoSuggestBox</c> 是必须的：标题栏那颗搜索框就是它，
    /// 漏了会出现「在搜索框里打空格会切歌」这种一眼就能看见的事故。
    /// </remarks>
    private bool IsTextInputFocused() =>
        FocusManager.GetFocusedElement(ShellRoot.XamlRoot)
            is TextBox or RichEditBox or PasswordBox or AutoSuggestBox or NumberBox;

    private static Windows.System.VirtualKeyModifiers ToVirtualKeyModifiers(ShortcutModifiers modifiers)
    {
        var result = Windows.System.VirtualKeyModifiers.None;
        if (modifiers.HasFlag(ShortcutModifiers.Control)) result |= Windows.System.VirtualKeyModifiers.Control;

        // Win32 的 Alt 在 WinRT 侧叫 Menu，两边名字不同但指的是同一个键。
        if (modifiers.HasFlag(ShortcutModifiers.Alt)) result |= Windows.System.VirtualKeyModifiers.Menu;
        if (modifiers.HasFlag(ShortcutModifiers.Shift)) result |= Windows.System.VirtualKeyModifiers.Shift;
        return result;
    }

    private static ShortcutModifiers ToShortcutModifiers(Windows.System.VirtualKeyModifiers modifiers)
    {
        var result = ShortcutModifiers.None;
        if (modifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control)) result |= ShortcutModifiers.Control;
        if (modifiers.HasFlag(Windows.System.VirtualKeyModifiers.Menu)) result |= ShortcutModifiers.Alt;
        if (modifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift)) result |= ShortcutModifiers.Shift;
        return result;
    }

    private void OnThemeFlyoutOpening(object sender, object args) => SyncThemeSelection();

    /// <summary>
    /// 账号下拉框打开时补拉统计。
    /// </summary>
    /// <remarks>
    /// <b>不 await</b>：Opening 是同步事件，这里等一个网络往返会把下拉框卡住。
    /// 异常由 <see cref="AccountViewModel.RefreshStatsAsync"/> 自己吞掉 ——
    /// 漏出去会变成 UnobservedTaskException，被 App 记成 Critical 日志。
    /// </remarks>
    private void OnAccountFlyoutOpening(object sender, object args)
    {
        _ = Account.RefreshStatsAsync();
        Account.RefreshRememberedAccounts();
    }

    /// <summary>账号入口里的「登录」（未登录态下那一颗，或已登录时想换个号）。</summary>
    private void OnSignInClick(object sender, RoutedEventArgs e) => ShowLoginDialog();

    /// <summary>
    /// 进「切换账号」二级列表。
    /// </summary>
    /// <remarks>
    /// <b>靠 <c>AppMotion.SwapAsync</c> 换内容</b>，与页内 Tab、发现页卡片换页是同一套：
    /// 旧内容沿进/退方向淡出，换完再让新内容从反方向进来。
    /// 动画元素是两块面板共同的父节点 —— 只动画内容，不动弹层本身（弹层尺寸会随内容变，
    /// 那是布局的事，插手会让它抖）。
    /// </remarks>
    private void OnShowSwitchListClick(object sender, RoutedEventArgs e)
        => _ = AppMotion.SwapAsync(AccountFlyoutRoot, Account.ShowSwitchList, 1);

    /// <summary>从二级列表退回账号信息。<c>-1</c> 让进出方向对称。</summary>
    private void OnHideSwitchListClick(object sender, RoutedEventArgs e)
        => _ = AppMotion.SwapAsync(AccountFlyoutRoot, Account.HideSwitchList, -1);

    /// <summary>
    /// 从「切换账号」列表里移除一个账号。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>确认框放在窗口而不是视图模型</b>：那是一个界面决策（要不要弹、按钮怎么摆），
    /// 而 <c>XamlRoot</c> 也拿不到视图模型里去。做法与「清空播放列表」一致。
    /// </para>
    /// <para>
    /// <b>确认文案要写明「不动本地数据」</b>：用户看到「移除」会担心连播放记录一起没了，
    /// 而这两件事确实是分开的（<c>accounts\&lt;uid&gt;\</c> 原样留着）。
    /// </para>
    /// </remarks>
    private async void OnForgetRememberedAccountClick(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row)
        {
            return;
        }

        var dialog = CreateAppDialog($"移除「{row.DisplayName}」？");
        dialog.Content = "只移除这台机器上保存的登录凭据，之后要重新扫码或收验证码才能登回来。"
            + "该账号的播放记录、搜索历史仍保留在本机。";
        dialog.PrimaryButtonText = "移除";
        dialog.CloseButtonText = "取消";
        dialog.DefaultButton = ContentDialogButton.Close;

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        Account.ForgetAccount(row);
    }

    /// <summary>
    /// 切到列表里的另一个账号。
    /// </summary>
    /// <remarks>
    /// <b>切完把弹层收起来。</b> 不收的话，弹层还停在「切换账号」那一屏、而统计是空的
    /// （换号时旧数据已被清掉，新数据要等下次打开才拉）—— 看起来像没切成。
    /// 收起之后标题栏头像立刻变成新账号的，那个变化本身就是反馈。
    /// </remarks>
    private void OnSwitchRememberedAccountClick(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row)
        {
            return;
        }

        if (Account.SwitchAccount(row))
        {
            AccountButton.Flyout?.Hide();
        }
    }

    /// <summary>取出行模板里的那一行。两个 Click 共用一个取法。</summary>
    private static RememberedAccountRow? RowOf(object sender) =>
        (sender as FrameworkElement)?.DataContext as RememberedAccountRow;

    private void SyncThemeSelection() => ThemeOptions.SelectedItem = Theme.Current switch
    {
        AppTheme.Light => LightThemeOption,
        AppTheme.Dark => DarkThemeOption,
        _ => SystemThemeOption,
    };

    private void OnMiniPlayerClick(object sender, RoutedEventArgs e)
        => MiniPlayer.ToggleCommand.Execute(null);

    /// <summary>
    /// 标题栏那颗齿轮。<b>压栈</b>而不是换根：从「发现」进去，返回就该回到「发现」。
    /// </summary>
    private void OnSettingsClick(object sender, RoutedEventArgs e)
        => _navigation.Navigate<SettingsPage>();

    private void OnRecognizeClick(object sender, RoutedEventArgs e)
    {
        DismissSearchUi();
        _navigation.Navigate<MusicRecognizePage>();
    }

    /// <summary>
    /// 托盘菜单的「设置」：把主窗口带回前台，落在设置页。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>先切页再显示窗口。</b> 窗口是从托盘里拽出来的，反过来做的话用户会先看见上一页、
    /// 再看着它跳走（与「返回时先露顶部再跳」是同一类毛病）。
    /// </para>
    /// <para>
    /// <b>与标题栏那颗齿轮同一条路</b>：<c>Navigate</c> 压栈，不是换根 —— 从哪儿开的就退回到哪儿。
    /// 已经在设置页时栈按身份判等、不重复压栈，也不会重跑页面生命周期。
    /// </para>
    /// <para>
    /// <b>唯一会收起菜单的菜单项。</b> 菜单浮在设置页上挡着不是要的效果。
    /// 收起由托盘库自己做：它的菜单窗口一旦失去激活就会 <c>Hide()</c> 整颗菜单并藏起窗口
    /// （<c>TaskbarIcon.ContextMenu.WinUI.SecondWindow</c> 的 <c>window.Activated</c> 分支）——
    /// 主窗口被激活正是这个时机。所以这里要做的只有一件事：置位
    /// <see cref="_dismissTrayMenu"/>，别让 <see cref="OnTrayMenuContentTapped"/>
    /// 再把菜单窗口带回前台（那一步会把菜单重新激活、于是又弹回来）。
    /// </para>
    /// <para>
    /// 库在 2.4.1 没有公开的「关菜单」方法（<c>CloseContextMenu</c> 是 2.5 才有的），
    /// 不要为了这一步去写按键或点窗口那类绕路。
    /// </para>
    /// </remarks>
    [RelayCommand]
    private void OpenSettings()
    {
        _dismissTrayMenu = true;
        _navigation.Navigate<SettingsPage>();
        ShowMainWindow();
    }

    private void OnMiniPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MiniPlayerViewModel.IsEnabled))
        {
            UpdateMiniPlayerButtonState();
        }
    }

    /// <remarks>
    /// 激活态的着色走 XAML 里的 VisualState，不在这里直接设画刷 ——
    /// 直接设会用一次 <c>ThemeResource</c> 的结果永久盖住，切主题后前景不跟着变。
    /// </remarks>
    private void UpdateMiniPlayerButtonState()
        => VisualStateManager.GoToState(
            MiniPlayerButton, MiniPlayer.IsEnabled ? "MiniPlayerActive" : "MiniPlayerInactive", false);

    private void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ThemeOptions.SelectedItem is not ListViewItem selected)
        {
            return;
        }

        Theme.Select(selected == LightThemeOption
            ? AppTheme.Light
            : selected == DarkThemeOption ? AppTheme.Dark : AppTheme.System);
    }

    // ── 托盘与关闭到托盘 ─────────────────────────────────────────────────────

    /// <summary>主窗口上给「会话结束」用的子类标识。1 是 <c>WindowRenderActivity</c>，2 是桌面歌词的光标处理。</summary>
    private const nuint SessionWatchSubclassId = 4;

    /// <summary>
    /// 主窗口即将关闭：没被明确要求退出就拦下来，隐藏到托盘。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>为什么是 <see cref="AppWindow"/> 的 <c>Closing</c>，不是 <see cref="Window"/> 的 <c>Closed</c>。</b>
    /// <c>Closed</c> 在窗口**已经销毁之后**才触发，那时唯一能做的只剩重开一个窗口；
    /// <c>Closing</c> 在 <c>WM_CLOSE</c> 路径上、销毁之前触发，而且可以 <c>Cancel</c>。
    /// </para>
    /// <para>
    /// <b>取消之后 <c>Closed</c> 根本不会触发</b>，于是 App 在 <c>OnLaunched</c> 里挂的那条清理串
    /// （<c>TearDownForShutdown</c> → 两个 WindowHost → SMTC → 播放引擎 → 容器）自然被跳过 ——
    /// 这正是「关到托盘还在放歌」要的效果，<c>App.xaml.cs</c> 因此一行都不用改。
    /// 真退出时放行，那条链原样跑完。
    /// </para>
    /// <para>
    /// <b>不要改成 <c>AppWindow.Destroy()</c></b>：那个 API 绕过 <c>Closing</c>，
    /// 会让关闭到托盘静默失效（表现为「点 ✕ 进程就没了」，而代码看起来完全正常）。
    /// </para>
    /// </remarks>
    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!TrayCloseDecision.ShouldCancelClose(_exitRequested, _sessionEnding))
        {
            return;
        }

        args.Cancel = true;

        // 标题栏输入可能由子窗口接收，隐藏后就无法再从鼠标位置找到它。
        _captionInputWindow = NativeMethods.GetCursorPos(out var point) ? GetCaptionInputWindow(point) : 0;
        AppWindow.Hide();
    }

    private nint GetCaptionInputWindow(NativeMethods.NativePoint point)
    {
        if (IsLyricsFullscreen) return 0;
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var target = NativeMethods.WindowFromPoint(point);
        if (target == 0 || NativeMethods.GetAncestor(target, NativeMethods.GaRoot) != handle) return 0;
        if (!NativeMethods.ScreenToClient(handle, ref point)) return 0;

        try
        {
            var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            foreach (var kind in CaptionButtonKinds)
            {
                foreach (var rect in source.GetRegionRects(kind))
                {
                    if (point.X >= rect.X && point.X < rect.X + rect.Width
                        && point.Y >= rect.Y && point.Y < rect.Y + rect.Height) return target;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"读取标题栏按钮位置失败：{ex.Message}");
        }
        return 0;
    }

    private void RefreshCaptionHover()
    {
        if (!_captionRefreshPending || _closed || !AppWindow.IsVisible || IsMinimized) return;
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (NativeMethods.GetForegroundWindow() != handle) return;

        _captionRefreshPending = false;
        var input = _captionInputWindow;
        _captionInputWindow = 0;
        if (IsLyricsFullscreen || _hiddenCaptionPresenter is not null || NativeMethods.GetCapture() != 0) return;
        if (!NativeMethods.GetCursorPos(out var point) || GetCaptionInputWindow(point) != 0) return;

        // 只更新本窗口的指针状态，不移动系统光标，也不改变键盘焦点。
        if (input != 0 && input != handle && NativeMethods.GetAncestor(input, NativeMethods.GaRoot) == handle)
            RefreshCaptionPointer(input, point);
        RefreshCaptionPointer(handle, point);
    }

    private static void RefreshCaptionPointer(nint window, NativeMethods.NativePoint point)
    {
        var underPointer = NativeMethods.WindowFromPoint(point) == window;
        if (!NativeMethods.ScreenToClient(window, ref point)) return;
        var coordinates = (point.X & 0xffff) | (point.Y << 16);
        NativeMethods.SendMessage(window, NativeMethods.WmMouseMove, 0, coordinates);
        if (!underPointer) NativeMethods.SendMessage(window, NativeMethods.WmMouseLeave, 0, 0);
        NativeMethods.SendMessage(window, NativeMethods.WmNcMouseLeave, 0, 0);
    }

    /// <summary>托盘菜单的「退出」。结束进程只走这一条路，重启也从这里收尾。</summary>
    /// <remarks>
    /// 只置位再关窗口 —— 真正的收尾全部复用 App 那条既有的清理串，这里不重复实现任何一步。
    /// </remarks>
    [RelayCommand]
    private void ExitApp()
    {
        _exitRequested = true;
        Close();
    }

    /// <summary>
    /// 托盘菜单的「重启」：先拉起新进程，再走 <see cref="ExitApp"/> 的收尾链。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 新进程带 <c>--restart-wait &lt;pid&gt;</c>，由 <see cref="Program"/> 在单实例判定之前
    /// 等本进程退完。直接起会被单实例互斥量判成第二个实例 —— 它的寿命等于进程寿命，
    /// 于是新进程只发一次唤醒广播然后自己退出，表现成「点了没反应」。
    /// </para>
    /// <para>
    /// <b>拉不起来就不退出。</b> 用户点的是重启，变成「关掉不再打开」是更坏的结果。
    /// 本类没有日志设施（同 <see cref="DisposeTray"/> 的取舍），失败走通知条。
    /// </para>
    /// </remarks>
    [RelayCommand]
    private void RestartApp()
    {
        if (Environment.ProcessPath is not { Length: > 0 } executable)
        {
            Notifications.Show("无法确定程序路径，重启失败", NoticeSeverity.Error);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(executable)
            {
                Arguments = $"--restart-wait {Environment.ProcessId}",
                // 从快捷方式启动时当前目录可能是别处，新进程统一落在程序目录。
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
            Notifications.Show("重启失败，请手动退出后重新打开", NoticeSeverity.Error);
            return;
        }

        ExitApp();
    }

    /// <summary>
    /// 自动检查查到了新版本，把更新对话框弹出来。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>弹不出来就退化成一条通知。</b> 未登录启动时登录框正开着，而
    /// <c>ContentDialog.ShowAsync</c> 在已有对话框开着时会抛 —— 那是个真实且常见的组合
    /// （首装 + 未登录），不能让它变成一次静默的失败。
    /// </para>
    /// <para>
    /// 通知里那句「可在设置→关于里更新」是有用的：关于页那一行版本号旁边也挂着新版本提示，
    /// 两条路都能到同一个对话框。
    /// </para>
    /// </remarks>
    private async void OnUpdateFound(object? sender, EventArgs args)
    {
        try
        {
            await UpdateDialog.ShowAsync(ShellRoot.XamlRoot, Theme.RequestedTheme, _updates);
        }
        catch (Exception)
        {
            // 不记日志也不把异常串摆给用户：本类没有日志设施（同 DisposeTray 的取舍），
            // 而这里要的是一句用户能照做的话。
            Notifications.Show($"发现新版本 {_updates.LatestVersionLabel}，可在「设置 → 关于」里更新");
        }
    }

    /// <summary>
    /// 安装程序已经起来了。
    /// </summary>
    /// <remarks>
    /// 走 <see cref="ExitApp"/> 那条既有的收尾链，而不是自己杀进程 ——
    /// 那条链里排着「当前页收尾 → 两个 WindowHost → SMTC → 播放引擎 → 容器」。
    /// </remarks>
    private void OnUpdateExitRequested(object? sender, EventArgs args) => ExitApp();

    /// <summary>
    /// 把主窗口带回前台。托盘图标的左键与单实例唤醒都走这里。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>顺序不能改。</b> <c>SetForegroundWindow</c> 要求调用进程是前台进程 ——
    /// 用户刚点了托盘图标，前台就是本进程。这几行与它们的理由是照抄
    /// <c>MiniPlayerWindow.OnReturnToMainClick</c>（那边踩过同族的坑：「点了 ▢ 主窗口没起来」）。
    /// </para>
    /// <para>
    /// <c>IsIconic</c> 那一支是给「窗口被最小化过」用的：光 <c>Show</c> 不会把最小化的窗口还原。
    /// </para>
    /// </remarks>
    [RelayCommand]
    private void ShowMainWindow()
    {
        if (!AppWindow.IsVisible) _captionRefreshPending = true;
        AppWindow.Show(activateWindow: true);
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);

        if (NativeMethods.IsIconic(handle))
        {
            NativeMethods.ShowWindow(handle, NativeMethods.SwRestore);
        }

        NativeMethods.SetForegroundWindow(handle);
        Activate();
        // 已激活的窗口可能不再触发 Activated，两个入口共用一次刷新。
        if (_captionRefreshPending) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, RefreshCaptionHover);
    }

    /// <summary>播放操作只执行命令，保持托盘菜单打开，便于连续切歌或暂停。</summary>
    private void OnTrayPreviousClick(object sender, RoutedEventArgs e)
    {
        Player.PreviousCommand.Execute(null);
    }

    private void OnTrayPlayPauseClick(object sender, RoutedEventArgs e)
    {
        Player.TogglePlayPauseCommand.Execute(null);
    }

    private void OnTrayNextClick(object sender, RoutedEventArgs e)
    {
        Player.NextCommand.Execute(null);
    }

    // 效率面板底部的三个动作。前两项（小窗、桌面歌词）直接绑 ToggleCommand，
    // 这三项要走主窗口自己的命令：设置要带回前台，重启与退出要经过收尾链。
    private void OnTrayPanelSettingsRequested(object? sender, EventArgs e) =>
        OpenSettingsCommand.Execute(null);

    private void OnTrayPanelRestartRequested(object? sender, EventArgs e) =>
        RestartAppCommand.Execute(null);

    private void OnTrayPanelExitRequested(object? sender, EventArgs e) =>
        ExitAppCommand.Execute(null);

    /// <summary>
    /// 托盘右键后把效率面板挪到图标正上方。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>必须同步做，不能排进 DispatcherQueue。</b>库的处理器的执行顺序在构造函数里先于本方法，
    /// 它已经 <c>ShowWindow</c> + <c>SetForegroundWindow</c>，但窗口还没走到第一次 WM_PAINT；
    /// 在这条调用栈里直接 <c>SetWindowPos</c>，首帧就会画在新位置，不会出现「先露一下再跳」。
    /// 排队会让用户先看到光标旁的位置再看到它跳过去。
    /// </para>
    /// <para>
    /// 只处理效率面板；简洁菜单保持库原本的「贴着光标」定位。
    /// </para>
    /// </remarks>
    private void OnTrayMouseEvent(object? sender, MessageWindow.MouseEventReceivedEventArgs args)
    {
        if (args.MouseEvent != MouseEvent.IconRightMouseUp || !Theme.IsEfficientTrayMenu)
        {
            return;
        }

        var window = NativeMethods.GetForegroundWindow();
        if (window == 0 || window == WinRT.Interop.WindowNative.GetWindowHandle(this))
        {
            return;
        }

        NativeMethods.GetWindowThreadProcessId(window, out var processId);
        if (processId != (uint)Environment.ProcessId)
        {
            return;
        }

        // 库创建的第二个窗口是置顶的；主窗口不是。这一条把「挪错窗口」挡掉。
        var exStyle = NativeMethods.GetWindowLongPtr(window, NativeMethods.GwlExStyle).ToInt64();
        if ((exStyle & NativeMethods.WsExTopmost) == 0)
        {
            return;
        }

        MoveTrayPanelAboveIcon(window);
    }

    private void MoveTrayPanelAboveIcon(nint window)
    {
        if (!TryGetTrayIconRect(out var icon) ||
            !NativeMethods.GetWindowRect(window, out var current))
        {
            return;
        }

        var width = current.Right - current.Left;
        var height = current.Bottom - current.Top;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var dpi = NativeMethods.GetDpiForWindow(window);
        var gap = (int)Math.Round(8.0 * dpi / 96.0);
        var x = icon.Left + (icon.Right - icon.Left) / 2 - width / 2;
        var y = icon.Top - height - gap;

        // 贴边时收回显示器工作区，避免面板跑到屏幕外。
        var monitor = NativeMethods.MonitorFromRect(ref icon, NativeMethods.MonitorDefaultToNearest);
        var info = new NativeMethods.MonitorInfo
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.MonitorInfo>(),
        };
        if (monitor != 0 && NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            x = Math.Clamp(x, info.Work.Left, Math.Max(info.Work.Left, info.Work.Right - width));
            y = Math.Clamp(y, info.Work.Top, Math.Max(info.Work.Top, info.Work.Bottom - height));
        }

        NativeMethods.SetWindowPos(
            window,
            NativeMethods.HwndTopmost,
            x,
            y,
            0,
            0,
            NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
    }

    /// <summary>托盘图标当前所在的屏幕矩形（物理像素）。</summary>
    private bool TryGetTrayIconRect(out NativeMethods.NativeRect rect)
    {
        rect = default;
        if (Tray.TrayIcon is not { } icon)
        {
            return false;
        }

        var identifier = new NativeMethods.NotifyIconIdentifier
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.NotifyIconIdentifier>(),
            Window = icon.MessageWindow.Handle,
            Id = 0,
            Guid = icon.Id,
        };

        return NativeMethods.Shell_NotifyIconGetRect(ref identifier, out rect) >= 0;
    }

    private void OnTrayMenuContentPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // 不让 MenuFlyoutItem 进入默认点击路径；默认路径执行命令后会关闭整颗菜单。
        // 内嵌播放按钮仍先处理自己的指针事件与 Click。
        e.Handled = true;
    }

    private void OnTrayMenuContentTapped(object sender, TappedRoutedEventArgs e)
    {
        // 不向托盘库的整行 Tapped 处理器冒泡；只执行当前项的命令。
        e.Handled = true;
        for (var ancestor = sender as DependencyObject;
             ancestor is not null;
             ancestor = VisualTreeHelper.GetParent(ancestor))
        {
            if (ancestor is TrayMenuItem item)
            {
                var command = item.Command;
                if (item.IsEnabled && command?.CanExecute(item.CommandParameter) == true)
                {
                    var menuWindow = NativeMethods.GetForegroundWindow();

                    // 标志在执行前清零，由命令自己置位 —— 它决定这次要不要收起菜单。
                    _dismissTrayMenu = false;
                    command.Execute(item.CommandParameter);

                    // 小窗首次显示会激活新窗口；把托盘窗口带回，继续显示原位置的菜单。
                    // 「退出」真正关闭应用，「设置」要把前台交给主窗口，两者都不恢复菜单窗口。
                    if (!_dismissTrayMenu && !_exitRequested && !_closed && menuWindow != 0 &&
                        NativeMethods.GetForegroundWindow() != menuWindow)
                    {
                        NativeMethods.ShowWindow(menuWindow, 4); // SW_SHOWNOACTIVATE
                        NativeMethods.SetForegroundWindow(menuWindow);
                    }
                }
                break;
            }
        }
    }

    /// <summary>真退出时把托盘图标摘掉。</summary>
    /// <remarks>
    /// <para>
    /// 不摘的话通知区域会留一个**幽灵图标**（悬停一下才消失）。
    /// </para>
    /// <para>
    /// <b>必须吞掉异常</b>：该库对已释放的对象再 Dispose 会抛 <c>ObjectDisposedException</c>，
    /// 而这里已经在关窗口的路上 —— 抛出去会把 App 那条清理串打断，那比多一个图标严重得多。
    /// 这里刻意不记日志：<c>MainWindow</c> 全类没有日志设施，为这一条引入一个 logger 不划算，
    /// 而失败后果只是外观问题。
    /// </para>
    /// </remarks>
    private void DisposeTray()
    {
        try
        {
            Tray.Dispose();
        }
        catch (Exception)
        {
            // 见上面的说明：这一处的失败是外观问题，不值得打断关机流程。
        }
    }

    /// <summary>
    /// 盯着 <c>WM_QUERYENDSESSION</c>（系统注销 / 关机）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 为什么要这一层：注销走的是 <c>WM_QUERYENDSESSION</c>、**不是 <c>WM_CLOSE</c>**，
    /// 而 <see cref="OnAppWindowClosing"/> 只挂在后一条路径上。拿不到会话结束的信号，
    /// 就分不清「用户点了 ✕」和「系统在关机」，万一 WinUI 在关机路上也会关窗口，
    /// 就会变成「这个应用阻止了关机」—— 那比多留一个窗口严重得多，所以这里宁可多守一道。
    /// </para>
    /// <para>
    /// 子类 id 用 4（1 被 <c>WindowRenderActivity</c>、2 被桌面歌词的光标处理占了）。
    /// </para>
    /// </remarks>
    private void WatchSessionEnd()
    {
        _sessionWatchProc = OnSessionWatchMessage;

        NativeMethods.SetWindowSubclass(
            WinRT.Interop.WindowNative.GetWindowHandle(this),
            _sessionWatchProc,
            SessionWatchSubclassId,
            0);
    }

    private void UnwatchSessionEnd()
    {
        if (_sessionWatchProc is not { } proc)
        {
            return;
        }

        try
        {
            NativeMethods.RemoveWindowSubclass(
                WinRT.Interop.WindowNative.GetWindowHandle(this), proc, SessionWatchSubclassId);
        }
        catch (Exception)
        {
            // 窗口正在销毁，移除失败是正常的；Windows 自己会清掉子类引用。
        }

        // 最后才丢引用：原生侧还要拿它去匹配，提前置空会让上面的移除落空。
        _sessionWatchProc = null;
    }

    private nint OnSessionWatchMessage(nint window, uint message, nuint wParam, nint lParam,
        nuint subclassId, nuint referenceData)
    {
        if (message == NativeMethods.WmQueryEndSession)
        {
            _sessionEnding = true;
        }

        return NativeMethods.DefSubclassProc(window, message, wParam, lParam);
    }

    /// <summary>
    /// 首次运行（或记录不可用）时的默认窗口尺寸，单位是**逻辑像素**。
    /// </summary>
    /// <remarks>
    /// 用户指定的默认窗口尺寸，逻辑像素。换到别的 DPI 时窗口按比例缩放，布局与列数不变。
    /// </remarks>
    private const int DefaultWidthDip = 957;

    private const int DefaultHeightDip = 793;

    /// <summary>布局需要的最小宽度，逻辑像素。播放条三栏再压就要裁按钮。</summary>
    private const int MinWidthDip = 957;

    /// <summary>
    /// 最小高度，逻辑像素。沿用 0.6.x 的 560：793 是默认窗口高度，不是布局下限，
    /// 拿它当最小值会让 1080p@150%、2560×1600@200% 这类工作区较小的屏幕出现
    /// 「最小尺寸大于工作区」，最大化时两个约束互斥。
    /// </summary>
    private const int MinHeightDip = 560;

    /// <summary>
    /// 摆窗口：有记录就还原，没有就默认尺寸 + 居中。顺带设最小尺寸。
    /// </summary>
    /// <remarks>
    /// <b>最小尺寸不是可选的润色。</b> 播放条是三栏布局，窗口窄到一定程度后中间那栏会被压得
    /// 比按钮还窄，表现是「播放按钮的图标显示不全」——控件没坏，是被裁了。
    /// 下限见 <see cref="MinWidthDip"/> / <see cref="MinHeightDip"/>，实际取值还会被工作区夹住。
    /// <para>
    /// <b><c>PreferredMinimumWidth/Height</c> 收的是物理像素</b>（Win32 屏幕坐标），
    /// 与逻辑像素差一个 DPI 比例 —— 直接传逻辑值，125% 下最小值会小一圈，
    /// 表现为「窗口还能继续缩」。所以这里按窗口 DPI 换算。
    /// 换显示器导致 DPI 变化时由 <see cref="OnAppWindowChanged"/> 重设。
    /// </para>
    /// </remarks>
    private void ApplyWindowPlacement()
    {
        if (AppWindow.Presenter is not OverlappedPresenter)
        {
            return;
        }

        ApplyMinimumWindowSize();

        // 有记录、且那块屏幕还在，就原样还原。
        if (_placement.Load() is { } saved && IsOnSomeDisplay(saved))
        {
            AppWindow.MoveAndResize(new RectInt32(saved.X, saved.Y, saved.Width, saved.Height));

            return;
        }

        CenterAtDefaultSize();
    }

    private bool _applyingMinimumWindowSize;

    /// <summary>
    /// 按当前窗口 DPI 设最小尺寸。
    /// </summary>
    /// <remarks>
    /// API 收物理像素，所以逻辑尺寸要乘 <c>GetDpiForWindow / 96</c>。
    /// 窗口被拖到另一块 DPI 不同的显示器后必须重算，否则最小值会跟新的缩放对不上。
    /// <para>
    /// <b>结果还要按工作区夹一次。</b> 设计下限在小屏或高缩放下可能超过工作区；不夹取的话，
    /// 最大化要求窗口等于工作区、最小尺寸又要求不小于设计值，两个约束互斥 —— 每次写最小尺寸
    /// 都会引起一次尺寸变化，<see cref="OnAppWindowChanged"/> 同步回调进来再写一次，形成无限递归。
    /// </para>
    /// </remarks>
    private void ApplyMinimumWindowSize()
    {
        if (_applyingMinimumWindowSize || AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        var scale = NativeMethods.GetDpiForWindow(
            Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;

        // 工作区是物理像素，与 PreferredMinimum* 同单位。
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min((int)Math.Round(MinWidthDip * scale), work.Width);
        var height = Math.Min((int)Math.Round(MinHeightDip * scale), work.Height);

        _applyingMinimumWindowSize = true;
        try
        {
            if (presenter.PreferredMinimumWidth != width) presenter.PreferredMinimumWidth = width;
            if (presenter.PreferredMinimumHeight != height) presenter.PreferredMinimumHeight = height;
        }
        finally
        {
            _applyingMinimumWindowSize = false;
        }
    }

    /// <summary>窗口在显示器之间移动或缩放变化后，最小尺寸要按新的 DPI 重设。</summary>
    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPositionChange || args.DidSizeChange)
        {
            ApplyMinimumWindowSize();
        }

        // 最大化 / 还原会改窗口的非客户区，WinUI 已登记的沉浸页拖拽区可能失效，
        // 表现为顶部按住拖不动、要轻微缩放一下才恢复（microsoft-ui-xaml#10391）。
        if (args.DidSizeChange && AppWindow.Presenter is OverlappedPresenter presenter
            && presenter.State != _lastWindowState)
        {
            _lastWindowState = presenter.State;
            QueueDragRegionRefresh();
        }

        // 尺寸 / 位置一变，标题栏的客户区坐标也跟着变，顺手校验一次。
        if (args.DidSizeChange || args.DidPositionChange) ApplyTitleBarDragRegion();
        if (args.DidSizeChange) QueueTitleBarInsetCompensation();
    }

    /// <summary>
    /// 记录里的坐标还在某块屏幕上吗。
    /// </summary>
    /// <remarks>
    /// <b>这一步不能省。</b> 上次把窗口放在副屏上、这次副屏拔了，直接还原会把窗口丢到
    /// 看不见的地方 —— 用户看到的是「应用打不开」。
    /// </remarks>
    private bool IsOnSomeDisplay(WindowPlacement placement)
    {
        var rect = new RectInt32(placement.X, placement.Y, placement.Width, placement.Height);

        // Fallback.None：不在任何屏幕上就返回 null，而不是硬塞给主屏。
        return DisplayArea.GetFromRect(rect, DisplayAreaFallback.None) is not null;
    }

    /// <summary>默认尺寸 + 居中。</summary>
    private void CenterAtDefaultSize()
    {
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;

        // AppWindow 收的是**物理像素**，而默认尺寸是按逻辑像素定的 —— 不换算的话，
        // 125% 缩放下窗口会比预期小一圈。
        var scale = NativeMethods.GetDpiForWindow(
            Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;

        // 也别超出工作区（小屏或缩放很大的机器上会）。
        var width = Math.Min((int)Math.Round(DefaultWidthDip * scale), work.Width);
        var height = Math.Min((int)Math.Round(DefaultHeightDip * scale), work.Height);

        AppWindow.MoveAndResize(new RectInt32(
            work.X + ((work.Width - width) / 2),
            work.Y + ((work.Height - height) / 2),
            width,
            height));
    }

    /// <summary>
    /// 关闭时记下窗口位置。
    /// </summary>
    /// <remarks>
    /// <b>最大化状态下不记。</b> 那时记录的是最大化后的尺寸，下次还原会得到一个
    /// 铺满屏幕、且无法再放大的窗口。保留上一次普通状态的记录才有意义。
    /// </remarks>
    private void SaveWindowPlacement()
    {
        if (IsLyricsFullscreen)
        {
            return;
        }

        if (AppWindow.Presenter is OverlappedPresenter { State: not OverlappedPresenterState.Restored })
        {
            return;
        }

        _placement.Save(new WindowPlacement(
            AppWindow.Position.X,
            AppWindow.Position.Y,
            AppWindow.Size.Width,
            AppWindow.Size.Height));
    }

    /// <summary>
    /// 第一次布局完成后决定去哪一页。
    /// </summary>
    /// <remarks>
    /// <b>会话不在这里恢复</b>：它在解析主窗口之前就恢复了（见 <c>App.OnLaunched</c>），
    /// 因为队列归属哪个账号，决定了主窗口构造时读哪个目录的队列。那次恢复发生时本窗口还没订阅
    /// <c>AccountChanged</c>，所以「已经登录」这一支得在这里自己把外壳立起来 ——
    /// 走的是 <see cref="OnAccountChanged"/> 那一条用的同一个方法。两条路都只拉一次侧栏，
    /// 不会把 <c>userCreate</c> 发两遍。
    /// </remarks>
    private void OnHostLoaded(object sender, RoutedEventArgs e)
    {
        PageHost.Loaded -= OnHostLoaded;

        // 启动时查一次新版本。自己的等待（几秒）与「开关关着就不查」都在 ViewModel 里，
        // 这里只负责在**外壳立起来之后**叫它 —— 早于此弹不出对话框（XamlRoot 还没有）。
        _ = _updates.RunStartupCheckAsync();

        if (_login.IsAuthenticated)
        {
            EnterAuthenticatedShell();
            NavigateToStartupPage();
            return;
        }

        // 没有会话：进匿名外壳，落点按设置走（账号专属页回退发现页），并弹一次登录框。
        // ★ 关掉之后本次运行不再自动弹 —— 未登录也能搜索与浏览，登录只影响播放与账号数据。
        //   这也是「登录框能关掉」的前提：关掉之后有一块能用的界面，而不是一个死胡同。
        // ★ 必须显式进外壳：已登录那条路是靠 EnterAuthenticatedShell 把外壳立起来的，
        //   而匿名**不会触发那个事件**，不叫这一次的话搜索框与账号入口还停在 XAML 的初始态。
        EnterAnonymousShell();
        NavigateToStartupPage();
        ShowLoginDialog();
    }

    /// <summary>
    /// 会话没了（用户登出，或服务端返回 11012 把它清掉）就回登录页。
    /// </summary>
    /// <remarks>
    /// <b>登录成功也会触发这个事件</b>，但那时 <c>IsAuthenticated</c> 为真：不在这里导航
    /// （由登录页自己切页，避免两处同时导航），只负责把侧栏的数据换成新账号的。
    /// <para>
    /// <b>事件可能来自线程池</b>：换取会话的最后一步（<c>BodianLogin.Adopt</c>）是
    /// <c>ConfigureAwait(false)</c> 之后的续体。而下面要改 <c>Nav</c>、搜索框、侧栏列表这些 UI 对象，
    /// 跨线程访问会抛 0x8001010E。不记日志：本类没有日志设施（同 <see cref="DisposeTray"/> 的取舍）。
    /// </para>
    /// </remarks>
    /// <summary>
    /// 切号把播放队列换掉了，说一声。
    /// </summary>
    /// <remarks>
    /// <b>由外壳弹，不由协调器弹</b>：协调器不能注入通知通道 —— 那指向 <c>TrackActionsService</c>，
    /// 而它依赖协调器，会成环。协调器只抛事件，见 <c>PlaybackCoordinator.ScopeSwitched</c>。
    /// <para>
    /// <b>启动时恢复会话也会走到这条路</b>，那一次旧作用域是空的；每次都弹会把正常启动变成骚扰，
    /// 所以只在换出时队列里确实有东西、或有歌在播时才说。
    /// </para>
    /// </remarks>
    private void OnQueueScopeSwitched(object? sender, Playback.QueueScopeSwitchedEventArgs e)
    {
        if (!e.HadSomething) { return; }

        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnQueueScopeSwitched(sender, e));
            return;
        }

        Notifications.Show("播放队列已切换");
    }

    private void OnAccountChanged(object? sender, EventArgs e)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnAccountChanged(sender, e));
            return;
        }

        if (!_login.IsAuthenticated)
        {
            // 登出、以及被服务端判死，都回到「未登录的外壳」—— 同一件「不再有会话」的事，
            // 不该有两条各写一遍的路径。界面照常用，只是登录才有的几项收起来。
            EnterAnonymousShell();

            // 主动登出是用户自己的动作，不必解释；被服务端判死（11012）要说一句 ——
            // 否则用户只看到自己莫名其妙被踢了出来。切到一个失效账号时走的也是这条路。
            if (_login.LastSessionEndWasServerInitiated)
            {
                Notifications.Show("该账号的登录已失效，请重新登录", NoticeSeverity.Error);
            }

            return;
        }

        EnterAuthenticatedShell();
    }

    /// <summary>
    /// 把外壳带进「已登录」的样子：放出来、拉侧栏、丢掉上一个账号留下的页面缓存与数据。
    /// </summary>
    /// <remarks>
    /// <b>两个入口共用一份。</b> 运行中登录 / 切号走 <see cref="OnAccountChanged"/>；
    /// 启动时那一次恢复排在主窗口构造之前（见 <c>App.OnLaunched</c>），事件发出来时本窗口
    /// 还没订阅，于是由 <see cref="OnHostLoaded"/> 直接调这里 —— 两处各写一遍迟早会漏掉其中一步。
    /// </remarks>
    private void EnterAuthenticatedShell()
    {
        _sidebarShortcuts.RefreshVisibility();
        ShowShell();

        // 换号之后「创建的歌单」是另一份：先清空再重拉。
        // 清空不能只指望 LoadAsync —— 它现在失败时不再动列表（见 SidebarViewModel.LoadAsync），
        // 少这一步，重拉失败就会把上一个账号的歌单留给新账号看。
        _sidebar.Reset();
        _ = LoadSidebarAsync();

        // 侧栏那批闲置的根页缓存里存的是上一个账号的页面实例（它们的 ViewModel 也记着「我加载过了」），
        // 不丢的话，换号后点「我喜欢的」会拿回旧实例、跳过加载，看到的还是上一个人的数据。
        _navigation.ReleaseCachedPages();

        // 当前页上的数据也可能是上一个账号的（「我喜欢的」「最近播放」「收藏的歌单/专辑/关注的歌手」）。
        // ★ 页面自己不会收到第二次进场通知 —— 它还在屏幕上，走不到 OnNavigatedTo，
        //   而那条路本来就只加载一次。所以这里主动叫一次；接口只给账号级页面实现，
        //   实体页与设置页不会被牵连。
        if (_navigation.Current is IAccountScopedView scoped)
        {
            _ = scoped.OnAccountSwitchedAsync();
        }
    }

    private void OnSearchGotFocus(object sender, RoutedEventArgs args)
    {
        // 禁用返回按钮、卸载页面或 Esc 收起浮窗都可能迁移焦点；只有键盘主动切入才展开。
        if (_isNavigatingBack
            || FocusManager.GetFocusedElement(ShellRoot.XamlRoot) is not Control { FocusState: FocusState.Keyboard } focused
            || !IsWithin(focused, SearchBox)) return;
        ShowSearchPanel();
    }

    private void OnSearchPointerPressed(object sender, PointerRoutedEventArgs args) => ShowSearchPanel();

    private void ShowSearchPanel()
    {
        if (!string.IsNullOrWhiteSpace(SearchBox.Text) || SearchBarHost.Visibility != Visibility.Visible) return;
        Search.ClearSuggestions();
        SearchBox.IsSuggestionListOpen = false;
        PositionSearchPanel();
        // 不调用 Focus、不创建 light-dismiss 遮罩；输入继续留在搜索框。
        SearchPanel.Visibility = Visibility.Visible;
        _ = Search.EnsureHotWordsAsync();
    }

    private void PositionSearchPanel()
    {
        var anchor = SearchBox.TransformToVisual(ShellRoot).TransformPoint(new Windows.Foundation.Point(0, SearchBox.ActualHeight));
        SearchPanel.Width = SearchBox.ActualWidth;
        SearchPanel.MaxHeight = Math.Max(100, ShellRoot.ActualHeight - anchor.Y - 12);
        SearchPanel.Margin = new Thickness(anchor.X, anchor.Y + 6, 0, 0);
    }

    private static bool IsWithin(DependencyObject? element, DependencyObject ancestor)
    {
        while (element is not null)
        {
            if (ReferenceEquals(element, ancestor)) return true;
            element = VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    private void OnShellPointerPressed(object sender, PointerRoutedEventArgs args)
    {
        var source = args.OriginalSource as DependencyObject;
        if (IsWithin(source, SearchBox) || IsWithin(source, SearchPanel)) return;
        // 只关闭，不吞掉点击；侧栏、主题等控件仍响应这一次点击。
        DismissSearchUi();
    }

    private void OnShellGotFocus(object sender, RoutedEventArgs args)
    {
        var focused = FocusManager.GetFocusedElement(ShellRoot.XamlRoot) as DependencyObject;
        if (!IsWithin(focused, SearchBox) && !IsWithin(focused, SearchPanel)) DismissSearchUi();
    }

    private void OnShellKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != Windows.System.VirtualKey.Escape) return;

        // 歌单浮层压在整个第 1 行上（含播放队列抽屉的左半边），Esc 先收它。
        if (_playlistsPaneOpen)
        {
            HidePlaylistsPane();
            args.Handled = true;
            return;
        }

        // 抽屉盖在最上面，Esc 先收它。
        if (Queue.IsOpen)
        {
            CloseQueue();
            args.Handled = true;
            return;
        }

        if (SearchPanel.Visibility != Visibility.Visible && !SearchBox.IsSuggestionListOpen) return;
        DismissSearchUi();
        SearchBox.Focus(FocusState.Programmatic);
        args.Handled = true;
    }

    /// <summary>抽屉的宽度上限。窄窗口下会被 <c>SizeChanged</c> 压到窗口内。</summary>
    private const double QueuePaneWidth = 380;

    /// <summary>通知条的宽度上限。窄窗口下会随视口宽度收紧。</summary>
    private const double NotificationBarMaxWidth = 520;

    /// <summary>通知条左右两侧与窗口边缘的最小留白。</summary>
    private const double NotificationHorizontalGap = 16;

    /// <summary>
    /// 常规态下通知条距**内容区**底边的空隙。
    /// </summary>
    /// <remarks>
    /// 那底下还有 80 高的播放条（第 2 行），所以通知条实际落在离窗口底 92 处。
    /// 与 XAML 里 <c>NotificationBar</c> 的初始 <c>Margin</c> 是同一个数。
    /// </remarks>
    private const double NotificationBottomGap = 12;

    /// <summary>常规态下两张浮层卡片距**内容区**上沿的空隙。与 XAML 里那两处初始 <c>Margin</c> 同值。</summary>
    private const double OverlayTopGap = 8;

    /// <summary>
    /// 常规态下浮层距**内容区**底边的空隙。
    /// </summary>
    /// <remarks>
    /// 常规态下浮层只跨第 1 行，底下还有 80 高的播放条，碰不到任何东西，留一点边距就够。
    /// </remarks>
    private const double OverlayBottomGap = 12;

    /// <summary>
    /// 沉浸态下浮层距**窗口**底边的距离。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 沉浸页把播放条收进 <c>PlayerHost.Visibility = Collapsed</c>，第 2 行高度归零 ——
    /// 浮层会一路铺到窗口底部，压住歌词页/MV 页自己的进度条与那排传输按钮。
    /// </para>
    /// <para>
    /// <b>取 96 的依据与 <see cref="ImmersiveNotificationInset"/> 同源</b>：歌词页的进度滑块
    /// 上沿在距窗底 91（<c>LyricsPage.xaml</c> 里那段算式），96 落在它上方；MV 页对应位置是 85。
    /// 传输按钮比滑块还低（距窗底 63），所以这一档一并盖住了它。
    /// </para>
    /// </remarks>
    private const double ImmersiveOverlayBottom = 96;

    /// <summary>
    /// 沉浸态下浮层要额外往下让开的高度。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>沉浸页自己的标题栏是一条真正的非客户区拖拽带。</b> <c>LyricsTitleBar</c> / <c>MvTitleBar</c>
    /// 都是 <c>Height="48"</c>、<c>VerticalAlignment="Top"</c>，由 <c>SetTitleBar</c> 交给系统 ——
    /// 那条带子里除了沉浸页左端的几颗按钮，中段是拖拽区，右端是系统的最小化/最大化/关闭。
    /// </para>
    /// <para>
    /// 而沉浸态下外层第 0 行被收起来（<c>AppTitleBar.Visibility = Collapsed</c>）、**行高归零**，
    /// 于是 <c>Grid.Row="1"</c> 的浮层从窗口顶端 8px 处就开始，头部那颗收起按钮正好落进带子里。
    /// </para>
    /// <para>
    /// <b>非客户区是在 <c>WM_NCHITTEST</c> 阶段处理的，先于 XAML 命中测试</b> ——
    /// 所以浮层画得再靠上也没用，那颗按钮收不到点击，表现为「抽屉开出来就关不掉了」。
    /// 只能让浮层让开这条带子。
    /// </para>
    /// <para>
    /// <b>刻意不跟着「沉浸页 chrome 是否可见」变</b>：chrome 藏起来时窗口连边框带标题栏一起被摘掉
    /// （<c>SetLyricsChromeVisible</c> 那条路），理论上不需要让开，但那条路上先前设过的拖拽区
    /// 是否还留着没有把握。多让 48 的代价只是浮层顶上多一段空白，少让的代价是按钮点不动 ——
    /// 两边的代价不对称，取稳的那边。
    /// </para>
    /// </remarks>
    private const double ImmersiveChromeHeight = 48;

    /// <summary>
    /// 沉浸态下通知条距**窗口**底边的距离。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 沉浸页把播放条收进 <c>PlayerHost.Visibility = Collapsed</c>，第 2 行高度归零 ——
    /// 通知条会跟着掉到窗口底部，正好压在歌词页/MV 页自己的传输按钮上。
    /// 所以这一档要按沉浸页自己的底栏量。
    /// </para>
    /// <para>
    /// <b>取 96 的依据</b>：歌词页的进度滑块上沿在距窗底 91（见 <c>LyricsPage.xaml</c> 里那段算式），
    /// MV 页对应位置是 85，96 让两边都落在进度条上方、碰不到按钮。
    /// </para>
    /// <para>
    /// <b>已知代价：会盖住歌词页那条 64 高的频谱。</b> 频谱占距窗底 92~156，
    /// 而进度条上沿 91、频谱下沿 92 —— 中间一像素空档都没有。
    /// 那一页底部就是这么挤，不压按钮就必然压频谱（频谱是装饰，压它比压按钮好些）。
    /// </para>
    /// </remarks>
    private const double ImmersiveNotificationInset = 96;

    /// <summary>开合播放队列抽屉。播放条与歌词页的队列按钮都走这里。</summary>
    public void ToggleQueue()
    {
        if (Queue.IsOpen)
        {
            CloseQueue();
            return;
        }

        Queue.IsOpen = true;
        if (_queuePanel is null)
        {
            _queuePanel = new PlayQueuePanel { ViewModel = Queue };
            _queuePanel.ClearRequested += OnClearQueueRequested;
            _queuePanel.CloseRequested += OnQueueCloseRequested;
            QueuePane.Child = _queuePanel;
        }

        AppMotion.OpenSidePanel(QueueOverlay, QueuePane, AppMotion.SidePanelSlideDistance);
    }

    private void CloseQueue(bool immediate = false)
    {
        if (!Queue.IsOpen && QueueOverlay.Visibility != Visibility.Visible) return;
        Queue.IsOpen = false;
        _ = AppMotion.CloseSidePanelAsync(
            QueueOverlay,
            QueuePane,
            AppMotion.SidePanelSlideDistance,
            immediate,
            ReleaseQueuePanel);
    }

    private void ReleaseQueuePanel()
    {
        if (Queue.IsOpen || _queuePanel is null) return;
        _queuePanel.ClearRequested -= OnClearQueueRequested;
        _queuePanel.CloseRequested -= OnQueueCloseRequested;
        QueuePane.Child = null;
        _queuePanel.ClearValue(PlayQueuePanel.ViewModelProperty);
        _queuePanel = null;
    }

    private void OnQueueDismissTapped(object sender, TappedRoutedEventArgs args)
    {
        CloseQueue();
        args.Handled = true;
    }

    private void OnQueueCloseRequested(object? sender, EventArgs args) => CloseQueue();

    /// <summary>
    /// 清空队列。
    /// </summary>
    /// <remarks>
    /// 确认框放在窗口而不是 ViewModel：那是一个界面决策（要不要弹、按钮怎么摆），
    /// 而 <c>XamlRoot</c> 也拿不到 ViewModel 里去。做法与 <c>RecentPage</c> 清空播放记录一致。
    /// </remarks>
    private async void OnClearQueueRequested(object? sender, EventArgs args)
    {
        var dialog = CreateAppDialog("清空播放列表？");
        dialog.Content = "只会清掉这一份播放队列，正在播的这首会继续放完。";
        dialog.PrimaryButtonText = "清空";
        dialog.CloseButtonText = "取消";
        dialog.DefaultButton = ContentDialogButton.Close;

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        Queue.Clear();
    }

    private void DismissSearchUi()
    {
        SearchPanel.Visibility = Visibility.Collapsed;
        Search.ClearSuggestions();
        SearchBox.IsSuggestionListOpen = false;
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        Search.Keyword = sender.Text;
        if (string.IsNullOrWhiteSpace(sender.Text)) ShowSearchPanel();
        else
        {
            SearchPanel.Visibility = Visibility.Collapsed;
            _ = Search.UpdateSuggestionsAsync(sender.Text);
        }
    }

    private void OnSearchQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) =>
        SubmitSearch(args.ChosenSuggestion as string ?? args.QueryText);

    private void OnSearchHotWordsRetry(object sender, RoutedEventArgs args) => _ = Search.EnsureHotWordsAsync();

    private void OnSearchHotWordClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is SearchHotWord word) SubmitSearch(word.Keyword);
    }

    private void OnSearchHistoryClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is string keyword) SubmitSearch(keyword);
    }

    private void OnBackClick(object sender, RoutedEventArgs args) => GoBack();

    /// <summary>
    /// 一路退出沉浸，回到进入沉浸之前那个常规页。MV 页左上那颗向下箭头用它。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>退一层不够。</b> 沉浸页是从常规页压上来的，而 MV 又是从歌词页压上来的 ——
    /// 只退一层会落回歌词页，那还是沉浸页，且和 MV 页上的「只听歌」做的是同一件事。
    /// 所以退到落点不再是沉浸页为止。
    /// </para>
    /// <para>
    /// 从常规页（播放条那颗 MV 按钮）直接进来的情况自然只退一层：落点本来就不是沉浸页。
    /// </para>
    /// </remarks>
    public void ExitImmersiveToShell()
        => NavigateBack(() => _navigation.GoBackTo(page => page is not LyricsPage and not MvPage));

    public void GoBack() => NavigateBack(_navigation.GoBack);

    private void NavigateBack(Action navigate)
    {
        if (_isChangingLyricsPresenter) return;
        if (!_navigation.CanGoBack) return;

        _isNavigatingBack = true;
        try
        {
            DismissSearchUi();
            _backFocusPending = true;
            navigate();
            DismissSearchUi();
        }
        finally
        {
            _isNavigatingBack = false;
        }
    }

    private void SubmitSearch(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return;
        DismissSearchUi();
        Search.Keyword = keyword.Trim();
        Search.SearchCommand.Execute(null);
        _navigation.Navigate<SearchPage>();
    }

    /// <summary>
    /// 回登录页，<b>并把侧栏与搜索框整个藏起来</b>。
    /// </summary>
    /// <remarks>
    /// 登录宿主显示居中弹窗；侧栏留在旁边会露出上一个账号的歌单名 —— 那既是错的信息，
    /// 也是不该在未登录状态出现的信息。搜索框同理：未登录时搜出来也播不了。
    /// </remarks>
    /// <summary>
    /// 未登录状态下的外壳：侧栏、搜索、账号入口都在，只有登录才有意义的几项收起来。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>未登录是一个稳态，不是「要把界面拆掉」的事件。</b> 服务端只在播放与账号数据上要会话
    /// （见 <c>docs/anonymous-browse.md</c> 的实测表），发现 / 榜单 / 乐库 / 搜索 / 评论 / 歌词
    /// 匿名都能用，所以外壳照常显示。
    /// </para>
    /// <para>
    /// <b>当前页若是「登录才有」的那一类，要挪走。</b> 登出或掉线时人就停在那儿的话，
    /// 它会去请求一个需要会话的接口，然后显示一行「登录后可查看」—— 不如直接回发现页。
    /// </para>
    /// </remarks>
    private void EnterAnonymousShell()
    {
        _navigation.ReleaseCachedPages();
        _sidebarShortcuts.RefreshVisibility();
        ShowShell();

        // 上一个账号的自建歌单名还留在列表里，而这一段现在要收起来 —— 收之前先清掉。
        _sidebar.Reset();

        if (IsAccountOnlyPage(_navigation.Current))
        {
            _navigation.NavigateRoot<DiscoverPage>();
        }

        UpdateSidebarPaneMode();
    }

    /// <summary>这一页是不是「没登录就没意义」的那几页。</summary>
    private static bool IsAccountOnlyPage(Page? page) =>
        page is FavoritesPage or CollectedAlbumsPage or CollectedPlaylistsPage or FollowedArtistsPage or AudioMemoryPage;

    /// <summary>
    /// 打开登录框：<b>浮在当前页面之上</b>，既不是宿主页也不进导航栈。
    /// </summary>
    /// <remarks>
    /// 打开与关闭都不改变用户所在的页面，所以「添加账号」反悔时不会掉进
    /// 「只能退出应用」那种死胡同，也不会留下任何等着被退掉的状态。
    /// </remarks>
    private void ShowLoginDialog()
    {
        HidePlaylistsPane();

        // 挂在外壳的 XamlRoot 上、每次新建一个 —— 见 LoginDialog 里关于
        // 「弹层可能已不在屏幕上而 IsOpen 仍为真」的那段说明。
        _ = LoginDialog.ShowAsync(ShellRoot.XamlRoot, Theme.RequestedTheme, _loginViewModel);
    }

    /// <summary>显示侧栏、标题栏搜索框与账号入口。</summary>
    /// <remarks>
    /// 未登录时也走这里 —— 那时账号入口显示成「登录」，登录才有的侧栏项由
    /// <see cref="UpdateSidebarPaneMode"/> 收起来。
    /// </remarks>
    private void ShowShell()
    {
        Nav.IsPaneVisible = true;
        SearchBarHost.Visibility = Visibility.Visible;
        AccountButton.Visibility = Visibility.Visible;

        // 顺手同步一次侧栏项的显隐：登录后不该等侧栏拉完才看见「我喜欢的」。
        UpdateSidebarPaneMode();
    }

    private async Task LoadSidebarAsync()
    {
        await _sidebar.LoadAsync().ConfigureAwait(true);
        AfterSidebarChanged();
    }

    /// <summary>
    /// 侧栏歌单数据换过之后的收尾：显不显示这一段、高亮还成不成立、高度要不要重算。
    /// </summary>
    /// <remarks>
    /// 列表内容本身不重建：<c>ItemsSource</c> 直接绑 <see cref="SidebarViewModel.Playlists"/>
    /// （<c>ObservableCollection</c>），增删自己会同步。这跟以前「整段重建」的理由不同 ——
    /// 现在没有「项」要建，只有一段的显隐与高度。
    /// </remarks>
    private void AfterSidebarChanged()
    {
        UpdateSidebarPaneMode();
        SyncPlaylistTabStyles();

        // 浮层里复用 PlaylistListView，自己的错误视图单独控制显隐。
        PaneErrorView.Visibility = _sidebar.ActiveError is null ? Visibility.Collapsed : Visibility.Visible;

        // 列表换了，原来那一行可能已经不在里面。
        SyncSelection();

        // 失败行的出现/消失会改变这一段的高度，重算一次。
        SyncPlaylistSectionHeight();
    }

    /// <summary>
    /// 侧栏展开 ↔ 紧凑栏（48px 图标轨）切换时，这一段在「列表」与「一颗图标」之间换形态。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>判据是 <see cref="NavigationView.IsPaneOpen"/>，不是 <c>DisplayMode</c>。</b>
    /// <c>PaneDisplayMode=Left</c> 时 WinUI 的 <c>UpdateAdaptiveLayout</c> 把 <c>DisplayMode</c>
    /// 写死成 <c>Expanded</c>，窗口再窄也不变；真正的收起态是 <c>IsPaneOpen=false</c> +
    /// <c>SplitView</c> 的 ClosedCompact，对应模板里的 <c>ListSizeCompact</c> 视觉状态
    /// （<c>PaneContentGrid.Width = CompactPaneLength = 48</c>）。拿 <c>DisplayModeChanged</c>
    /// 当判据的话，这里一次都不会被触发。
    /// </para>
    /// <para>
    /// 收起时整段藏起来还有一个原因：紧凑态下模板把 <c>FooterContentBorder</c> 压进 48px
    /// 并裁切（上游 issue #10415 未修），留着就是一条被切坏的内容。
    /// </para>
    /// </remarks>
    // 侧栏收起与展开动画倍率（WinUI SplitView 默认两条过渡均为 200ms）。
    private const double SidebarCloseSpeedRatio = 1.8;
    private const double SidebarOpenSpeedRatio = 1.6;

    private void OnNavLoaded(object sender, RoutedEventArgs e)
    {
        Nav.Loaded -= OnNavLoaded;
        TuneSidebarPaneTransitions();
    }

    /// <summary>
    /// 加快 NavigationView 内部 SplitView 的侧栏收起与展开过渡时长。
    /// 模板结构变化导致找不到目标节点时静默回退到系统默认节奏。
    /// </summary>
    private void TuneSidebarPaneTransitions()
    {
        var splitView = FindDescendant<SplitView>(Nav, "RootSplitView");
        if (splitView is null)
        {
            return;
        }

        if (VisualTreeHelper.GetChildrenCount(splitView) == 0)
        {
            splitView.ApplyTemplate();
        }

        if (VisualTreeHelper.GetChildrenCount(splitView) == 0
            || VisualTreeHelper.GetChild(splitView, 0) is not FrameworkElement root)
        {
            return;
        }

        foreach (var group in VisualStateManager.GetVisualStateGroups(root))
        {
            if (group.Name != "DisplayModeStates")
            {
                continue;
            }

            foreach (var transition in group.Transitions)
            {
                if (transition.Storyboard is null)
                {
                    continue;
                }

                if (transition.From == "OpenInlineLeft" && transition.To == "ClosedCompactLeft")
                {
                    transition.Storyboard.SpeedRatio = SidebarCloseSpeedRatio;
                }
                else if (transition.From == "ClosedCompactLeft" && transition.To == "OpenInlineLeft")
                {
                    transition.Storyboard.SpeedRatio = SidebarOpenSpeedRatio;
                }
            }

            return;
        }
    }

    private static T? FindDescendant<T>(DependencyObject root, string? name = null) where T : FrameworkElement
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && (name is null || match.Name == name))
            {
                return match;
            }

            var nested = FindDescendant<T>(child, name);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private void UpdateSidebarPaneMode()
    {
        var compact = !Nav.IsPaneOpen;

        // 判据是「有没有登录」，不是「有没有歌单」。
        // 这一段现在带着「新建歌单」入口，零歌单时恰恰最需要它，
        // 失败重试入口仍由 ErrorText 单独驱动，与这里正交。
        var signedIn = _login.IsAuthenticated;

        PlaylistSection.Visibility = signedIn && !compact ? Visibility.Visible : Visibility.Collapsed;
        CompactPlaylistsItem.Visibility = signedIn && compact ? Visibility.Visible : Visibility.Collapsed;

        // 顶部快捷区仅切换展开/收起面板可见性，不重建快捷项视觉树。
        ShortcutBar.IsCompact = compact;

        // 中部仅保留高频两项：「我喜欢的」需登录，「最近播放」始终可见。
        FavoritesItem.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;

        // 标题栏左侧那块 Logo 占位要和栏宽对齐，否则收起后搜索框与返回键还停在 200px 处，
        // 中间空出一段被压住的侧栏。宽度直接问 Nav 要，不另抄一份常量，
        // OpenPaneLength / CompactPaneLength 就是布局真正用的两个值。
        LogoHost.Width = compact ? Nav.CompactPaneLength : Nav.OpenPaneLength;

        // 收起时只留图标。内边距同时收到 12：48 宽的轨道刚好 12 + 24(图标) + 12 居中，
        // 留 24 的话图标会被顶到轨道右缘，与下面那排图标对不齐。
        LogoLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        LogoHost.Padding = compact ? new Thickness(12, 0, 12, 0) : new Thickness(24, 0, 0, 0);
        UpdateSidebarResizerVisual();

        // 拖拽区按子元素边界算，而 AutoRefreshDragRegions 是关掉的，宽度变了要重算一次。
        // 以低优先级排到队列尾，避免与侧栏收起/展开首帧抢占 UI 线程。
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_closed && !_immersiveVisible && !IsMinimized) AppTitleBar.RecomputeDragRegions();
        });

        // 展开态自己有那一段，浮层就没用了；收起时反过来，浮层不该留着。
        if (!compact)
        {
            HidePlaylistsPane(immediate: true);
        }

        // 展开之后页脚才量得到高度。
        SyncPlaylistSectionHeight();
    }

    private void OnSidebarResizeStarted(object? sender, EventArgs e)
    {
        if (!Nav.IsPaneOpen)
        {
            return;
        }

        _sidebarResizing = true;
        _sidebarResizeStartWidth = Nav.OpenPaneLength;
        _pendingSidebarResizeWidth = null;
    }

    private void OnSidebarResizeDelta(object? sender, double deltaX)
    {
        if (!_sidebarResizing || !Nav.IsPaneOpen)
        {
            return;
        }

        var next = ClampSidebarWidthForViewport(_sidebarResizeStartWidth + deltaX);
        _preferredSidebarWidth = next;
        _pendingSidebarResizeWidth = next;

        if (!_sidebarResizeFrameHooked)
        {
            _sidebarResizeFrameHooked = true;
            CompositionTarget.Rendering += OnSidebarResizeRendering;
        }
    }

    private void OnSidebarResizeRendering(object? sender, object e)
    {
        DetachSidebarResizeFrame();

        if (!_sidebarResizing || !Nav.IsPaneOpen || _pendingSidebarResizeWidth is not { } next)
        {
            return;
        }

        _pendingSidebarResizeWidth = null;
        var atBoundary = Math.Abs(next - SidebarSettings.MinWidth) < 0.5
            || Math.Abs(next - ClampSidebarWidthForViewport(SidebarSettings.MaxWidth)) < 0.5;
        if (!atBoundary && Math.Abs(next - Nav.OpenPaneLength) < SidebarResizeDragStep)
        {
            return;
        }

        ApplySidebarWidth(next, persist: false, recomputeDragRegions: false);
    }

    private void DetachSidebarResizeFrame()
    {
        if (!_sidebarResizeFrameHooked)
        {
            return;
        }

        _sidebarResizeFrameHooked = false;
        CompositionTarget.Rendering -= OnSidebarResizeRendering;
    }

    private void OnSidebarResizeCompleted(object? sender, EventArgs e)
    {
        DetachSidebarResizeFrame();
        _pendingSidebarResizeWidth = null;

        if (!_sidebarResizing)
        {
            return;
        }

        _sidebarResizing = false;
        _preferredSidebarWidth = SidebarSettings.NormalizeWidth(_preferredSidebarWidth);
        ApplySidebarWidth(_preferredSidebarWidth, persist: true, recomputeDragRegions: true);
    }

    private void OnSidebarResizeResetRequested(object? sender, EventArgs e)
    {
        DetachSidebarResizeFrame();
        _pendingSidebarResizeWidth = null;

        if (!Nav.IsPaneOpen)
        {
            return;
        }

        _sidebarResizing = false;
        _preferredSidebarWidth = SidebarSettings.DefaultWidth;
        ApplySidebarWidth(_preferredSidebarWidth, persist: true, recomputeDragRegions: true);
    }

    /// <summary>
    /// 按全局上下限与当前窗口可用宽度夹紧侧栏宽度，确保右侧主内容区不被压扁。
    /// </summary>
    private double ClampSidebarWidthForViewport(double rawWidth)
    {
        var maxByViewport = SidebarSettings.MaxWidth;
        if (ShellRoot.ActualWidth > 0)
        {
            maxByViewport = Math.Clamp(
                ShellRoot.ActualWidth - MinContentWidthForSidebarResize,
                SidebarSettings.MinWidth,
                SidebarSettings.MaxWidth);
        }

        return Math.Round(Math.Clamp(rawWidth, SidebarSettings.MinWidth, maxByViewport));
    }

    /// <summary>
    /// 同步侧栏展开宽度到 NavigationView、标题栏 Logo 占位、高亮裁切层与拖拽手柄。
    /// </summary>
    private void ApplySidebarWidth(double targetWidth, bool persist, bool recomputeDragRegions)
    {
        var effectiveWidth = ClampSidebarWidthForViewport(targetWidth);

        if (Math.Abs(Nav.OpenPaneLength - effectiveWidth) >= 0.5)
        {
            Nav.OpenPaneLength = effectiveWidth;
        }

        if (Math.Abs(SidebarIndicatorLayer.Width - effectiveWidth) >= 0.5)
        {
            SidebarIndicatorLayer.Width = effectiveWidth;
        }

        if (Nav.IsPaneOpen && Math.Abs(LogoHost.Width - effectiveWidth) >= 0.5)
        {
            LogoHost.Width = effectiveWidth;
        }

        UpdateSidebarResizerVisual();

        if (persist)
        {
            _sidebarShortcuts.SaveSidebarWidth(_preferredSidebarWidth);
        }

        if (recomputeDragRegions)
        {
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (!_closed && !_immersiveVisible && !IsMinimized)
                {
                    AppTitleBar.RecomputeDragRegions();
                }
            });
        }
    }

    private void UpdateSidebarResizerVisual()
    {
        var visible = Nav.Visibility == Visibility.Visible && Nav.IsPaneOpen;
        SidebarResizer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SidebarResizer.Margin = new Thickness(
            Math.Max(0, Nav.OpenPaneLength - SidebarResizeHandle.HitWidth / 2),
            0,
            0,
            0);
    }

    /// <summary>收起态：轨道上那颗图标点一下开、再点一下关。</summary>
    private void TogglePlaylistsPane()
    {
        if (_playlistsPaneOpen)
        {
            HidePlaylistsPane();
            return;
        }

        _playlistsPaneOpen = true;
        AppMotion.OpenSidePanel(PlaylistsOverlay, PlaylistsPane, -AppMotion.SidePanelSlideDistance);
    }

    private void HidePlaylistsPane(bool immediate = false)
    {
        if (!_playlistsPaneOpen && PlaylistsOverlay.Visibility != Visibility.Visible) return;
        _playlistsPaneOpen = false;
        _ = AppMotion.CloseSidePanelAsync(
            PlaylistsOverlay,
            PlaylistsPane,
            -AppMotion.SidePanelSlideDistance,
            immediate);
    }

    /// <summary>点面板以外的地方收起。与播放队列抽屉同一种收法。</summary>
    private void OnPlaylistsDismissTapped(object sender, TappedRoutedEventArgs e) => HidePlaylistsPane();

    /// <summary>浮层右上角的收起按钮。</summary>
    private void OnPlaylistsCloseClick(object sender, RoutedEventArgs e) => HidePlaylistsPane();

    /// <summary>展开态标题行与浮层标题行里那颗「新建歌单」，两处共用同一个动作。</summary>
    private async void OnCreatePlaylistClick(object sender, RoutedEventArgs e)
        => await ShowCreatePlaylistDialogAsync();

    /// <summary>展开态标题行与浮层标题行里那颗「导入波点歌单」，两处共用同一个动作。</summary>
    private async void OnImportPlaylistClick(object sender, RoutedEventArgs e)
        => await ShowImportPlaylistDialogAsync();

    /// <summary>刷新当前激活的底部歌单页签（自建或收藏）。</summary>
    private void OnRefreshPlaylistsClick(object sender, RoutedEventArgs e) => _ = RefreshActiveSidebarPlaylistsAsync();

    private void OnCreatedTabClick(object sender, RoutedEventArgs e) => _ = SwitchSidebarPlaylistTabAsync(SidebarPlaylistTab.Created);

    private void OnCollectedTabClick(object sender, RoutedEventArgs e) => _ = SwitchSidebarPlaylistTabAsync(SidebarPlaylistTab.Collected);

    private async Task SwitchSidebarPlaylistTabAsync(SidebarPlaylistTab tab)
    {
        await _sidebar.SwitchTabAsync(tab).ConfigureAwait(true);
        AfterSidebarChanged();
    }

    private async Task RefreshActiveSidebarPlaylistsAsync()
    {
        await _sidebar.RefreshActiveAsync().ConfigureAwait(true);
        AfterSidebarChanged();
    }

    private void SyncPlaylistTabStyles()
    {
        var active = (Style)ShellRoot.Resources["SidebarTabActiveButtonStyle"];
        var inactive = (Style)ShellRoot.Resources["SidebarTabInactiveButtonStyle"];

        CreatedTabButton.Style = _sidebar.IsCreatedTab ? active : inactive;
        CollectedTabButton.Style = _sidebar.IsCollectedTab ? active : inactive;
        PaneCreatedTabButton.Style = _sidebar.IsCreatedTab ? active : inactive;
        PaneCollectedTabButton.Style = _sidebar.IsCollectedTab ? active : inactive;
    }

    private int ResolveSidebarPlaylistSource(Playlist playlist) =>
        _sidebar.IsCreatedTab
            ? SidebarPlaylistSource
            : (playlist.SourceType > 0 ? playlist.SourceType : CollectedPlaylistSource);

    private void OnShortcutInvoked(object? sender, SidebarShortcutItem item)
    {
        if (item.IsFeature && item.FeatureKey is { Length: > 0 } key)
        {
            NavigateToTag(key);
            return;
        }

        if (item.IsArtist && item.ArtistId is { } artistId)
        {
            _navigation.NavigateRoot(_artistFactory(new Artist
            {
                Id = artistId,
                Name = item.DisplayName,
                CoverImage = item.AvatarUri,
            }));
        }
    }

    private async void OnCustomizeSidebarRequested(object? sender, EventArgs e)
    {
        if (_sidebarCustomizeOpen)
        {
            return;
        }

        _sidebarCustomizeOpen = true;
        HidePlaylistsPane();

        try
        {
            var dialog = AppDialogs.Create("自定义侧栏", ShellRoot.XamlRoot, Theme.RequestedTheme,
                maxWidth: PanelLayout.SidebarMaxWidth + 52);
            dialog.Resources["ContentDialogMaxHeight"] = PanelLayout.SidebarMaxHeight + 80;

            var content = new SidebarCustomizeDialogContent(_sidebarShortcuts);
            content.DoneRequested += (_, _) => dialog.Hide();
            content.UpdateAdaptiveBounds(AppDialogs.GetViewportSize(ShellRoot.XamlRoot));
            using var viewportSubscription = AppDialogs.SubscribeViewportResize(
                ShellRoot.XamlRoot,
                content.UpdateAdaptiveBounds,
                dialog);
            string? pendingFeatureKey = null;
            Artist? pendingArtist = null;

            content.FeatureNavigateRequested += (_, key) =>
            {
                pendingFeatureKey = key;
                dialog.Hide();
            };
            content.ArtistNavigateRequested += (_, artist) =>
            {
                pendingArtist = artist;
                dialog.Hide();
            };

            dialog.Content = content;
            try
            {
                await dialog.ShowAsync();
            }
            finally
            {
                content.DisposePending();
            }

            if (!string.IsNullOrEmpty(pendingFeatureKey))
            {
                NavigateToTag(pendingFeatureKey);
            }
            else if (pendingArtist is not null)
            {
                _navigation.NavigateRoot(_artistFactory(pendingArtist));
            }
        }
        finally
        {
            _sidebarCustomizeOpen = false;
        }
    }

    private void OnAccountFollowedArtistsClick(object sender, RoutedEventArgs e)
    {
        AccountButton.Flyout?.Hide();
        _navigation.Navigate<FollowedArtistsPage>();
    }

    private void OnAccountAudioMemoryClick(object sender, RoutedEventArgs e)
    {
        AccountButton.Flyout?.Hide();
        _navigation.Navigate<AudioMemoryPage>();
    }

    private void OnAccountCollectedAlbumsClick(object sender, RoutedEventArgs e)
    {
        AccountButton.Flyout?.Hide();
        _navigation.Navigate<CollectedAlbumsPage>();
    }

    /// <summary>
    /// 详情页删掉了一个自建歌单：把侧栏那一行摘掉，并离开那一页。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>摘掉是本地动作，不重拉列表</b> —— 删除的写请求已经成功，为此再拉一次是白跑。
    /// </para>
    /// <para>
    /// <b>为什么是换根而不是返回</b>：自建歌单详情是从侧栏 <c>NavigateRoot</c> 进来的根页，
    /// 栈里没有上一页，<c>GoBack</c> 无处可去。落点与启动时一致（「我喜欢的」）。
    /// </para>
    /// </remarks>
    void IPlaylistLibrarySink.OnPlaylistRemoved(long playlistId)
    {
        _sidebar.RemovePlaylist(playlistId);
        AfterSidebarChanged();

        if (_navigation.Current is PlaylistDetailPage page && page.ViewModel.Playlist.Id == playlistId)
        {
            _navigation.NavigateRoot<FavoritesPage>();
        }
    }

    /// <summary>编辑过的歌单：侧栏那一行的名字与封面就地换掉，**不导航**（歌单还在，用户也还停在详情页）。</summary>
    void IPlaylistLibrarySink.OnPlaylistUpdated(long playlistId, string name, Uri? cover)
    {
        _sidebar.UpdatePlaylist(playlistId, name, cover);
        AfterSidebarChanged();
    }

    /// <summary>桌面端 WinRT 互操作（选文件等）要拿宿主窗口来初始化。</summary>
    nint IWindowHandleProvider.WindowHandle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    /// <summary>小窗的「回到主界面」走这里，与托盘入口共用同一套显示逻辑。</summary>
    void IWindowHandleProvider.ShowMainWindow() => ShowMainWindow();

    /// <summary>
    /// 新建歌单的输入框：名字 + 一行「设置为隐私歌单」。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>校验靠 <c>IsPrimaryButtonEnabled</c>，不用 <c>PrimaryButtonClick</c> + deferral。</b>
    /// 名字为空时主按钮就是灰的，回车与点击都无效 —— 不用把已经弹出来的对话框再拦住。
    /// </para>
    /// <para>
    /// <b>默认按钮是「创建」</b>，与清空队列、取消收藏那类破坏性操作「默认落在取消」相反：
    /// 用户是按了 + 才进来的，这是个建设性动作。
    /// </para>
    /// <para>
    /// <b>不设长度上限</b>：实测服务端对 50 字的名字照建（文档 2.4），客户端加上限只会挡住合法输入。
    /// 反过来空白必须自己挡 —— 实测服务端对空名字也照建。
    /// </para>
    /// <para>
    /// <b>建完不收浮层</b>：浮层里那份列表绑的就是 <c>_sidebar.Playlists</c>，
    /// 新行当场出现在最上面，这就是成功反馈；收起态（48 DIP 图标轨）没有别的地方能显示它。
    /// </para>
    /// </remarks>
    private async Task ShowCreatePlaylistDialogAsync()
    {
        var nameBox = new TextBox
        {
            PlaceholderText = "给你的歌单起个名字吧...",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var privateSwitch = new ToggleSwitch
        {
            IsOn = false,
            MinWidth = 0,
            OffContent = "",
            OnContent = "",
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        var privateRow = new Grid { ColumnSpacing = 12 };
        privateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        privateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        privateRow.Children.Add(new TextBlock
        {
            Text = "设置为隐私歌单",
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(privateSwitch, 1);
        privateRow.Children.Add(privateSwitch);

        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(nameBox);
        content.Children.Add(privateRow);

        var dialog = CreateAppDialog("新建歌单");
        dialog.Content = content;
        dialog.PrimaryButtonText = "创建";
        dialog.CloseButtonText = "取消";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.IsPrimaryButtonEnabled = false;

        nameBox.TextChanged += (_, _) =>
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);

        // 打开就聚焦输入框，直接敲名字 + 回车即提交（单行 TextBox 不吞 Enter）。
        dialog.Opened += (_, _) => nameBox.Focus(FocusState.Programmatic);

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var name = nameBox.Text.Trim();

        if (await _sidebar.CreateAsync(name, privateSwitch.IsOn))
        {
            AfterSidebarChanged();
            Notifications.Show($"已创建「{name}」", NoticeSeverity.Success);
            return;
        }

        var failed = CreateAppDialog("没能新建歌单");
        failed.Content = _sidebar.CreateErrorText ?? "请稍后再试。";
        failed.CloseButtonText = "知道了";

        await failed.ShowAsync();
    }

    /// <summary>
    /// 导入歌单对话框：支持波点、酷我与 QQ音乐歌单链接三级校验、预览与导入进度反馈。
    /// </summary>
    private async Task ShowImportPlaylistDialogAsync()
    {
        var content = new ImportPlaylistDialogContent(_playlistImport);
        var dialog = AppDialogs.Create("导入歌单", ShellRoot.XamlRoot, Theme.RequestedTheme, maxWidth: 440);
        dialog.Content = content;
        dialog.PrimaryButtonText = "导入";
        dialog.CloseButtonText = "取消";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.IsPrimaryButtonEnabled = false;

        content.StateChanged += (_, _) => dialog.IsPrimaryButtonEnabled = content.CanImport;
        dialog.Opened += (_, _) => content.FocusLinkBox();

        CancellationTokenSource? importCts = null;
        PlaylistImportResult? importOutcome = null;
        Uri? importedCover = null;
        var canceledBeforeCreate = false;

        dialog.Closing += (_, closingArgs) =>
        {
            if (content.IsImporting && importCts is not null && !importCts.IsCancellationRequested)
            {
                // 导入执行中点击取消：先通知后台任务中断，待 PrimaryButtonClick 收尾后再关闭对话框。
                closingArgs.Cancel = true;
                importCts.Cancel();
            }
        };

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var preview = content.Preview;
            var targetName = preview?.UsesServerImport == true
                ? preview.Name
                : content.TargetPlaylistName;
            if (preview is null || (!preview.UsesServerImport && string.IsNullOrWhiteSpace(targetName)))
            {
                args.Cancel = true;
                return;
            }

            var deferral = args.GetDeferral();
            importCts = new CancellationTokenSource();
            var isPrivate = content.IsPrivate;
            content.BeginImportUi();

            var progress = new Progress<PlaylistImportProgress>(p =>
                DispatcherQueue.TryEnqueue(() => content.ReportImportProgress(p)));

            try
            {
                importedCover = preview.CoverImage;
                importOutcome = await _playlistImport
                    .ImportAsync(preview, targetName, isPrivate, progress, importCts.Token)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                canceledBeforeCreate = true;
            }
            catch (BodianNotSignedInException)
            {
                args.Cancel = true;
                content.EndImportUiWithError("登录后才可以导入歌单。");
            }
            catch (InvalidOperationException ex)
            {
                args.Cancel = true;
                content.EndImportUiWithError(string.IsNullOrWhiteSpace(ex.Message) ? "登录状态已改变，请重新登录后再试。" : ex.Message);
            }
            catch (Exception)
            {
                args.Cancel = true;
                content.EndImportUiWithError("导入歌单失败，请稍后再试。");
            }
            finally
            {
                importCts.Dispose();
                importCts = null;
                deferral.Complete();
            }
        };

        await dialog.ShowAsync();

        if (importOutcome is not null)
        {
            if (importOutcome.QueuedInBackground)
            {
                Notifications.Show("导入任务已提交到波点服务端，请稍后刷新「创建的歌单」查看", NoticeSeverity.Informational);
                return;
            }

            if (importOutcome.NewPlaylistId > 0)
            {
                _sidebar.InsertPlaylist(importOutcome.ToCreatedPlaylist(importedCover));
                AfterSidebarChanged();
            }

            if (importOutcome.Canceled)
            {
                Notifications.Show(
                    $"已取消导入，「{importOutcome.PlaylistName}」已写入 {importOutcome.AddedTracks} / {importOutcome.TotalTracks} 首",
                    NoticeSeverity.Informational);
            }
            else if (importOutcome.TotalTracks == 0)
            {
                Notifications.Show($"已导入空歌单「{importOutcome.PlaylistName}」", NoticeSeverity.Success);
            }
            else if (importOutcome.FailedTracks > 0)
            {
                Notifications.Show(
                    $"已导入「{importOutcome.PlaylistName}」（成功 {importOutcome.AddedTracks} 首，失败 {importOutcome.FailedTracks} 首）",
                    NoticeSeverity.Informational);
            }
            else
            {
                Notifications.Show(
                    $"已导入「{importOutcome.PlaylistName}」（共 {importOutcome.AddedTracks} 首）",
                    NoticeSeverity.Success);
            }

            return;
        }

        if (canceledBeforeCreate)
        {
            Notifications.Show("已取消导入歌单", NoticeSeverity.Informational);
        }
    }

    /// <summary>
    /// 通知条的关闭按钮：收起当前这条，队列里排着的紧接着上。
    /// </summary>
    /// <remarks>
    /// 关掉按钮是自绘的，显隐由 <see cref="OnNotificationChanged"/> 播动画——
    /// 这里只负责通知，不碰界面。
    /// </remarks>
    private void OnNotificationCloseClick(object sender, RoutedEventArgs e) => Notifications.Dismiss();

    /// <summary>通知条浮现的位移：贴着底边轻抬一下即可，不做成大幅滑入。</summary>
    private const float NotificationFloatDistance = 6;

    /// <summary>
    /// 通知条浮现 / 收起的时长。
    /// </summary>
    /// <remarks>
    /// 比 <see cref="AppMotion.Quick"/> 慢一档：150 ms 配位移显得急，220 ms 才像“浮”出来。
    /// </remarks>
    private static readonly TimeSpan NotificationFloatDuration = TimeSpan.FromMilliseconds(220);

    /// <summary>
    /// 通知条的出现 / 消失动画。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>不能只绑 <c>Visibility</c></b>：那样收起是瞬间消失；淡出期间还得保持可见，
    /// 所以显隐由这里接管，元素在 XAML 里初始是 Collapsed。
    /// </para>
    /// <para>
    /// <b>收起推迟一拍</b>：排队里的下一条和当前条的清除发生在同一次调用里，
    /// 不并掉就变成「淡出 → 淡入」闪一下；推迟之后看到的才是最终状态。
    /// </para>
    /// <para>
    /// 已经在显示时再收到新通知只换文案，不重播入场动画。
    /// </para>
    /// </remarks>
    private void OnNotificationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(NotificationViewModel.Current))
        {
            return;
        }

        var version = ++_notificationVersion;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (version != _notificationVersion)
            {
                return;
            }

            if (Notifications.Current is not null)
            {
                _ = ShowNotificationBarAsync();
            }
            else
            {
                _ = HideNotificationBarAsync();
            }
        });
    }

    /// <summary>通知条基准缩放对应的窗口宽度与高度。</summary>
    private const double NotificationBaseViewportWidth = 1280;
    private const double NotificationBaseViewportHeight = 800;

    /// <summary>通知条随窗口放大的缩放上限。</summary>
    private const double NotificationMaxScale = 1.45;

    private double ComputeNotificationScale()
    {
        if (ShellRoot.ActualWidth <= 0 || ShellRoot.ActualHeight <= 0)
        {
            return 1.0;
        }

        var widthScale = ShellRoot.ActualWidth / NotificationBaseViewportWidth;
        var heightScale = ShellRoot.ActualHeight / NotificationBaseViewportHeight;
        return Math.Clamp(Math.Min(widthScale, heightScale), 1.0, NotificationMaxScale);
    }

    private void UpdateNotificationBarLayout()
    {
        if (ShellRoot.ActualWidth <= 0)
        {
            return;
        }

        var scale = ComputeNotificationScale();
        var horizontalGap = Math.Round(NotificationHorizontalGap * scale);
        var bottomGap = _immersiveVisible
            ? ImmersiveNotificationInset
            : Math.Round(NotificationBottomGap * scale);

        NotificationBar.Margin = new Thickness(horizontalGap, 0, horizontalGap, bottomGap);
        NotificationBar.Padding = new Thickness(
            Math.Round(12 * scale),
            Math.Round(6 * scale),
            Math.Round(6 * scale),
            Math.Round(6 * scale));
        NotificationBar.CornerRadius = new CornerRadius(Math.Round(8 * scale));
        NotificationBar.MaxWidth = Math.Max(0, Math.Min(Math.Round(NotificationBarMaxWidth * scale), ShellRoot.ActualWidth - horizontalGap * 2));

        NotificationContentGrid.ColumnSpacing = Math.Round(8 * scale);

        var dotSize = Math.Round(8 * scale);
        NotificationInfoDot.Width = dotSize;
        NotificationInfoDot.Height = dotSize;
        NotificationSuccessDot.Width = dotSize;
        NotificationSuccessDot.Height = dotSize;
        NotificationErrorDot.Width = dotSize;
        NotificationErrorDot.Height = dotSize;

        NotificationMessageText.FontSize = Math.Round(14 * scale, 1);

        var closeSize = Math.Round(22 * scale);
        NotificationCloseButton.Width = closeSize;
        NotificationCloseButton.Height = closeSize;
        NotificationCloseIcon.Size = Math.Round(10 * scale);
    }

    private async Task ShowNotificationBarAsync()
    {
        if (_notificationShown)
        {
            return;
        }

        _notificationShown = true;
        UpdateNotificationBarLayout();

        // 先可见、再由 EnterAsync 把初始透明度和位移设好 —— 两件事在同一帧之前完成，
        // 不会先露出来再跳。
        NotificationBar.Visibility = Visibility.Visible;
        await AppMotion.EnterAsync(NotificationBar, 0, NotificationFloatDistance, NotificationFloatDuration);
    }

    private async Task HideNotificationBarAsync()
    {
        if (!_notificationShown)
        {
            return;
        }

        _notificationShown = false;

        if (!await AppMotion.ExitAsync(NotificationBar, 0, NotificationFloatDistance, NotificationFloatDuration))
        {
            // 被新通知打断：入场动画已经由 ShowNotificationBarAsync 接手。
            _notificationShown = true;
            return;
        }

        // 动画结束前又来了新通知时，这里不收起，交给下一次 ShowNotificationBarAsync。
        if (Notifications.Current is null)
        {
            NotificationBar.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// 造一个跟随应用主题、并且收紧了内边距的对话框。
    /// </summary>
    /// <remarks>
    /// 主题与内边距的规矩收在 <see cref="AppDialogs"/> 里，与详情页的编辑对话框共用一份 ——
    /// 那边拿不到这个私有方法，各写一份必然会漂移。
    /// </remarks>
    private ContentDialog CreateAppDialog(string title)
        => AppDialogs.Create(title, ShellRoot.XamlRoot, Theme.RequestedTheme);

    /// <summary>浮层里点了某个歌单：换根进详情，顺手把浮层收掉。</summary>
    private void OnPanePlaylistInvoked(object? sender, Playlist playlist)
    {
        HidePlaylistsPane();
        _navigation.NavigateRoot(_playlistDetailFactory(playlist, ResolveSidebarPlaylistSource(playlist)));
    }

    /// <summary>
    /// 给「创建的歌单」这一段一个高度：从固定项之下一直铺到面板底部。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 页脚那一行是 Auto，内容多高就多高，NavigationView 不替我们算上限 —— 不给高度时
    /// 这一段会把菜单区顶掉、自己溢出面板底部被裁掉。所以这里自己算。
    /// </para>
    /// <para>
    /// <b>两条判据缺一不可，它们共同保证「设高度 → 再布局 → 再算」必然收敛。</b>
    /// </para>
    /// <para>
    /// 一是<b>输入必须与本段高度无关</b>：只量「最后一个固定项的底边」与面板高度，
    /// 两者都在页脚上方，本段怎么变都不影响它们。
    /// ★ 别改成量菜单区的 <c>MenuItemsHost</c>：它在滚动区里会被拉伸到视口高，
    /// 而视口 = 星号行 = 面板高减页脚高 —— 于是本段一变、量到的值就跟着变，永远算不完，
    /// 表现是整个窗口卡死（实测踩过）。
    /// </para>
    /// <para>
    /// 二是<b>输入没变就不重算</b>：本方法挂在 <c>LayoutUpdated</c> 上，每次布局都会来。
    /// 缓存上一次的两个输入，只有它们真的变了才写 <c>Height</c>，否则「设高度触发的额外布局」
    /// 会把同一件事再做一遍。
    /// </para>
    /// <para>
    /// 窗口压到最小（957×793）时剩余空间不够，这时保到 <see cref="MinPlaylistSectionHeight"/>，
    /// 代价是菜单区自己出现滚动条 —— 那种高度下没有既让固定项不滚、又看得见歌单的排法。
    /// </para>
    /// </remarks>
    private void SyncPlaylistSectionHeight()
    {
        if (PlaylistSection.Visibility != Visibility.Visible)
        {
            return;
        }

        var navHeight = Nav.ActualHeight;
        var anchorBottom = MeasureMenuAnchorBottom();

        // 还没布局完：下一轮 LayoutUpdated 再来。
        if (navHeight <= 0 || double.IsNaN(anchorBottom))
        {
            return;
        }

        if (Math.Abs(navHeight - _lastNavHeight) < 0.5 && Math.Abs(anchorBottom - _lastAnchorBottom) < 0.5)
        {
            return;
        }

        _lastNavHeight = navHeight;
        _lastAnchorBottom = anchorBottom;

        PlaylistSection.Height = Math.Max(
            MinPlaylistSectionHeight,
            navHeight - anchorBottom - PaneFooterBottomMargin - PlaylistSectionSlack);
    }

    /// <summary>
    /// 菜单区最后一个可见项的底边（相对 <see cref="Nav"/>）。
    /// </summary>
    /// <returns>还没布局完时返回 <see cref="double.NaN"/>。</returns>
    /// <remarks>
    /// 取「最后一个可见项」而不是累加全部项，是让它自己跟着菜单内容走：以后往 <c>MenuItems</c>
    /// 里增删项都不用改这里。收起态那颗紧凑栏图标是 <c>Collapsed</c>，自然被跳过；
    /// 短的窗口里用户把菜单区滚下去时，项的位置会整体偏移 —— 那种高度下高度本来就被压到下限，
    /// 偏移只影响下限之上的那几个像素，可以接受。
    /// </remarks>
    private double MeasureMenuAnchorBottom()
    {
        FrameworkElement? anchor = null;

        foreach (var item in Nav.MenuItems)
        {
            // 有容器就量容器（外边距算在容器上），没有就退回量项本身。
            var element = Nav.ContainerFromMenuItem(item) as FrameworkElement ?? item as FrameworkElement;

            if (element is { Visibility: Visibility.Visible, ActualHeight: > 0 })
            {
                anchor = element;
            }
        }

        return anchor is null
            ? double.NaN
            : anchor.TransformToVisual(Nav).TransformPoint(default).Y + anchor.ActualHeight;
    }

    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        // 标题与分隔符没有 Tag，点击时不该做任何事。
        if (args.InvokedItemContainer is not NavigationViewItem { Tag: string tag })
        {
            return;
        }

        NavigateToTag(tag);
    }

    /// <summary>
    /// 启动后按外观设置进入选定的侧栏根页。
    /// </summary>
    /// <remarks>
    /// <b>只在启动时读一次。</b> 改设置不会把人从当前页面拽走。
    /// 未登录时账号专属页没有入口（侧栏里也是藏起来的），落回发现页 ——
    /// 与匿名外壳「发现 / 榜单 / 乐库 / 最近播放照常可用」的既有约定一致。
    /// </remarks>
    private void NavigateToStartupPage()
    {
        var section = Theme.StartupPage;

        if (!_login.IsAuthenticated && IsAccountOnlySection(section))
        {
            section = StartupSection.Discover;
        }

        NavigateToTag(section switch
        {
            StartupSection.Discover => DiscoverTag,
            StartupSection.Bangs => BangsTag,
            StartupSection.Library => LibraryTag,
            StartupSection.Favorites => FavoritesTag,
            StartupSection.Recent => RecentTag,
            StartupSection.CollectedAlbums => CollectedAlbumsTag,
            StartupSection.CollectedPlaylists => CollectedPlaylistsTag,
            StartupSection.FollowedArtists => FollowedArtistsTag,
            StartupSection.AudioMemory => AudioMemoryTag,
            _ => DiscoverTag,
        });
    }

    /// <summary>启动落点里「登录才有意义」的那几页。</summary>
    private static bool IsAccountOnlySection(StartupSection section) =>
        section is StartupSection.Favorites
            or StartupSection.CollectedAlbums
            or StartupSection.CollectedPlaylists
            or StartupSection.FollowedArtists
            or StartupSection.AudioMemory;

    /// <summary>按侧栏项的 Tag 换根。启动落点与点击共用这一份，避免两处映射漂移。</summary>
    private void NavigateToTag(string tag)
    {
        switch (tag)
        {
            case DiscoverTag:
                _navigation.NavigateRoot<DiscoverPage>();
                break;

            case BangsTag:
                _navigation.NavigateRoot<BangListPage>();
                break;

            case LibraryTag:
                _navigation.NavigateRoot<LibraryPage>();
                break;

            case FavoritesTag:
                _navigation.NavigateRoot<FavoritesPage>();
                break;

            case RecentTag:
                _navigation.NavigateRoot<RecentPage>();
                break;

            case CollectedAlbumsTag:
                _navigation.NavigateRoot<CollectedAlbumsPage>();
                break;

            case CollectedPlaylistsTag:
                _navigation.NavigateRoot<CollectedPlaylistsPage>();
                break;

            case FollowedArtistsTag:
                _navigation.NavigateRoot<FollowedArtistsPage>();
                break;

            case AudioMemoryTag:
                _navigation.NavigateRoot<AudioMemoryPage>();
                break;

            case PlaylistsRailTag:
                // 收起态那颗图标：开关歌单浮层。这一项配了 SelectsOnInvoked=False，
                // 所以它不会被选成高亮，也不会污染 Nav.SelectedItem。
                TogglePlaylistsPane();
                break;
        }
    }

    /// <summary>面板底部歌单列表点击：按当前页签决定自建（source = 5）或收藏（source = 4）。</summary>
    private void OnSidebarPlaylistInvoked(object? sender, Playlist playlist) =>
        _navigation.NavigateRoot(_playlistDetailFactory(playlist, ResolveSidebarPlaylistSource(playlist)));

    private void OnPlaylistsRetryRequested(object? sender, EventArgs e) => _ = RefreshActiveSidebarPlaylistsAsync();

    public event EventHandler? RenderingStateChanged;
    private bool _windowVisible = true;

    private void UpdateShellResourceState()
    {
        if (_closed) return;
        PlayingBars.SetWindowRendering(ShellRoot.XamlRoot, _windowVisible && !_renderActivity.IsSuspended);
        ShellBackdrop.IsResourceSuspended = ShellBackdrop.Visibility != Visibility.Visible
            || !_windowVisible || _renderActivity.IsMinimized;
        ShellFlowLayer.IsResourceSuspended = ShellFlowLayer.Visibility != Visibility.Visible
            || !_windowVisible || _renderActivity.IsMinimized;
        ShellFlowLayer.IsPaused = ShellFlowLayer.Visibility != Visibility.Visible
            || !_windowVisible || _renderActivity.IsSuspended;
    }

    private void ReleaseBackgroundCaches()
    {
        Bowen.WinUI.Media.CoverImageCache.Clear();
        _navigation.ReleaseCachedPages();
    }

    public bool IsRenderingSuspended => _renderActivity.IsSuspended;
    public bool IsMinimized => _renderActivity.IsMinimized;
    public bool IsWindowVisible => _renderActivity.IsVisible;

    internal bool IsChangingLyricsPresenter => _isChangingLyricsPresenter;

    public bool IsLyricsFullscreen => _lyricsFullscreen;

    /// <summary>
    /// 进入沉浸态：收起外壳（侧栏、播放条、标题栏），只留 <c>ImmersiveHost</c>。
    /// </summary>
    /// <remarks>
    /// 歌词页与 MV 页共用这一套 —— 它做的本来就不是「歌词」的事，只是最早只有歌词页用，
    /// 才叫了这个名字。两者要隐藏和恢复的东西完全一致。
    /// </remarks>
    public void EnterImmersive(FrameworkElement titleBar)
    {
        RestoreNativeCaption();
        _coverMotion?.Cancel();
        _immersiveMotionVersion++;
        _immersiveEntryY = _nextImmersiveEntryFromImmersive ? 28 : (float)ShellRoot.ActualHeight * 0.94f;
        _nextImmersiveEntryFromImmersive = false;
        _immersiveVisible = true;
        _lyricsChromeVisible = true;
        _lyricsTitleBar = titleBar;

        // 换页时上一页的 Mica 请求不能带给下一页；外壳选了 Mica 时仍保留窗口背板。
        _lyricsMicaRequested = false;
        ApplyWindowBackdrop();
        DismissSearchUi();
        // 展开时保留外壳作背景，动画结束后再收起，行高在过渡中保持稳定。
        SetShellSurfaceVisible(true);

        // 播放条一收，第 2 行的高度就归零，通知条会跟着掉到窗口底部、压在沉浸页自己的传输按钮上。
        // 按沉浸页的量抬一次，见 ImmersiveNotificationInset。
        UpdateNotificationBarLayout();

        // 同一个道理，掉到顶上的是两张浮层：第 0 行一收，它们就从窗口顶端 8px 处开始，
        // 头部按钮落进沉浸页标题栏那条非客户区里，点不动。见 ImmersiveChromeHeight。
        SyncOverlayInsets();

        ImmersiveHost.Visibility = Visibility.Visible;
        // 全屏由系统呈现器接管，窗口没有标题栏；保留页面引用，退出全屏时再挂回去。
        SetTitleBar(IsLyricsFullscreen ? null : titleBar);
        WatchTitleBarDragRegion(titleBar);
        UpdateCaptionButtonColors();
        if (AppWindow.Presenter is OverlappedPresenter presenter) _lastWindowState = presenter.State;
        QueueDragRegionRefresh();
    }

    /// <summary>
    /// 在「窗口化」与「无边框全屏」之间切换。
    /// </summary>
    /// <remarks>
    /// 歌词页与 MV 页共用。恢复时把标题栏交还给 <c>_lyricsTitleBar</c> ——
    /// 那个字段由 <see cref="EnterImmersive"/> 填成当前沉浸页的标题栏，所以对两页都对。
    /// </remarks>
    public async Task ToggleImmersiveFullscreenAsync()
    {
        if (_isChangingLyricsPresenter) return;
        var performanceStart = Stopwatch.GetTimestamp();
        var performanceLogger = (Application.Current.Resources["BowenLoggerFactory"] as ILoggerFactory)?.CreateLogger<MainWindow>();
        var performanceEnabled = Environment.GetEnvironmentVariable("BODIAN_LYRICS_DIAGNOSTICS") == "1";
        _isChangingLyricsPresenter = true;
        _renderActivity.BeginTransition();
        if (performanceEnabled) performanceLogger?.LogInformation("全屏阶段：暂停绘制 {Elapsed:F2} ms", Stopwatch.GetElapsedTime(performanceStart).TotalMilliseconds);
        try
        {
            RestoreNativeCaption();
            if (performanceEnabled) performanceLogger?.LogInformation("全屏阶段：恢复按钮累计 {Elapsed:F2} ms", Stopwatch.GetElapsedTime(performanceStart).TotalMilliseconds);
            if (IsLyricsFullscreen)
            {
                await RestoreLyricsPresenterAsync();
            }
            else
            {
                if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
                var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
                var placement = new NativeMethods.WindowPlacement { Length = (uint)Marshal.SizeOf<NativeMethods.WindowPlacement>() };
                if (!NativeMethods.GetWindowPlacement(handle, ref placement))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "无法保存全屏前的窗口位置");
                _lyricsRestorePresenter = presenter;
                _lyricsRestorePlacement = placement;
                _lyricsFullscreen = true;
                SetTitleBar(null);
                // 用系统自带的 FullScreen 呈现器覆盖整块显示器。手写样式只能改窗口矩形，
                // 任务栏是置顶窗口，仍会压在上面；呈现器由系统负责隐藏任务栏与边框。
                AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            }
        }
        finally
        {
            _isChangingLyricsPresenter = false;
            if (!_closed) _renderActivity.EndTransition();
            if (performanceEnabled) performanceLogger?.LogInformation("全屏阶段：切换窗口累计 {Elapsed:F2} ms", Stopwatch.GetElapsedTime(performanceStart).TotalMilliseconds);
        }
    }

    private async Task RestoreLyricsPresenterAsync()
    {
        if (_lyricsRestorePresenter is null) return;
        _lyricsFullscreen = false;
        var presenter = _lyricsRestorePresenter;
        _lyricsRestorePresenter = null;
        // 切回全屏前的 Overlapped 呈现器，再把窗口放回原来的位置与显示状态。
        AppWindow.SetPresenter(presenter);
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var placement = _lyricsRestorePlacement;
        await Task.Run(() => RestoreLyricsWindow(handle, placement));
        if (!_closed)
        {
            SetTitleBar(_lyricsTitleBar);
            WatchTitleBarDragRegion(_lyricsTitleBar);
            // 恢复 WINDOWPLACEMENT 可能带回最大化状态，此时窗口刚重建过框架，再登记一次。
            if (AppWindow.Presenter is OverlappedPresenter windowPresenter) _lastWindowState = windowPresenter.State;
            QueueDragRegionRefresh();
        }
    }

    private void RestoreLyricsPresenter()
    {
        if (_lyricsRestorePresenter is null) return;
        _lyricsFullscreen = false;
        var presenter = _lyricsRestorePresenter;
        _lyricsRestorePresenter = null;
        AppWindow.SetPresenter(presenter);
        RestoreLyricsWindow(WinRT.Interop.WindowNative.GetWindowHandle(this), _lyricsRestorePlacement);
        SetTitleBar(_lyricsTitleBar);
        WatchTitleBarDragRegion(_lyricsTitleBar);
        if (AppWindow.Presenter is OverlappedPresenter windowPresenter) _lastWindowState = windowPresenter.State;
    }

    private static void RestoreLyricsWindow(nint handle, NativeMethods.WindowPlacement placement)
    {
        if (!NativeMethods.SetWindowPlacement(handle, ref placement))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法恢复全屏前的窗口位置");
    }

    /// <summary>当前系统是否支持 Mica（Mica 只在 Windows 11 上可用）。</summary>
    public static bool IsMicaSupported { get; } = CheckMicaSupport();

    private static bool CheckMicaSupport()
    {
        try
        {
            return MicaController.IsSupported();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 歌词页请求切换 Mica 背板。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>这里只提交请求，不直接写 <see cref="Window.SystemBackdrop"/>。</b>
    /// 外壳背景也可能选 Mica；两边都直接写会互相覆盖，进出沉浸态时尤其明显。
    /// 由 <see cref="ApplyWindowBackdrop"/> 统一解析当前该用哪种背板。
    /// </para>
    /// <para>
    /// 外壳底色层与氛围层的显隐由当前背景模式决定；歌词页自己的封面层由 <c>LyricsPage</c> 负责。
    /// </para>
    /// </remarks>
    public void SetLyricsMaterialBackdrop(bool enabled)
    {
        _lyricsMicaRequested = enabled && IsMicaSupported;
        ApplyWindowBackdrop();
    }

    /// <summary>
    /// 解析并应用窗口背板与外壳背景层。
    /// </summary>
    /// <remarks>
    /// <b>唯一的 <see cref="Window.SystemBackdrop"/> 写入点。</b> Mica 是窗口级属性，
    /// 外壳与歌词页都可能要求它；这里按「沉浸态优先看歌词页请求，否则看外壳模式」合并。
    /// 沉浸入场期间外壳还可见，因此外壳选了 Mica 时即使歌词页没请求也保留。
    /// </remarks>
    private void ApplyWindowBackdrop()
    {
        var shellMica = _shellBackground.EffectiveMode == ShellBackgroundMode.Mica;
        var wantMica = IsMicaSupported
            && ((_immersiveVisible && (_lyricsMicaRequested || shellMica))
                || (!_immersiveVisible && shellMica));

        var useMica = wantMica && EnsureMicaController();

        if (useMica)
        {
            // 歌词页与 MV 页固定深色；常规页面跟随外壳实际主题。
            SetMicaTheme(_immersiveVisible || CurrentAmbientTheme == AmbientTheme.Dark);

            // 旧实现可能留下 MicaBackdrop；控制器接管后清空，避免两层背板。
            if (SystemBackdrop is not null)
            {
                SystemBackdrop = null;
            }
        }
        else
        {
            _micaController?.Dispose();
            _micaController = null;
            _micaConfiguration = null;

            if (SystemBackdrop is not null)
            {
                SystemBackdrop = null;
            }
        }

        if (!_immersiveVisible)
        {
            ApplyShellBackgroundLayers();
        }
    }

    /// <summary>
    /// 切换 Mica 的明暗主题。
    /// </summary>
    /// <remarks>
    /// <b>必须重新 SetSystemBackdropConfiguration。</b> 只改 <see cref="SystemBackdropConfiguration.Theme"/>
    /// 不会让已创建的控制器重新读取配置 —— 表现就是切到歌词页后仍然是外壳的亮色 Mica，
    /// 退出时再闪一下。每次主题变化都重新提交一次配置。
    /// </remarks>
    private void SetMicaTheme(bool dark)
    {
        if (_micaController is null || _micaConfiguration is null)
        {
            return;
        }

        var theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;

        if (_micaConfiguration.Theme == theme)
        {
            return;
        }

        _micaConfiguration.Theme = theme;
        _micaController.SetSystemBackdropConfiguration(_micaConfiguration);
    }

    /// <summary>首次需要 Mica 时创建控制器，并绑定到当前窗口。</summary>
    private bool EnsureMicaController()
    {
        if (_micaController is not null)
        {
            return true;
        }

        try
        {
            _micaConfiguration = new SystemBackdropConfiguration
            {
                IsInputActive = true,
                Theme = _immersiveVisible || CurrentAmbientTheme == AmbientTheme.Dark
                    ? SystemBackdropTheme.Dark
                    : SystemBackdropTheme.Light,
            };

            _micaController = new MicaController();
            _micaController.AddSystemBackdropTarget(
                this.As<Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop>());
            _micaController.SetSystemBackdropConfiguration(_micaConfiguration);

            return true;
        }
        catch (Exception exception)
        {
            _micaController?.Dispose();
            _micaController = null;
            _micaConfiguration = null;

            (Application.Current.Resources["BowenLoggerFactory"] as ILoggerFactory)
                ?.CreateLogger<MainWindow>()
                .LogWarning(exception, "Mica 初始化失败，回退封面取色");

            return false;
        }
    }

    private void OnShellBackgroundChanged(object? sender, PropertyChangedEventArgs args)
        => ApplyWindowBackdrop();

    /// <summary>外壳当前的实际主题。未加载时退回应用请求的主题。</summary>
    private AmbientTheme CurrentAmbientTheme => ShellRoot.ActualTheme switch
    {
        ElementTheme.Dark => AmbientTheme.Dark,
        ElementTheme.Light => AmbientTheme.Light,
        _ => Application.Current.RequestedTheme == ApplicationTheme.Dark
            ? AmbientTheme.Dark
            : AmbientTheme.Light,
    };

    /// <summary>按外壳背景模式摆放底色层、纯色层、图片层与氛围层；四者互斥。</summary>
    private void ApplyShellBackgroundLayers()
    {
        var mode = _shellBackground.EffectiveMode;

        // 控制器创建失败时不能让底色 / 氛围层一直藏着，否则整窗没有背景。
        if (mode == ShellBackgroundMode.Mica && _micaController is null)
        {
            mode = ShellBackgroundMode.CoverAmbient;
        }

        var custom = mode == ShellBackgroundMode.CustomImage && _shellBackground.HasImage;
        var micaTint = mode == ShellBackgroundMode.Mica && _shellBackground.MicaTintEnabled;

        ShellSurfaceBorder.Visibility = mode is ShellBackgroundMode.CoverAmbient or ShellBackgroundMode.CustomImage
            ? Visibility.Visible
            : Visibility.Collapsed;

        ShellSolidLayer.Visibility = mode == ShellBackgroundMode.SolidColor
            ? Visibility.Visible
            : Visibility.Collapsed;

        // Mica 着色复用同一套多色封面氛围层：叠在系统材质上，切歌时沿用 650ms 过渡。
        ShellBackdrop.Visibility = mode == ShellBackgroundMode.CoverAmbient || micaTint
            ? Visibility.Visible
            : Visibility.Collapsed;

        ShellFlowLayer.Visibility = mode == ShellBackgroundMode.FlowGradient
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (mode == ShellBackgroundMode.FlowGradient)
        {
            ShellFlowLayer.Palette = _shellBackground.EffectiveFlowPalette;
        }

        ShellImageLayer.Visibility = custom
            ? Visibility.Visible
            : Visibility.Collapsed;

        ShellImageDimLayer.Visibility = custom
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (mode == ShellBackgroundMode.SolidColor)
        {
            _shellSolidBrush ??= new SolidColorBrush();
            _shellSolidBrush.Color = ToColor(_shellBackground.SolidColorFor(CurrentAmbientTheme));
            ShellSolidLayer.Background = _shellSolidBrush;
        }

        if (custom)
        {
            ShellImageLayer.SetImage(
                _shellBackground.ImageFilePath,
                _shellBackground.ImageBlur,
                _shellBackground.ImageFocusX,
                _shellBackground.ImageFocusY,
                _shellBackground.ImageZoom);

            ShellImageDimLayer.Background = new SolidColorBrush(
                CurrentAmbientTheme == AmbientTheme.Dark
                    ? Color.FromArgb(0xFF, 0, 0, 0)
                    : Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
            ShellImageDimLayer.Opacity = _shellBackground.ImageDim;
        }
        else
        {
            ShellImageLayer.Clear();
        }

        UpdateShellResourceState();
    }

    private static Color ToColor(uint argb)
        => Color.FromArgb(
            (byte)(argb >> 24),
            (byte)(argb >> 16),
            (byte)(argb >> 8),
            (byte)argb);

    /// <summary>退出沉浸态，恢复外壳。与 <see cref="EnterImmersive"/> 成对。</summary>
    public void ExitImmersive()
    {
        _immersiveMotionVersion++;

        // ★ 先收树、再复位视觉状态。退场动画结束时合成层的不透明度已经是 0，
        //   而 Reset 会立刻把它写回 1；Visibility 的收树要等下一轮布局，
        //   顺序反过来时中间那一帧会把整页歌词以不透明状态又画出来（收起时「闪一下」）。
        ImmersiveHost.Visibility = Visibility.Collapsed;
        AppMotion.Reset(ImmersiveHost);
        RestoreNativeCaption();
        // 歌词与 MV 互切时宿主不换、窗口也没离开沉浸态，保留当前全屏状态；
        // 只有真正退出沉浸（回到常规页）时才恢复进入全屏前的窗口。
        if (!_nextImmersiveEntryFromImmersive) RestoreLyricsPresenter();
        _immersiveVisible = false;
        _lyricsChromeVisible = true;
        _lyricsTitleBar = null;
        // 先把窗口背板切回外壳主题，再显示外壳；否则亮色 Mica 退出时会先露一帧深色。
        SetLyricsMaterialBackdrop(false);
        SetShellSurfaceVisible(true);

        // 播放条回来了，通知条也跟着回到「播放条上方」那个位置。
        UpdateNotificationBarLayout();
        SyncOverlayInsets();

        SetTitleBar(AppTitleBar);
        WatchTitleBarDragRegion(AppTitleBar);
        UpdateCaptionButtonColors();
        // 沉浸页期间标题栏是收起的，等外壳重新布局后再量。
        QueueTitleBarInsetCompensation();
        QueueDragRegionRefresh();
    }

    /// <summary>
    /// 按当前是不是沉浸态摆正两张浮层卡片的上下边距。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 常规态：落在第 1 行里再加 <see cref="OverlayTopGap"/> / <see cref="OverlayBottomGap"/>，
    /// 与两处 XAML 里的初始值一致。
    /// </para>
    /// <para>
    /// 沉浸态：**上下两头都要改**。第 0 行高度归零，浮层顶端会陷进沉浸页标题栏那条非客户区，
    /// 头部那颗收起按钮点不动（见 <see cref="ImmersiveChromeHeight"/>）；第 2 行也归零，
    /// 浮层会一路铺到窗口底部压住进度条（见 <see cref="ImmersiveOverlayBottom"/>）。
    /// </para>
    /// </remarks>
    private void SyncOverlayInsets()
    {
        var top = OverlayTopGap + (_immersiveVisible ? ImmersiveChromeHeight : 0);
        var bottom = _immersiveVisible ? ImmersiveOverlayBottom : OverlayBottomGap;

        QueuePane.Margin = new Thickness(0, top, 12, bottom);
        PlaylistsPane.Margin = new Thickness(56, top, 0, bottom);
    }

    /// <summary>
    /// 窗口关闭前让当前页收尾：把「必须赶在容器释放之前做的事」做掉。
    /// </summary>
    /// <remarks>
    /// <b>必须在 <c>_host.Dispose()</c> 之前调。</b> 容器会释放它捕获的瞬态 ViewModel，
    /// MV 页的 <c>MediaPlayer</c> 就是其中之一 —— 它得先与 <c>MediaPlayerElement</c> 解绑，
    /// 否则原生对象在元素还持着它时被释放，表现为**关闭即卡死**。
    /// 关窗口不走导航，页面的离场通知收不到，所以这条通道是必要的，见 <see cref="IShutdownAware"/>。
    /// </remarks>
    public void TearDownForShutdown() => (_navigation.Current as IShutdownAware)?.OnShuttingDown();

    public void SetLyricsChromeVisible(bool visible)
    {
        if (IsMinimized || _lyricsChromeVisible == visible) return;
        _lyricsChromeVisible = visible;
        if (IsLyricsFullscreen) return;
        if (visible)
        {
            RestoreNativeCaption();
        }
        else if (_immersiveVisible && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            _hiddenCaptionPresenter = presenter;
            _captionRestoreBorder = presenter.HasBorder;
            _captionRestoreTitleBar = presenter.HasTitleBar;
            presenter.SetBorderAndTitleBar(_captionRestoreBorder, false);
        }
        UpdateCaptionButtonColors();
        // 关 / 开原生标题栏都会重建窗口的非客户区，已登记的自定义拖拽区可能被系统清掉；
        // 收起动画不能只淡出按钮，顶部那条仍要能按住拖动窗口，所以两种状态都补登记一次。
        QueueDragRegionRefresh();
    }

    private void RestoreNativeCaption()
    {
        if (_hiddenCaptionPresenter is not { } presenter) return;
        presenter.SetBorderAndTitleBar(_captionRestoreBorder, _captionRestoreTitleBar);
        _hiddenCaptionPresenter = null;
    }

    /// <summary>
    /// 重新登记当前页标题栏的拖拽区。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>Window.SetTitleBar</c> 登记的拖拽矩形会被系统在非客户区重建后丢弃：自动收起时
    /// <c>SetBorderAndTitleBar</c> 开关原生标题栏、进出全屏、最大化 / 还原都会触发。
    /// 丢了之后不会自己回来，表现为顶部按住拖不动窗口，轻微缩放一下又好了
    /// （microsoft-ui-xaml#10391）。这里排到下一轮布局后再登记一次。
    /// </para>
    /// <para>
    /// <b>但只靠 <c>SetTitleBar</c> 不够</b>：它内部缓存了上一次的拖拽矩形，矩形没变时
    /// 直接返回，不会把已经被系统清掉的区域补回来。真正兜底的是
    /// <see cref="ApplyTitleBarDragRegion"/>。
    /// </para>
    /// </remarks>
    private void QueueDragRegionRefresh()
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (_closed || IsMinimized) return;
            // 系统全屏没有窗口标题栏，登记了也没有意义。
            if (_immersiveVisible && IsLyricsFullscreen) return;
            var titleBar = _immersiveVisible ? _lyricsTitleBar : AppTitleBar;
            if (titleBar is null) return;
            SetTitleBar(titleBar);
            WatchTitleBarDragRegion(titleBar);
            if (titleBar is Microsoft.UI.Xaml.Controls.TitleBar control) control.RecomputeDragRegions();
            ApplyTitleBarDragRegion();
        });
    }

    /// <summary>
    /// 让当前标题栏的布局变化都触发一次拖拽区校验。
    /// </summary>
    /// <remarks>
    /// 标题栏首次布局、页面进场、外壳收起、窗口缩放都会经过 <c>LayoutUpdated</c>。
    /// 校验本身只读，只有区域确实丢了才写，所以挂在上面不产生额外抖动。
    /// </remarks>
    private void WatchTitleBarDragRegion(FrameworkElement? titleBar)
    {
        if (ReferenceEquals(_dragRegionTitleBar, titleBar)) return;
        if (_dragRegionTitleBar is { } previous) previous.LayoutUpdated -= OnTitleBarLayoutUpdated;
        _dragRegionTitleBar = titleBar;
        if (titleBar is not null) titleBar.LayoutUpdated += OnTitleBarLayoutUpdated;
    }

    private void OnTitleBarLayoutUpdated(object? sender, object args) => ApplyTitleBarDragRegion();

    /// <summary>
    /// 把窗口拖拽区重新写到当前标题栏的实际位置。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Window.SetTitleBar"/> 只在标题栏矩形变化时重写 Caption 区，而且内部缓存了
    /// 上一次的矩形：非客户区被重建清空后，再用同样的矩形调一次是空操作，区域不会回来。
    /// 所以这里绕开它，直接按标题栏的实际 bounds 校验并写入
    /// （与 WinUI 内部 <c>CWindowChrome</c> 用的是同一套坐标换算）。
    /// </para>
    /// <para>
    /// 系统里现有的 Caption 区与目标矩形一致时不写，布局期间反复调用也不会闪。
    /// </para>
    /// </remarks>
    private void ApplyTitleBarDragRegion()
    {
        if (_closed || IsMinimized) return;
        // 系统全屏没有窗口标题栏。
        if (_immersiveVisible && IsLyricsFullscreen) return;
        var titleBar = _immersiveVisible ? _lyricsTitleBar : AppTitleBar;
        if (titleBar is not { IsLoaded: true } element
            || element.XamlRoot is not { } xamlRoot
            || element.ActualWidth <= 0
            || element.ActualHeight <= 0)
        {
            return;
        }

        var scale = xamlRoot.RasterizationScale;
        if (scale <= 0) return;

        var bounds = element.TransformToVisual(null)
            .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        var rect = new RectInt32(
            (int)Math.Round(bounds.X * scale),
            (int)Math.Round(bounds.Y * scale),
            (int)Math.Round(bounds.Width * scale),
            (int)Math.Round(bounds.Height * scale));
        if (rect.Width <= 0 || rect.Height <= 0) return;

        try
        {
            var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            // 目标矩形已经在系统里就不动：布局期间会被反复调用，没必要每次都重写。
            if (source.GetRegionRects(NonClientRegionKind.Caption).Any(existing =>
                existing.X == rect.X && existing.Y == rect.Y
                && existing.Width == rect.Width && existing.Height == rect.Height))
            {
                return;
            }

            source.ClearRegionRects(NonClientRegionKind.Caption);
            source.SetRegionRects(NonClientRegionKind.Caption, [rect]);
        }
        catch (Exception)
        {
            // 窗口还没进 compositor 时这个 API 会抛，下一轮布局再补。
        }
    }

    private void SetShellSurfaceVisible(bool visible)
    {
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        AppTitleBar.Visibility = visibility;
        Nav.Visibility = visibility;
        SidebarIndicatorLayer.Visibility = visibility; // 高亮块画在 Nav 底下，跟着外壳一起藏
        PlayerHost.Visibility = visibility;
        UpdateSidebarResizerVisual();

        if (visible)
        {
            // 外壳回来时按当前背景模式恢复底色 / 纯色 / 氛围层，不能一律显示。
            ApplyShellBackgroundLayers();
        }
        else
        {
            ShellSolidLayer.Visibility = Visibility.Collapsed;
            ShellBackdrop.Visibility = Visibility.Collapsed;
            ShellFlowLayer.Visibility = Visibility.Collapsed;
        }

        UpdateShellResourceState();
    }

    private async Task AnimateBeforeNavigationAsync(Page current, Page next)
    {
        _coverMotion?.Cancel();
        _nextImmersiveEntryFromImmersive = (current is LyricsPage or MvPage) && (next is LyricsPage or MvPage);
        if (current is not LyricsPage and not MvPage || next is LyricsPage or MvPage) return;
        _immersiveMotionVersion++;
        // 退场动画期间外壳就要露出来；先把 Mica 切到外壳主题，避免亮色外壳先闪一帧深色。
        SetMicaTheme(CurrentAmbientTheme == AmbientTheme.Dark);
        SetShellSurfaceVisible(true);
        if (_closed || IsRenderingSuspended || _isChangingLyricsPresenter)
        {
            AppMotion.Reset(ImmersiveHost);
            return;
        }
        if (current is LyricsPage lyricsPage)
        {
            // 外壳重新测量后，播放条的封面才有可用落点；封面在独立层中回位。
            // 页面自己的背景层与内容层同时退场（见 LyricsPage.PlayExitAsync），
            // 两者分别对应参考实现的 600 ms / 400 ms；导航等最长的那一块结束。
            ShellRoot.UpdateLayout();
            await Task.WhenAll(
                _coverTransitions?.PlayLyricsDepartureAsync(next) ?? Task.FromResult(false),
                lyricsPage.PlayExitAsync());
        }
        else
        {
            await AppMotion.ExitAsync(ImmersiveHost, 0, (float)ShellRoot.ActualHeight * 0.94f,
                AppMotion.Collapse, 1, bottomOrigin: true);
        }
    }

    private async Task AnimateImmersiveEntranceAsync(Page page)
    {
        var version = ++_immersiveMotionVersion;
        var height = _immersiveEntryY;
        var coverEntrance = _coverTransitions?.HasLyricsEntrance(page) == true;
        var finished = await AppMotion.EnterAsync(ImmersiveHost, 0, coverEntrance ? 0 : height,
            coverEntrance ? TimeSpan.FromMilliseconds(520)
                : height > 28 ? AppMotion.Expand : AppMotion.Standard,
            coverEntrance || page is MvPage ? 1 : 0.97f, bottomOrigin: true);
        if (!finished || _closed || version != _immersiveMotionVersion
            || !ReferenceEquals(_navigation.Current, page)) return;
        SetShellSurfaceVisible(false);
        // 外壳收起后布局还会走一轮；MV 页没有歌词页自动收起 chrome 那条自愈路径，
        // 这里补一次拖拽区校验，保证入场结束时顶部已经能拖。
        ApplyTitleBarDragRegion();
        // 外壳已经整块藏起：把常规宿主换成退出沉浸时的落点，用户看不见这次换页。
        // 少了这一步，从歌词页点进专辑再退回歌词后，退出歌词会先露出那张专辑页。
        var previousPage = _navigation.ShellPage;
        _navigation.SettleShellUnderImmersive();
        if (!ReferenceEquals(previousPage, _navigation.ShellPage)) SyncSelection();
        // 外壳收好后再让歌词页切 Mica，否则入场过程中会透出后面的外壳页面。
        if (page is LyricsPage lyrics) lyrics.OnImmersiveEntranceCompleted();
    }

    private void OnNavigated(object? sender, Page page)
    {
        _coverMotion?.Cancel();
        if (page is LyricsPage or MvPage) _ = AnimateImmersiveEntranceAsync(page);
        if (_backFocusPending)
        {
            _backFocusPending = false;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || !ReferenceEquals(_navigation.Current, page)) return;
                RestoreFocusToPage(page);
            });
        }
        SyncSelection();
        if (!_immersiveVisible) DispatcherQueue.TryEnqueue(() =>
        {
            if (!_immersiveVisible && !IsMinimized) AppTitleBar.RecomputeDragRegions();
        });
    }

    /// <summary>
    /// 返回后把键盘焦点放回目标页。
    /// </summary>
    /// <remarks>
    /// <b>一次可能落不下去。</b> 页面刚挂回宿主时还没完成布局，这时
    /// <see cref="UIElement.Focus"/> 会静默返回 false；焦点就留在标题栏的返回键上，
    /// 而返回键随即因 <c>CanGoBack</c> 变假而禁用，Windows 会把焦点顺移到相邻的搜索框，
    /// 表现成「没点搜索框却出现光标」。所以失败时等下一次布局结束再试。
    /// </remarks>
    private void RestoreFocusToPage(Page page)
    {
        UIElement FindTarget() => FocusManager.FindFirstFocusableElement(page) as UIElement ?? page;
        if (FindTarget().Focus(FocusState.Programmatic)) return;

        void OnLayoutUpdated(object? sender, object args)
        {
            page.LayoutUpdated -= OnLayoutUpdated;
            if (_closed || !ReferenceEquals(_navigation.Current, page)) return;
            FindTarget().Focus(FocusState.Programmatic);
        }

        page.LayoutUpdated += OnLayoutUpdated;
    }

    /// <summary>按常规宿主中的页面同步快捷区、固定导航和歌单列表的选中状态。</summary>
    private void SyncSelection()
    {
        // 歌词和 MV 覆盖在常规页面上，进出动画期间保持下层页面的高亮。
        var page = _navigation.ShellPage;
        var featureKey = page switch
        {
            DiscoverPage => DiscoverTag,
            BangListPage => BangsTag,
            LibraryPage => LibraryTag,
            CollectedAlbumsPage => CollectedAlbumsTag,
            FollowedArtistsPage => FollowedArtistsTag,
            AudioMemoryPage => AudioMemoryTag,
            _ => null,
        };
        _sidebarShortcuts.SetActiveSelection(featureKey, (page as ArtistDetailPage)?.ViewModel.Artist.Id);

        Nav.SelectedItem = page switch
        {
            FavoritesPage => FavoritesItem,
            RecentPage => RecentItem,
            _ => null,
        };
        FooterPlaylistList.SelectPlaylist((page as PlaylistDetailPage)?.ViewModel.Playlist.Id);
    }
}
