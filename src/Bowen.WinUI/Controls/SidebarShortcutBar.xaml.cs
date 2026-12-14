using System.ComponentModel;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 侧栏顶部的自定义快捷区：展开态为 2 列宫格（最多 6 项）+ 虚线自定义入口，
/// 收起态（48 DIP）自动折为单列图标。
/// </summary>
public sealed partial class SidebarShortcutBar : UserControl
{
    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(
            nameof(IsCompact),
            typeof(bool),
            typeof(SidebarShortcutBar),
            new PropertyMetadata(false, OnIsCompactChanged));

    private readonly SolidColorBrush _transparentBrush = new(Microsoft.UI.Colors.Transparent);
    private SidebarShortcutsViewModel? _viewModel;
    private bool _attached;
    private bool _expandedDirty = true;
    private bool _compactDirty = true;
    private bool _rebuildScheduled;
    private readonly List<SidebarShortcutItem> _subscribedItems = [];
    private readonly List<TileRefs> _expandedTiles = [];
    private readonly List<TileRefs> _compactTiles = [];

    public SidebarShortcutBar()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public event EventHandler<SidebarShortcutItem>? ShortcutInvoked;

    public event EventHandler? CustomizeRequested;

    public void Bind(SidebarShortcutsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        if (ReferenceEquals(_viewModel, viewModel))
        {
            AttachViewModel();
            return;
        }

        DetachViewModel();
        _viewModel = viewModel;
        AttachViewModel();
        CustomizeLabel.Text = _viewModel.CustomizeButtonLabel;
        MarkBothPanelsDirty();
        RebuildActivePanel();
    }

