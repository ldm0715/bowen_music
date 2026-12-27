using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Numerics;
using System.Windows.Input;
using Bowen.Core.Models;
using Bowen.WinUI.ViewModels;
using Bowen.WinUI.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Bowen.WinUI.Controls;

/// <summary>排序模式下行尾快捷菜单的移动方向。</summary>
public enum TrackMoveDirection
{
    Top,
    Up,
    Down,
    Bottom,
}

/// <summary>
/// 曲目列表。搜索页、我喜欢的页、歌单详情页等共用。
/// </summary>
/// <remarks>
/// <para>
/// <b>点行只报 <see cref="Track"/>，不报下标。</b> 队列要的是「当前列表里的第几首」，
/// 而下标取决于页面用的是哪个集合（搜索结果还是歌单曲目），控件不该知道 ——
/// 页面拿到曲目后自己 <c>IndexOf</c>。
/// </para>
/// <para>
/// <b>对外契约没有变</b>：<see cref="ItemsSource"/> 收 <c>IEnumerable&lt;Track&gt;</c>，
/// 内部投影成 <see cref="TrackRow"/> 只是为了拿到序号与「正在播放」两个可绑定状态。
/// 调用方（6 个页面）一行都不用改。
/// </para>
/// </remarks>
public sealed partial class TrackListView : UserControl
{
    /// <summary>要显示的曲目集合。</summary>
    /// <remarks>
    /// 类型是 <see cref="object"/> 而不是 <c>IEnumerable&lt;Track&gt;</c>：
    /// <c>x:Bind</c> 到这里只做赋值，集合本身由控件消费，
    /// 收紧类型只会在 XAML 侧多一层转换。
    /// </remarks>
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(
            nameof(ItemsSource),
            typeof(object),
            typeof(TrackListView),
            new PropertyMetadata(null, OnItemsSourceChanged));

    /// <summary>
    /// 「正在播放」的来源。不设的话在 <c>Loaded</c> 时回落到
    /// <c>Application.Current.Resources["BowenNowPlaying"]</c>。
    /// </summary>
    /// <remarks>
    /// <b>这是一处刻意的局部例外。</b> 控件的构造函数必须无参（XAML 实例化要求），
    /// 拿不到 DI 容器里的 <see cref="PlayerViewModel"/>。要让 6 个页面各自把它传进来，
    /// 就得改 6 份 XAML + 6 个 ViewModel；这里改为由宿主在 App 资源里放一份引用，
    /// 控件自己去取。显式传 <see cref="NowPlaying"/> 仍然优先。
    /// </remarks>
    public static readonly DependencyProperty NowPlayingProperty =
        DependencyProperty.Register(
            nameof(NowPlaying),
            typeof(PlayerViewModel),
            typeof(TrackListView),
            new PropertyMetadata(null));

    /// <summary>还有没有下一页。转给内部列表的 <see cref="AutoPaging.HasMoreProperty"/>。</summary>
    public static readonly DependencyProperty HasMoreProperty =
        DependencyProperty.Register(
            nameof(HasMore),
            typeof(bool),
            typeof(TrackListView),
            new PropertyMetadata(false));

    /// <summary>滚到末尾时执行。转给内部列表的 <see cref="AutoPaging.CommandProperty"/>。</summary>
    /// <remarks>
    /// 转发而不是让页面自己去 <see cref="AutoPaging"/> 上挂：页面只跟这个包装控件打交道，
    /// 不必知道它内部用的是哪个列表、也不必去猜视觉树结构。
    /// </remarks>
    public static readonly DependencyProperty LoadMoreCommandProperty =
        DependencyProperty.Register(
            nameof(LoadMoreCommand),
            typeof(ICommand),
            typeof(TrackListView),
            new PropertyMetadata(null));

    /// <summary>列表内容之前的附加内容（例如「本周最爱」的第 1 名焦点卡片），跟着列表一起滚。</summary>
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(
            nameof(Header),
            typeof(object),
            typeof(TrackListView),
            new PropertyMetadata(null, OnHeaderChanged));

    /// <summary>列表内容之后的附加内容，页面拿它放「没有更多了哦~」与失败重试。</summary>
    /// <remarks>
    /// <b>转给内部列表的 <c>Footer</c>，让它跟着列表一起滚。</b> 钉在页面底部的话，
    /// 提示与列表末尾之间会隔着一大片空白，看不出「是这个列表到底了」。
    /// </remarks>
    public static readonly DependencyProperty FooterProperty =
        DependencyProperty.Register(
            nameof(Footer),
            typeof(object),
            typeof(TrackListView),
            new PropertyMetadata(null, OnFooterChanged));

