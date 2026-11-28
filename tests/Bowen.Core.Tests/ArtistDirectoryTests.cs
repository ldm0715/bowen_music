using Bowen.Core.Api;
using Bowen.Core.Api.Paging;
using Bowen.Core.Models;
using Bowen.Core.Tests.Support;
using Bowen.WinUI.ViewModels;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>
/// 歌手分类广场接口与 <see cref="LibraryViewModel"/> 双页签协作测试（使用真实 fixture，零真实网络）。
/// </summary>
public sealed class ArtistDirectoryTests : IDisposable
{
    private readonly ReplayHandler _handler = new();
    private readonly BodianSession _session = BodianSession.CreateAnonymous();
    private readonly BodianHttpTransport _transport;
    private readonly BodianApi _api;

    public ArtistDirectoryTests()
    {
        _transport = new BodianHttpTransport(
            _handler,
            new BodianTransportOptions(),
            _session,
            new FakeDeviceIdentity(),
            FixedTimeProvider.Golden);

        _api = new BodianApi(_transport, _session, new FakeDeviceIdentity());
    }

    public void Dispose() => _transport.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetArtistCategories_MapsRealFixture()
    {
        _handler.Responder = _ => ReplayHandler.Json(Fixtures.Read("artist-categories.json"));

        var dimensions = await _api.GetArtistCategoriesAsync(Ct);

        Assert.Equal(3, dimensions.Count);
        Assert.Equal("region", dimensions[0].IdName);
        Assert.Equal(["全部", "华语", "欧美", "韩国", "日本"], dimensions[0].Options.Select(o => o.Name).ToArray());
        Assert.Equal([0, 1, 3, 66, 88], dimensions[0].Options.Select(o => o.Value).ToArray());

        Assert.Equal("gender", dimensions[1].IdName);
        Assert.Equal(4, dimensions[1].Options.Count);

        Assert.Equal("genre", dimensions[2].IdName);
        Assert.Equal(13, dimensions[2].Options.Count);
        Assert.StartsWith("https://bd-api.kuwo.cn/api/service/artist/categories?", _handler.LastRequest.Url);
    }

    [Fact]
    public async Task GetArtistsByCategory_SendsExpectedQueryAndMapsRealFixture()
    {
        _handler.Responder = _ => ReplayHandler.Json(Fixtures.Read("artist-list-by-categories.json"));
        var cursor = new PagedCursor(PagingConvention.ArtistDirectory, pageSize: 10);

        var page = await _api.GetArtistsByCategoryAsync(new ArtistCategoryFilter(Region: 1, Gender: 2, Genre: 5), cursor, Ct);

        Assert.Equal(10, page.Items.Count);
        Assert.Equal(2639, page.Total);
        Assert.Equal(336, page.Items[0].Id);
        Assert.Equal("周杰伦", page.Items[0].Name);
        Assert.Equal("Jay Chou", page.Items[0].AliasName);
        Assert.Equal(1706, page.Items[0].SongCount);
        Assert.Equal(45, page.Items[0].AlbumCount);
        Assert.NotNull(page.Items[0].CoverImage);

        var url = _handler.LastRequest.Url;
        Assert.Contains("/api/service/artist/listByCategories?", url);
        Assert.Contains("region=1", url);
        Assert.Contains("gender=2", url);
        Assert.Contains("genre=5", url);
        Assert.Contains("pageNum=1", url);
        Assert.Contains("pageSize=10", url);
        Assert.False(cursor.Exhausted);
        Assert.Equal(2, cursor.PageNumber);
    }

    [Fact]
    public async Task GetArtistsByCategory_EmptyRows_MarksCursorExhausted()
    {
        _handler.Responder = _ => ReplayHandler.Json(
            """{"code":200,"msg":"success","data":{"pageNum":1,"pageSize":30,"total":0,"pages":0,"rows":[]}}""");
        var cursor = new PagedCursor(PagingConvention.ArtistDirectory, pageSize: 30);

        var page = await _api.GetArtistsByCategoryAsync(new ArtistCategoryFilter(88, 3, 12), cursor, Ct);

        Assert.Empty(page.Items);
        Assert.True(cursor.Exhausted);
    }

    [Fact]
    public async Task LibraryViewModel_LoadsArtistsLazilyAndReloadsOnFilterChange()
    {
        var requestedUrls = new List<string>();
        _handler.Responder = request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            requestedUrls.Add(url);

            if (url.Contains("play/music/library/navigation", StringComparison.Ordinal))
            {
                return ReplayHandler.Json(Fixtures.Read("musiclib-navigation.json"));
            }

            if (url.Contains("service/artist/categories", StringComparison.Ordinal))
            {
                return ReplayHandler.Json(Fixtures.Read("artist-categories.json"));
            }

            return ReplayHandler.Json(Fixtures.Read("artist-list-by-categories.json"));
        };

        var vm = new LibraryViewModel(_api);
        await vm.EnsureLoadedAsync(Ct);

        Assert.True(vm.IsLibraryTab);
        Assert.NotEmpty(vm.Groups);
        Assert.Single(requestedUrls);
        Assert.Empty(vm.Artists.Items);

        await vm.EnsureArtistsLoadedAsync(Ct);

        Assert.Equal(5, vm.RegionTabs.Count);
        Assert.Equal(4, vm.GenderTabs.Count);
        Assert.Equal(13, vm.GenreTabs.Count);
        Assert.Equal(10, vm.Artists.Items.Count);
        Assert.Contains(requestedUrls, url => url.Contains("region=0&gender=0&genre=0", StringComparison.Ordinal));

        vm.SelectedRegionIndex = 1; // 华语 (value=1)
        await vm.Artists.ReloadAsync(Ct);

        Assert.Contains(requestedUrls, url => url.Contains("region=1&gender=0&genre=0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PagedList_ConcurrentReload_CancelsPreviousRequestAndKeepsLatestResult()
    {
        var firstStarted = new TaskCompletionSource();
        var firstCanceled = new TaskCompletionSource();
        var call = 0;

        var list = new PagedList<int>(
            async (cursor, token) =>
            {
                var current = Interlocked.Increment(ref call);
                if (current == 1)
                {
                    firstStarted.SetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, token);
                    }
                    catch (OperationCanceledException)
                    {
                        firstCanceled.SetResult();
                        throw;
                    }
                }

                return new PagedResult<int>([99, 100], cursor.Offset, cursor.PageSize, 2);
            },
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            "测试列表",
            "暂无内容");

        var firstTask = list.ReloadAsync(Ct);
        await firstStarted.Task;

        var secondTask = list.ReloadAsync(Ct);
        await Task.WhenAll(firstTask, secondTask);

        Assert.True(firstCanceled.Task.IsCompletedSuccessfully);
        Assert.Equal([99, 100], list.Items);
        Assert.False(list.LoadFailed);
        Assert.False(list.IsBusy);
    }
}
