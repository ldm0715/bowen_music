using Bowen.Core.Api;
using Bowen.Core.Diagnostics;
using Bowen.Core.Lyrics;
using Bowen.Core.Models;
using Bowen.Core.Models.Home;
using Bowen.Core.Models.Login;
using Bowen.Core.Playback;
using Bowen.Core.Services;
using Bowen.Core.Services.Abstractions;
using Bowen.Core.Services.Implementations;
using Bowen.WinUI.Playback;
using Bowen.WinUI.Recognition;
using Bowen.WinUI.Services;
using Bowen.WinUI.ViewModels;
using Bowen.WinUI.Controls;
using Bowen.WinUI.Media;
using Bowen.WinUI.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Serilog;
using Serilog.Extensions.Logging;

namespace Bowen.WinUI;

/// <summary>
/// 应用入口，同时是 DI 组合根。
/// </summary>
/// <remarks>
/// <para>
/// P1 的 WinUI 只做到「能启动的空窗口 + 组合根」，不做导航、页面与 ViewModel。
/// 组合根是 P1 唯一无法用单测覆盖、又必须存在的东西——依赖装配只在这里发生。
/// </para>
/// <para>
/// 启动路径变长本身是风险（unpackaged + self-contained 的 bootstrapper 是本仓库踩过的坑），
/// 所以 Hosting 在这一阶段就接上，而不是留到 P2。
/// </para>
/// </remarks>
public partial class App : Application
{
    /// <summary>
    /// DI 容器。
    /// </summary>
    /// <remarks>
    /// <b>初值 <c>null!</c> 不是笔误。</b> 第二个实例会在构造函数里提前返回，那时它确实是 null；
    /// 而那条路径在 <see cref="OnLaunched"/> 第一步就退出了，永远不会读到这个字段。
    /// 声明成可空的代价是十几处解引用都要加空值判断，而那些地方全都是「已经在主实例里」的代码。
    /// </remarks>
    private readonly IHost _host = null!;

    /// <summary>
    /// 本进程是重复启动的第二个实例，只负责把已有实例唤到前台然后退出。
    /// </summary>
    /// <remarks>
    /// 这个实例<b>没有 Host、没有窗口</b>，所以 <see cref="OnLaunched"/> 里第一件事就是退出，
    /// 绝不能走到任何碰 <see cref="_host"/> 的分支。
    /// </remarks>
    private readonly bool _isSecondaryInstance;

