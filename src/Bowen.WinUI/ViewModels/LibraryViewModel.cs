using System.Collections.ObjectModel;
using Bowen.Core.Api;
using Bowen.Core.Api.Paging;
using Bowen.Core.Diagnostics;
using Bowen.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bowen.WinUI.ViewModels;

/// <summary>
/// 乐库与歌手页的视图模型：以「乐库 / 歌手」双页签组织。
/// </summary>
/// <remarks>
/// <para>
/// 「乐库」首屏即加载，一次 <c>play/music/library/navigation</c> 返回 15 个大类及子类。
/// </para>
/// <para>
/// 「歌手」采用按需加载：首次切换到该页签时先拉 <c>service/artist/categories</c>（地区 / 性别 / 曲风），
/// 分类到位后再拉 <c>service/artist/listByCategories</c>（1 基，<c>pageNum</c>/<c>pageSize</c>）。
/// </para>
/// </remarks>
public sealed partial class LibraryViewModel : ObservableObject
{
    private static readonly string[] PageTabs = ["乐库", "歌手"];

    private readonly IBodianApi _api;
    private readonly ILogger<LibraryViewModel> _logger;

    private bool _libraryLoaded;
    private bool _artistCategoriesLoaded;
    private IReadOnlyList<ArtistCategoryOption> _regionOptions = [];
    private IReadOnlyList<ArtistCategoryOption> _genderOptions = [];
    private IReadOnlyList<ArtistCategoryOption> _genreOptions = [];

