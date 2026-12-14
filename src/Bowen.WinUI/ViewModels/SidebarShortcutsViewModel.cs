using Bowen.Core.Api;
using Bowen.Core.Models;
using Bowen.Core.Services.Abstractions;
using Bowen.WinUI.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Bowen.WinUI.ViewModels;

/// <summary>侧栏顶部自定义宫格里的单条展示项。</summary>
public sealed partial class SidebarShortcutItem : ObservableObject
{
    public SidebarShortcutItem(
        SidebarShortcut shortcut,
        string displayName,
        string toolTipText,
        string iconResourceKey)
    {
        Shortcut = shortcut;
        DisplayName = displayName;
        ToolTipText = toolTipText;
        IconResourceKey = iconResourceKey;
    }

    public SidebarShortcut Shortcut { get; private set; }

    public SidebarShortcutKind Kind => Shortcut.Kind;

    public string Key => Shortcut.Key;

    public bool IsArtist => Shortcut.Kind == SidebarShortcutKind.Artist;

    public bool IsFeature => Shortcut.Kind == SidebarShortcutKind.Feature;

    public string? FeatureKey => IsFeature ? Shortcut.Key : null;

    public long? ArtistId => Shortcut.TryGetArtistId(out var id) ? id : null;

    public string DisplayName { get; private set; }

    public string ToolTipText { get; private set; }

    public string IconResourceKey { get; }

    public Uri? AvatarUri => Shortcut.TryGetAvatarUri();

    public ImageSource? AvatarSource => IsArtist ? CoverImageCache.Get(AvatarUri, 128) : null;

    public bool HasAvatar => IsArtist && AvatarUri is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedVisibility))]
    public partial bool IsSelected { get; set; }

    public Visibility SelectedVisibility => IsSelected ? Visibility.Visible : Visibility.Collapsed;

    internal void UpdateArtistMetadata(SidebarShortcut updatedShortcut)
    {
        var nameChanged = !string.Equals(DisplayName, updatedShortcut.Name, StringComparison.Ordinal);
        var avatarChanged = !string.Equals(Shortcut.AvatarUrl, updatedShortcut.AvatarUrl, StringComparison.Ordinal);

        Shortcut = updatedShortcut;
        DisplayName = updatedShortcut.Name;
        ToolTipText = updatedShortcut.Name;

        if (nameChanged)
        {
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(ToolTipText));
        }

        if (avatarChanged)
        {
            OnPropertyChanged(nameof(AvatarUri));
            OnPropertyChanged(nameof(AvatarSource));
            OnPropertyChanged(nameof(HasAvatar));
        }
    }
}

/// <summary>自定义管理面板加载出来的歌手候选结果。</summary>
public sealed record SidebarArtistCandidates(
    IReadOnlyList<Artist> FollowedArtists,
    string? FollowedError,
    IReadOnlyList<FrequentArtist> FrequentArtists);

/// <summary>
/// 侧栏顶部自定义快捷入口的状态与持久化协调器。
/// </summary>
public sealed partial class SidebarShortcutsViewModel : ObservableObject
{
    private readonly ISettingsStore _settings;
    private readonly IBodianApi _api;
    private readonly IPlayHistoryStore _history;
    private readonly IBodianLogin _login;
    private readonly ILogger<SidebarShortcutsViewModel> _logger;
    private readonly DispatcherQueue? _dispatcher = DispatcherQueue.GetForCurrentThread();

    private IReadOnlyList<SidebarShortcut> _configured = [];
    private List<SidebarShortcutItem> _visibleShortcuts = [];
    private bool? _lastSignedIn;
    private string? _activeFeatureKey;
    private long? _activeArtistId;

    public SidebarShortcutsViewModel(
        ISettingsStore settings,
        IBodianApi api,
        IPlayHistoryStore history,
        IBodianLogin login,
        ILogger<SidebarShortcutsViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(login);

        _settings = settings;
        _api = api;
        _history = history;
        _login = login;
        _logger = logger ?? NullLogger<SidebarShortcutsViewModel>.Instance;

        _configured = (_settings.Current.Sidebar ?? new SidebarSettings()).Normalized().Shortcuts
            ?? SidebarSettings.CreateDefaultShortcuts();

        RebuildVisibleItems();
    }

    /// <summary>当前登录态下在侧栏顶部实际显示的快捷项。</summary>
    public IReadOnlyList<SidebarShortcutItem> VisibleShortcuts => _visibleShortcuts;

    /// <summary>顶部可见快捷项集合批量更新后触发（单次通知，避免逐项重建视觉树）。</summary>
    public event EventHandler? VisibleShortcutsChanged;

    /// <summary>已配置的快捷项快照（包含未登录时暂时隐藏的功能项）。</summary>
    public IReadOnlyList<SidebarShortcut> ConfiguredShortcuts => _configured;