    private static void OnIsCompactChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (SidebarShortcutBar)d;
        var compact = (bool)e.NewValue;
        bar.ExpandedPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        bar.CompactPanel.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        bar.RebuildActivePanelIfDirty();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && !_attached)
        {
            AttachViewModel();
            CustomizeLabel.Text = _viewModel.CustomizeButtonLabel;
            MarkBothPanelsDirty();
            RebuildActivePanel();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _rebuildScheduled = false;
        DetachViewModel();
    }

    private void AttachViewModel()
    {
        if (_viewModel is null || _attached)
        {
            return;
        }

        _viewModel.VisibleShortcutsChanged += OnVisibleShortcutsChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _attached = true;
    }

    private void DetachViewModel()
    {
        if (_viewModel is not null && _attached)
        {
            _viewModel.VisibleShortcutsChanged -= OnVisibleShortcutsChanged;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _attached = false;
        }

        ClearItemSubscriptions();
    }

    private void ClearItemSubscriptions()
    {
        foreach (var item in _subscribedItems)
        {
            item.PropertyChanged -= OnShortcutItemPropertyChanged;
        }

        _subscribedItems.Clear();
    }

    private void ResubscribeItems()
    {
        ClearItemSubscriptions();
        if (_viewModel is null)
        {
            return;
        }

        foreach (var item in _viewModel.VisibleShortcuts)
        {
            item.PropertyChanged += OnShortcutItemPropertyChanged;
            _subscribedItems.Add(item);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is not null && e.PropertyName == nameof(SidebarShortcutsViewModel.CustomizeButtonLabel))
        {
            CustomizeLabel.Text = _viewModel.CustomizeButtonLabel;
        }
    }

    private void OnVisibleShortcutsChanged(object? sender, EventArgs e)
    {
        MarkBothPanelsDirty();
        ScheduleRebuild();
    }

    private void OnShortcutItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SidebarShortcutItem.IsSelected))
        {
            SyncSelectionVisuals();
            return;
        }

        if (sender is not SidebarShortcutItem item)
        {
            return;
        }

        if (e.PropertyName == nameof(SidebarShortcutItem.DisplayName))
        {
            SyncItemTextVisuals(item);
        }
        else if (e.PropertyName == nameof(SidebarShortcutItem.AvatarSource))
        {
            SyncItemAvatarVisuals(item);
        }
    }

    private void MarkBothPanelsDirty()
    {
        _expandedDirty = true;
        _compactDirty = true;
    }

    private void ScheduleRebuild()
    {
        if (_rebuildScheduled)
        {
            return;
        }

        if (DispatcherQueue is { } queue)
        {
            _rebuildScheduled = true;
            // 用 Normal 优先级合并同帧更新，确保改动在弹窗仍打开时立即落地，不积压到关闭动画期间。
            if (!queue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
            {
                if (!_rebuildScheduled)
                {
                    return;
                }

                _rebuildScheduled = false;
                if (_attached)
                {
                    RebuildActivePanelIfDirty();
                }
            }))
            {
                _rebuildScheduled = false;
                RebuildActivePanel();
            }
        }
        else
        {
            RebuildActivePanel();
        }
    }

    private void RebuildActivePanelIfDirty()
    {
        if ((IsCompact && !_compactDirty) || (!IsCompact && !_expandedDirty))
        {
            return;
        }

        RebuildActivePanel();
    }

    private void RebuildActivePanel()
    {
        ResubscribeItems();

        if (IsCompact)
        {
            RebuildCompactPanel();
        }
        else
        {
            RebuildExpandedPanel();
        }
    }

    private void RebuildExpandedPanel()
    {
        TileGrid.Children.Clear();
        TileGrid.RowDefinitions.Clear();
        _expandedTiles.Clear();
        _expandedDirty = false;

        if (_viewModel is null)
        {
            TileGrid.Visibility = Visibility.Collapsed;
            return;
        }

        var items = _viewModel.VisibleShortcuts;
        TileGrid.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var rows = (items.Count + 1) / 2;
        for (var r = 0; r < rows; r++)
        {
            TileGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        }

        for (var i = 0; i < items.Count; i++)
        {
            var tile = BuildExpandedTile(items[i], out var refs);
            Grid.SetRow(tile, i / 2);
            Grid.SetColumn(tile, i % 2);
            TileGrid.Children.Add(tile);
            _expandedTiles.Add(refs);
        }

        SyncPanelSelection(_expandedTiles);
    }

    private void RebuildCompactPanel()
    {
        CompactList.Children.Clear();
        _compactTiles.Clear();
        _compactDirty = false;

        if (_viewModel is null)
        {
            return;
        }

        foreach (var item in _viewModel.VisibleShortcuts)
        {
            CompactList.Children.Add(BuildCompactTile(item, out var refs));
            _compactTiles.Add(refs);
        }

        SyncPanelSelection(_compactTiles);
    }

    private Grid BuildExpandedTile(SidebarShortcutItem item, out TileRefs refs)
    {
        var host = new Grid { Tag = item };

        var idleBg = new Border { Style = (Style)Resources["ShortcutIdleBgStyle"] };
        host.Children.Add(idleBg);

        var selectedBg = new Border
        {
            Name = "SelectedBg",
            Style = (Style)Resources["ShortcutSelectedBgStyle"],
            Visibility = item.SelectedVisibility,
        };
        host.Children.Add(selectedBg);

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var visual = BuildLeadingVisual(item, iconSize: 16, avatarSize: 20, out var avatarHost);
        visual.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(visual);

        var label = new TextBlock
        {
            Text = item.DisplayName,
            FontSize = 12,
            MaxWidth = item.IsArtist ? 52 : 56,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
        };
        content.Children.Add(label);

        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(6, 0, 6, 0),
            Background = _transparentBrush,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Content = content,
            Tag = item,
        };
        ToolTipService.SetToolTip(button, item.ToolTipText);
        button.Click += OnTileClick;
        host.Children.Add(button);

        refs = new TileRefs(item, selectedBg, button, avatarHost, label, IconSize: 16);
        return host;
    }

    private Grid BuildCompactTile(SidebarShortcutItem item, out TileRefs refs)
    {
        var host = new Grid
        {
            Width = 40,
            Height = 36,
            HorizontalAlignment = HorizontalAlignment.Center,
            Tag = item,
        };

        var selectedBg = new Border
        {
            Name = "SelectedBg",
            Style = (Style)Resources["ShortcutSelectedBgStyle"],
            Visibility = item.SelectedVisibility,
        };
        host.Children.Add(selectedBg);

        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            Background = _transparentBrush,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Content = BuildLeadingVisual(item, iconSize: 16, avatarSize: 22, out var avatarHost),
            Tag = item,
        };
        ToolTipService.SetToolTip(button, item.ToolTipText);
        button.Click += OnTileClick;
        host.Children.Add(button);

        refs = new TileRefs(item, selectedBg, button, avatarHost, LabelText: null, IconSize: 16);
        return host;
    }

    private FrameworkElement BuildLeadingVisual(
        SidebarShortcutItem item,
        double iconSize,
        double avatarSize,
        out Border? avatarHost)
    {
        if (item.IsArtist)
        {
            var container = new Border
            {
                Style = (Style)Resources["ShortcutAvatarHostStyle"],
                Width = avatarSize,
                Height = avatarSize,
                CornerRadius = new CornerRadius(avatarSize / 2),
            };

            ApplyAvatarContent(container, item, iconSize);
            avatarHost = container;
            return container;
        }

        avatarHost = null;
        return new Icon
        {
            Size = iconSize,
            Data = ResolveIconData(item.IconResourceKey),
        };
    }

    private static void ApplyAvatarContent(Border container, SidebarShortcutItem item, double iconSize)
    {
        if (item.HasAvatar && item.AvatarSource is { } source)
        {
            if (container.Child is Image image)
            {
                image.Source = source;
            }
            else
            {
                container.Child = new Image
                {
                    Source = source,
                    Stretch = Stretch.UniformToFill,
                };
            }
        }
        else
        {
            container.Child = new Icon
            {
                Size = iconSize - 2,
                Data = ResolveIconData("IconPerson"),
            };
        }
    }

    private static string ResolveIconData(string resourceKey) =>
        Application.Current.Resources.TryGetValue(resourceKey, out var value) && value is string path
            ? path
            : "";

    private void SyncSelectionVisuals()
    {
        if (!_expandedDirty)
        {
            SyncPanelSelection(_expandedTiles);
        }

        if (!_compactDirty)
        {
            SyncPanelSelection(_compactTiles);
        }
    }

    private static void SyncPanelSelection(List<TileRefs> tiles)
    {
        foreach (var tile in tiles)
        {
            tile.SelectedBg.Visibility = tile.Item.SelectedVisibility;
        }
    }

    private void SyncItemTextVisuals(SidebarShortcutItem target)
    {
        if (!_expandedDirty)
        {
            SyncPanelItemText(_expandedTiles, target);
        }

        if (!_compactDirty)
        {
            SyncPanelItemText(_compactTiles, target);
        }
    }

    private static void SyncPanelItemText(List<TileRefs> tiles, SidebarShortcutItem target)
    {
        foreach (var tile in tiles)
        {
            if (!ReferenceEquals(tile.Item, target))
            {
                continue;
            }

            if (tile.LabelText is not null)
            {
                tile.LabelText.Text = target.DisplayName;
            }

            ToolTipService.SetToolTip(tile.Button, target.ToolTipText);
        }
    }

    private void SyncItemAvatarVisuals(SidebarShortcutItem target)
    {
        if (!_expandedDirty)
        {
            SyncPanelItemAvatar(_expandedTiles, target);
        }

        if (!_compactDirty)
        {
            SyncPanelItemAvatar(_compactTiles, target);
        }
    }

    private static void SyncPanelItemAvatar(List<TileRefs> tiles, SidebarShortcutItem target)
    {
        foreach (var tile in tiles)
        {
            if (ReferenceEquals(tile.Item, target) && tile.AvatarHost is not null)
            {
                ApplyAvatarContent(tile.AvatarHost, target, tile.IconSize);
            }
        }
    }

    private void OnTileClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: SidebarShortcutItem item })
        {
            ShortcutInvoked?.Invoke(this, item);
        }
    }

    private void OnCustomizeClick(object sender, RoutedEventArgs e) =>
        CustomizeRequested?.Invoke(this, EventArgs.Empty);

    private readonly record struct TileRefs(
        SidebarShortcutItem Item,
        Border SelectedBg,
        Button Button,
        Border? AvatarHost,
        TextBlock? LabelText,
        double IconSize);
}