    /// <summary>
    /// 列表是不是处在多选态。置 <c>false</c> 会连选择一起清掉（「退出多选 = 取消选择」）。
    /// </summary>
    /// <remarks>
    /// 双向：工具栏写它进/出多选，页面也可以绑出去显示状态。
    /// </remarks>
    public static readonly DependencyProperty IsSelectionModeProperty =
        DependencyProperty.Register(
            nameof(IsSelectionMode),
            typeof(bool),
            typeof(TrackListView),
            new PropertyMetadata(false, OnIsSelectionModeChanged));

    /// <summary>已选条数。工具栏的「已选 N 首」绑它。</summary>
    /// <remarks>
    /// <b>对外只读靠 <c>private set</c>，不用 <c>RegisterReadOnly</c></b>：后者要的
    /// <c>DependencyPropertyKey</c> 这个 WinUI 版本里取不到（仓库里也没有先例）。
    /// <c>x:Bind</c> 的 OneWay 只读不写，这样够用。
    /// </remarks>
    public static readonly DependencyProperty IsReorderingProperty =
        DependencyProperty.Register(
            nameof(IsReordering),
            typeof(bool),
            typeof(TrackListView),
            new PropertyMetadata(false, OnIsReorderingChanged));

    public static readonly DependencyProperty SelectionCountProperty =
        DependencyProperty.Register(
            nameof(SelectionCount), typeof(int), typeof(TrackListView), new PropertyMetadata(0));

    /// <summary>已加载的行是不是全被选上了（列表为空时为 <c>false</c>）。「全选 / 取消全选」按钮据此切文案。</summary>
    public static readonly DependencyProperty IsAllSelectedProperty =
        DependencyProperty.Register(
            nameof(IsAllSelected), typeof(bool), typeof(TrackListView), new PropertyMetadata(false));

    /// <summary>是否在列表右下角显示快捷操作栏（回到顶部 / 定位当前播放歌曲）。默认开启，短列表可设为 false 关闭。</summary>
    public static readonly DependencyProperty ShowQuickActionsProperty =
        DependencyProperty.Register(
            nameof(ShowQuickActions),
            typeof(bool),
            typeof(TrackListView),
            new PropertyMetadata(true, OnShowQuickActionsChanged));

    /// <summary>快捷操作栏竖排时给列表底部预留的内边距，保证最后一行可滚出浮栏区域。</summary>
    /// <remarks>两颗按钮 36 + 间距 8 + 36，加底部外边距 12，共 92；取 96 留一点余量。</remarks>
    private const double VerticalQuickActionsBottomReserve = 96;

    /// <summary>快捷操作栏横排时给列表底部预留的内边距。</summary>
    /// <remarks>一排按钮 36，加底部外边距 12，共 48；取 56 留一点余量。</remarks>
    private const double HorizontalQuickActionsBottomReserve = 56;

    /// <summary>悬浮按钮投影抬升高度。</summary>
    private const float QuickActionsLift = 12;

    /// <summary>定位后等待滚动落位并触发闪烁的兜底上限。</summary>
    private const int FlashRetryLimit = 12;

    /// <summary>定位等待容器实现的重试间隔。</summary>
    private static readonly TimeSpan FlashRetryInterval = TimeSpan.FromMilliseconds(45);

    private readonly ThemeShadow _scrollTopShadow = new();
    private readonly ThemeShadow _locateCurrentShadow = new();
    private INotifyCollectionChanged? _observed;
    private PlayerViewModel? _nowPlaying;
    private ViewModeService? _viewMode;
    private ITrackBatchActions? _actions;
    private ScrollViewer? _scrollViewer;
    private DispatcherQueueTimer? _flashWaitTimer;
    private DispatcherQueueTimer? _staticFlashTimer;
    private Storyboard? _flashStoryboard;
    private TrackRow? _pendingFlashRow;
    private bool _waitScrollEndForFlash;
    private int _pendingFlashRetries;
    private TrackRow? _flashingRow;
    private Border? _flashingLayer;

    /// <summary>
    /// 选中的行。
    /// </summary>
    /// <remarks>
    /// <b>存行对象，不存曲目 id。</b> id 有两点不够：<c>Id &lt;= 0</c> 的行（搜索页的性能样本、
    /// 播放历史重建的 Track）根本没法建键；同一首歌在列表里出现两次时按 id 存会两行一起选中。
    /// 代价是列表重建后引用失效 —— 那正是「刷新要退出多选」这条约定的由来，见 <see cref="Rebuild"/>。
    /// </remarks>
    private readonly HashSet<TrackRow> _selected = [];
    private bool _syncingRows;
    private bool _syncingFromDrag;
    private int _pendingDragOldIndex = -1;
    private TrackRow? _pendingDragRow;
    private MenuFlyout? _reorderMenu;
    private TrackRow? _reorderMenuRow;
    private int _currentIndex = -1;
    private TrackListQuickActionState? _quickActionState;