    public bool IsSignedIn => _login.IsAuthenticated;

    public int ConfiguredCount => _configured.Count;

    public bool IsFull => _configured.Count >= SidebarSettings.MaxShortcuts;

    public string CustomizeButtonLabel => IsFull ? "管理快捷" : "自定义快捷";

    public event EventHandler? ShortcutsChanged;

    public static string GetFeatureIconKey(string featureKey) => featureKey switch
    {
        SidebarFeatures.Discover => "IconCompass",
        SidebarFeatures.Bangs => "IconChart",
        SidebarFeatures.Library => "IconViewGrid",
        SidebarFeatures.CollectedAlbums => "IconDisc",
        SidebarFeatures.FollowedArtists => "IconPerson",
        SidebarFeatures.AudioMemory => "IconTimeout",
        _ => "IconCompass",
    };

    /// <summary>登录态变化后重算顶部可见项，不改持久化配置。</summary>
    public void RefreshVisibility()
    {
        var signedIn = _login.IsAuthenticated;
        if (_lastSignedIn == signedIn)
        {
            return;
        }

        RebuildVisibleItems();
        OnPropertyChanged(nameof(IsSignedIn));
    }

    /// <summary>同步顶部宫格的选中态，返回是否有项命中高亮。</summary>
    public bool SetActiveSelection(string? featureKey, long? artistId)
    {
        _activeFeatureKey = featureKey;
        _activeArtistId = artistId;

        var matched = false;
        foreach (var item in VisibleShortcuts)
        {
            var selected = (item.IsFeature && featureKey is not null &&
                            string.Equals(item.FeatureKey, featureKey, StringComparison.OrdinalIgnoreCase))
                           || (item.IsArtist && artistId is { } id && item.ArtistId == id);

            item.IsSelected = selected;
            if (selected)
            {
                matched = true;
            }
        }

        return matched;
    }

    /// <summary>检查某项是否已被固定。</summary>
    public bool IsPinned(SidebarShortcutKind kind, string key) =>
        _configured.Any(s => s.Kind == kind && string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>获取已保存的侧栏展开宽度（已经过范围规范化）。</summary>
    public double GetSidebarWidth() =>
        SidebarSettings.NormalizeWidth(_settings.Current.Sidebar?.Width);

    /// <summary>保存侧栏展开宽度（后台防抖落盘，不影响已固定的快捷入口）。</summary>
    public void SaveSidebarWidth(double width)
    {
        var normalizedWidth = SidebarSettings.NormalizeWidth(width);
        _settings.Update(current =>
        {
            var existing = (current.Sidebar ?? new SidebarSettings()).Normalized();
            current.Sidebar = existing with { Width = normalizedWidth };
        });
    }

    /// <summary>保存新的快捷配置并立即刷新侧栏（持久化走后台防抖落盘）。</summary>
    public void SaveShortcuts(IReadOnlyList<SidebarShortcut> shortcuts)
    {
        ArgumentNullException.ThrowIfNull(shortcuts);

        var normalized = new SidebarSettings { Shortcuts = shortcuts.ToArray() }.Normalized();
        _configured = normalized.Shortcuts ?? [];

        _settings.Update(current =>
        {
            var existingWidth = current.Sidebar?.Width;
            current.Sidebar = (normalized with { Width = existingWidth }).Normalized();
        });

        RebuildVisibleItems();
        NotifySummaryChanged();
        ShortcutsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>把待写的快捷配置立即刷入磁盘（可在后台线程调用）。</summary>
    public void FlushSettings() => _settings.Flush();

    /// <summary>恢复默认的 3 个快捷功能。</summary>
    public void ResetToDefault() => SaveShortcuts(SidebarSettings.CreateDefaultShortcuts());

    /// <summary>
    /// 为刚固定的歌手补充真实肖像 URL（例如从本地历史固定时只有曲目封面兜底）。
    /// 失败静默忽略，保留原快照。
    /// </summary>
    public async Task TryEnrichArtistAvatarAsync(long artistId, CancellationToken cancellationToken = default)
    {
        if (artistId <= 0)
        {
            return;
        }

        try
        {
            var detail = await _api.GetArtistInfoAsync(artistId, cancellationToken).ConfigureAwait(false);
            if (detail?.CoverImage is null)
            {
                return;
            }

            var updatedAvatar = detail.CoverImage.AbsoluteUri;
            void Apply()
            {
                SidebarShortcut? updatedShortcut = null;
                var next = new List<SidebarShortcut>(_configured.Count);

                foreach (var item in _configured)
                {
                    if (item.TryGetArtistId(out var id) && id == artistId &&
                        !string.Equals(item.AvatarUrl, updatedAvatar, StringComparison.Ordinal))
                    {
                        updatedShortcut = item with
                        {
                            AvatarUrl = updatedAvatar,
                            Name = string.IsNullOrWhiteSpace(detail.Name) ? item.Name : detail.Name,
                        };
                        next.Add(updatedShortcut);
                    }
                    else
                    {
                        next.Add(item);
                    }
                }

                if (updatedShortcut is null)
                {
                    return;
                }

                // 原地更新头像与名称并落盘，避免整栏重建打断弹窗关闭动画。
                var normalized = new SidebarSettings { Shortcuts = next.ToArray() }.Normalized();
                _configured = normalized.Shortcuts ?? [];

                _settings.Update(current =>
                {
                    var existingWidth = current.Sidebar?.Width;
                    current.Sidebar = (normalized with { Width = existingWidth }).Normalized();
                });

                foreach (var visible in _visibleShortcuts)
                {
                    if (visible.IsArtist && visible.ArtistId == artistId)
                    {
                        visible.UpdateArtistMetadata(updatedShortcut);
                    }
                }
            }

            if (_dispatcher is not null)
            {
                _dispatcher.TryEnqueue(Apply);
            }
            else
            {
                Apply();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "补充侧栏歌手 {ArtistId} 头像失败，保留原封面", artistId);
        }
    }

    /// <summary>打开管理面板时按需加载「关注的歌手」与「最近常听歌手」（周播放优先，失败回退本地历史）。</summary>
    public async Task<SidebarArtistCandidates> LoadCandidatesAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Artist> followed = [];
        string? followedError = null;
        Dictionary<long, Uri?>? knownAvatars = null;
        IReadOnlyList<FrequentArtist> frequent = [];

        if (_login.IsAuthenticated)
        {
            var followedTask = TryLoadFollowedArtistsAsync(cancellationToken);
            var weeklyTask = TryLoadWeeklyRankingAsync(cancellationToken);

            await Task.WhenAll(followedTask, weeklyTask).ConfigureAwait(true);

            var followedResult = await followedTask.ConfigureAwait(true);
            followed = followedResult.Artists;
            followedError = followedResult.Error;

            if (followed.Count > 0)
            {
                knownAvatars = new Dictionary<long, Uri?>(followed.Count);
                foreach (var artist in followed)
                {
                    if (artist.Id > 0 && artist.CoverImage is not null)
                    {
                        knownAvatars[artist.Id] = artist.CoverImage;
                    }
                }
            }

            var weekly = await weeklyTask.ConfigureAwait(true);
            if (weekly is { Count: > 0 })
            {
                frequent = FrequentArtists.FromWeeklyRanking(weekly, knownAvatars, FrequentArtists.DefaultMaxCount);
            }
        }

        if (frequent.Count == 0)
        {
            try
            {
                var recent = await _history.GetRecentAsync(500, cancellationToken).ConfigureAwait(true);
                frequent = FrequentArtists.FromHistory(recent, knownAvatars, FrequentArtists.DefaultMaxCount);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "聚合本地最近常听歌手失败");
            }
        }

        return new SidebarArtistCandidates(followed, followedError, frequent);
    }

