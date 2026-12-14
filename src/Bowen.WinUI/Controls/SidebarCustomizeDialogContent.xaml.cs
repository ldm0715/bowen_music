using System.Globalization;
using Bowen.Core.Models;
using Bowen.WinUI.Media;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 「自定义侧栏」对话框内容：管理已固定项排序与增删，支持常用功能、关注歌手与最近常听歌手。
/// 每次增删或调序即时保存并刷新侧栏。
/// </summary>
public sealed partial class SidebarCustomizeDialogContent : UserControl
{
    private const int MaxDisplayedArtists = 6;

    private readonly SidebarShortcutsViewModel _viewModel;
    private readonly List<SidebarShortcut> _current;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    private IReadOnlyList<Artist> _followedArtists = [];
    private IReadOnlyList<FrequentArtist> _frequentArtists = [];
    private string _followedQuery = "";

    public SidebarCustomizeDialogContent(SidebarShortcutsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        _viewModel = viewModel;
        _current = [.. viewModel.ConfiguredShortcuts];

        InitializeComponent();

        FollowedSection.Visibility = _viewModel.IsSignedIn ? Visibility.Visible : Visibility.Collapsed;
        RenderAll();
        _ = LoadCandidatesAsync();
    }

    /// <summary>用户点击了「常用功能」卡片主体，请求直接打开该页面并关闭对话框。</summary>
    public event EventHandler<string>? FeatureNavigateRequested;

    /// <summary>用户点击了歌手卡片主体，请求直接打开该歌手详情页并关闭对话框。</summary>
    public event EventHandler<Artist>? ArtistNavigateRequested;

    /// <summary>幂等取消在途加载并释放令牌源。</summary>
    public void DisposePending()
    {
        _disposed = true;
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

    private void MovePinned(int index, int delta)
    {
        var target = index + delta;
        if (index < 0 || index >= _current.Count || target < 0 || target >= _current.Count)
        {
            return;
        }

        (_current[index], _current[target]) = (_current[target], _current[index]);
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
        PinnedPanel.Children.Clear();
        PinnedEmptyText.Visibility = _current.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        for (var i = 0; i < _current.Count; i++)
        {
            var index = i;
            var item = _current[i];

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
            };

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

            if (_current.Count > 1)
            {
                var leftBtn = new Button
                {
                    Style = (Style)Resources["MiniIconButtonStyle"],
                    IsEnabled = index > 0,
                    Content = new Icon { Size = 10, Data = ResolveIconData("IconChevronLeft") },
                };
                ToolTipService.SetToolTip(leftBtn, "左移");
                leftBtn.Click += (_, _) => MovePinned(index, -1);
                row.Children.Add(leftBtn);

                var rightBtn = new Button
                {
                    Style = (Style)Resources["MiniIconButtonStyle"],
                    IsEnabled = index < _current.Count - 1,
                    Content = new Icon { Size = 10, Data = ResolveIconData("IconChevronRight") },
                };
                ToolTipService.SetToolTip(rightBtn, "右移");
                rightBtn.Click += (_, _) => MovePinned(index, 1);
                row.Children.Add(rightBtn);
            }

            var removeBtn = new Button
            {
                Style = (Style)Resources["MiniIconButtonStyle"],
                Content = new Icon { Size = 10, Data = ResolveIconData("IconDismiss") },
            };
            ToolTipService.SetToolTip(removeBtn, "移除");
            removeBtn.Click += (_, _) => RemovePinnedAt(index);
            row.Children.Add(removeBtn);

            var chip = new Border
            {
                Style = (Style)Resources["PinnedChipBorderStyle"],
                Child = row,
            };

            PinnedPanel.Children.Add(chip);
        }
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