    public TrackListView()
    {
        InitializeComponent();

        ScrollToTopHost.Shadow = _scrollTopShadow;
        ScrollToTopHost.Translation = new Vector3(0, 0, QuickActionsLift);
        LocateCurrentHost.Shadow = _locateCurrentShadow;
        LocateCurrentHost.Translation = new Vector3(0, 0, QuickActionsLift);
        ApplyListPadding();

        Rows.CollectionChanged += OnRowsCollectionChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>用户点了某一行。参数是被点的曲目。<b>多选态下不触发</b>，那时点行是勾选。</summary>
    public event EventHandler<Track>? TrackInvoked;

    /// <summary>选中项或选择模式变了。</summary>
    public event EventHandler? SelectionChanged;

    public event EventHandler<(int OldIndex, int NewIndex)>? TrackMoved;

    public event EventHandler<(Track Track, TrackMoveDirection Direction)>? TrackQuickMoveRequested;

    private readonly ResettableCollection<TrackRow> _rows = new();

    /// <summary>投影出来的行。绑到内部 <c>ListView.ItemsSource</c>。</summary>
    public ObservableCollection<TrackRow> Rows => _rows;

    public object? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public PlayerViewModel? NowPlaying
    {
        get => (PlayerViewModel?)GetValue(NowPlayingProperty);
        set => SetValue(NowPlayingProperty, value);
    }

    public bool HasMore
    {
        get => (bool)GetValue(HasMoreProperty);
        set => SetValue(HasMoreProperty, value);
    }

    public ICommand? LoadMoreCommand
    {
        get => (ICommand?)GetValue(LoadMoreCommandProperty);
        set => SetValue(LoadMoreCommandProperty, value);
    }

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    public bool IsSelectionMode
    {
        get => (bool)GetValue(IsSelectionModeProperty);
        set => SetValue(IsSelectionModeProperty, value);
    }

    public bool IsReordering
    {
        get => (bool)GetValue(IsReorderingProperty);
        set => SetValue(IsReorderingProperty, value);
    }

    public int SelectionCount
    {
        get => (int)GetValue(SelectionCountProperty);
        private set => SetValue(SelectionCountProperty, value);
    }

    public bool IsAllSelected
    {
        get => (bool)GetValue(IsAllSelectedProperty);
        private set => SetValue(IsAllSelectedProperty, value);
    }

    public bool ShowQuickActions
    {
        get => (bool)GetValue(ShowQuickActionsProperty);
        set => SetValue(ShowQuickActionsProperty, value);
    }

    /// <summary>
    /// 当前列表里的全部曲目，按显示顺序。
    /// </summary>
    /// <remarks>
    /// 工具栏的「全部加入播放列表」用它。按钮所在页面若有 <see cref="LoadAllAsync"/>，
    /// 工具栏会先把剩余页拉完再取这里；没有分页的页面（AI 歌单）取到的就是全部。
    /// </remarks>
    public IReadOnlyList<Track> SourceTracks
    {
        get
        {
            var tracks = new List<Track>(Rows.Count);

            foreach (var row in Rows)
            {
                tracks.Add(row.Source);
            }

            return tracks;
        }
    }

    /// <summary>
    /// 「全部加入播放列表」之前把整个列表拉完。<c>null</c> 表示这一页没有分页
    /// （已加载的就是全部）。
    /// </summary>
    /// <remarks>
    /// 由页面在构造时接上自己的 <c>LoadAllAsync</c>。工具栏不直接认识各页的 ViewModel，
    /// 所以走这个委托。返回值表示是否真的拉到了底：中途失败或撞页数上限时为 <c>false</c>。
    /// </remarks>
    public Func<CancellationToken, Task<bool>>? LoadAllAsync { get; set; }

    /// <summary>
    /// 「全部加入播放列表」最多翻多少页。<b>有限值不是保守，是防止服务端异常时无限拉取</b> ——
    /// 正常情况下任何歌单都到不了这个量级（30 首/页 × 200 页）。
    /// </summary>
    public const int LoadAllPageLimit = 200;

    /// <summary>被勾上的曲目，<b>按列表顺序</b>而不是点击顺序 —— 加进歌单后看到的是列表原本的次序。</summary>
    public IReadOnlyList<Track> GetSelectedTracks()
    {
        var tracks = new List<Track>(_selected.Count);

        foreach (var row in Rows)
        {
            if (_selected.Contains(row))
            {
                tracks.Add(row.Source);
            }
        }

        return tracks;
    }

    /// <summary>全选<b>已加载</b>的行。之后滚出来的新行不会被自动选上，计数会跟着变大。</summary>
    public void SelectAll()
    {
        _selected.UnionWith(Rows);
        SyncRealizedRows();
        SyncSelectionState();
    }

    /// <summary>清空选择，<b>但不退出多选态</b>。</summary>
    public void ClearSelection()
    {
        if (_selected.Count == 0)
        {
            return;
        }

        _selected.Clear();

        SyncRealizedRows();
        SyncSelectionState();
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TrackListView)d).Observe(e.NewValue as INotifyCollectionChanged);

