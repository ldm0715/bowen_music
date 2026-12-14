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

    private readonly SidebarShortcutsViewModel _viewModel;
    private readonly List<SidebarShortcut> _current;
    private readonly ThemeShadow _ghostShadow = new();
    private readonly InputSystemCursor _dragCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);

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

    public SidebarCustomizeDialogContent(SidebarShortcutsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        _viewModel = viewModel;
        _current = [.. viewModel.ConfiguredShortcuts];

        InitializeComponent();

        DragGhost.Shadow = _ghostShadow;
        DragGhost.Translation = new Vector3(0, 0, GhostLift);

        // 指针捕获挂在稳定的根容器上，避免重排 PinnedPanel 子项时触发捕获丢失。
        RootGrid.AddHandler(PointerMovedEvent, new PointerEventHandler(OnRootPointerMoved), true);
        RootGrid.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnRootPointerReleased), true);
        RootGrid.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnRootPointerCaptureLost), true);
        RootGrid.AddHandler(PointerCanceledEvent, new PointerEventHandler(OnRootPointerCanceled), true);

        FollowedSection.Visibility = _viewModel.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
        RenderAll();
        _ = LoadCandidatesAsync();
    }

    /// <summary>用户点击了「常用功能」卡片主体，请求直接打开该页面并关闭对话框。</summary>
    public event EventHandler<string>? FeatureNavigateRequested;

    /// <summary>用户点击了歌手卡片主体，请求直接打开该歌手详情页并关闭对话框。</summary>
    public event EventHandler<Artist>? ArtistNavigateRequested;

    /// <summary>幂等取消在途加载并释放资源。</summary>
    public void DisposePending()
    {
        EndDrag(restoreOrder: false);
        ProtectedCursor = null;

        if (!_disposed)
        {
            _disposed = true;
            _dragCursor.Dispose();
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

            RenderArtistGrids();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnRetryCandidatesClick(object sender, RoutedEventArgs e) => _ = LoadCandidatesAsync();

    private void OnFollowedSearchChanged(object sender, TextChangedEventArgs e)
    {
        _followedQuery = FollowedSearchBox.Text.Trim();
        RenderArtistGrids();
    }

    private void OnResetDefaultClick(object sender, RoutedEventArgs e)
    {
        _current.Clear();
        _current.AddRange(SidebarSettings.CreateDefaultShortcuts());
        Commit();
    }

    private void Commit()
    {
        _viewModel.SaveShortcuts(_current);
        _current.Clear();
        _current.AddRange(_viewModel.ConfiguredShortcuts);
        RenderAll();
    }

    private bool IsPinned(SidebarShortcutKind kind, string key) =>
        _current.Any(s => s.Kind == kind && string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));

    private bool IsFull => _current.Count >= SidebarSettings.MaxShortcuts;

    private void ToggleFeature(string featureKey)
    {
        var index = _current.FindIndex(s =>
            s.Kind == SidebarShortcutKind.Feature &&
            string.Equals(s.Key, featureKey, StringComparison.OrdinalIgnoreCase));

        if (index >= 0)
        {
            _current.RemoveAt(index);
            Commit();
            return;
        }

        if (IsFull)
        {
            return;
        }

        _current.Add(SidebarShortcut.Feature(featureKey));
        Commit();
    }

    private void ToggleArtist(long artistId, string name, Uri? avatar, bool shouldEnrichAvatar)
    {
        var key = artistId.ToString(CultureInfo.InvariantCulture);
        var index = _current.FindIndex(s =>
            s.Kind == SidebarShortcutKind.Artist &&
            string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));

        if (index >= 0)
        {
            _current.RemoveAt(index);
            Commit();
            return;
        }

        if (IsFull)
        {
            return;
        }

        _current.Add(SidebarShortcut.Artist(artistId, name, avatar));
        Commit();

        if (shouldEnrichAvatar)
        {
            _ = _viewModel.TryEnrichArtistAvatarAsync(artistId);
        }
    }

    private void ReorderPinned(int from, int to)
    {
        if (from == to || from < 0 || from >= _current.Count || to < 0 || to >= _current.Count)
        {
            return;
        }

        var item = _current[from];
        _current.RemoveAt(from);
        _current.Insert(to, item);
        Commit();
    }

    private void RemovePinnedAt(int index)
    {
        if (index < 0 || index >= _current.Count)
        {
            return;
        }

        _current.RemoveAt(index);
        Commit();
    }

    private void RenderAll()
    {
        CountText.Text = $"已固定 {_current.Count} / {SidebarSettings.MaxShortcuts}";
        LimitHintText.Visibility = IsFull ? Visibility.Visible : Visibility.Collapsed;

        RenderPinnedStrip();
        RenderFeaturesGrid();
        RenderArtistGrids();
    }

    private void RenderPinnedStrip()
    {
        EndDrag(restoreOrder: false);
        PinnedPanel.Children.Clear();

        var canReorder = _current.Count > 1;
        PinnedHeaderText.Text = canReorder ? "已固定（拖动调整顺序）" : "已固定";
        PinnedEmptyText.Visibility = _current.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        for (var i = 0; i < _current.Count; i++)
        {
            var item = _current[i];

            var removeBtn = new Button
            {
                Style = (Style)Resources["MiniIconButtonStyle"],
                Content = new Icon { Size = 10, Data = ResolveIconData("IconDismiss") },
            };
            ToolTipService.SetToolTip(removeBtn, "移除");

            var chip = new Border
            {
                Style = (Style)Resources["PinnedChipBorderStyle"],
                Child = BuildPinnedChipRow(item, canReorder, removeBtn),
            };

            removeBtn.Click += (_, _) =>
            {
                var currentIndex = PinnedPanel.Children.IndexOf(chip);
                if (currentIndex >= 0)
                {
                    RemovePinnedAt(currentIndex);
                }
            };

            if (canReorder)
            {
                chip.PointerPressed += (_, e) => OnChipPointerPressed(chip, item, removeBtn, e);
                chip.PointerEntered += (_, _) =>
                {
                    if (!_dragging)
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
                    if (!_dragging)
                    {
                        ProtectedCursor = _dragCursor;
                    }
                };
            }

            PinnedPanel.Children.Add(chip);
        }
    }

    private StackPanel BuildPinnedChipRow(SidebarShortcut item, bool showHandle, Button? removeButton)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (showHandle)
        {
            row.Children.Add(new Icon
            {
                Size = 11,
                Opacity = 0.65,
                Data = ResolveIconData("IconDragHandle"),
            });
        }

        if (item.Kind == SidebarShortcutKind.Feature)
        {
            var def = SidebarFeatures.Find(item.Key);
            row.Children.Add(new Icon
            {
                Size = 13,
                Data = ResolveIconData(SidebarShortcutsViewModel.GetFeatureIconKey(item.Key)),
            });
            row.Children.Add(new TextBlock
            {
                Text = def?.ShortLabel ?? item.Key,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else
        {
            row.Children.Add(BuildMiniAvatar(item.TryGetAvatarUri(), 18));
            row.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontSize = 12,
                MaxWidth = 88,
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
                    Data = ResolveIconData("IconDismiss"),
                },
            });
        }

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

        var index = PinnedPanel.Children.IndexOf(chip);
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

        var from = _dragFrom;
        var slot = _dragSlot;
        var wasDragging = _dragging;

        EndDrag(restoreOrder: false);

        if (wasDragging && slot != from)
        {
            ReorderPinned(from, slot);
        }

        e.Handled = true;
    }

    private void OnRootPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId != e.Pointer.PointerId)
        {
            return;
        }

        EndDrag(restoreOrder: true);
    }

    private void OnRootPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId != e.Pointer.PointerId)
        {
            return;
        }

        EndDrag(restoreOrder: true);
    }

    private void LiftDrag(Point pointerInRoot)
    {
        if (_dragChip is null || _dragItem is null)
        {
            return;
        }

        _dragging = true;
        ProtectedCursor = _dragCursor;

        DragGhost.Child = BuildPinnedChipRow(_dragItem, showHandle: true, removeButton: null);
        DragGhost.Width = _dragChip.ActualWidth;
        DragGhost.Height = _dragChip.ActualHeight;
        DragGhost.Visibility = Visibility.Visible;

        _dragChip.Style = (Style)Resources["PinnedChipPlaceholderStyle"];

        MoveGhost(pointerInRoot);
    }

    private void MoveGhost(Point pointerInRoot)
    {
        var x = pointerInRoot.X - _grabOffset.X;
        var y = pointerInRoot.Y - _grabOffset.Y;

        var maxX = Math.Max(0, RootGrid.ActualWidth - DragGhost.Width + 12);
        var maxY = Math.Max(0, RootGrid.ActualHeight - DragGhost.Height);

        DragGhostShift.X = Math.Clamp(x, -12, maxX);
        DragGhostShift.Y = Math.Clamp(y, 0, maxY);
    }

    private void UpdateDragSlot(Point pointerInPanel)
    {
        if (_dragChip is null || _dragSlot < 0 || _dragSlot >= PinnedPanel.Children.Count)
        {
            return;
        }

        var targetSlot = FindTargetSlot(pointerInPanel);
        if (targetSlot == _dragSlot)
        {
            return;
        }

        PinnedPanel.Children.RemoveAt(_dragSlot);
        PinnedPanel.Children.Insert(targetSlot, _dragChip);
        _dragSlot = targetSlot;
        PinnedPanel.UpdateLayout();
    }

    private int FindTargetSlot(Point pointerInPanel)
    {
        var count = PinnedPanel.Children.Count;
        if (count <= 1)
        {
            return _dragSlot;
        }

        var rects = new List<(int Index, Rect Bounds, bool IsPlaceholder)>(count);
        for (var i = 0; i < count; i++)
        {
            if (PinnedPanel.Children[i] is not FrameworkElement child)
            {
                continue;
            }

            var origin = child.TransformToVisual(PinnedPanel).TransformPoint(default);
            var bounds = new Rect(origin.X, origin.Y, child.ActualWidth, child.ActualHeight);
            var isPlaceholder = i == _dragSlot;

            // 指针仍在占位芯片内部时保持当前位置，避免不同宽度芯片边界抖动。
            if (isPlaceholder &&
                pointerInPanel.X >= bounds.Left - 2 &&
                pointerInPanel.X <= bounds.Right + 2 &&
                pointerInPanel.Y >= bounds.Top - 2 &&
                pointerInPanel.Y <= bounds.Bottom + 2)
            {
                return _dragSlot;
            }

            rects.Add((i, bounds, isPlaceholder));
        }

        if (rects.Count <= 1)
        {
            return _dragSlot;
        }

        // 将芯片按行分组，并记录每个非占位芯片在除去占位项后的相对序号。
        var rows = new List<(double Top, double Bottom, List<(int OtherIndex, Rect Bounds)> Others)>();
        var otherIndex = 0;

        foreach (var entry in rects)
        {
            if (rows.Count == 0 || Math.Abs(entry.Bounds.Top - rows[^1].Top) > 4)
            {
                rows.Add((entry.Bounds.Top, entry.Bounds.Bottom, []));
            }
            else
            {
                var last = rows[^1];
                rows[^1] = (Math.Min(last.Top, entry.Bounds.Top), Math.Max(last.Bottom, entry.Bounds.Bottom), last.Others);
            }

            if (!entry.IsPlaceholder)
            {
                rows[^1].Others.Add((otherIndex, entry.Bounds));
                otherIndex++;
            }
        }

        // 选出指针纵向命中或距离最近的行。
        var selectedRow = rows[0];
        var bestDistance = double.PositiveInfinity;
        foreach (var row in rows)
        {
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

        if (selectedRow.Others.Count == 0)
        {
            return _dragSlot;
        }

        foreach (var other in selectedRow.Others)
        {
            var centerX = other.Bounds.Left + (other.Bounds.Width * 0.5);
            if (pointerInPanel.X < centerX)
            {
                return other.OtherIndex;
            }
        }

        return selectedRow.Others[^1].OtherIndex + 1;
    }

    private void EndDrag(bool restoreOrder)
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
        _dragging = false;

        RootGrid.ReleasePointerCaptures();
        DragGhost.Visibility = Visibility.Collapsed;
        DragGhost.Child = null;
        ProtectedCursor = null;

        if (chip is not null)
        {
            chip.Style = (Style)Resources["PinnedChipBorderStyle"];

            if (restoreOrder &&
                slot != from &&
                from >= 0 &&
                from < PinnedPanel.Children.Count &&
                slot >= 0 &&
                slot < PinnedPanel.Children.Count &&
                ReferenceEquals(PinnedPanel.Children[slot], chip))
            {
                PinnedPanel.Children.RemoveAt(slot);
                PinnedPanel.Children.Insert(from, chip);
            }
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

    private void RenderFeaturesGrid()
    {
        FeaturesGrid.Children.Clear();
        FeaturesGrid.RowDefinitions.Clear();

        var signedIn = _viewModel.IsSignedIn;
        var features = SidebarFeatures.All;
        var rows = (features.Count + 1) / 2;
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
                    Style = (Style)Resources["SecondaryCaptionStyle"],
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
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(7),
                IsEnabled = !blockedByAuth,
                Content = navContent,
            };
            ToolTipService.SetToolTip(navButton, blockedByAuth ? "登录后可访问" : $"打开「{feature.FullLabel}」");
            navButton.Click += (_, _) => FeatureNavigateRequested?.Invoke(this, feature.Key);
            Grid.SetColumn(navButton, 0);
            cardGrid.Children.Add(navButton);

            var actionButton = new Button
            {
                Style = (Style)Resources["BadgeButtonStyle"],
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = canToggle,
                Content = new Icon
                {
                    Size = 12,
                    Data = ResolveIconData(pinned ? "IconSubtract" : "IconAdd"),
                },
            };
            ToolTipService.SetToolTip(
                actionButton,
                pinned ? "从侧栏移除" : (blockedByAuth ? "登录后可用" : (IsFull ? "已达 6 项上限" : "固定到侧栏")));
            actionButton.Click += (_, _) => ToggleFeature(feature.Key);
            Grid.SetColumn(actionButton, 1);
            cardGrid.Children.Add(actionButton);

            var card = new Border
            {
                Style = (Style)Resources["CardBorderStyle"],
                Opacity = blockedByAuth ? 0.55 : 1.0,
                Child = cardGrid,
            };

            Grid.SetRow(card, i / 2);
            Grid.SetColumn(card, i % 2);
            FeaturesGrid.Children.Add(card);
        }
    }

    private void RenderArtistGrids()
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

            RenderArtistGrid(FollowedGrid, FollowedEmptyText, visibleFollowed);
        }

        RenderArtistGrid(
            FrequentGrid,
            FrequentEmptyText,
            _frequentArtists
                .Take(MaxDisplayedArtists)
                .Select(a => (a.Id, a.Name, a.Avatar, true))
                .ToArray());
    }

    private void RenderArtistGrid(
        Grid grid,
        TextBlock emptyText,
        IReadOnlyList<(long Id, string Name, Uri? Avatar, bool ShouldEnrich)> artists)
    {
        grid.Children.Clear();
        grid.RowDefinitions.Clear();

        if (artists.Count == 0)
        {
            grid.Visibility = Visibility.Collapsed;
            emptyText.Visibility = Visibility.Visible;
            return;
        }

        grid.Visibility = Visibility.Visible;
        emptyText.Visibility = Visibility.Collapsed;

        var rows = (artists.Count + 2) / 3;
        for (var r = 0; r < rows; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < artists.Count; i++)
        {
            var entry = artists[i];
            var key = entry.Id.ToString(CultureInfo.InvariantCulture);
            var pinned = IsPinned(SidebarShortcutKind.Artist, key);
            var canToggle = pinned || !IsFull;

            var cardGrid = new Grid();

            var body = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 6,
            };
            body.Children.Add(BuildMiniAvatar(entry.Avatar, 44));
            body.Children.Add(new TextBlock
            {
                Text = entry.Name,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
                MaxWidth = 128,
            });

            var openButton = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(8, 12, 8, 10),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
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

            var badgeButton = new Button
            {
                Style = (Style)Resources["BadgeButtonStyle"],
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 6, 0),
                IsEnabled = canToggle,
                Content = new Icon
                {
                    Size = 11,
                    Data = ResolveIconData(pinned ? "IconSubtract" : "IconAdd"),
                },
            };
            ToolTipService.SetToolTip(
                badgeButton,
                pinned ? "从侧栏移除" : (IsFull ? "已达 6 项上限" : "固定到侧栏"));
            badgeButton.Click += (_, _) => ToggleArtist(entry.Id, entry.Name, entry.Avatar, entry.ShouldEnrich);
            cardGrid.Children.Add(badgeButton);

            var card = new Border
            {
                Style = (Style)Resources["CardBorderStyle"],
                Opacity = pinned ? 0.85 : 1.0,
                Child = cardGrid,
            };

            Grid.SetRow(card, i / 3);
            Grid.SetColumn(card, i % 3);
            grid.Children.Add(card);
        }
    }

    private Border BuildMiniAvatar(Uri? avatar, double size)
    {
        var border = new Border
        {
            Style = (Style)Resources["AvatarBorderStyle"],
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
                Data = ResolveIconData("IconPerson"),
            };
        }

        return border;
    }

    private static string ResolveIconData(string resourceKey) =>
        Application.Current.Resources.TryGetValue(resourceKey, out var value) && value is string path
            ? path
            : "";
}
