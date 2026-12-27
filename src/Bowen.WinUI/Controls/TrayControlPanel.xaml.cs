using System.ComponentModel;
using Bowen.Core.Models;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using ICompositionSupportsSystemBackdrop = Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 托盘「效率面板」的内容：正在播放、转台、音量、主题、音效/音质/队列、底部动作。
/// </summary>
/// <remarks>
/// <para>
/// <b>尺寸固定</b>：托盘库的 SecondWindow 只在弹出那一刻量一次窗口，所以根元素写死宽高，
/// 两个页签共用同一块固定高区域。改高度时要同步改 <see cref="MainWindow"/> 里
/// <c>TrayPanelItemStyle</c> 的 <c>MinHeight</c>，否则库强写的 <c>Height=32</c> 会裁掉内容。
/// </para>
/// <para>
/// <b>面板内不许再开 Flyout</b>：SecondWindow 是独立窗口，二级弹层会让它失活并被收起。
/// 音效、音质、队列因此全部内联。
/// </para>
/// </remarks>
public sealed partial class TrayControlPanel : UserControl
{
    private PlayerViewModel? _seekingPlayer;
    private long? _seekingTrackId;

    public TrayControlPanel()
    {
        InitializeComponent();

        // 托盘库在面板这一项上挂了「Tapped 即收起」。子控件（按钮、滑块、列表项）
        // 可能先一步把事件标成 Handled，模板根上的处理器就收不到；这里用
        // handledEventsToo 再兜一层，保证事件不会冒到菜单项那一层。
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnPanelPointerPressed), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler(OnPanelPointerPressed), true);
        AddHandler(TappedEvent, new TappedEventHandler(OnPanelTapped), true);

        PositionSlider.AddHandler(PointerPressedEvent, new PointerEventHandler(OnProgressPressed), true);
        PositionSlider.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnProgressReleased), true);
        PositionSlider.AddHandler(PointerCanceledEvent, new PointerEventHandler(OnProgressCanceled), true);
        PositionSlider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnProgressCaptureLost), true);

        Loaded += (_, _) =>
        {
            Bindings.Update();
            ApplyHostTheme();
            // 面板可能上次就关在队列页：重新打开时不会走 OnQueueTabClick，
            // 这里补一次队列状态与当前行的定位。
            if (IsQueueTab) ShowQueue();
        };

        // 面板收起后不再让队列为这块不可见区域重建。
        Unloaded += (_, _) =>
        {
            CancelSeek();
            ShowVolume(false);
            SetQueueTabActive(false);
        };
    }

    private void OnProgressPressed(object sender, PointerRoutedEventArgs e)
    {
        if (Player is not { HasTrack: true, DurationSeconds: > 0 } player) return;
        _seekingPlayer = player;
        _seekingTrackId = player.CurrentTrackId;
        player.IsSeeking = true;
    }

    private void OnProgressReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_seekingPlayer is not { } player) return;
        if (player != Player || player.CurrentTrackId != _seekingTrackId)
        {
            CancelSeek();
            return;
        }

        _seekingPlayer = null;
        _ = player.SeekToAsync(PositionSlider.Value);
    }

    private void OnProgressCanceled(object sender, PointerRoutedEventArgs e) => CancelSeek();

    private void OnProgressCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        // 原生滑块可能在 PointerReleased 冒泡前释放捕获。
        if (_seekingPlayer != null) DispatcherQueue.TryEnqueue(CancelSeek);
    }

    private void CancelSeek()
    {
        if (_seekingPlayer is not { } player) return;
        _seekingPlayer = null;
        player.IsSeeking = false;
        PositionSlider.Value = Player?.PositionSeconds ?? 0;
    }

    private void OnPanelPointerPressed(object sender, PointerRoutedEventArgs e) =>
        e.Handled = true;

    private void OnPanelTapped(object sender, TappedRoutedEventArgs e) =>
        e.Handled = true;

    public static readonly DependencyProperty PlayerProperty = DependencyProperty.Register(
        nameof(Player),
        typeof(PlayerViewModel),
        typeof(TrayControlPanel),
        new PropertyMetadata(null, OnInputChanged));

    public static readonly DependencyProperty EffectsProperty = DependencyProperty.Register(
        nameof(Effects),
        typeof(AudioEffectsViewModel),
        typeof(TrayControlPanel),
        new PropertyMetadata(null, OnInputChanged));

    public static readonly DependencyProperty QueueProperty = DependencyProperty.Register(
        nameof(Queue),
        typeof(PlayQueueViewModel),
        typeof(TrayControlPanel),
        new PropertyMetadata(null, OnInputChanged));

    public static readonly DependencyProperty ThemeProperty = DependencyProperty.Register(
        nameof(Theme),
        typeof(ThemeViewModel),
        typeof(TrayControlPanel),
        new PropertyMetadata(null, OnInputChanged));

    public static readonly DependencyProperty MiniPlayerProperty = DependencyProperty.Register(
        nameof(MiniPlayer),
        typeof(MiniPlayerViewModel),
        typeof(TrayControlPanel),
        new PropertyMetadata(null, OnInputChanged));

    public static readonly DependencyProperty DesktopLyricsProperty = DependencyProperty.Register(
        nameof(DesktopLyrics),
        typeof(DesktopLyricsViewModel),
        typeof(TrayControlPanel),
        new PropertyMetadata(null, OnInputChanged));

    public static readonly DependencyProperty PanelTabProperty = DependencyProperty.Register(
        nameof(PanelTab),
        typeof(int),
        typeof(TrayControlPanel),
        new PropertyMetadata(0, OnInputChanged));

    private static void OnInputChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var panel = (TrayControlPanel)sender;

        if (args.Property == ThemeProperty)
        {
            panel.ObserveTheme(args.NewValue as ThemeViewModel);
        }

        // 这些绑定默认是 OneTime：依赖属性换了实例或页签变了，必须手动重算一次。
        panel.Bindings.Update();
    }

    private ThemeViewModel? _observedTheme;
    private ThemedAcrylicBackdrop? _hostBackdrop;

    private void ObserveTheme(ThemeViewModel? theme)
    {
        if (_observedTheme is not null)
        {
            _observedTheme.PropertyChanged -= OnThemePropertyChanged;
        }

        _observedTheme = theme;

        if (theme is not null)
        {
            theme.PropertyChanged += OnThemePropertyChanged;
        }
    }

    private void OnThemePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ThemeViewModel.ActualTheme))
        {
            ApplyHostTheme();
        }
    }

    /// <summary>
    /// 把托盘库自建的 <see cref="Popup"/>、<see cref="MenuFlyoutPresenter"/> 及其系统背板对齐到外壳实际主题。
    /// </summary>
    /// <remarks>
    /// <para>
    /// WinUI 的 <see cref="MenuFlyout"/> 打开时把默认背板挂在外层 <see cref="Popup.SystemBackdrop"/> 上；
    /// 仅在已打开后替换 <see cref="MenuFlyoutPresenter.SystemBackdrop"/> 不会同步到当前 <see cref="Popup"/>，
    /// 要等下次重新打开才生效。且内置 <see cref="DesktopAcrylicBackdrop"/> 通过
    /// <c>GetDefaultSystemBackdropConfiguration</c> 读取 SecondWindow 根部主题，切主题时容易读到旧值。
    /// </para>
    /// <para>
    /// 这里使用显式驱动 <see cref="DesktopAcrylicController"/> 的自定义背板，直接挂到外层
    /// <see cref="Popup"/>（并同步到 presenter 供重开复用），按 <see cref="ThemeViewModel.ActualTheme"/>
    /// 显式提交 <see cref="SystemBackdropConfiguration.Theme"/>。
    /// </para>
    /// </remarks>
    private void ApplyHostTheme()
    {
        if (Theme is not { } theme)
        {
            return;
        }

        var targetTheme = theme.ActualTheme;
        if (targetTheme == ElementTheme.Default)
        {
            return;
        }

        if (XamlRoot?.Content is FrameworkElement root && root.RequestedTheme != targetTheme)
        {
            root.RequestedTheme = targetTheme;
        }

        if (RequestedTheme != targetTheme)
        {
            RequestedTheme = targetTheme;
        }

        var presenter = FindHostPresenter();
        if (presenter is null)
        {
            return;
        }

        if (presenter.RequestedTheme != targetTheme)
        {
            presenter.RequestedTheme = targetTheme;
        }

        var popup = FindHostPopup(presenter);
        if (popup is not null && popup.RequestedTheme != targetTheme)
        {
            popup.RequestedTheme = targetTheme;
        }

        if (!DesktopAcrylicController.IsSupported())
        {
            return;
        }

        if (_hostBackdrop is null)
        {
            _hostBackdrop = new ThemedAcrylicBackdrop(targetTheme);
        }
        else
        {
            _hostBackdrop.SetTheme(targetTheme);
        }

        if (!ReferenceEquals(presenter.SystemBackdrop, _hostBackdrop))
        {
            presenter.SystemBackdrop = _hostBackdrop;
        }

        if (popup is not null && !ReferenceEquals(popup.SystemBackdrop, _hostBackdrop))
        {
            popup.SystemBackdrop = _hostBackdrop;
        }
    }

    private MenuFlyoutPresenter? FindHostPresenter()
    {
        for (var node = VisualTreeHelper.GetParent(this);
             node is not null;
             node = VisualTreeHelper.GetParent(node))
        {
            if (node is MenuFlyoutPresenter presenter)
            {
                return presenter;
            }
        }

        return null;
    }

    private Popup? FindHostPopup(MenuFlyoutPresenter presenter)
    {
        if (XamlRoot is not { } root)
        {
            return null;
        }

        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
        {
            if (popup.Child is not null && IsSameOrDescendant(presenter, popup.Child))
            {
                return popup;
            }
        }

        return null;
    }

    private static bool IsSameOrDescendant(DependencyObject target, DependencyObject ancestor)
    {
        for (var node = (DependencyObject?)target;
             node is not null;
             node = VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 由应用显式控制明暗主题的桌面亚克力背板，避免 SecondWindow 切主题时读到过期默认配置。
    /// </summary>
    private sealed class ThemedAcrylicBackdrop : SystemBackdrop
    {
        private sealed record TargetEntry(
            ICompositionSupportsSystemBackdrop Target,
            DesktopAcrylicController Controller,
            SystemBackdropConfiguration Configuration);

        private readonly List<TargetEntry> _targets = [];
        private ElementTheme _theme;

        public ThemedAcrylicBackdrop(ElementTheme initialTheme) => _theme = initialTheme;

        public void SetTheme(ElementTheme theme)
        {
            _theme = theme;
            foreach (var entry in _targets)
            {
                ApplyConfiguration(entry);
            }
        }

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(connectedTarget, xamlRoot);

            RemoveTarget(connectedTarget);

            var controller = new DesktopAcrylicController();
            controller.AddSystemBackdropTarget(connectedTarget);

            var defaults = GetDefaultSystemBackdropConfiguration(connectedTarget, xamlRoot);
            var configuration = new SystemBackdropConfiguration
            {
                IsInputActive = true,
                IsHighContrast = defaults.IsHighContrast,
                HighContrastBackgroundColor = defaults.HighContrastBackgroundColor,
                Theme = ToBackdropTheme(_theme),
            };
            controller.SetSystemBackdropConfiguration(configuration);
            _targets.Add(new TargetEntry(connectedTarget, controller, configuration));
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop connectedTarget)
        {
            base.OnTargetDisconnected(connectedTarget);
            RemoveTarget(connectedTarget);
        }

        protected override void OnDefaultSystemBackdropConfigurationChanged(
            ICompositionSupportsSystemBackdrop target,
            XamlRoot xamlRoot)
        {
            var entry = FindTarget(target);
            if (entry is null)
            {
                return;
            }

            // 同步系统高对比度等状态，但主题始终以应用显式指定的值为准。
            var defaults = GetDefaultSystemBackdropConfiguration(target, xamlRoot);
            entry.Configuration.IsHighContrast = defaults.IsHighContrast;
            entry.Configuration.HighContrastBackgroundColor = defaults.HighContrastBackgroundColor;
            ApplyConfiguration(entry);
        }

        private TargetEntry? FindTarget(ICompositionSupportsSystemBackdrop target)
        {
            for (var i = 0; i < _targets.Count; i++)
            {
                if (Equals(_targets[i].Target, target))
                {
                    return _targets[i];
                }
            }

            return null;
        }

        private void RemoveTarget(ICompositionSupportsSystemBackdrop target)
        {
            for (var i = _targets.Count - 1; i >= 0; i--)
            {
                if (Equals(_targets[i].Target, target))
                {
                    _targets[i].Controller.Dispose();
                    _targets.RemoveAt(i);
                }
            }
        }

        private void ApplyConfiguration(TargetEntry entry)
        {
            entry.Configuration.IsInputActive = true;
            entry.Configuration.Theme = ToBackdropTheme(_theme);
            entry.Controller.SetSystemBackdropConfiguration(entry.Configuration);
        }

        private static SystemBackdropTheme ToBackdropTheme(ElementTheme theme) => theme switch
        {
            ElementTheme.Dark => SystemBackdropTheme.Dark,
            ElementTheme.Light => SystemBackdropTheme.Light,
            _ => SystemBackdropTheme.Default,
        };
    }

    public PlayerViewModel? Player
    {
        get => (PlayerViewModel?)GetValue(PlayerProperty);
        set => SetValue(PlayerProperty, value);
    }

    public AudioEffectsViewModel? Effects
    {
        get => (AudioEffectsViewModel?)GetValue(EffectsProperty);
        set => SetValue(EffectsProperty, value);
    }

    public PlayQueueViewModel? Queue
    {
        get => (PlayQueueViewModel?)GetValue(QueueProperty);
        set => SetValue(QueueProperty, value);
    }

    public ThemeViewModel? Theme
    {
        get => (ThemeViewModel?)GetValue(ThemeProperty);
        set => SetValue(ThemeProperty, value);
    }

    public MiniPlayerViewModel? MiniPlayer
    {
        get => (MiniPlayerViewModel?)GetValue(MiniPlayerProperty);
        set => SetValue(MiniPlayerProperty, value);
    }

    public DesktopLyricsViewModel? DesktopLyrics
    {
        get => (DesktopLyricsViewModel?)GetValue(DesktopLyricsProperty);
        set => SetValue(DesktopLyricsProperty, value);
    }

    /// <summary>0 音效 / 1 播放列表。</summary>
    public int PanelTab
    {
        get => (int)GetValue(PanelTabProperty);
        set => SetValue(PanelTabProperty, value);
    }

    public bool IsEffectsTab => PanelTab == 0;

    public bool IsQueueTab => PanelTab == 1;

    /// <summary>设置要把主窗口带回前台，由宿主执行现有的 OpenSettings。</summary>
    public event EventHandler? SettingsRequested;

    public event EventHandler? RestartRequested;

    public event EventHandler? ExitRequested;

    private void OnEffectsTabClick(object sender, RoutedEventArgs e)
    {
        SetQueueTabActive(false);
        PanelTab = 0;
    }

    private void OnQueueTabClick(object sender, RoutedEventArgs e)
    {
        PanelTab = 1;
        ShowQueue();
    }

    /// <summary>
    /// 队列页显示出来：同步「面板开着」状态，并把当前播放那一行滚进可视区。
    /// </summary>
    /// <remarks>
    /// 面板没有走主窗口抽屉的 <c>IsOpen</c>，必须单独告知队列「这里也开着」，
    /// 否则 <c>Rows</c> 不会随切歌刷新。切回本页时开关可能已经是 true，再强制补一次。
    /// </remarks>
    private void ShowQueue()
    {
        if (Queue is { } queue)
        {
            queue.IsTrayPanelOpen = true;
            queue.RefreshNow();
        }

        RevealCurrentRow();
    }

    /// <summary>
    /// 把正在播放那一行滚进可视区。
    /// </summary>
    /// <remarks>
    /// 页签刚切过来时列表还是 Collapsed，容器也还没生成，直接 <c>ScrollIntoView</c>
    /// 会落空。排到下一轮布局之后再滚；行对象在 <c>RefreshNow</c> 之后取，避免拿到被重建掉的旧行。
    /// </remarks>
    private void RevealCurrentRow()
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!IsQueueTab || Queue is not { } queue)
            {
                return;
            }

            foreach (var row in queue.Rows)
            {
                if (row.IsCurrent)
                {
                    // 页签刚切换时可视树还没走到这一页，先把布局赶出来，行容器才生成得出来。
                    QueueList.UpdateLayout();
                    QueueList.ScrollIntoView(row, ScrollIntoViewAlignment.Leading);
                    return;
                }
            }
        });
    }

    private void SetQueueTabActive(bool active)
    {
        if (Queue is { } queue)
        {
            queue.IsTrayPanelOpen = active;
        }
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e) =>
        Player?.ToggleFavoriteCommand.Execute(null);

    private void OnVolumeClick(object sender, RoutedEventArgs e)
    {
        CancelSeek();
        ShowVolume(VolumeRow.Visibility == Visibility.Collapsed);
    }

    private void ShowVolume(bool visible)
    {
        VolumeRow.Visibility = Formats.Visible(visible);
        ProgressRow.Visibility = Formats.VisibleWhenFalse(visible);
    }

    private void OnVolumeWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint(VolumeButton).Properties.MouseWheelDelta;
        if (delta == 0 || Player is not { } player) return;
        if (player.IsMuted && delta > 0) player.ToggleMute();
        player.Volume = Math.Clamp(player.Volume + Math.Sign(delta) * 5, 0, 100);
        e.Handled = true;
    }

    private void OnMuteClick(object sender, RoutedEventArgs e) => Player?.ToggleMute();

    private void OnThemeSystemClick(object sender, RoutedEventArgs e) => Theme?.Select(AppTheme.System);

    private void OnThemeLightClick(object sender, RoutedEventArgs e) => Theme?.Select(AppTheme.Light);

    private void OnThemeDarkClick(object sender, RoutedEventArgs e) => Theme?.Select(AppTheme.Dark);

    private void OnEffectsClassicClick(object sender, RoutedEventArgs e) =>
        Effects?.SelectedTabIndex = 0;

    private void OnEffectsEnhancedClick(object sender, RoutedEventArgs e) =>
        Effects?.SelectedTabIndex = 1;

    private void OnEffectsCustomClick(object sender, RoutedEventArgs e) =>
        Effects?.SelectedTabIndex = 2;

    private void OnPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // SelectedPreset 回写也会走到这里；已经选中的那一项不要再执行一次，
        // SelectPreset 的语义是「再点一次取消」。
        if (e.AddedItems.Count > 0 &&
            e.AddedItems[0] is AudioEffectPresetItem { IsSelected: false } item)
        {
            Effects?.SelectPresetCommand.Execute(item);
        }
    }

    private void OnCustomPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 与内置预设同一套去重逻辑：只有用户主动选中的未选中项才下命令。
        if (e.AddedItems.Count > 0 &&
            e.AddedItems[0] is CustomEqPresetItem { IsSelected: false } item)
        {
            Effects?.SelectCustomPresetCommand.Execute(item);
        }
    }

    private void OnStandardQualityClick(object sender, RoutedEventArgs e) =>
        _ = Player?.SwitchQualityAsync(AudioQuality.Standard);

    private void OnHighQualityClick(object sender, RoutedEventArgs e) =>
        _ = Player?.SwitchQualityAsync(AudioQuality.High);

    private void OnLosslessQualityClick(object sender, RoutedEventArgs e) =>
        _ = Player?.SwitchQualityAsync(AudioQuality.Lossless);

    private void OnQueueClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PlayQueueRow row)
        {
            Queue?.Play(row.Position);
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void OnRestartClick(object sender, RoutedEventArgs e) =>
        RestartRequested?.Invoke(this, EventArgs.Empty);

    private void OnExitClick(object sender, RoutedEventArgs e) =>
        ExitRequested?.Invoke(this, EventArgs.Empty);
}
