using Bowen.Core.Models;
using Bowen.WinUI.Services;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Bowen.WinUI.Views;

/// <summary>
/// 乐库与歌手页：含「乐库」与「歌手」两个页签，作为侧栏的一个根页。
/// </summary>
public sealed partial class LibraryPage : Page, INavigationAware
{
    private readonly Func<MusicCategoryGroup, LibraryCategoryPage> _categoryFactory;
    private readonly Func<Artist, ArtistDetailPage> _artistFactory;
    private readonly INavigationService _navigation;

    public LibraryPage(
        LibraryViewModel viewModel,
        INavigationService navigation,
        Func<MusicCategoryGroup, LibraryCategoryPage> categoryFactory,
        Func<Artist, ArtistDetailPage> artistFactory)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(categoryFactory);
        ArgumentNullException.ThrowIfNull(artistFactory);

        ViewModel = viewModel;
        _navigation = navigation;
        _categoryFactory = categoryFactory;
        _artistFactory = artistFactory;

        InitializeComponent();
    }

    public LibraryViewModel ViewModel { get; }

    public void OnNavigatedTo() => _ = ViewModel.EnsureLoadedAsync();

    public void OnNavigatedFrom()
    {
    }

    private void OnGroupClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is MusicCategoryGroup group)
        {
            _navigation.Navigate(_categoryFactory(group));
        }
    }

    private void OnArtistClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is Artist artist)
        {
            _navigation.Navigate(_artistFactory(artist));
        }
    }
}