    // 直接推给内部列表，不走 x:Bind：Header / Footer 属性元素与子内容的赋值顺序在 XAML 里没有保证，
    // OneTime 绑定时可能还没轮到它们。
    private static void OnHeaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TrackListView)d).List.Header = e.NewValue;

    private static void OnFooterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TrackListView)d).List.Footer = e.NewValue;

    private static void OnShowQuickActionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (TrackListView)d;
        view.ApplyListPadding();
        view.SyncQuickActions();
    }

    private void Observe(INotifyCollectionChanged? source)
    {
        if (_observed is not null)
        {
            _observed.CollectionChanged -= OnSourceCollectionChanged;
        }

        _observed = source;

        if (_observed is not null)
        {
            _observed.CollectionChanged += OnSourceCollectionChanged;
        }

        Rebuild();
    }

    private void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Move
            && e.OldStartingIndex >= 0 && e.OldStartingIndex < Rows.Count
            && e.NewStartingIndex >= 0 && e.NewStartingIndex < Rows.Count)
        {
            if (_syncingFromDrag)
            {
                return;
            }

            _syncingRows = true;
            try
            {
                Rows.Move(e.OldStartingIndex, e.NewStartingIndex);
                RefreshMovedRange(e.OldStartingIndex, e.NewStartingIndex);
            }
            finally
            {
                _syncingRows = false;
            }

            return;
        }
        // 只对末尾追加走增量路径，保留已有行的选择和滚动位置。
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is not null
            && e.NewStartingIndex == Rows.Count)
        {
            foreach (var item in e.NewItems)
            {
                if (ToRow(item, Rows.Count + 1) is { } row)
                {
                    if (_currentIndex < 0 && row.Source.Id == _nowPlaying?.CurrentTrackId)
                        _currentIndex = Rows.Count;
                    _syncingRows = true;
                    try { Rows.Add(row); }
                    finally { _syncingRows = false; }
                }
            }

            // 行数变了，「是不是全选」可能跟着变（新行默认没选中）。
            if (IsSelectionMode && (IsAllSelected || e.NewStartingIndex == 0)) SyncSelectionState();
            SyncQuickActions();

            return;
        }

        Rebuild();
    }

    private void Rebuild()
    {
        // 重建会换掉全部 TrackRow，选择集合里存的旧引用随之失效 —— 直接丢掉。
        // 这也是「刷新前必须先退出多选」那条约定的由来：留着计数就是错的。
        CancelPendingFlash();
        CloseReorderMenu();
        StopLocateFlash();
        _selected.Clear();
        _pendingDragOldIndex = -1;
        _pendingDragRow = null;
        _currentIndex = -1;
        _syncingRows = true;
        try
        {
            _rows.ReplaceAll(ProjectRows());
        }
        finally
        {
            _syncingRows = false;
        }
        SyncSelectionState();
        SyncQuickActions();
    }

    private IEnumerable<TrackRow> ProjectRows()
    {
        if (ItemsSource is not IEnumerable items) yield break;
        var ordinal = 1;
        var current = _nowPlaying?.CurrentTrackId;
        foreach (var item in items)
        {
            if (ToRow(item, ordinal) is not { } row) continue;
            if (_currentIndex < 0 && row.Source.Id == current) _currentIndex = ordinal - 1;
            yield return row;
            ordinal++;
        }
    }

    /// <summary>
    /// 把一个列表项投影成行。
    /// </summary>
    /// <remarks>
    /// 两种数据源都收：曲目列表按顺序编号；榜单条目用自带的 <c>Rank</c> 且不补零
    /// （「第 1 名」写成 <c>01</c> 是错的）。这样榜单详情页也能直接用这个控件，
    /// 而不必维护第二套行模板。
    /// </remarks>
    private static TrackRow? ToRow(object? item, int ordinal) => item switch
    {
        RankedTrack ranked => new TrackRow
        {
            Source = ranked.Track,
            Ordinal = ranked.Rank,
            PadOrdinal = false,
        },
        PlayRankingRow ranking => new TrackRow
        {
            Source = ranking.Track,
            Ordinal = ranking.Rank,
            PadOrdinal = false,
            TrailingText = ranking.PlayCountLabel,
        },
        Track track => new TrackRow { Source = track, Ordinal = ordinal },
        _ => null,
    };

    // ── 正在播放 ────────────────────────────────────────────────────────────

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 点无音源行时要给一句提示。与 TrackListToolbar 同一处例外：构造函数拿不到 DI，
        // 从 App 资源里取；取不到就静默不响应，不额外报错。
        _actions ??= Application.Current.Resources["BowenTrackActions"] as ITrackBatchActions;

        // 显式指定的优先；没指定就回落到宿主放进 App 资源的那一份。
        var target = NowPlaying
            ?? Application.Current.Resources["BowenNowPlaying"] as PlayerViewModel;

        if (!ReferenceEquals(target, _nowPlaying))
        {
            if (_nowPlaying is not null)
            {
                _nowPlaying.PropertyChanged -= OnNowPlayingChanged;
            }

            _nowPlaying = target;

            if (_nowPlaying is not null)
            {
                _nowPlaying.PropertyChanged += OnNowPlayingChanged;
            }
        }

        // 快捷操作栏横排还是竖排，同样来自 App 资源里的单例。
        var viewMode = Application.Current.Resources["BowenViewMode"] as ViewModeService;
        if (!ReferenceEquals(viewMode, _viewMode))
        {
            if (_viewMode is not null)
            {
                _viewMode.PropertyChanged -= OnViewModeChanged;
            }

            _viewMode = viewMode;

            if (_viewMode is not null)
            {
                _viewMode.PropertyChanged += OnViewModeChanged;
            }
        }

        ApplyQuickActionsLayout();
        EnsureScrollViewerAttached();
        if (_scrollViewer is null) List.LayoutUpdated += OnListLayoutUpdated;
        SyncCurrent();
        SyncQuickActions();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_nowPlaying is not null)
        {
            _nowPlaying.PropertyChanged -= OnNowPlayingChanged;
            _nowPlaying = null;
        }

        if (_viewMode is not null)
        {
            _viewMode.PropertyChanged -= OnViewModeChanged;
            _viewMode = null;
        }

        List.LayoutUpdated -= OnListLayoutUpdated;
        CloseReorderMenu();
        DetachScrollViewer();
        CancelPendingFlash();
        StopLocateFlash();
    }

    private void OnViewModeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModeService.QuickActionsLayout))
        {
            ApplyQuickActionsLayout();
        }
    }

    /// <summary>按设置把右下角快捷操作栏排成一列或一行，并同步列表底部留白。</summary>
    private void ApplyQuickActionsLayout()
    {
        QuickActionsBar.Orientation = _viewMode?.QuickActionsLayout == QuickActionsLayout.Horizontal
            ? Orientation.Horizontal
            : Orientation.Vertical;

        ApplyListPadding();
    }

    private void OnNowPlayingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerViewModel.CurrentTrackId))
        {
            SyncCurrent();
            SyncQuickActions();
        }
    }

    /// <summary>定位取首次出现的曲目，重复出现的行仍各自显示播放标记。</summary>
    private void SyncCurrent()
    {
        var current = _nowPlaying?.CurrentTrackId;
        _currentIndex = -1;
        if (current.HasValue)
        {
            for (var i = 0; i < Rows.Count; i++)
            {
                if (Rows[i].Source.Id != current.Value) continue;
                _currentIndex = i;
                break;
            }
        }
        SyncRealizedRows();
    }

    private void SyncRealizedRows()
    {
        if (List.ItemsPanelRoot is not Panel panel) return;
        foreach (var child in panel.Children)
            if (child is ListViewItem { Content: TrackRow row }) SyncRow(row);
    }

    private void SyncRow(TrackRow row)
    {
        row.IsSelectionMode = IsSelectionMode;
        row.IsReordering = IsReordering;
        row.IsSelected = _selected.Contains(row);
        row.IsCurrent = row.Source.Id == _nowPlaying?.CurrentTrackId;
    }

    // ── 右下角快捷操作栏 ───────────────────────────────────────────────────

    private void ApplyListPadding()
    {
        var basePadding = Application.Current.Resources.TryGetValue("SpaceVerticalScrollContentPadding", out var raw)
            && raw is Thickness thickness
                ? thickness
                : new Thickness(0, 0, 24, 0);

        var reserve = _viewMode?.QuickActionsLayout == QuickActionsLayout.Horizontal
            ? HorizontalQuickActionsBottomReserve
            : VerticalQuickActionsBottomReserve;

        List.Padding = ShowQuickActions
            ? new Thickness(basePadding.Left, basePadding.Top, basePadding.Right, basePadding.Bottom + reserve)
            : basePadding;
    }

    private void OnListLayoutUpdated(object? sender, object e)
    {
        if (_scrollViewer is null && IsLoaded)
        {
            EnsureScrollViewerAttached();
        }
    }

    private void EnsureScrollViewerAttached()
    {
        var viewer = FindDescendant<ScrollViewer>(List);

        if (ReferenceEquals(viewer, _scrollViewer))
        {
            return;
        }

        DetachScrollViewer();
        _scrollViewer = viewer;

        if (_scrollViewer is not null)
        {
            List.LayoutUpdated -= OnListLayoutUpdated;
            _scrollViewer.ViewChanged += OnScrollViewerViewChanged;
            SyncQuickActions();
        }
    }

    private void DetachScrollViewer()
    {
        if (_scrollViewer is null)
        {
            return;
        }

        _scrollViewer.ViewChanged -= OnScrollViewerViewChanged;
        _scrollViewer = null;
    }

    private void OnScrollViewerViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        SyncQuickActions();

        if (!e.IsIntermediate && _waitScrollEndForFlash && _pendingFlashRow is { } row)
        {
            _waitScrollEndForFlash = false;
            if (TryStartLocateFlash(row))
            {
                CancelPendingFlash();
            }
        }
    }

    private void SyncQuickActions()
    {
        var offset = _scrollViewer?.VerticalOffset ?? 0;
        var state = TrackListQuickActions.Evaluate(ShowQuickActions, Rows.Count, _currentIndex, offset);
        if (state == _quickActionState) return;
        _quickActionState = state;

        QuickActionsBar.Visibility = state.IsBarVisible ? Visibility.Visible : Visibility.Collapsed;
        ScrollToTopButton.IsEnabled = state.CanScrollTop;
        LocateCurrentButton.IsEnabled = state.CanLocateCurrent;
    }

    private void OnScrollToTopClick(object sender, RoutedEventArgs e)
    {
        EnsureScrollViewerAttached();
        _scrollViewer?.ChangeView(null, 0, null, disableAnimation: !AppMotion.IsEnabled);
    }

    private void OnLocateCurrentClick(object sender, RoutedEventArgs e)
    {
        var targetIndex = _currentIndex;
        if (targetIndex < 0 || targetIndex >= Rows.Count)
        {
            return;
        }

        var targetRow = Rows[targetIndex];
        EnsureScrollViewerAttached();

        var animatedScroll = false;
        if (ScrollRowToCenter(targetIndex, disableAnimation: !AppMotion.IsEnabled, out var moved))
        {
            animatedScroll = moved && AppMotion.IsEnabled;
        }
        else
        {
            List.ScrollIntoView(targetRow, ScrollIntoViewAlignment.Default);
            animatedScroll = AppMotion.IsEnabled;
        }

        ScheduleLocateFlash(targetRow, waitForScrollEnd: animatedScroll);
    }

    private bool ScrollRowToCenter(int targetIndex, bool disableAnimation, out bool moved)
    {
        moved = false;

        if (_scrollViewer is not { } scroll
            || List.ItemsPanelRoot is not ItemsStackPanel panel
            || Rows.Count == 0
            || scroll.ViewportHeight <= 0)
        {
            return false;
        }

        var anchorIndex = panel.FirstVisibleIndex;
        if (anchorIndex < 0 || List.ContainerFromIndex(anchorIndex) is not FrameworkElement anchorRow)
        {
            return false;
        }

        var pitch = anchorRow.ActualHeight + anchorRow.Margin.Top + anchorRow.Margin.Bottom;
        if (!double.IsFinite(pitch) || pitch <= 0)
        {
            return false;
        }

        var anchorTop = anchorRow.TransformToVisual(panel).TransformPoint(default).Y;
        var offset = TrackListQuickActions.ComputeCenterOffset(
            targetIndex,
            Rows.Count,
            anchorIndex,
            anchorTop,
            pitch,
            scroll.ViewportHeight,
            scroll.ScrollableHeight);

        if (offset is null)
        {
            return false;
        }

        moved = Math.Abs(offset.Value - scroll.VerticalOffset) > TrackListQuickActions.TopOffsetTolerance;
        if (moved)
        {
            scroll.ChangeView(null, offset.Value, null, disableAnimation);
        }

        return true;
    }

    private void ScheduleLocateFlash(TrackRow row, bool waitForScrollEnd)
    {
        CancelPendingFlash();
        StopLocateFlash();

        _pendingFlashRow = row;
        _waitScrollEndForFlash = waitForScrollEnd;
        _pendingFlashRetries = FlashRetryLimit;

        if (!waitForScrollEnd && TryStartLocateFlash(row))
        {
            CancelPendingFlash();
            return;
        }

        if (DispatcherQueue is not { } dispatcher)
        {
            CancelPendingFlash();
            return;
        }

        _flashWaitTimer ??= CreateFlashWaitTimer(dispatcher);
        _flashWaitTimer.Start();
    }

    private DispatcherQueueTimer CreateFlashWaitTimer(DispatcherQueue dispatcher)
    {
        var timer = dispatcher.CreateTimer();
        timer.Interval = FlashRetryInterval;
        timer.IsRepeating = true;
        timer.Tick += OnFlashWaitTick;
        return timer;
    }

    private void OnFlashWaitTick(DispatcherQueueTimer sender, object args)
    {
        if (_pendingFlashRow is null || !IsLoaded)
        {
            CancelPendingFlash();
            return;
        }

        _pendingFlashRetries--;

        // 等待平滑滚动停稳后再闪烁，但兜底防止 ViewChanged 未按预期到来。
        if (_waitScrollEndForFlash && _pendingFlashRetries > 3)
        {
            return;
        }

        _waitScrollEndForFlash = false;
        if (TryStartLocateFlash(_pendingFlashRow) || _pendingFlashRetries <= 0)
        {
            CancelPendingFlash();
        }
    }

    private void CancelPendingFlash()
    {
        _flashWaitTimer?.Stop();
        _pendingFlashRow = null;
        _waitScrollEndForFlash = false;
        _pendingFlashRetries = 0;
    }

    private bool TryStartLocateFlash(TrackRow row)
    {
        if (List.ContainerFromItem(row) is not ListViewItem container)
        {
            return false;
        }

        if (FindDescendantByName<Border>(container, "LocateFlashLayer") is not { } layer)
        {
            return false;
        }

        StartLocateFlash(row, layer);
        return true;
    }

    private void StartLocateFlash(TrackRow row, Border layer)
    {
        StopLocateFlash();
        _flashingRow = row;
        _flashingLayer = layer;

        if (!AppMotion.IsEnabled)
        {
            // 系统关闭动画时给出短暂静态高亮后归零。
            layer.Opacity = 0.85;
            if (DispatcherQueue is { } dispatcher)
            {
                _staticFlashTimer ??= CreateStaticFlashTimer(dispatcher);
                _staticFlashTimer.Start();
            }

            return;
        }

        // 用 XAML Storyboard 直接驱动 UIElement.Opacity，避免 XAML 与 Composition Opacity 互相覆盖。
        var animation = new DoubleAnimationUsingKeyFrames
        {
            FillBehavior = FillBehavior.Stop,
        };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0 });
        animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(160), Value = 0.95 });
        animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(420), Value = 0.25 });
        animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(640), Value = 0.85 });
        animation.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(1050), Value = 0 });

        Storyboard.SetTarget(animation, layer);
        Storyboard.SetTargetProperty(animation, nameof(UIElement.Opacity));

        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Completed += OnFlashStoryboardCompleted;

        _flashStoryboard = storyboard;
        storyboard.Begin();
    }

    private DispatcherQueueTimer CreateStaticFlashTimer(DispatcherQueue dispatcher)
    {
        var timer = dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(450);
        timer.IsRepeating = false;
        timer.Tick += (sender, _) =>
        {
            sender.Stop();
            StopLocateFlash();
        };
        return timer;
    }

    private void OnFlashStoryboardCompleted(object? sender, object e)
    {
        if (!ReferenceEquals(sender, _flashStoryboard))
        {
            return;
        }

        StopLocateFlash();
    }

    private void StopLocateFlash()
    {
        _staticFlashTimer?.Stop();

        if (_flashStoryboard is not null)
        {
            _flashStoryboard.Completed -= OnFlashStoryboardCompleted;
            _flashStoryboard.Stop();
            _flashStoryboard = null;
        }

        if (_flashingLayer is not null)
        {
            ResetFlashLayer(_flashingLayer);
            _flashingLayer = null;
        }

        _flashingRow = null;
    }

    private static void ResetFlashLayer(Border layer)
    {
        layer.Opacity = 0;
    }

    private static T? FindDescendant<T>(DependencyObject? node)
        where T : DependencyObject
    {
        if (node is null)
        {
            return null;
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    private static T? FindDescendantByName<T>(DependencyObject? node, string name)
        where T : FrameworkElement
    {
        if (node is null)
        {
            return null;
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T match && match.Name == name)
            {
                return match;
            }

            if (FindDescendantByName<T>(child, name) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    // ── 行交互 ──────────────────────────────────────────────────────────────

    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e) => SetPointerOver(sender, true);

    private void OnRowPointerExited(object sender, PointerRoutedEventArgs e) => SetPointerOver(sender, false);

    private static void SetPointerOver(object sender, bool value)
    {
        if (sender is FrameworkElement { DataContext: TrackRow row })
        {
            row.IsPointerOver = value;
        }
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        // 选择保存在列表中，容器换行时只同步这一个数据项。
        if (args.Item is TrackRow row)
        {
            if (args.InRecycleQueue)
            {
                if (ReferenceEquals(row, _reorderMenuRow)) CloseReorderMenu();
                row.IsPointerOver = false;
                row.IsMenuOpen = false;
            }
            else SyncRow(row);
        }

        if (_flashingLayer is not null && args.ItemContainer is ListViewItem container
            && (args.InRecycleQueue || !ReferenceEquals(args.Item, _flashingRow))
            && ReferenceEquals(_flashingLayer, FindDescendantByName<Border>(container, "LocateFlashLayer")))
            StopLocateFlash();
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not TrackRow row)
        {
            return;
        }

        // 多选态下点行是勾选，不是播放 —— 这里不抛 TrackInvoked，
        // 否则页面收到会走成「播这一首」，勾选变成误播。
        if (IsSelectionMode)
        {
            ToggleSelection(row);
            return;
        }

        // 无音源行不进入播放路径。多选态仍可勾选，批量移出还要用得上。
        if (row.Source.IsUnavailable)
        {
            _actions?.ShowNotice("这首歌暂时没有音源。", NoticeSeverity.Informational);
            return;
        }

        if (TrackInvoked is not null)
            CoverDropAnimation.Request(List.ContainerFromItem(row) as FrameworkElement, row.Source.Id);
        TrackInvoked?.Invoke(this, row.Source);
    }

    // ── 选择 ────────────────────────────────────────────────────────────────

    private static void OnIsSelectionModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TrackListView)d).ApplySelectionMode();

    /// <summary>进出多选都清空选择，只刷新已实现的行。</summary>
    private void ApplySelectionMode()
    {
        _selected.Clear();
        SyncRealizedRows();
        SyncSelectionState();
    }

    private void ToggleSelection(TrackRow row)
    {
        if (!_selected.Remove(row))
        {
            _selected.Add(row);
        }

        row.IsSelected = _selected.Contains(row);
        SyncSelectionState();
    }

    /// <summary>把计数、「是不是全选」刷出去，并通知订阅方。</summary>
    private static void OnIsReorderingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TrackListView)d).ApplyReorderingMode();

    private void ApplyReorderingMode()
    {
        var on = IsReordering;
        if (on && IsSelectionMode)
        {
            IsSelectionMode = false;
        }

        List.CanReorderItems = on;
        List.AllowDrop = on;
        List.IsItemClickEnabled = !on;
        _pendingDragOldIndex = -1;
        _pendingDragRow = null;

        if (!on) CloseReorderMenu();
        SyncRealizedRows();
    }

    private void OnRowsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_syncingRows || !IsReordering)
        {
            return;
        }

        if (e.Action == NotifyCollectionChangedAction.Remove && e.OldItems is { Count: 1 } && e.OldItems[0] is TrackRow removed)
        {
            _pendingDragOldIndex = e.OldStartingIndex;
            _pendingDragRow = removed;
            return;
        }

        if (e.Action == NotifyCollectionChangedAction.Add
            && _pendingDragRow is not null
            && e.NewItems is { Count: 1 }
            && ReferenceEquals(e.NewItems[0], _pendingDragRow))
        {
            var oldIndex = _pendingDragOldIndex;
            var newIndex = e.NewStartingIndex;
            _pendingDragOldIndex = -1;
            _pendingDragRow = null;

            RefreshMovedRange(oldIndex, newIndex);

            if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
            {
                _syncingFromDrag = true;
                try
                {
                    TrackMoved?.Invoke(this, (oldIndex, newIndex));
                }
                finally
                {
                    _syncingFromDrag = false;
                }
            }
        }
    }

    private void RefreshMovedRange(int oldIndex, int newIndex)
    {
        var first = Math.Min(oldIndex, newIndex);
        var last = Math.Max(oldIndex, newIndex);
        if (first < 0 || last >= Rows.Count) return;
        var current = _nowPlaying?.CurrentTrackId;
        if (_currentIndex >= first && _currentIndex <= last) _currentIndex = -1;
        for (var i = first; i <= last; i++)
        {
            Rows[i].Ordinal = i + 1;
            if (_currentIndex < 0 && Rows[i].Source.Id == current) _currentIndex = i;
        }
    }

    private void OnReorderMenuClick(object sender, RoutedEventArgs args)
    {
        if (!IsReordering || sender is not Button { DataContext: TrackRow row } button) return;
        _reorderMenu ??= CreateReorderMenu();
        _reorderMenuRow = row;
        _reorderMenu.ShowAt(button);
    }

    private MenuFlyout CreateReorderMenu()
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        menu.Closed += (_, _) => _reorderMenuRow = null;
        AddItem("置顶", "\uE898", TrackMoveDirection.Top);
        AddItem("上移", "\uE74A", TrackMoveDirection.Up);
        AddItem("下移", "\uE74B", TrackMoveDirection.Down);
        AddItem("置底", "\uE896", TrackMoveDirection.Bottom);
        return menu;

        void AddItem(string text, string glyph, TrackMoveDirection direction)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) =>
            {
                if (IsReordering && _reorderMenuRow is { } row)
                    TrackQuickMoveRequested?.Invoke(this, (row.Source, direction));
            };
            menu.Items.Add(item);
        }
    }

    private void CloseReorderMenu()
    {
        _reorderMenuRow = null;
        _reorderMenu?.Hide();
    }

    private void SyncSelectionState()
    {
        SelectionCount = _selected.Count;
        IsAllSelected = Rows.Count > 0 && _selected.Count == Rows.Count;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
