using Bowen.WinUI.Services;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 曲目行尾的「更多」按钮。行模板只给它一个 <see cref="Row"/>，其余自洽。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要做成控件</b>：行模板有三份（共享列表、搜索页综合结果、榜单预览），
/// 把按钮与菜单写进每一份就是三份要同步的复制品。
/// </para>
/// <para>
/// <b>菜单内容不在这里</b>：各项动作与「选歌单」两个面板在 <see cref="TrackActionsMenu"/> 里，
/// 与歌词页底部那颗「更多」共用同一份。本控件只负责「行」的那一半 —— 悬停显隐、
/// 以及容器回收时的清理。
/// </para>
/// <para>
/// <b>服务走 App 资源</b>：控件是 XAML 实例化的，构造函数拿不到 DI 容器 ——
/// 与 <c>TrackListView.NowPlaying</c> 同一处例外。
/// </para>
/// <para>
/// <b>已知取舍</b>：按钮只在悬停时出现，键盘用户 Tab 到行上看不到它，也就无法用键盘打开菜单。
/// 这是按用户要求做的取舍，不是遗漏。
/// </para>
/// </remarks>
public sealed partial class TrackMoreButton : UserControl
{
    private TrackActionsService? _service;
    private TrackActionsMenu? _menu;
    private FrameworkElement? _subscribedContextTarget;

    public TrackMoreButton()
    {
        InitializeComponent();
        Loaded += (_, _) => { EnsureService(); SubscribeContextTarget(); };
        Unloaded += (_, _) => { UnsubscribeContextTarget(); MoreFlyout.Hide(); ReleaseMenu(); };
    }

    public static readonly DependencyProperty ContextTargetProperty = DependencyProperty.Register(
        nameof(ContextTarget),
        typeof(FrameworkElement),
        typeof(TrackMoreButton),
        new PropertyMetadata(null, OnContextTargetChanged));

    public FrameworkElement? ContextTarget
    {
        get => (FrameworkElement?)GetValue(ContextTargetProperty);
        set => SetValue(ContextTargetProperty, value);
    }

    private static void OnContextTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var button = (TrackMoreButton)d;
        button.UnsubscribeContextTarget();
        button.MoreFlyout.Hide();
        button.ReleaseMenu();
        if (button.IsLoaded) button.SubscribeContextTarget();
    }

    private void SubscribeContextTarget()
    {
        if (ContextTarget is not { } target || _subscribedContextTarget == target) return;
        UnsubscribeContextTarget();
        _subscribedContextTarget = target;
        target.ContextRequested += OnContextRequested;
        target.ContextCanceled += OnContextCanceled;
    }

    private void UnsubscribeContextTarget()
    {
        if (_subscribedContextTarget is not { } target) return;
        target.ContextRequested -= OnContextRequested;
        target.ContextCanceled -= OnContextCanceled;
        _subscribedContextTarget = null;
    }

    // 手势升级为操作（如按住后滑动）时会触发 ContextCanceled；
    // 手动 ShowAt 的宿主按文档约定收到它就得收起菜单，否则菜单会残留在行上。
    private void OnContextCanceled(UIElement sender, RoutedEventArgs args) => MoreFlyout.Hide();

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (args.Handled || sender is not FrameworkElement target || target != _subscribedContextTarget
            || Row is not { } row || row.IsReordering || row.IsSelectionMode || row.IsUnavailable
            || EnsureService() is null) return;

        if (!row.IsMenuOpen)
        {
            var options = new FlyoutShowOptions();
            if (args.TryGetPosition(target, out var position)) options.Position = position;
            MoreFlyout.ShowAt(target, options);
        }
        args.Handled = true;
    }

    /// <summary>这一行对应的数据。</summary>
    public static readonly DependencyProperty RowProperty = DependencyProperty.Register(
        nameof(Row),
        typeof(TrackRow),
        typeof(TrackMoreButton),
        new PropertyMetadata(null, OnRowChanged));

    /// <summary>菜单的状态与动作，只在菜单打开期间持有。</summary>
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel),
        typeof(TrackActionsViewModel),
        typeof(TrackMoreButton),
        new PropertyMetadata(null));

    public TrackRow? Row
    {
        get => (TrackRow?)GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    public TrackActionsViewModel? ViewModel
    {
        get => (TrackActionsViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private static void OnRowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var button = (TrackMoreButton)d;

        // 容器被回收去装别的曲目时，旧那一行的菜单必须关掉并清掉「开着」——
        // 否则菜单会挂在新曲目上，或者旧行的按钮再也不消失。
        if (e.OldValue is TrackRow previous)
        {
            previous.IsMenuOpen = false;
        }

        button.MoreFlyout.Hide();

        button.ReleaseMenu();
    }

    private TrackActionsService? EnsureService()
    {
        if (_service is not null)
        {
            return _service;
        }

        _service = Application.Current.Resources["BowenTrackActions"] as TrackActionsService;

        // 拿不到服务就整个收起来：留一个点不动的按钮比没有它更糟。
        if (_service is null)
        {
            Visibility = Visibility.Collapsed;
        }

        return _service;
    }

    private void OnFlyoutOpening(object? sender, object e)
    {
        if (Row is not { } row || EnsureService() is not { } service) return;
        row.IsMenuOpen = true;
        ViewModel = service.Create(row.Source);
        _menu = new TrackActionsMenu { ViewModel = ViewModel };
        _menu.CloseRequested += OnMenuCloseRequested;
        MoreFlyout.Content = _menu;
        _menu.Initialize();
    }

    private void OnFlyoutClosed(object? sender, object e)
    {
        if (Row is { } row)
        {
            row.IsMenuOpen = false;
        }

        ReleaseMenu();
    }

    private void ReleaseMenu()
    {
        if (_menu is not null)
        {
            _menu.CloseRequested -= OnMenuCloseRequested;
            _menu.Reset();
            MoreFlyout.Content = null;
            _menu.ViewModel = null;
            _menu = null;
        }
        ViewModel = null;
        if (Row is { } row) row.IsMenuOpen = false;
    }

    /// <summary>菜单里的某个动作要求关窗。它是内容控件，拿不到这个 Flyout，只能往上抛。</summary>
    private void OnMenuCloseRequested(object? sender, EventArgs e) => MoreFlyout.Hide();
}