    public LibraryViewModel(IBodianApi api, ILogger<LibraryViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(api);

        _api = api;
        _logger = logger ?? NullLogger<LibraryViewModel>.Instance;

        Artists = new PagedList<Artist>(
            FetchArtistsAsync,
            _logger,
            "分类歌手",
            "该筛选条件下暂无歌手。",
            PagingConvention.ArtistDirectory,
            countUnit: "位",
            keySelector: static artist => artist.Id);

        Artists.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(PagedList<Artist>.ShowInitialLoading) or nameof(PagedList<Artist>.ShowInitialError))
            {
                OnPropertyChanged(nameof(ShowArtistsInitialLoading));
                OnPropertyChanged(nameof(ShowArtistsInitialError));
            }
            else if (args.PropertyName == nameof(PagedList<Artist>.Error))
            {
                OnPropertyChanged(nameof(ArtistsError));
            }
            else if (args.PropertyName == nameof(PagedList<Artist>.StatusText))
            {
                OnPropertyChanged(nameof(HeaderStatusText));
            }
        };
    }

    public IReadOnlyList<string> Tabs => PageTabs;

    /// <summary>15 个乐库大类。顺序与服务端返回的 priority 一致。</summary>
    public ObservableCollection<MusicCategoryGroup> Groups { get; } = [];

    /// <summary>按地区 / 性别 / 曲风分页拉取的歌手列表。</summary>
    public PagedList<Artist> Artists { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryTab))]
    [NotifyPropertyChangedFor(nameof(IsArtistsTab))]
    [NotifyPropertyChangedFor(nameof(HeaderStatusText))]
    public partial int SelectedTab { get; set; }

    public bool IsLibraryTab => SelectedTab == 0;

    public bool IsArtistsTab => SelectedTab == 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInitialLoading))]
    [NotifyPropertyChangedFor(nameof(ShowInitialError))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInitialError))]
    public partial LoadErrorInfo? Error { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderStatusText))]
    public partial string StatusText { get; set; } = "";

    public bool ShowInitialLoading => IsBusy && Groups.Count == 0;

    public bool ShowInitialError => !IsBusy && Groups.Count == 0 && Error is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowArtistsInitialLoading))]
    [NotifyPropertyChangedFor(nameof(ShowArtistsInitialError))]
    public partial bool IsArtistCategoriesBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowArtistsInitialError))]
    [NotifyPropertyChangedFor(nameof(ArtistsError))]
    public partial LoadErrorInfo? ArtistCategoriesError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRegionTabs))]
    public partial IReadOnlyList<string> RegionTabs { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGenderTabs))]
    public partial IReadOnlyList<string> GenderTabs { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGenreTabs))]
    public partial IReadOnlyList<string> GenreTabs { get; private set; } = [];

    public bool HasRegionTabs => RegionTabs.Count > 0;

    public bool HasGenderTabs => GenderTabs.Count > 0;

    public bool HasGenreTabs => GenreTabs.Count > 0;

    [ObservableProperty]
    public partial int SelectedRegionIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedGenderIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedGenreIndex { get; set; }

    /// <summary>页头副标题状态文案，随当前页签切换。</summary>
    public string HeaderStatusText => IsLibraryTab ? StatusText : Artists.StatusText;

    /// <summary>歌手页签首屏加载态：分类拉取中，或分类到位后首屏歌手拉取中。</summary>
    public bool ShowArtistsInitialLoading => IsArtistCategoriesBusy || Artists.ShowInitialLoading;

    /// <summary>歌手页签首屏错误态：分类加载失败，或歌手首屏加载失败。</summary>
    public bool ShowArtistsInitialError =>
        (!IsArtistCategoriesBusy && ArtistCategoriesError is not null && !HasArtistCategories)
        || (HasArtistCategories && Artists.ShowInitialError);

    /// <summary>歌手页签统一错误页绑定的错误信息。</summary>
    public LoadErrorInfo? ArtistsError =>
        !HasArtistCategories ? ArtistCategoriesError : Artists.Error;

    private bool HasArtistCategories =>
        _regionOptions.Count > 0 || _genderOptions.Count > 0 || _genreOptions.Count > 0;

    partial void OnSelectedTabChanged(int value)
    {
        if (value == 1)
        {
            _ = EnsureArtistsLoadedAsync();
        }
    }

    partial void OnSelectedRegionIndexChanged(int value) => ReloadArtistsIfReady(value, _regionOptions.Count);

    partial void OnSelectedGenderIndexChanged(int value) => ReloadArtistsIfReady(value, _genderOptions.Count);

    partial void OnSelectedGenreIndexChanged(int value) => ReloadArtistsIfReady(value, _genreOptions.Count);

    /// <summary>重新拉取乐库。错误页重试按钮调用它。</summary>
    [RelayCommand]
    public Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        _libraryLoaded = false;
        return EnsureLoadedAsync(cancellationToken);
    }

    /// <summary>重新拉取歌手页签：分类未成功则重拉分类，否则重拉当前筛选下的歌手列表。</summary>
    [RelayCommand]
    public Task ReloadArtistsAsync(CancellationToken cancellationToken = default)
    {
        if (!_artistCategoriesLoaded || !HasArtistCategories)
        {
            _artistCategoriesLoaded = false;
            return EnsureArtistsLoadedAsync(cancellationToken);
        }

        return Artists.ReloadAsync(cancellationToken);
    }

    /// <summary>首次进入页面时调用，加载当前激活页签。</summary>
    public async Task EnsureLoadedAsync(CancellationToken cancellationToken = default)
    {
        if (IsArtistsTab)
        {
            await EnsureArtistsLoadedAsync(cancellationToken).ConfigureAwait(true);
            return;
        }

        if (_libraryLoaded || IsBusy)
        {
            return;
        }

        _libraryLoaded = true;
        IsBusy = true;
        Error = null;
        StatusText = "";

        try
        {
            var groups = await _api.GetMusicLibraryAsync(cancellationToken).ConfigureAwait(true);

            Groups.Clear();

            foreach (var group in groups)
            {
                Groups.Add(group);
            }

            var children = Groups.Sum(group => group.Children.Count);

            StatusText = Groups.Count == 0
                ? "没有取到分类。"
                : $"{Groups.Count} 个大类、{children} 个子类";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "加载乐库失败");

            _libraryLoaded = false;
            Error = LoadErrorInfo.FromException(ex);
            StatusText = "";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>首次切到「歌手」页签时按需加载分类与默认歌手列表。</summary>
    public async Task EnsureArtistsLoadedAsync(CancellationToken cancellationToken = default)
    {
        if (!_artistCategoriesLoaded)
        {
            if (IsArtistCategoriesBusy)
            {
                return;
            }

            IsArtistCategoriesBusy = true;
            ArtistCategoriesError = null;

            try
            {
                var dimensions = await _api.GetArtistCategoriesAsync(cancellationToken).ConfigureAwait(true);
                ApplyArtistCategories(dimensions);
                _artistCategoriesLoaded = true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "加载歌手分类失败");
                ArtistCategoriesError = LoadErrorInfo.FromException(ex);
                return;
            }
            finally
            {
                IsArtistCategoriesBusy = false;
            }
        }

        await Artists.EnsureLoadedAsync(cancellationToken).ConfigureAwait(true);
    }

    private void ApplyArtistCategories(IReadOnlyList<ArtistCategoryDimension> dimensions)
    {
        _regionOptions = FindDimension(dimensions, "region", 0);
        _genderOptions = FindDimension(dimensions, "gender", 1);
        _genreOptions = FindDimension(dimensions, "genre", 2);

        RegionTabs = _regionOptions.Select(option => option.Name).ToArray();
        GenderTabs = _genderOptions.Select(option => option.Name).ToArray();
        GenreTabs = _genreOptions.Select(option => option.Name).ToArray();

        SelectedRegionIndex = _regionOptions.Count > 0 ? 0 : -1;
        SelectedGenderIndex = _genderOptions.Count > 0 ? 0 : -1;
        SelectedGenreIndex = _genreOptions.Count > 0 ? 0 : -1;
    }

    private static IReadOnlyList<ArtistCategoryOption> FindDimension(
        IReadOnlyList<ArtistCategoryDimension> dimensions,
        string idName,
        int fallbackIndex)
    {
        var matched = dimensions.FirstOrDefault(dimension =>
            string.Equals(dimension.IdName, idName, StringComparison.OrdinalIgnoreCase));
        if (matched is not null)
        {
            return matched.Options;
        }

        return fallbackIndex >= 0 && fallbackIndex < dimensions.Count
            ? dimensions[fallbackIndex].Options
            : [];
    }

    private void ReloadArtistsIfReady(int index, int count)
    {
        if (!_artistCategoriesLoaded || index < 0 || index >= count)
        {
            return;
        }

        _ = Artists.ReloadAsync();
    }

    private Task<PagedResult<Artist>> FetchArtistsAsync(PagedCursor cursor, CancellationToken cancellationToken)
    {
        var filter = new ArtistCategoryFilter(
            Region: GetSelectedValue(_regionOptions, SelectedRegionIndex),
            Gender: GetSelectedValue(_genderOptions, SelectedGenderIndex),
            Genre: GetSelectedValue(_genreOptions, SelectedGenreIndex));

        return _api.GetArtistsByCategoryAsync(filter, cursor, cancellationToken);
    }

    private static int GetSelectedValue(IReadOnlyList<ArtistCategoryOption> options, int index) =>
        index >= 0 && index < options.Count ? options[index].Value : 0;
}
