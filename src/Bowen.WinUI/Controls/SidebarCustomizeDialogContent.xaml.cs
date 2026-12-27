using System.Globalization;
using System.Numerics;
using Bowen.Core.Models;
using Bowen.WinUI.Media;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 「自定义侧栏」对话框内容：管理已固定项排序与增删，支持常用功能、关注歌手与最近常听歌手。
/// 每次增删或调序即时保存并刷新侧栏。
/// </summary>
public sealed partial class SidebarCustomizeDialogContent : UserControl
{
    private const int MaxDisplayedArtists = 6;
    private const double DragThreshold = 4;
    private const float GhostLift = 24;
    private const float GhostLiftScale = 1.03f;
    private static readonly TimeSpan SlotShiftDuration = TimeSpan.FromMilliseconds(140);

    private readonly SidebarShortcutsViewModel _viewModel;
    private readonly List<SidebarShortcut> _current;
    private readonly ThemeShadow _ghostShadow = new();
    private readonly InputSystemCursor _dragCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    private readonly SolidColorBrush _transparentBrush = new(Microsoft.UI.Colors.Transparent);

    private readonly Style _cardBorderStyle;
    private readonly Style _pinnedChipStyle;
    private readonly Style _pinnedPlaceholderStyle;
    private readonly Style _avatarBorderStyle;
    private readonly Style _badgeButtonStyle;
    private readonly Style _miniIconButtonStyle;
    private readonly Style _secondaryCaptionStyle;

    private readonly string _iconAdd;
    private readonly string _iconSubtract;
    private readonly string _iconDismiss;
    private readonly string _iconDragHandle;
    private readonly string _iconPerson;

    private readonly List<PinnedChipHandle> _pinnedChips = [];
    private readonly List<FeatureCardHandle> _featureCards = [];
    private readonly List<ArtistCardHandle> _followedCards = [];
    private readonly List<ArtistCardHandle> _frequentCards = [];

    private CancellationTokenSource? _cts;
    private bool _disposed;

    private IReadOnlyList<Artist> _followedArtists = [];
    private IReadOnlyList<FrequentArtist> _frequentArtists = [];
    private string _followedQuery = "";

    private uint? _dragPointerId;
    private Border? _dragChip;
    private SidebarShortcut? _dragItem;
    private int _dragFrom = -1;
    private int _dragSlot = -1;
    private Point _dragOrigin;
    private Point _grabOffset;
    private bool _dragging;

    private Size[] _dragSizes = new Size[SidebarSettings.MaxShortcuts];
    private Rect[] _baseRects = new Rect[SidebarSettings.MaxShortcuts];
    private Rect[] _slotRects = new Rect[SidebarSettings.MaxShortcuts];
    private double _dragPanelWidth;
    private int _dragCount;
    private bool _split = true;
    private double _pinnedItemWidth = 186;
    private double _pinnedItemHeight = 42;
    private double _artistAvatarSize = 32;

