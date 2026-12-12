using Bowen.Core.Models;
using Bowen.WinUI.Controls;
using Bowen.WinUI.Services;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Bowen.WinUI.Views;

/// <summary>
/// 专辑详情页：简介 + 曲目。
/// </summary>
/// <remarks>
/// <b>压在栈上的详情页，不是根</b>：从「已购音乐」或「收藏的专辑」点进来时，
/// 侧栏该继续高亮原来那一项。
/// </remarks>
public sealed partial class AlbumDetailPage : Page, INavigationAware, IAccountScopedView
{
    private readonly INavigationService _navigation;
    private readonly Func<Artist, ArtistDetailPage> _artistFactory;

    public AlbumDetailPage(
        AlbumDetailViewModel viewModel,
        INavigationService navigation,
        Func<Artist, ArtistDetailPage> artistFactory)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(artistFactory);

        ViewModel = viewModel;
        _navigation = navigation;
        _artistFactory = artistFactory;

        InitializeComponent();

        // 「全部加入」前先把剩余页拉完：只加已加载的那一屏不是「全部」。
        AlbumTracksList.LoadAllAsync = token =>
            ViewModel.Tracks.LoadAllAsync(TrackListView.LoadAllPageLimit, token);
    }

    public AlbumDetailViewModel ViewModel { get; }

    public void OnNavigatedTo() => _ = ViewModel.EnsureLoadedAsync();

    /// <summary>只刷新收藏态，不重拉专辑内容。</summary>
    public Task OnAccountSwitchedAsync() => ViewModel.RefreshAccountStateAsync();

    /// <summary>不需要收尾：两次请求都是懒加载的，没有常驻订阅要摘。</summary>
    public void OnNavigatedFrom()
    {
    }

    private void OnTrackInvoked(object? sender, Track track) => _ = ViewModel.PlayAsync(track);

    private void OnToggleHeaderClick(object sender, RoutedEventArgs e)
    {
        var before = DetailHeaderMotion.Capture(CoverFrame, HeaderGrid, DescriptionExpander);
        ViewModel.ViewMode.ToggleDetailHeaderCommand.Execute(null);
        var nowCompact = ViewModel.ViewMode.CompactDetailHeader;
        DetailHeaderMotion.AnimateAfterToggle(
            PageRoot,
            before,
            nowCompact,
            CoverFrame,
            HeaderGrid,
            DescriptionExpander,
            nowCompact ? CompactInfoBlock : ExpandedInfoBlock,
            AlbumToolbar,
            AlbumTracksList);
    }

    /// <summary>
    /// 收藏 / 取消收藏。
    /// </summary>
    /// <remarks>
    /// <b>取消收藏先弹一次确认</b>，收藏直接做 —— 两边代价不对称。
    /// 弹窗放页面而不是 ViewModel：那是界面决策，且 <c>XamlRoot</c> 也拿不到 ViewModel 里去
    /// （同 <c>RecentPage</c> 的清空记录）。弹窗样式与歌单页、歌手页一致。
    /// </remarks>
    private async void OnCollectClick(object sender, RoutedEventArgs e)
    {
        var collected = ViewModel.IsCollected == true;

        if (collected)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,

                // 代码构造的 ContentDialog 不在可视树里，不显式给主题就永远跟随系统 ——
                // 应用内切成深色时它还是一块白板。与「删除歌单」那个框同一档。
                RequestedTheme = ActualTheme,
                Title = "取消收藏？",
                Content = "会把这张专辑从你的收藏里移除，之后可以再收藏回来。",
                PrimaryButtonText = "取消收藏",
                CloseButtonText = "再想想",
                DefaultButton = ContentDialogButton.Close,
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }
        }

        await ViewModel.SetCollectedAsync(!collected);
    }

    /// <summary>
    /// 点头部的歌手进歌手页。
    /// </summary>
    /// <remarks>
    /// <b>不带计数</b>：专辑这边只知道歌手名与头像，歌曲数、专辑数、粉丝数都要靠
    /// 歌手页自己去取（<c>GetArtistInfoAsync</c>），取到之前头部那行元信息是不显示的。
    /// </remarks>
    private async void OnArtistClick(object sender, RoutedEventArgs e)
    {
        // 明细优先；老来源没有 artists[] 时退回 artistId 那一位。
        var artists = ViewModel.BuildArtistChoices();

        if (artists.Count == 0)
        {
            return;
        }

        if (artists.Count == 1 && artists[0].IsAvailable)
        {
            // 单歌手直接跳，没有选择框来接管共享头像：把页头这颗头像显式交给动画层，
            // 否则只有多歌手 → 选人弹窗那条路有头像飞入。
            CoverTransitionAnimator.PrepareFromClick(ArtistAvatar, Formats.ArtistCoverKey(artists[0].Id));
            NavigateTo(artists[0]);
            return;
        }

        if (await ArtistPickerDialog.ShowAsync(artists, XamlRoot, ActualTheme) is { } chosen)
        {
            NavigateTo(chosen);
        }
    }

    private void NavigateTo(ArtistChoice artist)
    {
        if (!artist.IsAvailable)
        {
            return;
        }

        _navigation.Navigate(_artistFactory(artist.ToArtist()));
    }
}
