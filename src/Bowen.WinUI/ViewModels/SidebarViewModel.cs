using System.Collections.ObjectModel;
using System.Windows.Input;
using Bowen.Core.Api;
using Bowen.Core.Api.Paging;
using Bowen.Core.Diagnostics;
using Bowen.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Xaml;

namespace Bowen.WinUI.ViewModels;

/// <summary>侧栏底部歌单区的页签。</summary>
public enum SidebarPlaylistTab
{
    Created,
    Collected,
}

/// <summary>
/// 侧栏底部歌单区状态（自建歌单与收藏歌单双页签）。
/// 自建歌单在登录后自动加载；收藏歌单在首次切换到该页签时懒加载并支持翻页。
/// </summary>
public sealed partial class SidebarViewModel : ObservableObject
{
    private readonly IBodianApi _api;
    private readonly ILogger<SidebarViewModel> _logger;
    private readonly HashSet<long> _collectedSeenIds = [];

    private PagedCursor? _collectedCursor;
    private bool _collectedLoaded;
    private int _collectedGeneration;

    public SidebarViewModel(IBodianApi api, ILogger<SidebarViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(api);

        _api = api;
        _logger = logger ?? NullLogger<SidebarViewModel>.Instance;
        LoadMoreCollectedCommand = new AsyncRelayCommand(() => LoadMoreCollectedAsync());
    }

    /// <summary>自建歌单。</summary>
    public ObservableCollection<Playlist> Playlists { get; } = [];

    /// <summary>收藏歌单。</summary>
    public ObservableCollection<Playlist> CollectedPlaylists { get; } = [];