    public App()
    {
        // ★ 必须在创建任何窗口之前。
        //   同一个 AUMID 也要写进开始菜单快捷方式（见 StartMenuShortcutInstaller），两处必须一致。
        NativeMethods.SetCurrentProcessExplicitAppUserModelID(AppIdentity.AppUserModelId);

        InitializeComponent();

        // 单实例判定。主窗口的 ✕ 改成了「关闭到托盘」，进程会一直活着，所以从开始菜单
        // 再点一次必须变成「唤醒已有实例」，否则会出现两个托盘图标、两份播放引擎抢同一个
        // 系统媒体会话（见 SingleInstanceCoordinator 的说明）。
        //
        // ★ 位置在 InitializeComponent 之后：再往前挪就要跳过 App.xaml 的资源加载，
        //   那是一条平时永不执行、只在这个分支上走的初始化路径 —— 为省一次资源字典合并
        //   去踩一个没人验证过的启动路径不划算。真正贵的东西（DI 容器、所有服务、主窗口、
        //   开始菜单快捷方式、性能场景）都在下面，这里已经全部跳过了。
        if (!SingleInstanceCoordinator.TryAcquirePrimary())
        {
            SingleInstanceCoordinator.SignalExistingInstance();
            _isSecondaryInstance = true;
            return;
        }

        // ★ 必须在单实例判定之后、建窗口之前。
        //   重复启动的进程只负责唤醒已有实例，不能在这里迁移或归档配置文件 ——
        //   那会和主实例并发读写同一份 settings。输入法兼容的预读是只读的，放在 Program 里。
        var settingsBootstrap = SettingsBootstrap.Load(warning: Program.Report);

        var builder = Host.CreateApplicationBuilder();

        // 只留 Serilog，去掉默认的控制台与 EventLog provider
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ILoggerProvider>(CreateSerilogProvider());

        // ★ 脱敏收口：包住整个 ILoggerFactory，任何 provider 都绕不过
        //
        // 内层工厂用 GetServices<ILoggerProvider>() 显式搭出来，**不能**解析 ILoggerFactory 自身
        // ——那会无限递归。
        builder.Services.AddSingleton<ILoggerFactory>(sp =>
            new RedactingLoggerFactory(new LoggerFactory(sp.GetServices<ILoggerProvider>())));

        // 统一配置的唯一读写入口。bootstrap 已经在单实例判定之后加载好并做过迁移；
        // 这里只把它交给容器，之后的读写都走同一个单例。
        builder.Services.AddSingleton<ISettingsStore>(sp => new JsonAppSettingsStore(
            settingsBootstrap.Settings,
            logger: sp.GetRequiredService<ILogger<JsonAppSettingsStore>>()));

        builder.Services.AddSingleton<BodianTransportOptions>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IDeviceIdentity, FileDeviceIdentity>();
        builder.Services.AddSingleton<ICredentialStore, DpapiCredentialStore>();

        // 「记住的账号」清单（DPAPI 加密），供账号快捷切换用。与 session.dat 分开，见 AppPaths 的说明。
        // 与凭据一样显式写工厂：构造参数里有个可选的路径，交给容器按默认值挑容易出意外。
        builder.Services.AddSingleton<IRememberedAccountsStore>(sp => new DpapiRememberedAccountsStore(
            logger: sp.GetRequiredService<ILogger<DpapiRememberedAccountsStore>>()));

        // 播放历史是**明文 JSON**（不是凭据，内容里不含账号标识），按账号分目录。
        // 显式写工厂：构造参数里有个可选的路径，交给容器按默认值挑容易出意外。
        builder.Services.AddSingleton<IPlayHistoryStore>(sp => new JsonPlayHistoryStore(
            clock: sp.GetRequiredService<TimeProvider>(),
            logger: sp.GetRequiredService<ILogger<JsonPlayHistoryStore>>(),
            account: sp.GetRequiredService<ICurrentAccount>()));

        // 听歌识曲本地历史（最多 200 条，按账号分目录）。
        builder.Services.AddSingleton<IRecognizeHistoryStore>(sp => new JsonRecognizeHistoryStore(
            clock: sp.GetRequiredService<TimeProvider>(),
            logger: sp.GetRequiredService<ILogger<JsonRecognizeHistoryStore>>(),
            account: sp.GetRequiredService<ICurrentAccount>()));
        builder.Services.AddSingleton<AudioFileDecoder>();

        // 外观设置在统一配置里，主窗口构造时同步读一次 —— 主题必须在第一帧之前定下来。
        builder.Services.AddSingleton<IInputMethodSettingsStore>(sp => new UnifiedInputMethodSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<InputMethodSettingsViewModel>();

        builder.Services.AddSingleton<IThemeSettingsStore>(sp => new UnifiedThemeSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));

        // 主窗口外壳背景。与主题同一份配置，不同 section。
        builder.Services.AddSingleton<IShellBackgroundSettingsStore>(sp => new UnifiedShellBackgroundSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<ShellBackgroundViewModel>();

        // 背景图片的导入、亮度估算与删除。歌词页与外壳共用同一个无状态服务。
        builder.Services.AddSingleton<BackgroundImageStore>();

        // 窗口位置记忆。统一配置的 windows.main，与外观偏好同一份文件、不同 section。
        builder.Services.AddSingleton<IWindowPlacementStore>(sp => new UnifiedWindowPlacementStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<BodianSession>();

        // 「当前是谁」的抽象：账号级数据（队列 / 历史 / 搜索历史）靠它决定读写哪个目录。
        // 直接用同一个实例，省掉一层包装 —— 它本来就只需要 uid 与「变了」的通知。
        builder.Services.AddSingleton<ICurrentAccount>(sp => sp.GetRequiredService<BodianSession>());
        // ★ 必须显式声明成 HttpMessageHandler。
        //   CreateHandler 返回的是 SocketsHttpHandler 这个**具体类型**，不写泛型参数就会按它注册，
        //   而 BodianHttpTransport 的构造参数类型是 HttpMessageHandler —— 按接口/基类解析不到，
        //   报 "Unable to resolve service for type 'HttpMessageHandler'"。
        //   P1 的组合根从不解析 IBodianTransport（窗口只注入 devid 与 session），所以这个错
        //   一直潜伏到 P2 第一次真正用到传输层才暴露。
        builder.Services.AddSingleton<HttpMessageHandler>(sp => BodianHttpTransport.CreateHandler(
            sp.GetRequiredService<BodianTransportOptions>()));
        builder.Services.AddSingleton<IBodianTransport, BodianHttpTransport>();

        // 业务门面与扫码登录
        builder.Services.AddSingleton<LoginOptions>();
        builder.Services.AddSingleton<IBodianApi, BodianApi>();
        builder.Services.AddSingleton<IBodianLogin, BodianLogin>();
        builder.Services.AddSingleton<IPlaylistImportService>(sp => new PlaylistImportService(
            sp.GetRequiredService<IBodianApi>(),
            sp.GetRequiredService<HttpMessageHandler>(),
            sp.GetRequiredService<ILogger<PlaylistImportService>>()));

        // 播放。引擎是单例，退出时显式释放（见 OnLaunched 的 Closed 处理）。
        builder.Services.AddSingleton<IPlaybackService>(sp => new LibMpvPlaybackService(
            sp.GetRequiredService<ILogger<LibMpvPlaybackService>>()));
        builder.Services.AddSingleton<IAudioQualitySettingsStore>(sp => new UnifiedAudioQualitySettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<IPlaybackSettingsStore>(sp => new UnifiedPlaybackSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));

        // 播放队列快照仍单独一份文件：它是账号级数据，不是配置。
        builder.Services.AddSingleton<IPlayQueueSnapshotStore>(sp => new JsonPlayQueueSnapshotStore(
            logger: sp.GetRequiredService<ILogger<JsonPlayQueueSnapshotStore>>()));
        // 音量与音效在统一配置里。
        builder.Services.AddSingleton<IVolumeSettingsStore>(sp => new UnifiedVolumeSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<IAudioEffectSettingsStore>(sp => new UnifiedAudioEffectSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<AudioEffectsViewModel>();
        builder.Services.AddSingleton<PlaybackCoordinator>();

        // 系统媒体控件。构造时只订阅事件，会话在首次播放时才建 —— 所以必须在这里解析一次，
        // 否则这个单例永远不会被实例化，事件订阅也就不存在。
        builder.Services.AddSingleton<SmtcManager>();

        // 歌词。仓库带缓存（同一首歌不重复取词），面板与播放条共享同一个实例。
        builder.Services.AddSingleton(sp => new LyricRepository(sp.GetRequiredService<IBodianApi>()));

        // UI 基础设施
        builder.Services.AddSingleton<INavigationService, NavigationService>();
        builder.Services.AddSingleton<IQrImageFactory, QrImageFactory>();
        builder.Services.AddSingleton<IStartMenuShortcutInstaller, StartMenuShortcutInstaller>();
        builder.Services.AddSingleton<IClipboardService, ClipboardService>();
        // 喜欢状态是会话级缓存，必须单例：播放条与歌词页共享同一份。
        builder.Services.AddSingleton<ILikedSongsService, LikedSongsService>();
        // 关注歌手状态同理：歌手详情各处共享同一份本地列表（详情接口没有 follow 字段）。
        builder.Services.AddSingleton<IFollowedArtistsService, FollowedArtistsService>();

        // 跨端播放历史同步。登录态下把起播曲目上报到账号，手机端「最近播放」才能看到。
        builder.Services.AddSingleton<IPlayHistorySync, PlayHistorySync>();

        // 播放统计上报。播完 / 切歌时发 log.kuwo.cn/music.yl，驱动次数、时长与排行。
        builder.Services.AddSingleton<IPlayTelemetry, PlayTelemetry>();

        // 曲目行「更多」菜单的装配点。这几个接口指向同一个实例：
        // 行内控件从 App 资源拿它，而动作 ViewModel / 发现页只认接口（这样才能进离线测试）。
        builder.Services.AddSingleton<TrackActionsService>();
        builder.Services.AddSingleton<ITrackNavigator>(sp => sp.GetRequiredService<TrackActionsService>());
        builder.Services.AddSingleton<INoticeSink>(sp => sp.GetRequiredService<TrackActionsService>());
        builder.Services.AddSingleton<ITrackBatchActions>(sp => sp.GetRequiredService<TrackActionsService>());

        builder.Services.AddSingleton<MainWindow>();

        // 外壳自己实现它：删歌单之后要把侧栏那一行摘掉，并决定当前页去哪 ——
        // 两件事都只有外壳知道。与 INoticeSink 指向 TrackActionsService 是同一种接线。
        builder.Services.AddSingleton<IPlaylistLibrarySink>(sp => sp.GetRequiredService<MainWindow>());

        // 选文件（封面）要在显示前绑定宿主窗口，句柄只有 MainWindow 拿得到。
        builder.Services.AddSingleton<IWindowHandleProvider>(sp => sp.GetRequiredService<MainWindow>());

        // 播放条与侧栏常驻，所以这几个 ViewModel 是单例；页面则每次导航新建。
        builder.Services.AddSingleton<TrackStatisticsViewModel>();
        builder.Services.AddSingleton<PlayerViewModel>();

        // 全应用唯一的短提示出口。外壳里那一个 InfoBar 显示它，行内动作与播放引擎都往它里面发。
        builder.Services.AddSingleton<NotificationViewModel>();

        // 歌词页与桌面歌词的外观偏好、歌词海报，都在统一配置里。
        builder.Services.AddSingleton<ILyricsSettingsStore>(sp => new UnifiedLyricsSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<ILyricPosterSettingsStore>(sp => new UnifiedLyricPosterSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<LyricsViewModel>();

        // 界面字体偏好。改动仍只落盘，重启后生效。
        builder.Services.AddSingleton<IFontSettingsStore>(sp => new UnifiedFontSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<FontSettingsViewModel>();

        // 桌面歌词外观与几何各占一个 section；几何在 windows.desktopLyrics。
        builder.Services.AddSingleton<IDesktopLyricsSettingsStore>(sp => new UnifiedDesktopLyricsSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<IDesktopLyricsPlacementStore>(sp => new UnifiedDesktopLyricsPlacementStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<DesktopLyricsViewModel>();

        // 窗口本身是 transient，但由宿主单例懒创建、藏起来之后复用 —— 见 DesktopLyricsWindowHost。
        builder.Services.AddTransient<DesktopLyricsWindow>();
        builder.Services.AddSingleton<Func<DesktopLyricsWindow>>(sp =>
            sp.GetRequiredService<DesktopLyricsWindow>);
        builder.Services.AddSingleton<DesktopLyricsWindowHost>();

        // 小窗位置在 windows.miniPlayer。
        builder.Services.AddSingleton<IMiniPlayerPlacementStore>(sp => new UnifiedMiniPlayerPlacementStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<MiniPlayerViewModel>();

        // 窗口本身是 transient，但由宿主单例懒创建、藏起来之后复用 —— 见 MiniPlayerWindowHost。
        builder.Services.AddTransient<MiniPlayerWindow>();
        builder.Services.AddSingleton<Func<MiniPlayerWindow>>(sp =>
            sp.GetRequiredService<MiniPlayerWindow>);
        builder.Services.AddSingleton<MiniPlayerWindowHost>();

        // 单实例。互斥量的判定在构造函数里已经做过了，这里注册的是「接收唤醒广播」的那一半 ——
        // 它要在主窗口的 HWND 上装子类，所以得活到进程结束。
        builder.Services.AddSingleton<SingleInstanceCoordinator>();
        builder.Services.AddSingleton<PlayQueueViewModel>();
        // 「记住播放列表」开关的薄壳。真值在 PlaybackCoordinator 里，先后顺序由依赖保证。
        builder.Services.AddSingleton<RestoreQueueSettingsViewModel>();
        builder.Services.AddSingleton<AccountViewModel>();
        builder.Services.AddSingleton<SidebarViewModel>();
        builder.Services.AddSingleton<SidebarShortcutsViewModel>();
        builder.Services.AddSingleton<ISearchHistoryStore>(sp => new JsonSearchHistoryStore(
            logger: sp.GetRequiredService<ILogger<JsonSearchHistoryStore>>(),
            account: sp.GetRequiredService<ICurrentAccount>()));

        // 行列表 / 封面卡片偏好。与关键词历史分开：一个是内容、一个是界面偏好。
        // 服务本身是单例：搜索结果的三个页签与收藏的两页绑同一份状态。
        builder.Services.AddSingleton<IViewModeSettingsStore>(sp => new UnifiedViewModeSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<ViewModeService>();

        // 应用内快捷键。键位同步读，加速器要在窗口建起来之前装好。
        builder.Services.AddSingleton<IShortcutSettingsStore>(sp => new UnifiedShortcutSettingsStore(
            sp.GetRequiredService<ISettingsStore>()));
        builder.Services.AddSingleton<IShortcutService, ShortcutService>();

        // 封面磁盘缓存。复用 API 那条 HttpMessageHandler —— 同一份连接池；
        // CDN 请求不需要 bodian 的请求头，所以只借处理器、不借传输层。
        builder.Services.AddSingleton<ICoverDiskCache>(sp => new CoverDiskCache(
            sp.GetRequiredService<HttpMessageHandler>(),
            logger: sp.GetRequiredService<ILogger<CoverDiskCache>>()));

        // 清搜索历史时要把内存里那份也清掉，否则当前会话里建议列表还是满的。见 ISearchHistorySink。
        builder.Services.AddSingleton<ISearchHistorySink>(sp => sp.GetRequiredService<SearchViewModel>());
        builder.Services.AddSingleton<IStorageMaintenanceService>(sp => new StorageMaintenanceService(
            sp.GetRequiredService<IPlayHistoryStore>(),
            sp.GetRequiredService<ISearchHistorySink>(),
            sp.GetRequiredService<ICoverDiskCache>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<StorageMaintenanceService>>(),
            account: sp.GetRequiredService<ICurrentAccount>(),
            recognizeHistory: sp.GetRequiredService<IRecognizeHistoryStore>()));

        builder.Services.AddSingleton<SearchViewModel>();
        builder.Services.AddTransient<Func<Artist, ArtistDetailPage>>(sp => artist =>
            new ArtistDetailPage(new ArtistDetailViewModel(
                sp.GetRequiredService<IBodianApi>(), sp.GetRequiredService<PlaybackCoordinator>(),
                sp.GetRequiredService<BodianSession>(), sp.GetRequiredService<IClipboardService>(), artist,
                sp.GetRequiredService<INoticeSink>(), sp.GetRequiredService<IFollowedArtistsService>(),
                sp.GetRequiredService<ILogger<ArtistDetailViewModel>>()),
                sp.GetRequiredService<INavigationService>(),
                sp.GetRequiredService<Func<Album, AlbumDetailPage>>(),
                sp.GetRequiredService<Func<Artist, ArtistDetailPage>>()));
        builder.Services.AddSingleton<ThemeViewModel>();
        builder.Services.AddTransient<LoginViewModel>();
        builder.Services.AddTransient<LoginPage>();
        builder.Services.AddTransient<SearchPage>();
        builder.Services.AddTransient<SongCommentsViewModel>();
        // 歌词页只建一个，每次进出复用。每次新建时旧页面会被 XAML 原生侧的事件引用留住，
        // 连同歌词画布、频谱和 Win2D 资源一起回收不掉，进出一次多占约 5 MB。
        // 进出时的订阅与绘图资源由 OnNavigatedTo / OnNavigatedFrom 和各控件的 Unloaded 管理。
        builder.Services.AddSingleton<LyricsPage>();

        // 页面拥有播放器的生命周期；从根容器解析 IDisposable transient 会被保留到退出。
        // MV 页要带「哪首歌」构造，DI 解析不出来 —— 用工厂。
        builder.Services.AddTransient<Func<Track, MvPage>>(sp => track =>
            new MvPage(
                sp.GetRequiredService<MainWindow>(),
                new MvViewModel(sp.GetRequiredService<IBodianApi>(),
                    sp.GetRequiredService<PlayerViewModel>(), sp.GetRequiredService<ILogger<MvViewModel>>()),
                track));
        builder.Services.AddTransient<FavoritesViewModel>();
        builder.Services.AddTransient<FavoritesPage>();
        builder.Services.AddTransient<RecentViewModel>();
        builder.Services.AddTransient<RecentPage>();
        builder.Services.AddTransient<CollectedAlbumsViewModel>();
        builder.Services.AddTransient<CollectedAlbumsPage>();
        builder.Services.AddTransient<CollectedPlaylistsViewModel>();
        builder.Services.AddTransient<CollectedPlaylistsPage>();
        builder.Services.AddTransient<FollowedArtistsViewModel>();
        builder.Services.AddTransient<FollowedArtistsPage>();
        builder.Services.AddTransient<WeeklyFavoritesViewModel>();
        builder.Services.AddTransient<MonthlyReportViewModel>();
        builder.Services.AddTransient<AudioMemoryViewModel>();
        builder.Services.AddTransient<AudioMemoryPage>();
        builder.Services.AddTransient<MusicRecognizeViewModel>();
        builder.Services.AddTransient<MusicRecognizePage>();
        builder.Services.AddTransient<ShortcutSettingsViewModel>();
        builder.Services.AddTransient<StorageSettingsViewModel>();

        // 检查更新。AppUpdateOptions 是**唯一配置点** —— 仓库建好后只改它的三个字段。
        builder.Services.AddSingleton(AppUpdateOptions.Default);

        // 更新偏好（自动检查开关、已跳过的版本号）在统一配置的 update section。
        builder.Services.AddSingleton<IUpdatePreferencesStore>(sp => new UnifiedUpdatePreferencesStore(
            sp.GetRequiredService<ISettingsStore>()));

        // 更新通道的代理在统一配置的 proxy section。读取只在这里发生一次，之后由「网络」页写。
        builder.Services.AddSingleton<IProxySettingsStore>(sp => new UnifiedProxySettingsStore(
            sp.GetRequiredService<ISettingsStore>()));

        // ★ 单例，而且**与业务那条 HttpMessageHandler 是两个东西**。
        //   业务请求固定直连（见 BodianHttpTransport.CreateHandler）；更新检查要走哪条由用户定。
        //   它实现了 IDisposable —— 自己建的那个 handler 归它释放，容器退出时会调。
        builder.Services.AddSingleton(sp => new UpdateProxy(
            sp.GetRequiredService<IProxySettingsStore>().Load()));

        builder.Services.AddSingleton<IAppUpdateService>(sp => new GitHubReleaseUpdateService(
            sp.GetRequiredService<UpdateProxy>().Handler,
            sp.GetRequiredService<AppUpdateOptions>(),
            sp.GetRequiredService<ILogger<GitHubReleaseUpdateService>>()));

        // ★ 单例。同一份状态要服务三处：启动时的自动检查、关于页那颗按钮、以及下载与取消。
        //   各自持一份的话，「关于」页永远不知道后台那一次检查查到了什么。
        builder.Services.AddSingleton<UpdateViewModel>();

        builder.Services.AddTransient<AboutViewModel>();
        builder.Services.AddTransient<NetworkSettingsViewModel>();
        builder.Services.AddTransient<SettingsViewModel>();
        builder.Services.AddTransient<SettingsPage>();

        builder.Services.AddTransient<DiscoverViewModel>();
        builder.Services.AddTransient<DiscoverPage>();
        builder.Services.AddTransient<BangListViewModel>();
        builder.Services.AddTransient<BangListPage>();
        builder.Services.AddTransient<LibraryViewModel>();
        builder.Services.AddTransient<LibraryPage>();

        // 乐库分类页要带「哪个大类」构造，DI 解析不出来 —— 用工厂。
        builder.Services.AddTransient<Func<MusicCategoryGroup, LibraryCategoryPage>>(sp =>
            group => ((NavigationService)sp.GetRequiredService<INavigationService>()).GetDetail<LibraryCategoryPage, LibraryCategoryViewModel>(
                new LibraryCategoryViewModel(
                    sp.GetRequiredService<IBodianApi>(),
                    group,
                    sp.GetRequiredService<ILogger<LibraryCategoryViewModel>>(),
                    sp.GetRequiredService<ICurrentAccount>()),
                model => new LibraryCategoryPage(model, sp.GetRequiredService<INavigationService>(),
                sp.GetRequiredService<Func<Album, AlbumDetailPage>>())));

        // 专辑详情页要带「哪张专辑」构造，DI 解析不出来 —— 用工厂。
        builder.Services.AddTransient<Func<Album, AlbumDetailPage>>(sp => album =>
            ((NavigationService)sp.GetRequiredService<INavigationService>()).GetDetail<AlbumDetailPage, AlbumDetailViewModel>(
                new AlbumDetailViewModel(
                    sp.GetRequiredService<IBodianApi>(),
                    sp.GetRequiredService<PlaybackCoordinator>(),
                    sp.GetRequiredService<BodianSession>(),
                    sp.GetRequiredService<IClipboardService>(),
                    sp.GetRequiredService<INoticeSink>(),
                    album,
                    sp.GetRequiredService<ViewModeService>(),
                    sp.GetRequiredService<ILogger<AlbumDetailViewModel>>()),
                model => new AlbumDetailPage(model, sp.GetRequiredService<INavigationService>(),
                sp.GetRequiredService<Func<Artist, ArtistDetailPage>>())));

        // AI 歌单页要带「哪个序号 + 什么标题」构造，DI 解析不出来 —— 用工厂。
        // 标题一并传进去：模块里那一组的标题与详情响应的 title 实测逐字相同，
        // 先填上可以让页面在请求回来之前就有标题，不至于空着。
        builder.Services.AddTransient<Func<AiPlaylistRef, string, AiPlaylistPage>>(sp => (target, title) =>
            ((NavigationService)sp.GetRequiredService<INavigationService>()).GetDetail<AiPlaylistPage, AiPlaylistViewModel>(
                new AiPlaylistViewModel(
                    sp.GetRequiredService<IBodianApi>(),
                    sp.GetRequiredService<PlaybackCoordinator>(),
                    target,
                    title,
                    sp.GetRequiredService<ILogger<AiPlaylistViewModel>>()),
                model => new AiPlaylistPage(model)));

        // 榜详情要带「哪个榜」构造，DI 解析不出来 —— 用工厂。
        builder.Services.AddTransient<Func<Bang, BangDetailPage>>(sp => bang =>
            new BangDetailPage(new BangDetailViewModel(
                sp.GetRequiredService<IBodianApi>(),
                sp.GetRequiredService<PlaybackCoordinator>(),
                bang,
                sp.GetRequiredService<ILogger<BangDetailViewModel>>(),
                sp.GetRequiredService<ICurrentAccount>())));

        // 歌单详情要带「哪个歌单 + 哪个 source」构造，DI 解析不出来 —— 用工厂交给调用方，
        // 侧栏（自建歌单，source=5）与发现页（公开歌单，source=4）各传各的。
        builder.Services.AddTransient<Func<Playlist, int, PlaylistDetailPage>>(sp => (playlist, source) =>
            ((NavigationService)sp.GetRequiredService<INavigationService>()).GetDetail<PlaylistDetailPage, PlaylistDetailViewModel>(
                new PlaylistDetailViewModel(
                    sp.GetRequiredService<IBodianApi>(),
                    sp.GetRequiredService<PlaybackCoordinator>(),
                    sp.GetRequiredService<BodianSession>(),
                    sp.GetRequiredService<IBodianLogin>(),
                    sp.GetRequiredService<IClipboardService>(),
                    playlist,
                    source,
                    sp.GetRequiredService<INoticeSink>(),
                    sp.GetRequiredService<IPlaylistLibrarySink>(),
                    sp.GetRequiredService<ViewModeService>(),
                    sp.GetRequiredService<ILogger<PlaylistDetailViewModel>>()),
                model => new PlaylistDetailPage(model, sp.GetRequiredService<IWindowHandleProvider>())));

        // Win2D 歌词控件由歌词页构造注入（XAML 实例化要求无参构造，所以不能直接写在 XAML 里）
        builder.Services.AddTransient<LyricsCanvasView>();
        builder.Services.AddTransient<AudioSpectrumView>(sp => new AudioSpectrumView(
            sp.GetRequiredService<IPlaybackService>(),
            new AudioSpectrumSource(sp.GetRequiredService<ILogger<AudioSpectrumSource>>())));

        _host = builder.Build();
        _host.Start();
        Program.AttachLogger(_host.Services.GetRequiredService<ILogger<App>>());

        // 未处理异常必须进日志。
        // unpackaged + WinUI 下崩溃只留一句 STATUS_STOWED_EXCEPTION（0xC000027B），
        // 事件日志里也只有「模块 combase.dll、异常码 E_INVALIDARG」这种够不着原因的信息。
        // 这三条是唯一能把堆栈留下来的地方。
        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // 清掉上次崩溃留下的 mpv 磁盘缓存。引擎是懒初始化的，不能等第一次播放 ——
        // 启动后一直没播过歌的话，残留文件会一直占着磁盘。单实例保证此刻没有别的进程在用。
        AudioCacheCleaner.ClearStale(logger: _host.Services.GetRequiredService<ILogger<App>>());

        // 设备标识**不是凭据**（它是假名化的设备串，没有它就没有账号访问能力），
        // 记下来是为了让「客户端与 P0 探针用的是同一个 devid」这条验收可以核对。
        // 换设备标识在账号风控看来是异常信号，值得留痕。
        _host.Services.GetRequiredService<ILogger<App>>().LogInformation(
            "启动完成：设备标识 {DeviceId}，日志目录 {LogDirectory}",
            _host.Services.GetRequiredService<IDeviceIdentity>().Value,
            AppPaths.LogDirectory);

#if DEBUG
        // 脱敏自检：故意发一条含假凭据的日志。
        // 它证明的是「封装是活的」而不是「调用点记得脱敏」——后者不是这个项目的做法。
        // 只出现在 Debug 构建，不污染发布版日志。
        _host.Services.GetRequiredService<ILogger<App>>()
            .LogInformation("脱敏自检：token=fake-token-for-redaction-check&freeSign=fake-signs&uid=99999999");
#endif
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 第二个实例到此为止。唤醒广播已经发出去了，本进程没有 Host、没有窗口，
        // 下面每一行都会踩到 null 的 _host，所以这里必须返回。
        if (_isSecondaryInstance)
        {
            Exit();
            return;
        }

        // 应用自己的亚克力刷必须赶在任何窗口加载之前注入。不能放在构造函数里：
        // 那时 Application.Resources 还取不到（COMException 0x8000FFFF）。
        AcrylicMaterial.Initialize();

        MainWindow window;

        // 日志工厂也放进 App 资源：XAML 实例化的控件（构造函数必须无参）拿不到 DI 容器，
        // 这是它们唯一能拿到 logger 的通道。目前用它的有氛围背景层。
        // 曲目列表用的是同一个通道拿 PlayerViewModel，见 MainWindow 里的说明。
        Resources["BowenLoggerFactory"] = _host.Services.GetRequiredService<ILoggerFactory>();

        // 主题单例也走同一个通道：音量弹层是 XAML 实例化的控件，拿不到主窗口，
        // 只能从这里知道应用当前是浅色还是深色，好让 popup 不跟着沉浸页的深色走。
        Resources["BowenTheme"] = _host.Services.GetRequiredService<ThemeViewModel>();

        // 列表显示偏好：曲目列表要按它决定右下角快捷操作栏竖排还是横排。
        Resources["BowenViewMode"] = _host.Services.GetRequiredService<ViewModeService>();

        // 封面控件是 XAML 实例化的，卡片上的死链要补一次详情 —— 同样只能走资源通道。
        Resources["BowenPlaylistCovers"] = new PlaylistCoverResolver(
            _host.Services.GetRequiredService<IBodianApi>(),
            _host.Services.GetRequiredService<ILogger<PlaylistCoverResolver>>());

        // ★ 必须排在解析 MainWindow 之前：主窗口一构造，播放队列就已经从盘上读进内存了，
        //   而旧布局的数据这时候还平铺在根目录下 —— 晚一步就什么都读不到（看着像「数据丢了」）。
        //   它自己读 session.dat 定归属，不等会话恢复也能算对。
        AccountDataMigration.Run(
            _host.Services.GetRequiredService<ICredentialStore>(),
            _host.Services.GetRequiredService<ILogger<App>>());

        // ★ 会话恢复也必须排在解析 MainWindow 之前，与上面那条是同一个理由：队列归哪个账号，
        //   决定了主窗口构造时从哪个目录读队列。晚一步，协调器会先按未登录去读
        //   accounts\anonymous\queue.json（匿名桶里可能留着上次未登录时的旧队列），等会话恢复
        //   —— 那一步在主窗口首次布局之后 —— 再换一次；表现是播放条铺着匿名桶遗留的那一首，
        //   还弹一条「播放队列已切换」，而那根本不是切号。
        //   窗口出现的时机不受影响：外壳仍在主窗口首次布局之后才立起来（见 MainWindow.OnHostLoaded）。
        //   没有存档会话时这里是空操作，那时协调器按匿名读队列，正是该有的行为。
        _host.Services.GetRequiredService<IBodianLogin>().TryRestorePersistedSession();

        // 启动时应用已保存字体；设置页改动只落盘，不触碰当前窗口。
        _host.Services.GetRequiredService<FontSettingsViewModel>();

        try
        {
            window = _host.Services.GetRequiredService<MainWindow>();
        }
        catch (Exception ex)
        {
            // unpackaged 下启动期的异常不会自己进日志，进程只给一句
            // STATUS_STOWED_EXCEPTION（0xC000027B），看不出原因。显式记下来。
            _host.Services.GetRequiredService<ILogger<App>>().LogCritical(ex, "创建主窗口失败");
            throw;
        }

        // 字体的重启提示走通知条。构造注入会成环（通知条在主窗口里、主窗口构造依赖字体
        // 已应用），所以主窗口就绪后回填 —— 与 ThemeViewModel.Transition 同一条接线。
        _host.Services.GetRequiredService<FontSettingsViewModel>().Notice =
            _host.Services.GetRequiredService<INoticeSink>();

        window.Closed += (_, _) =>
        {
            // ★ 先让当前页收尾，**必须排在释放容器之前**：
            //   MV 页要把自己的 MediaPlayer 与元素解绑，否则容器释放它时元素还绑着 ——
            //   症状是「播放 MV 时点关闭直接卡死」。关窗口不走导航，页面收不到离场通知。
            window.TearDownForShutdown();

            // 停掉下到一半的更新包。**这里只覆盖真退出** —— 点 ✕ 关到托盘时窗口关闭被取消、
            // 整段根本不会跑，正是所愿：用户还在用这个程序，把他下到一半的包掐掉是错的。
            // 半截文件由服务自己删掉，不会留下一个像模像样的坏安装包。
            _host.Services.GetRequiredService<UpdateViewModel>().CancelDownload();

            // 桌面歌词窗与小窗也是独立的窗口，不关掉它们进程不会退出。
            _host.Services.GetRequiredService<DesktopLyricsWindowHost>().Dispose();
            _host.Services.GetRequiredService<MiniPlayerWindowHost>().Dispose();

            // 退出前把「播到哪了」同步写下去。必须排在释放引擎之前 —— 位置要从引擎读。
            // 点 ✕ 关到托盘时窗口关闭被取消、这里根本不会跑，正是所愿：只有真退出才落最后一笔。
            _host.Services.GetRequiredService<PlaybackCoordinator>().FlushForShutdown();

            // 先撤 SMTC 会话（它读引擎状态，得在引擎之前放）。
            _host.Services.GetRequiredService<SmtcManager>().Dispose();

            // 再放掉音频引擎（它会停 libmpv 的事件循环，卡住会拖住进程退出）。
            // 同步等待：窗口已经关了，这里阻塞不影响交互。
            _host.Services.GetRequiredService<IPlaybackService>()
                .DisposeAsync()
                .AsTask()
                .GetAwaiter()
                .GetResult();

            // 统一配置的待写内容在退出前落盘；容器释放时还会再兜一次（JsonAppSettingsStore.Dispose）。
            _host.Services.GetRequiredService<ISettingsStore>().Flush();

            // Dispose 会顺带 flush 掉 Serilog（注册时传了 dispose: true）
            _host.Dispose();
        };

        // 封面加载路径接上磁盘层。**必须在建窗口之前** —— 首个页面一加载就会去取封面，
        // 晚一步接上，那批图就白白走了网络。
        Media.CoverImageCache.AttachDiskCache(_host.Services.GetRequiredService<ICoverDiskCache>());

        window.Activate();

        // 解析一次，让 SmtcManager 的订阅生效（它自己是懒初始化的，这里不会建会话）。
        _host.Services.GetRequiredService<SmtcManager>();

        // 同上：解析一次，否则这个单例永远不会被实例化，对播放条那颗按钮的订阅也就不存在。
        // 构造时不会建窗口；这里补一次初始状态 —— 开关是落盘的，上次退出时开着的话，
        // 启动得把窗口建出来，否则按钮亮着而桌面上什么都没有。
        _host.Services.GetRequiredService<DesktopLyricsWindowHost>().ApplyInitialState();

        // 同上：小窗宿主也是懒初始化的，不解析一次就永远没人订阅标题栏那颗按钮。
        _host.Services.GetRequiredService<MiniPlayerWindowHost>();

        // 单实例：把主窗口挂上，之后再有实例启动时，那条广播会送到这里把窗口带回前台。
        // 订阅方在 UI 线程上被调用 —— 窗口消息只在拥有该窗口的线程上派发。
        var singleInstance = _host.Services.GetRequiredService<SingleInstanceCoordinator>();
        singleInstance.ActivationRequested += (_, _) => window.ShowMainWindowCommand.Execute(null);
        singleInstance.AttachTo(WinRT.Interop.WindowNative.GetWindowHandle(window));

        // 开始菜单快捷方式要在窗口起来之后再补 —— 系统媒体面板的应用名与图标取自它。
        // 同步做（不挪后台线程）：COM 的 ShellLink 是 STA 对象，UI 线程是 STA，
        // 挪到线程池（MTA）要靠宿主单线程套间代理，没必要引入那层不确定性。
        // 代价只是一次很小的文件读写，失败了也只记日志。
        _host.Services.GetRequiredService<IStartMenuShortcutInstaller>().EnsureInstalled();
        _ = PerformanceScenarios.RunAsync(_host.Services);
    }

    /// <summary>XAML 线程上的未处理异常。</summary>
    /// <remarks>
    /// <b>不设 <c>e.Handled = true</c></b>：把这个异常吞掉会让程序带着坏了的状态继续跑，
    /// 那比崩掉更难查。这里只负责留下堆栈。
    /// </remarks>
    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        => LogFatal(e.Exception, "XAML 未处理异常");

    private void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
        => LogFatal(e.ExceptionObject as Exception, "AppDomain 未处理异常");

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        => LogFatal(e.Exception, "未观察到的任务异常");

    /// <summary>把致命异常写进日志。找不到 logger 时退回标准错误。</summary>
    private void LogFatal(Exception? exception, string title)
    {
        try
        {
            _host.Services.GetRequiredService<ILogger<App>>().LogCritical(exception, "{Title}", title);
        }
        catch (Exception)
        {
            Console.Error.WriteLine($"{title}: {exception}");
        }
    }

    private static SerilogLoggerProvider CreateSerilogProvider()
    {
        var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.WithProperty("ProcessId", Environment.ProcessId)
            .WriteTo.File(
                Path.Combine(AppPaths.LogDirectory, "bowen-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [PID {ProcessId}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        return new SerilogLoggerProvider(logger, dispose: true);
    }
}
