using System.Collections.Specialized;
using System.ComponentModel;
using Bowen.WinUI.ViewModels;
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

    private SidebarShortcutsViewModel? _viewModel;
    private bool _attached;
    private readonly List<SidebarShortcutItem> _subscribedItems = [];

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
        RebuildItems();
    }

    private static void OnIsCompactChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (SidebarShortcutBar)d;
        var compact = (bool)e.NewValue;
        bar.ExpandedPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        bar.CompactPanel.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && !_attached)
        {
            AttachViewModel();
            CustomizeLabel.Text = _viewModel.CustomizeButtonLabel;
            RebuildItems();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => DetachViewModel();

    private void AttachViewModel()
    {
        if (_viewModel is null || _attached)
        {
            return;
        }

        _viewModel.VisibleShortcuts.CollectionChanged += OnVisibleShortcutsChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _attached = true;
    }

    private void DetachViewModel()
    {
        if (_viewModel is not null && _attached)
        {
            _viewModel.VisibleShortcuts.CollectionChanged -= OnVisibleShortcutsChanged;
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

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is not null && e.PropertyName == nameof(SidebarShortcutsViewModel.CustomizeButtonLabel))
        {
            CustomizeLabel.Text = _viewModel.CustomizeButtonLabel;
        }
    }

    private void OnVisibleShortcutsChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildItems();

    private void OnShortcutItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SidebarShortcutItem.IsSelected))
        {
            SyncSelectionVisuals();
        }
    }

    private void RebuildItems()
    {
        ClearItemSubscriptions();
        TileGrid.Children.Clear();
        TileGrid.RowDefinitions.Clear();
        CompactList.Children.Clear();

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
            var item = items[i];
            item.PropertyChanged += OnShortcutItemPropertyChanged;
            _subscribedItems.Add(item);

            var tile = BuildExpandedTile(item);
            Grid.SetRow(tile, i / 2);
            Grid.SetColumn(tile, i % 2);
            TileGrid.Children.Add(tile);

            CompactList.Children.Add(BuildCompactTile(item));
        }

        SyncSelectionVisuals();
    }

    private Grid BuildExpandedTile(SidebarShortcutItem item)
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

        var visual = BuildLeadingVisual(item, iconSize: 16, avatarSize: 20);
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
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Content = content,
            Tag = item,
        };
        ToolTipService.SetToolTip(button, item.ToolTipText);
        button.Click += OnTileClick;
        host.Children.Add(button);

        return host;
    }

    private Grid BuildCompactTile(SidebarShortcutItem item)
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
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Content = BuildLeadingVisual(item, iconSize: 16, avatarSize: 22),
            Tag = item,
        };
        ToolTipService.SetToolTip(button, item.ToolTipText);
        button.Click += OnTileClick;
        host.Children.Add(button);

        return host;
    }

    private FrameworkElement BuildLeadingVisual(SidebarShortcutItem item, double iconSize, double avatarSize)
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

            if (item.HasAvatar && item.AvatarSource is not null)
            {
                container.Child = new Image
                {
                    Source = item.AvatarSource,
                    Stretch = Stretch.UniformToFill,
                };
            }
            else
            {
                container.Child = new Icon
                {
                    Size = iconSize - 2,
                    Data = ResolveIconData("IconPerson"),
                };
            }

            return container;
        }

        return new Icon
        {
            Size = iconSize,
            Data = ResolveIconData(item.IconResourceKey),
        };
    }

    private static string ResolveIconData(string resourceKey) =>
        Application.Current.Resources.TryGetValue(resourceKey, out var value) && value is string path
            ? path
            : "";

    private void SyncSelectionVisuals()
    {
        SyncPanelSelection(TileGrid.Children);
        SyncPanelSelection(CompactList.Children);
    }

    private static void SyncPanelSelection(UIElementCollection children)
    {
        foreach (var child in children)
        {
            if (child is Grid { Tag: SidebarShortcutItem item } host)
            {
                foreach (var inner in host.Children)
                {
                    if (inner is Border { Name: "SelectedBg" } bg)
                    {
                        bg.Visibility = item.SelectedVisibility;
                    }
                }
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
}