    /// <summary>收藏歌单滚底翻页命令。</summary>
    public IAsyncRelayCommand LoadMoreCollectedCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCreatedTab))]
    [NotifyPropertyChangedFor(nameof(IsCollectedTab))]
    [NotifyPropertyChangedFor(nameof(ActivePlaylists))]
    [NotifyPropertyChangedFor(nameof(ActiveError))]
    [NotifyPropertyChangedFor(nameof(ShowActiveInitialLoading))]
    [NotifyPropertyChangedFor(nameof(CanRefreshActive))]
    [NotifyPropertyChangedFor(nameof(CreatedActionsVisibility))]
    [NotifyPropertyChangedFor(nameof(ActiveHasMore))]
    [NotifyPropertyChangedFor(nameof(ActiveLoadMoreCommand))]
    public partial SidebarPlaylistTab ActiveTab { get; set; } = SidebarPlaylistTab.Created;

    public bool IsCreatedTab => ActiveTab == SidebarPlaylistTab.Created;

    public bool IsCollectedTab => ActiveTab == SidebarPlaylistTab.Collected;

    /// <summary>当前页签展示的歌单集合。</summary>
    public ObservableCollection<Playlist> ActivePlaylists =>
        IsCreatedTab ? Playlists : CollectedPlaylists;

    /// <summary>当前页签的加载错误。</summary>
    public LoadErrorInfo? ActiveError => IsCreatedTab ? Error : CollectedError;

    /// <summary>当前页签是否处于首次空列表加载态。</summary>
    public bool ShowActiveInitialLoading =>
        IsCreatedTab ? ShowInitialLoading : ShowCollectedInitialLoading;

    /// <summary>当前页签是否允许刷新。</summary>
    public bool CanRefreshActive => IsCreatedTab ? CanRefresh : !IsCollectedBusy;

    /// <summary>新建与导入按钮仅在自建页签显示。</summary>
    public Visibility CreatedActionsVisibility =>
        IsCreatedTab ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>当前页签是否还有下一页（仅收藏歌单支持分页）。</summary>
    public bool ActiveHasMore => IsCollectedTab && HasMoreCollected;

    /// <summary>当前页签的加载更多命令。</summary>
    public ICommand? ActiveLoadMoreCommand => IsCollectedTab ? LoadMoreCollectedCommand : null;

    /// <summary>自建歌单拉取失败文案。</summary>
    [ObservableProperty]
    public partial string? ErrorText { get; set; }

    /// <summary>自建歌单拉取失败的结构化错误。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveError))]
    public partial LoadErrorInfo? Error { get; set; }

    /// <summary>收藏歌单拉取失败的结构化错误。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveError))]
    public partial LoadErrorInfo? CollectedError { get; set; }

    /// <summary>新建歌单失败文案，与列表错误独立。</summary>
    [ObservableProperty]
    public partial string? CreateErrorText { get; set; }

    /// <summary>自建歌单加载中。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    [NotifyPropertyChangedFor(nameof(CanRefreshActive))]
    [NotifyPropertyChangedFor(nameof(ShowInitialLoading))]
    [NotifyPropertyChangedFor(nameof(ShowActiveInitialLoading))]
    public partial bool IsBusy { get; set; }

    /// <summary>收藏歌单加载中。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefreshActive))]
    [NotifyPropertyChangedFor(nameof(ShowCollectedInitialLoading))]
    [NotifyPropertyChangedFor(nameof(ShowActiveInitialLoading))]
    public partial bool IsCollectedBusy { get; set; }

    /// <summary>收藏歌单是否还有更多页。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveHasMore))]
    public partial bool HasMoreCollected { get; set; }

    public bool CanRefresh => !IsBusy;

    public bool ShowInitialLoading => IsBusy && Playlists.Count == 0;

    public bool ShowCollectedInitialLoading => IsCollectedBusy && CollectedPlaylists.Count == 0;

    /// <summary>切换底部歌单页签；首次切到收藏歌单时触发懒加载。</summary>
    public Task SwitchTabAsync(SidebarPlaylistTab tab, CancellationToken cancellationToken = default)
    {
        ActiveTab = tab;

        if (tab == SidebarPlaylistTab.Collected && !_collectedLoaded && !IsCollectedBusy)
        {
            return LoadCollectedAsync(cancellationToken);
        }

        return Task.CompletedTask;
    }

    /// <summary>刷新当前激活的页签。</summary>
    public Task RefreshActiveAsync(CancellationToken cancellationToken = default) =>
        IsCreatedTab
            ? LoadAsync(cancellationToken)
            : LoadCollectedAsync(cancellationToken);

    /// <summary>拉取自建歌单。</summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ErrorText = null;
        Error = null;

        try
        {
            var playlists = await _api.GetCreatedPlaylistsAsync(cancellationToken).ConfigureAwait(true);

            Playlists.Clear();

            foreach (var playlist in playlists)
            {
                Playlists.Add(playlist);
            }
        }
        catch (Exception ex)
        {
            if (ex is BodianNotSignedInException)
            {
                ErrorText = null;
                Error = null;
            }
            else
            {
                _logger.LogWarning(ex, "拉取自建歌单失败");
                var info = LoadErrorInfo.FromException(ex);
                Error = info;
                ErrorText = info.BriefText;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>从头加载收藏歌单（首次懒加载或手动刷新）。</summary>
    public async Task LoadCollectedAsync(CancellationToken cancellationToken = default)
    {
        if (IsCollectedBusy)
        {
            return;
        }

        var generation = ++_collectedGeneration;
        IsCollectedBusy = true;
        CollectedError = null;

        var cursor = new PagedCursor(PagingConvention.OneBased);

        try
        {
            var page = await _api.GetCollectedPlaylistsAsync(cursor, cancellationToken).ConfigureAwait(true);
            if (generation != _collectedGeneration)
            {
                return;
            }

            _collectedCursor = cursor;
            _collectedSeenIds.Clear();
            CollectedPlaylists.Clear();

            foreach (var item in page.Items)
            {
                if (_collectedSeenIds.Add(item.Id))
                {
                    CollectedPlaylists.Add(item);
                }
            }

            _collectedLoaded = true;
            HasMoreCollected = !cursor.Exhausted;
        }
        catch (Exception ex)
        {
            if (generation != _collectedGeneration)
            {
                return;
            }

            if (ex is BodianNotSignedInException)
            {
                CollectedError = null;
            }
            else
            {
                _logger.LogWarning(ex, "拉取收藏歌单失败");
                CollectedError = LoadErrorInfo.FromException(ex);
            }
        }
        finally
        {
            if (generation == _collectedGeneration)
            {
                IsCollectedBusy = false;
            }
        }
    }

    /// <summary>加载下一页收藏歌单。</summary>
    public async Task LoadMoreCollectedAsync(CancellationToken cancellationToken = default)
    {
        if (IsCollectedBusy || !HasMoreCollected || _collectedCursor is null || _collectedCursor.Exhausted)
        {
            return;
        }

        var generation = _collectedGeneration;
        var cursor = _collectedCursor;
        IsCollectedBusy = true;
        CollectedError = null;

        try
        {
            var page = await _api.GetCollectedPlaylistsAsync(cursor, cancellationToken).ConfigureAwait(true);
            if (generation != _collectedGeneration)
            {
                return;
            }

            var added = 0;
            foreach (var item in page.Items)
            {
                if (_collectedSeenIds.Add(item.Id))
                {
                    CollectedPlaylists.Add(item);
                    added++;
                }
            }

            HasMoreCollected = added > 0 && !cursor.Exhausted;
        }
        catch (Exception ex)
        {
            if (generation != _collectedGeneration)
            {
                return;
            }

            if (ex is not BodianNotSignedInException)
            {
                _logger.LogWarning(ex, "翻页拉取收藏歌单失败");
                CollectedError = LoadErrorInfo.FromException(ex);
            }
        }
        finally
        {
            if (generation == _collectedGeneration)
            {
                IsCollectedBusy = false;
            }
        }
    }

    /// <summary>换号与登出时清空自建与收藏歌单状态。</summary>
    public void Reset()
    {
        _collectedGeneration++;
        Playlists.Clear();
        CollectedPlaylists.Clear();
        _collectedSeenIds.Clear();
        _collectedCursor = null;
        _collectedLoaded = false;
        HasMoreCollected = false;
        IsCollectedBusy = false;
        ErrorText = null;
        Error = null;
        CollectedError = null;
        CreateErrorText = null;
        ActiveTab = SidebarPlaylistTab.Created;
    }

    public void RemovePlaylist(long playlistId)
    {
        for (var i = 0; i < Playlists.Count; i++)
        {
            if (Playlists[i].Id == playlistId)
            {
                Playlists.RemoveAt(i);
                return;
            }
        }
    }

    public void UpdatePlaylist(long playlistId, string name, Uri? cover)
    {
        for (var i = 0; i < Playlists.Count; i++)
        {
            if (Playlists[i].Id != playlistId)
            {
                continue;
            }

            var current = Playlists[i];

            Playlists[i] = current with
            {
                Name = name,
                CoverImage = cover ?? current.CoverImage,
            };

            return;
        }
    }

    public async Task<bool> CreateAsync(string name, bool isPrivate, CancellationToken cancellationToken = default)
    {
        CreateErrorText = null;

        try
        {
            var id = await _api.CreatePlaylistAsync(name, isPrivate, cancellationToken).ConfigureAwait(true);

            Playlists.Insert(0, new Playlist { Id = id, Name = name.Trim(), IsPrivate = isPrivate });

            _logger.LogInformation("已新建歌单 {Name}（id {Id}，隐私 {IsPrivate}）", name, id, isPrivate);

            return true;
        }
        catch (InvalidOperationException)
        {
            CreateErrorText = "登录后可以新建歌单。";
            return false;
        }
        catch (ArgumentException ex)
        {
            CreateErrorText = ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "新建歌单失败");

            CreateErrorText = "新建歌单失败，请稍后再试。";
            return false;
        }
    }

    public void InsertPlaylist(Playlist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);

        for (var i = 0; i < Playlists.Count; i++)
        {
            if (Playlists[i].Id == playlist.Id)
            {
                Playlists[i] = playlist;
                return;
            }
        }

        Playlists.Insert(0, playlist);
    }
}