    public SidebarCustomizeDialogContent(SidebarShortcutsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        _viewModel = viewModel;
        _current = [.. viewModel.ConfiguredShortcuts];

        InitializeComponent();

        _cardBorderStyle = (Style)Resources["CardBorderStyle"];
        _pinnedChipStyle = (Style)Resources["PinnedChipBorderStyle"];
        _pinnedPlaceholderStyle = (Style)Resources["PinnedChipPlaceholderStyle"];
        _avatarBorderStyle = (Style)Resources["AvatarBorderStyle"];
        _badgeButtonStyle = (Style)Resources["BadgeButtonStyle"];
        _miniIconButtonStyle = (Style)Resources["MiniIconButtonStyle"];
        _secondaryCaptionStyle = (Style)Resources["SecondaryCaptionStyle"];

        _iconAdd = ResolveIconData("IconAdd");
        _iconSubtract = ResolveIconData("IconSubtract");
        _iconDismiss = ResolveIconData("IconDismiss");
        _iconDragHandle = ResolveIconData("IconDragHandle");
        _iconPerson = ResolveIconData("IconPerson");

        DragGhost.Shadow = _ghostShadow;
        DragGhost.Translation = new Vector3(0, 0, GhostLift);

        // 指针捕获挂在稳定的根容器上，避免手势在子元素间穿梭时丢失捕获。
        RootGrid.AddHandler(PointerMovedEvent, new PointerEventHandler(OnRootPointerMoved), true);
        RootGrid.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnRootPointerReleased), true);
        RootGrid.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnRootPointerCaptureLost), true);
        RootGrid.AddHandler(PointerCanceledEvent, new PointerEventHandler(OnRootPointerCanceled), true);

        FollowedSection.Visibility = _viewModel.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
        UpdateHeaderSummary();
        RebuildPinnedStrip();
        BuildFeaturesGrid();
        RebuildArtistGrids(rebuildFrequent: true);
        _ = LoadCandidatesAsync();

        Loaded += (_, _) => UpdateAdaptiveBounds(AppDialogs.GetViewportSize(XamlRoot));
    }

    /// <summary>用户点击了「常用功能」卡片主体，请求直接打开该页面并关闭对话框。</summary>
    public event EventHandler<string>? FeatureNavigateRequested;

    /// <summary>用户点击了歌手卡片主体，请求直接打开该歌手详情页并关闭对话框。</summary>
    public event EventHandler<Artist>? ArtistNavigateRequested;
    public event EventHandler? DoneRequested;

    private void OnDoneClick(object sender, RoutedEventArgs args) => DoneRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>幂等取消在途加载、刷盘并释放资源。</summary>
    public void DisposePending()
    {
        EndDrag(commitMove: false);
        ProtectedCursor = null;

        if (!_disposed)
        {
            _disposed = true;
            _dragCursor.Dispose();
            _ = Task.Run(_viewModel.FlushSettings);
        }

        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    public void UpdateAdaptiveBounds(Size viewport)
    {
        var layout = PanelLayout.Sidebar(viewport.Width, viewport.Height, _viewModel.IsSignedIn);
        if (RootGrid.Width == layout.Width && RootGrid.MaxHeight == layout.Height) return;

        EndDrag(commitMove: false);
        RootGrid.Width = layout.Width;
        // 候选项少时按内容收起，列表较长时只在栏内滚动。
        RootGrid.MaxHeight = layout.Height;
        _split = layout.PinnedWidth > 0;
        PinnedColumn.Width = new GridLength(layout.PinnedWidth);
        PinnedRow.Height = _split ? new GridLength(0) : GridLength.Auto;
        Columns.ColumnSpacing = layout.Gap;
        Columns.RowSpacing = _split ? 0 : 12;
        Grid.SetRowSpan(PinnedPane, _split ? 2 : 1);
        Grid.SetColumnSpan(PinnedPane, _split ? 1 : 2);
        PinnedPane.MaxHeight = _split ? layout.Height : Math.Floor(layout.Height * 0.4);
        _pinnedItemHeight = layout.PinnedHeight;
        _artistAvatarSize = layout.AvatarSize;
        RootGrid.RowSpacing = layout.Height < 440 ? 8 : 14;
        CandidateSections.Spacing = Math.Clamp(Math.Round(layout.Height / 28), 12, 24);
        UpdatePinnedWidths((_split ? layout.PinnedWidth : layout.Width) - 26);
        foreach (var handle in _pinnedChips) handle.Chip.MinHeight = _pinnedItemHeight;
        ArrangeCards(FeaturesGrid, layout.FeatureColumns);
        ArrangeCards(FollowedGrid, layout.ArtistColumns);
        ArrangeCards(FrequentGrid, layout.ArtistColumns);
        foreach (var card in FeaturesGrid.Children.OfType<Border>())
            card.MinHeight = Math.Max(42, _pinnedItemHeight + 4);
        ResizeArtistCards(_followedCards);
        ResizeArtistCards(_frequentCards);
        var candidateWidth = layout.Width - layout.PinnedWidth - layout.Gap;
        FollowedSearchBox.Width = Math.Clamp(Math.Round(candidateWidth * 0.32), 120, 212);
    }

    private void ResizeArtistCards(List<ArtistCardHandle> cards)
    {
        foreach (var handle in cards)
        {
            handle.Card.MinHeight = _artistAvatarSize + 22;
            if (handle.Avatar.Width == _artistAvatarSize) continue;
            handle.Avatar.Width = handle.Avatar.Height = _artistAvatarSize;
            handle.Avatar.CornerRadius = new CornerRadius(_artistAvatarSize / 2);
        }
    }

    private void OnPinnedPanelSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Width > 0) UpdatePinnedWidths(args.NewSize.Width);
    }

    private void UpdatePinnedWidths(double available)
    {
        var width = Math.Floor(_split || available < 330 ? available : (available - PinnedPanel.HorizontalSpacing) / 2);
        if (width <= 0 || _pinnedItemWidth == width) return;
        EndDrag(commitMove: false);
        _pinnedItemWidth = width;
        foreach (var handle in _pinnedChips) handle.Chip.Width = width;
    }

    private static void ArrangeCards(Grid grid, int columns)
    {
        if (grid.ColumnDefinitions.Count == columns) return;
        grid.ColumnDefinitions.Clear();
        for (var i = 0; i < columns; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Clear();
        for (var i = 0; i < grid.Children.Count; i++)
        {
            if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow((FrameworkElement)grid.Children[i], i / columns);
            Grid.SetColumn((FrameworkElement)grid.Children[i], i % columns);
        }
    }

    private async Task LoadCandidatesAsync()
    {
        if (_disposed)
        {
            return;
        }

        var nextCts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _cts, nextCts);
        if (previous is not null)
        {
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                previous.Dispose();
            }
        }

        var token = nextCts.Token;

        if (_viewModel.IsSignedIn)
        {
            FollowedLoadingPanel.Visibility = Visibility.Visible;
            FollowedErrorPanel.Visibility = Visibility.Collapsed;
            FollowedEmptyText.Visibility = Visibility.Collapsed;
            FollowedGrid.Visibility = Visibility.Collapsed;
        }

        try
        {
            var candidates = await _viewModel.LoadCandidatesAsync(token).ConfigureAwait(true);
            if (_disposed || token.IsCancellationRequested)
            {
                return;
            }

            _followedArtists = candidates.FollowedArtists;
            _frequentArtists = candidates.FrequentArtists;

            if (_viewModel.IsSignedIn)
            {
                FollowedLoadingPanel.Visibility = Visibility.Collapsed;

                if (!string.IsNullOrEmpty(candidates.FollowedError))
                {
                    FollowedErrorText.Text = candidates.FollowedError;
                    FollowedErrorPanel.Visibility = Visibility.Visible;
                }
                else
                {
                    FollowedErrorPanel.Visibility = Visibility.Collapsed;
                }
            }

            RebuildArtistGrids(rebuildFrequent: true);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnRetryCandidatesClick(object sender, RoutedEventArgs e) => _ = LoadCandidatesAsync();

    private void OnFollowedSearchChanged(object sender, TextChangedEventArgs e)
    {
        _followedQuery = FollowedSearchBox.Text.Trim();
        RebuildArtistGrids(rebuildFrequent: false);
    }

    private void OnResetDefaultClick(object sender, RoutedEventArgs e)
    {
        EndDrag(commitMove: false);
        _current.Clear();
        _current.AddRange(SidebarSettings.CreateDefaultShortcuts());
        SaveCurrentShortcuts(rebuildPinnedOnMismatch: false);
        RebuildPinnedStrip();
        UpdateHeaderSummary();
        SyncAllCardStates();
    }

    private void SaveCurrentShortcuts(bool rebuildPinnedOnMismatch = true)
    {
        _viewModel.SaveShortcuts(_current);
        var normalized = _viewModel.ConfiguredShortcuts;
        if (!ShortcutsSequenceEqual(_current, normalized))
        {
            _current.Clear();
            _current.AddRange(normalized);
            if (rebuildPinnedOnMismatch)
            {
                RebuildPinnedStrip();
            }
        }
    }

    private static bool ShortcutsSequenceEqual(
        IReadOnlyList<SidebarShortcut> left,
        IReadOnlyList<SidebarShortcut> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (left[i].Kind != right[i].Kind ||
                !string.Equals(left[i].Key, right[i].Key, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsPinned(SidebarShortcutKind kind, string key)
    {
        for (var i = 0; i < _current.Count; i++)
        {
            var item = _current[i];
            if (item.Kind == kind && string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsFull => _current.Count >= SidebarSettings.MaxShortcuts;

    private void ToggleFeature(string featureKey)
    {
        var index = _current.FindIndex(s =>
            s.Kind == SidebarShortcutKind.Feature &&
            string.Equals(s.Key, featureKey, StringComparison.OrdinalIgnoreCase));

        if (index >= 0)
        {
            RemovePinnedAt(index);
            return;
        }

        if (IsFull)
        {
            return;
        }

        AppendPinned(SidebarShortcut.Feature(featureKey));
    }

    private void ToggleArtist(long artistId, string name, Uri? avatar, bool shouldEnrichAvatar)
    {
        var key = artistId.ToString(CultureInfo.InvariantCulture);
        var index = _current.FindIndex(s =>
            s.Kind == SidebarShortcutKind.Artist &&
            string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));

        if (index >= 0)
        {
            RemovePinnedAt(index);
            return;
        }

        if (IsFull)
        {
            return;
        }

        AppendPinned(SidebarShortcut.Artist(artistId, name, avatar));

        if (shouldEnrichAvatar)
        {
            _ = _viewModel.TryEnrichArtistAvatarAsync(artistId);
        }
    }

    private void AppendPinned(SidebarShortcut item)
    {
        EndDrag(commitMove: false);
        _current.Add(item);

        var handle = CreatePinnedChip(item);
        _pinnedChips.Add(handle);
        PinnedPanel.Children.Add(handle.Chip);

        SaveCurrentShortcuts();
        SyncPinnedReorderChrome();
        UpdateHeaderSummary();
        SyncAllCardStates();
    }

    private void RemovePinnedAt(int index)
    {
        if (index < 0 || index >= _current.Count)
        {
            return;
        }

        EndDrag(commitMove: false);
        _current.RemoveAt(index);
        if (index < _pinnedChips.Count)
        {
            _pinnedChips.RemoveAt(index);
            PinnedPanel.Children.RemoveAt(index);
        }

        SaveCurrentShortcuts();
        SyncPinnedReorderChrome();
        UpdateHeaderSummary();
        SyncAllCardStates();
    }

    private void UpdateHeaderSummary()
    {
        CountText.Text = $"{_current.Count} / {SidebarSettings.MaxShortcuts}";
        LimitHintText.Visibility = IsFull ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SyncPinnedReorderChrome()
    {
        var canReorder = _current.Count > 1;
        PinnedHeaderText.Visibility = canReorder ? Visibility.Visible : Visibility.Collapsed;
        PinnedEmptyText.Visibility = _current.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var handleVisibility = canReorder ? Visibility.Visible : Visibility.Collapsed;
        for (var i = 0; i < _pinnedChips.Count; i++)
        {
            _pinnedChips[i].DragHandle.Visibility = handleVisibility;
        }
    }

    private void RebuildPinnedStrip()
    {
        EndDrag(commitMove: false);
        PinnedPanel.Children.Clear();
        _pinnedChips.Clear();

        for (var i = 0; i < _current.Count; i++)
        {
            var handle = CreatePinnedChip(_current[i]);
            _pinnedChips.Add(handle);
            PinnedPanel.Children.Add(handle.Chip);
        }

        SyncPinnedReorderChrome();
    }

    private PinnedChipHandle CreatePinnedChip(SidebarShortcut item)
    {
        var removeBtn = new Button
        {
            Style = _miniIconButtonStyle,
            Content = new Icon { Size = 10, Data = _iconDismiss },
        };
        ToolTipService.SetToolTip(removeBtn, "移除");

        var chip = new Border
        {
            Width = _pinnedItemWidth,
            MinHeight = _pinnedItemHeight,
            Style = _pinnedChipStyle,
            Child = BuildPinnedChipRow(item, includeHandle: true, showHandle: _current.Count > 1, removeBtn, out var dragHandle),
        };

        removeBtn.Click += (_, _) =>
        {
            var currentIndex = _pinnedChips.FindIndex(h => ReferenceEquals(h.Chip, chip));
            if (currentIndex >= 0)
            {
                RemovePinnedAt(currentIndex);
            }
        };

        chip.PointerPressed += (_, e) => OnChipPointerPressed(chip, item, removeBtn, e);
        chip.PointerEntered += (_, _) =>
        {
            if (!_dragging && _current.Count > 1)
            {
                ProtectedCursor = _dragCursor;
            }
        };
        chip.PointerExited += (_, _) =>
        {
            if (!_dragging)
            {
                ProtectedCursor = null;
            }
        };
        removeBtn.PointerEntered += (_, _) =>
        {
            if (!_dragging)
            {
                ProtectedCursor = null;
            }
        };
        removeBtn.PointerExited += (_, _) =>
        {
            if (!_dragging && _current.Count > 1)
            {
                ProtectedCursor = _dragCursor;
            }
        };

        return new PinnedChipHandle(item, chip, dragHandle!);
    }

    private Grid BuildPinnedChipRow(
        SidebarShortcut item,
        bool includeHandle,
        bool showHandle,
        Button? removeButton,
        out Icon? dragHandle)
    {
        var row = new Grid
        {
            ColumnSpacing = 7,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        dragHandle = null;
        if (includeHandle)
        {
            dragHandle = new Icon
            {
                Size = 11,
                Opacity = 0.65,
                Data = _iconDragHandle,
                Visibility = showHandle ? Visibility.Visible : Visibility.Collapsed,
            };
            row.Children.Add(dragHandle);
        }

        if (item.Kind == SidebarShortcutKind.Feature)
        {
            var def = SidebarFeatures.Find(item.Key);
            row.Children.Add(new Icon
            {
                Size = 16,
                Data = ResolveIconData(SidebarShortcutsViewModel.GetFeatureIconKey(item.Key)),
            });
            row.Children.Add(new TextBlock
            {
                Text = def?.FullLabel ?? item.Key,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else
        {
            row.Children.Add(BuildMiniAvatar(item.TryGetAvatarUri(), 22));
            row.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        if (removeButton is not null)
        {
            row.Children.Add(removeButton);
        }
        else
        {
            // 浮起预览保留与移除按钮等宽的图标占位，保证尺寸与原芯片一致。
            row.Children.Add(new Border
            {
                Width = 22,
                Height = 22,
                Child = new Icon
                {
                    Size = 10,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Data = _iconDismiss,
                },
            });
        }

        var column = includeHandle ? 0 : 1;
        foreach (var child in row.Children) Grid.SetColumn((FrameworkElement)child, column++);
        return row;
    }

    private void OnChipPointerPressed(Border chip, SidebarShortcut item, Button removeBtn, PointerRoutedEventArgs e)
    {
        if (_dragPointerId is not null || _current.Count <= 1)
        {
            return;
        }

        if (e.Pointer.PointerDeviceType == PointerDeviceType.Touch)
        {
            return;
        }

        if (IsDescendantOf(e.OriginalSource as DependencyObject, removeBtn))
        {
            return;
        }

        var point = e.GetCurrentPoint(RootGrid);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        var index = _pinnedChips.FindIndex(h => ReferenceEquals(h.Chip, chip));
        if (index < 0)
        {
            return;
        }

        var chipOrigin = chip.TransformToVisual(RootGrid).TransformPoint(default);

        _dragPointerId = e.Pointer.PointerId;
        _dragChip = chip;
        _dragItem = item;
        _dragFrom = index;
        _dragSlot = index;
        _dragOrigin = point.Position;
        _grabOffset = new Point(point.Position.X - chipOrigin.X, point.Position.Y - chipOrigin.Y);
        _dragging = false;

        RootGrid.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnRootPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId != e.Pointer.PointerId)
        {
            return;
        }

        var pointerInRoot = e.GetCurrentPoint(RootGrid).Position;
        if (!_dragging)
        {
            var dx = pointerInRoot.X - _dragOrigin.X;
            var dy = pointerInRoot.Y - _dragOrigin.Y;
            if ((dx * dx) + (dy * dy) < DragThreshold * DragThreshold)
            {
                return;
            }

            LiftDrag(pointerInRoot);
        }

        MoveGhost(pointerInRoot);
        UpdateDragSlot(e.GetCurrentPoint(PinnedPanel).Position);
        e.Handled = true;
    }

    private void OnRootPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId != e.Pointer.PointerId)
        {
            return;
        }

        var commitMove = _dragging && _dragSlot != _dragFrom;
        EndDrag(commitMove);
        e.Handled = true;
    }

    private void OnRootPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId != e.Pointer.PointerId)
        {
            return;
        }

        EndDrag(commitMove: false);
    }

    private void OnRootPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId != e.Pointer.PointerId)
        {
            return;
        }

        EndDrag(commitMove: false);
    }

    private void LiftDrag(Point pointerInRoot)
    {
        if (_dragChip is null || _dragItem is null)
        {
            return;
        }

        _dragging = true;
        ProtectedCursor = _dragCursor;

        // 起拖时缓存一次各芯片尺寸与基准布局矩形，整个拖动期间不再跨 WinRT 调 TransformToVisual 或 UpdateLayout。
        _dragCount = _pinnedChips.Count;
        EnsureDragBuffers(_dragCount);
        _dragPanelWidth = PinnedPanel.ActualWidth > 0 ? PinnedPanel.ActualWidth : RootGrid.ActualWidth;

        for (var i = 0; i < _dragCount; i++)
        {
            var c = _pinnedChips[i].Chip;
            var desired = c.DesiredSize;
            _dragSizes[i] = new Size(
                desired.Width > 0 ? desired.Width : c.ActualWidth,
                desired.Height > 0 ? desired.Height : c.ActualHeight);
        }

        WrapPanel.ComputeLayout(
            _dragSizes.AsSpan(0, _dragCount),
            _dragPanelWidth,
            PinnedPanel.HorizontalSpacing,
            PinnedPanel.VerticalSpacing,
            _baseRects.AsSpan(0, _dragCount));
        _baseRects.AsSpan(0, _dragCount).CopyTo(_slotRects);

        DragGhost.Child = BuildPinnedChipRow(_dragItem, includeHandle: true, showHandle: true, removeButton: null, out _);
        DragGhost.Width = _dragChip.ActualWidth;
        DragGhost.Height = _dragChip.ActualHeight;
        DragGhost.CenterPoint = new Vector3((float)(DragGhost.Width * 0.5), (float)(DragGhost.Height * 0.5), 0f);
        DragGhost.Scale = new Vector3(GhostLiftScale, GhostLiftScale, 1f);
        DragGhost.Visibility = Visibility.Visible;

        _dragChip.Style = _pinnedPlaceholderStyle;

        MoveGhost(pointerInRoot);
    }

    private void EnsureDragBuffers(int count)
    {
        if (_dragSizes.Length >= count)
        {
            return;
        }

        _dragSizes = new Size[count];
        _baseRects = new Rect[count];
        _slotRects = new Rect[count];
    }

    private void MoveGhost(Point pointerInRoot)
    {
        var x = pointerInRoot.X - _grabOffset.X;
        if (_split) x = _dragOrigin.X - _grabOffset.X;
        var y = pointerInRoot.Y - _grabOffset.Y;

        var maxX = Math.Max(0, RootGrid.ActualWidth - DragGhost.Width + 12);
        var maxY = Math.Max(0, RootGrid.ActualHeight - DragGhost.Height);

        var clampedX = Math.Clamp(x, -12, maxX);
        var clampedY = Math.Clamp(y, 0, maxY);
        DragGhost.Translation = new Vector3((float)clampedX, (float)clampedY, GhostLift);
    }

    private void UpdateDragSlot(Point pointerInPanel)
    {
        if (_dragChip is null || _dragCount <= 1 || _dragSlot < 0 || _dragSlot >= _dragCount)
        {
            return;
        }

        var targetSlot = FindTargetSlot(pointerInPanel);
        if (targetSlot == _dragSlot)
        {
            return;
        }

        _dragSlot = targetSlot;
        ApplyDragSlotShifts();
    }

    private void ApplyDragSlotShifts()
    {
        Span<Size> reorderedSizes = _dragCount <= 16 ? stackalloc Size[_dragCount] : new Size[_dragCount];

        for (var origIdx = 0; origIdx < _dragCount; origIdx++)
        {
            var newPos = MapVisualSlot(origIdx, _dragFrom, _dragSlot);
            reorderedSizes[newPos] = _dragSizes[origIdx];
        }

        var newHeight = WrapPanel.ComputeLayout(
            reorderedSizes,
            _dragPanelWidth,
            PinnedPanel.HorizontalSpacing,
            PinnedPanel.VerticalSpacing,
            _slotRects.AsSpan(0, _dragCount));

        if (newHeight > PinnedPanel.MinHeight && newHeight > PinnedPanel.ActualHeight + 1)
        {
            PinnedPanel.MinHeight = newHeight;
        }

        for (var origIdx = 0; origIdx < _dragCount; origIdx++)
        {
            var newPos = MapVisualSlot(origIdx, _dragFrom, _dragSlot);
            var target = _slotRects[newPos];
            var origin = _baseRects[origIdx];
            var shift = new Vector3((float)(target.X - origin.X), (float)(target.Y - origin.Y), 0f);
            var chip = _pinnedChips[origIdx].Chip;

            if (origIdx == _dragFrom)
            {
                // 占位芯片立刻落在新槽位，明确指示落点；其它芯片由 Composition 补间平滑让位。
                chip.TranslationTransition = null;
                chip.Translation = shift;
            }
            else
            {
                chip.TranslationTransition ??= new Vector3Transition { Duration = SlotShiftDuration };
                chip.Translation = shift;
            }
        }
    }

    private static int MapVisualSlot(int originalIndex, int from, int slot)
    {
        if (originalIndex == from)
        {
            return slot;
        }

        if (from < slot && originalIndex > from && originalIndex <= slot)
        {
            return originalIndex - 1;
        }

        if (from > slot && originalIndex >= slot && originalIndex < from)
        {
            return originalIndex + 1;
        }

        return originalIndex;
    }

    private int FindTargetSlot(Point pointerInPanel)
    {
        if (_dragCount <= 1)
        {
            return _dragSlot;
        }

        var placeholder = _slotRects[_dragSlot];
        // 指针仍在占位芯片内部时保持当前位置，避免不同宽度芯片边界抖动。
        if (pointerInPanel.X >= placeholder.Left - 2 &&
            pointerInPanel.X <= placeholder.Right + 2 &&
            pointerInPanel.Y >= placeholder.Top - 2 &&
            pointerInPanel.Y <= placeholder.Bottom + 2)
        {
            return _dragSlot;
        }

        // _slotRects 按视觉顺序排列，同一行在数组中是连续区间 [Start, End]。
        Span<RowSpan> rows = _dragCount <= 16 ? stackalloc RowSpan[_dragCount] : new RowSpan[_dragCount];
        var rowCount = 0;

        for (var pos = 0; pos < _dragCount; pos++)
        {
            var bounds = _slotRects[pos];
            if (rowCount == 0 || Math.Abs(bounds.Top - rows[rowCount - 1].Top) > 4)
            {
                rows[rowCount++] = new RowSpan(bounds.Top, bounds.Bottom, pos, pos);
            }
            else
            {
                ref var last = ref rows[rowCount - 1];
                last = new RowSpan(Math.Min(last.Top, bounds.Top), Math.Max(last.Bottom, bounds.Bottom), last.Start, pos);
            }
        }

        var selectedRow = rows[0];
        var bestDistance = double.PositiveInfinity;
        for (var r = 0; r < rowCount; r++)
        {
            var row = rows[r];
            if (pointerInPanel.Y >= row.Top && pointerInPanel.Y <= row.Bottom)
            {
                selectedRow = row;
                break;
            }

            var centerY = (row.Top + row.Bottom) * 0.5;
            var distance = Math.Abs(pointerInPanel.Y - centerY);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                selectedRow = row;
            }
        }

        if (selectedRow.Start == selectedRow.End) return selectedRow.Start;
        var lastOtherIndex = -1;
        for (var pos = selectedRow.Start; pos <= selectedRow.End; pos++)
        {
            if (pos == _dragSlot)
            {
                continue;
            }

            var otherIndex = pos < _dragSlot ? pos : pos - 1;
            lastOtherIndex = otherIndex;

            var bounds = _slotRects[pos];
            var centerX = bounds.Left + (bounds.Width * 0.5);
            if (pointerInPanel.X < centerX)
            {
                return otherIndex;
            }
        }

        return lastOtherIndex < 0 ? _dragSlot : lastOtherIndex + 1;
    }

    private void EndDrag(bool commitMove)
    {
        if (_dragPointerId is null && !_dragging)
        {
            return;
        }

        var chip = _dragChip;
        var from = _dragFrom;
        var slot = _dragSlot;

        _dragPointerId = null;
        _dragChip = null;
        _dragItem = null;
        _dragFrom = -1;
        _dragSlot = -1;
        _dragCount = 0;
        _dragging = false;

        RootGrid.ReleasePointerCaptures();
        DragGhost.Visibility = Visibility.Collapsed;
        DragGhost.Child = null;
        DragGhost.Scale = Vector3.One;
        ProtectedCursor = null;
        PinnedPanel.MinHeight = 0;

        // 归零不带过渡：松手时让位芯片已停在落点，同步提交新顺序后两者在同一帧抵消，不会反向回弹。
        for (var i = 0; i < _pinnedChips.Count; i++)
        {
            var c = _pinnedChips[i].Chip;
            c.TranslationTransition = null;
            c.Translation = Vector3.Zero;
        }

        if (chip is not null)
        {
            chip.Style = _pinnedChipStyle;
        }

        if (commitMove &&
            slot != from &&
            from >= 0 &&
            from < _current.Count &&
            slot >= 0 &&
            slot < _current.Count)
        {
            var item = _current[from];
            _current.RemoveAt(from);
            _current.Insert(slot, item);

            if (from < _pinnedChips.Count && slot <= _pinnedChips.Count)
            {
                var handle = _pinnedChips[from];
                _pinnedChips.RemoveAt(from);
                _pinnedChips.Insert(slot, handle);

                PinnedPanel.Children.RemoveAt(from);
                PinnedPanel.Children.Insert(slot, handle.Chip);
            }

            SaveCurrentShortcuts();
        }
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject ancestor)
    {
        var current = source;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void BuildFeaturesGrid()
    {
        FeaturesGrid.Children.Clear();
        FeaturesGrid.RowDefinitions.Clear();
        _featureCards.Clear();

        var signedIn = _viewModel.IsSignedIn;
        var features = SidebarFeatures.All;
        var columns = FeaturesGrid.ColumnDefinitions.Count;
        var rows = (features.Count + columns - 1) / columns;
        for (var r = 0; r < rows; r++)
        {
            FeaturesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < features.Count; i++)
        {
            var feature = features[i];
            var pinned = IsPinned(SidebarShortcutKind.Feature, feature.Key);
            var blockedByAuth = feature.RequiresSignIn && !signedIn;
            var canToggle = pinned || (!IsFull && !blockedByAuth);

            var cardGrid = new Grid { ColumnSpacing = 4 };
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var navContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
            };
            navContent.Children.Add(new Icon
            {
                Size = 15,
                Data = ResolveIconData(SidebarShortcutsViewModel.GetFeatureIconKey(feature.Key)),
            });

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = feature.FullLabel,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (blockedByAuth)
            {
                titleStack.Children.Add(new TextBlock
                {
                    Text = "登录后可用",
                    FontSize = 11,
                    Style = _secondaryCaptionStyle,
                });
            }

            navContent.Children.Add(titleStack);

            var navButton = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                MinWidth = 0,
                MinHeight = 40,
                Padding = new Thickness(10, 6, 4, 6),
                Background = _transparentBrush,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(7),
                IsEnabled = !blockedByAuth,
                Content = navContent,
            };
            ToolTipService.SetToolTip(navButton, blockedByAuth ? "登录后可访问" : $"打开「{feature.FullLabel}」");
            navButton.Click += (_, _) => FeatureNavigateRequested?.Invoke(this, feature.Key);
            Grid.SetColumn(navButton, 0);
            cardGrid.Children.Add(navButton);

            var actionIcon = new Icon
            {
                Size = 12,
                Data = pinned ? _iconSubtract : _iconAdd,
            };
            var actionButton = new Button
            {
                Style = _badgeButtonStyle,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = canToggle,
                Content = actionIcon,
            };
            ToolTipService.SetToolTip(
                actionButton,
                GetFeatureActionToolTip(pinned, blockedByAuth, IsFull));
            actionButton.Click += (_, _) => ToggleFeature(feature.Key);
            Grid.SetColumn(actionButton, 1);
            cardGrid.Children.Add(actionButton);

            var card = new Border
            {
                Style = _cardBorderStyle,
                Opacity = blockedByAuth ? 0.55 : 1.0,
                Child = cardGrid,
            };

            Grid.SetRow(card, i / columns);
            Grid.SetColumn(card, i % columns);
            FeaturesGrid.Children.Add(card);

            _featureCards.Add(new FeatureCardHandle(feature.Key, blockedByAuth, actionButton, actionIcon, pinned, canToggle));
        }
    }

    private void RebuildArtistGrids(bool rebuildFrequent)
    {
        if (_viewModel.IsSignedIn &&
            FollowedLoadingPanel.Visibility != Visibility.Visible &&
            FollowedErrorPanel.Visibility != Visibility.Visible)
        {
            var hasMoreThanLimit = _followedArtists.Count > MaxDisplayedArtists;
            FollowedSearchBox.Visibility = hasMoreThanLimit ? Visibility.Visible : Visibility.Collapsed;

            IEnumerable<Artist> filtered = _followedArtists;
            var hasQuery = !string.IsNullOrEmpty(_followedQuery);
            if (hasQuery)
            {
                filtered = filtered.Where(a => a.Name.Contains(_followedQuery, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                // 未搜索时优先展示已固定在侧栏的关注歌手，其余按关注顺序补足 6 位。
                filtered = filtered.OrderByDescending(a =>
                    IsPinned(SidebarShortcutKind.Artist, a.Id.ToString(CultureInfo.InvariantCulture)));
            }

            var matched = filtered.ToList();
            var visibleFollowed = matched
                .Take(MaxDisplayedArtists)
                .Select(a => (a.Id, a.Name, a.CoverImage, false))
                .ToArray();

            if (hasQuery)
            {
                FollowedCountHint.Text = matched.Count > MaxDisplayedArtists
                    ? $"匹配 {matched.Count} 位，仅展示前 {MaxDisplayedArtists} 位"
                    : $"匹配 {matched.Count} 位";
                FollowedCountHint.Visibility = Visibility.Visible;
                FollowedEmptyText.Text = "没有找到匹配的关注歌手。";
            }
            else if (hasMoreThanLimit)
            {
                FollowedCountHint.Text = $"共 {_followedArtists.Count} 位，可搜索筛选";
                FollowedCountHint.Visibility = Visibility.Visible;
                FollowedEmptyText.Text = "还没有关注的歌手。";
            }
            else
            {
                FollowedCountHint.Visibility = Visibility.Collapsed;
                FollowedEmptyText.Text = "还没有关注的歌手。";
            }

            RebuildArtistGrid(FollowedGrid, FollowedEmptyText, _followedCards, visibleFollowed);
        }

        if (rebuildFrequent)
        {
            RebuildArtistGrid(
                FrequentGrid,
                FrequentEmptyText,
                _frequentCards,
                _frequentArtists
                    .Take(MaxDisplayedArtists)
                    .Select(a => (a.Id, a.Name, a.Avatar, true))
                    .ToArray());
        }
    }

    private void RebuildArtistGrid(
        Grid grid,
        TextBlock emptyText,
        List<ArtistCardHandle> handles,
        IReadOnlyList<(long Id, string Name, Uri? Avatar, bool ShouldEnrich)> artists)
    {
        grid.Children.Clear();
        grid.RowDefinitions.Clear();
        handles.Clear();

        if (artists.Count == 0)
        {
            grid.Visibility = Visibility.Collapsed;
            emptyText.Visibility = Visibility.Visible;
            return;
        }

        grid.Visibility = Visibility.Visible;
        emptyText.Visibility = Visibility.Collapsed;

        var columns = grid.ColumnDefinitions.Count;
        var rows = (artists.Count + columns - 1) / columns;
        for (var r = 0; r < rows; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        var full = IsFull;
        for (var i = 0; i < artists.Count; i++)
        {
            var entry = artists[i];
            var key = entry.Id.ToString(CultureInfo.InvariantCulture);
            var pinned = IsPinned(SidebarShortcutKind.Artist, key);
            var canToggle = pinned || !full;

            var cardGrid = new Grid();
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var body = new Grid { ColumnSpacing = 8 };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var avatar = BuildMiniAvatar(entry.Avatar, _artistAvatarSize);
            body.Children.Add(avatar);
            var name = new TextBlock
            {
                Text = entry.Name,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
            };
            Grid.SetColumn(name, 1);
            body.Children.Add(name);

            var openButton = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                MinWidth = 0,
                MinHeight = 0,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(9, 8, 4, 8),
                Background = _transparentBrush,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(7),
                Content = body,
            };
            ToolTipService.SetToolTip(openButton, $"打开「{entry.Name}」歌手页");
            openButton.Click += (_, _) =>
                ArtistNavigateRequested?.Invoke(this, new Artist
                {
                    Id = entry.Id,
                    Name = entry.Name,
                    CoverImage = entry.Avatar,
                });
            cardGrid.Children.Add(openButton);

            var badgeIcon = new Icon
            {
                Size = 11,
                Data = pinned ? _iconSubtract : _iconAdd,
            };
            var badgeButton = new Button
            {
                Style = _badgeButtonStyle,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                IsEnabled = canToggle,
                Content = badgeIcon,
            };
            ToolTipService.SetToolTip(badgeButton, GetArtistActionToolTip(pinned, full));
            badgeButton.Click += (_, _) => ToggleArtist(entry.Id, entry.Name, entry.Avatar, entry.ShouldEnrich);
            Grid.SetColumn(badgeButton, 1);
            cardGrid.Children.Add(badgeButton);

            var card = new Border
            {
                Style = _cardBorderStyle,
                MinHeight = _artistAvatarSize + 22,
                Opacity = pinned ? 0.85 : 1.0,
                Child = cardGrid,
            };

            Grid.SetRow(card, i / columns);
            Grid.SetColumn(card, i % columns);
            grid.Children.Add(card);

            handles.Add(new ArtistCardHandle(key, card, avatar, badgeButton, badgeIcon, pinned, canToggle));
        }
    }

    private void SyncAllCardStates()
    {
        var full = IsFull;
        SyncFeatureCardStates(full);
        SyncArtistCardStates(_followedCards, full);
        SyncArtistCardStates(_frequentCards, full);
    }

    private void SyncFeatureCardStates(bool full)
    {
        for (var i = 0; i < _featureCards.Count; i++)
        {
            var handle = _featureCards[i];
            var pinned = IsPinned(SidebarShortcutKind.Feature, handle.Key);
            var canToggle = pinned || (!full && !handle.BlockedByAuth);

            if (pinned == handle.IsPinned && canToggle == handle.CanToggle)
            {
                continue;
            }

            if (pinned != handle.IsPinned)
            {
                handle.ActionIcon.Data = pinned ? _iconSubtract : _iconAdd;
            }

            if (canToggle != handle.CanToggle)
            {
                handle.ActionButton.IsEnabled = canToggle;
            }

            ToolTipService.SetToolTip(
                handle.ActionButton,
                GetFeatureActionToolTip(pinned, handle.BlockedByAuth, full));

            handle.IsPinned = pinned;
            handle.CanToggle = canToggle;
        }
    }

    private void SyncArtistCardStates(List<ArtistCardHandle> handles, bool full)
    {
        for (var i = 0; i < handles.Count; i++)
        {
            var handle = handles[i];
            var pinned = IsPinned(SidebarShortcutKind.Artist, handle.Key);
            var canToggle = pinned || !full;

            if (pinned == handle.IsPinned && canToggle == handle.CanToggle)
            {
                continue;
            }

            if (pinned != handle.IsPinned)
            {
                handle.ActionIcon.Data = pinned ? _iconSubtract : _iconAdd;
                handle.Card.Opacity = pinned ? 0.85 : 1.0;
            }

            if (canToggle != handle.CanToggle)
            {
                handle.ActionButton.IsEnabled = canToggle;
            }

            ToolTipService.SetToolTip(handle.ActionButton, GetArtistActionToolTip(pinned, full));

            handle.IsPinned = pinned;
            handle.CanToggle = canToggle;
        }
    }

    private static string GetFeatureActionToolTip(bool pinned, bool blockedByAuth, bool full) =>
        pinned ? "从侧栏移除" : (blockedByAuth ? "登录后可用" : (full ? "已达 6 项上限" : "固定到侧栏"));

    private static string GetArtistActionToolTip(bool pinned, bool full) =>
        pinned ? "从侧栏移除" : (full ? "已达 6 项上限" : "固定到侧栏");

    private Border BuildMiniAvatar(Uri? avatar, double size)
    {
        var border = new Border
        {
            Style = _avatarBorderStyle,
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var source = CoverImageCache.Get(avatar, 128);
        if (source is not null)
        {
            border.Child = new Image
            {
                Source = source,
                Stretch = Stretch.UniformToFill,
            };
        }
        else
        {
            border.Child = new Icon
            {
                Size = Math.Max(10, size * 0.45),
                Data = _iconPerson,
            };
        }

        return border;
    }

    private static string ResolveIconData(string resourceKey) =>
        Application.Current.Resources.TryGetValue(resourceKey, out var value) && value is string path
            ? path
            : "";

    private readonly record struct RowSpan(double Top, double Bottom, int Start, int End);

    private sealed class PinnedChipHandle(SidebarShortcut item, Border chip, Icon dragHandle)
    {
        public SidebarShortcut Item { get; } = item;
        public Border Chip { get; } = chip;
        public Icon DragHandle { get; } = dragHandle;
    }

    private sealed class FeatureCardHandle(
        string key,
        bool blockedByAuth,
        Button actionButton,
        Icon actionIcon,
        bool isPinned,
        bool canToggle)
    {
        public string Key { get; } = key;
        public bool BlockedByAuth { get; } = blockedByAuth;
        public Button ActionButton { get; } = actionButton;
        public Icon ActionIcon { get; } = actionIcon;
        public bool IsPinned { get; set; } = isPinned;
        public bool CanToggle { get; set; } = canToggle;
    }

    private sealed class ArtistCardHandle(
        string key,
        Border card,
        Border avatar,
        Button actionButton,
        Icon actionIcon,
        bool isPinned,
        bool canToggle)
    {
        public string Key { get; } = key;
        public Border Card { get; } = card;
        public Border Avatar { get; } = avatar;
        public Button ActionButton { get; } = actionButton;
        public Icon ActionIcon { get; } = actionIcon;
        public bool IsPinned { get; set; } = isPinned;
        public bool CanToggle { get; set; } = canToggle;
    }
}