    private async Task<(IReadOnlyList<Artist> Artists, string? Error)> TryLoadFollowedArtistsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var artists = await _api.GetFollowedArtistsAsync(cancellationToken).ConfigureAwait(false);
            return (artists, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "加载侧栏自定义面板的关注歌手失败");
            return ([], "加载关注歌手失败，请稍后重试。");
        }
    }

    private async Task<IReadOnlyList<Bowen.Core.Models.AudioMemory.PlayRankingEntry>?> TryLoadWeeklyRankingAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _api.GetWeeklyPlayRankingAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "加载周播放排行失败，回退本地播放历史");
            return null;
        }
    }

    private void RebuildVisibleItems()
    {
        var signedIn = _login.IsAuthenticated;
        _lastSignedIn = signedIn;

        var next = new List<SidebarShortcutItem>(_configured.Count);

        foreach (var shortcut in _configured)
        {
            if (shortcut.Kind == SidebarShortcutKind.Feature)
            {
                var def = SidebarFeatures.Find(shortcut.Key);
                if (def is null || (def.RequiresSignIn && !signedIn))
                {
                    continue;
                }

                next.Add(new SidebarShortcutItem(
                    shortcut,
                    def.ShortLabel,
                    def.FullLabel,
                    GetFeatureIconKey(def.Key)));
            }
            else if (shortcut.Kind == SidebarShortcutKind.Artist && shortcut.TryGetArtistId(out _))
            {
                next.Add(new SidebarShortcutItem(
                    shortcut,
                    shortcut.Name,
                    shortcut.Name,
                    "IconPerson"));
            }
        }

        _visibleShortcuts = next;
        SetActiveSelection(_activeFeatureKey, _activeArtistId);
        VisibleShortcutsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(ConfiguredCount));
        OnPropertyChanged(nameof(IsFull));
        OnPropertyChanged(nameof(CustomizeButtonLabel));
    }
}
