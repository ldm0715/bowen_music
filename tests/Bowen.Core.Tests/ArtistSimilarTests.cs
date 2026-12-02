using Bowen.Core.Api;
using Bowen.Core.Models;
using Bowen.Core.Services.Abstractions;
using Bowen.Core.Tests.Support;
using Bowen.WinUI.Playback;
using Bowen.WinUI.Services;
using Bowen.WinUI.ViewModels;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>
/// 相似歌手推荐接口与 <see cref="ArtistDetailViewModel"/> 介绍页签协作测试（使用真实 fixture，零真实网络）。
/// </summary>
public sealed class ArtistSimilarTests : IDisposable
{
    private readonly ReplayHandler _handler = new();
    private readonly BodianSession _session = BodianSession.CreateAnonymous();
    private readonly BodianHttpTransport _transport;
    private readonly BodianApi _api;

    public ArtistSimilarTests()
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
    public async Task GetSimilarArtists_MapsRealFixture()
    {
        _handler.Responder = _ => ReplayHandler.Json(Fixtures.Read("artist-similar-336.json"));

        var artists = await _api.GetSimilarArtistsAsync(336, Ct);

        Assert.Equal(10, artists.Count);
        Assert.Equal(1062, artists[0].Id);
        Assert.Equal("林俊杰", artists[0].Name);
        Assert.Equal("JJ Lin", artists[0].AliasName);
        Assert.Equal(1223, artists[0].SongCount);
        Assert.Equal(82, artists[0].AlbumCount);
        Assert.NotNull(artists[0].CoverImage);
        Assert.StartsWith("https://bd-api.kuwo.cn/api/service/artist/similar/336?", _handler.LastRequest.Url);
    }

    [Fact]
    public async Task GetSimilarArtists_EmptyList_ReturnsEmpty()
    {
        _handler.Responder = _ => ReplayHandler.Json(
            """{"code":200,"msg":"success","data":{"resultList":[]}}""");

        var artists = await _api.GetSimilarArtistsAsync(999999999, Ct);

        Assert.Empty(artists);
    }

    [Fact]
    public async Task GetSimilarArtists_InvalidArtistId_Throws()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _api.GetSimilarArtistsAsync(0, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _api.GetSimilarArtistsAsync(-1, Ct));
    }

    [Fact]
    public async Task ArtistDetailViewModel_LongIntroDefaultsCollapsed_AndLoadsSimilarLazilyOnce()
    {
        var requestedUrls = new List<string>();
        _handler.Responder = req =>
        {
            var url = req.RequestUri!.ToString();
            requestedUrls.Add(url);

            if (url.Contains("/api/service/artist/336?", StringComparison.Ordinal))
            {
                return ReplayHandler.Json(Fixtures.Read("artist-336.json"));
            }

            if (url.Contains("/api/service/artist/similar/336?", StringComparison.Ordinal))
            {
                return ReplayHandler.Json(Fixtures.Read("artist-similar-336.json"));
            }

            return ReplayHandler.Json("""{"code":200,"msg":"success","data":{"total":0,"resultList":[]}}""");
        };

        var vm = CreateViewModel(new Artist { Id = 336, Name = "周杰伦" });

        await vm.EnsureLoadedAsync(Ct);

        // 详情页加载后长简介默认折叠，但尚未切到「介绍」页签时不会拉相似歌手。
        Assert.True(vm.HasIntro);
        Assert.True(vm.CanExpandIntro);
        Assert.False(vm.IsIntroExpanded);
        Assert.True(vm.ShowIntroCollapsed);
        Assert.False(vm.ShowIntroExpanded);
        Assert.Equal("展开全部", vm.IntroToggleLabel);
        Assert.True(vm.IntroPreview.Length <= ArtistDetailViewModel.IntroPreviewMaxLength + 1);
        Assert.EndsWith("…", vm.IntroPreview, StringComparison.Ordinal);
        Assert.DoesNotContain(requestedUrls, url => url.Contains("/api/service/artist/similar/336", StringComparison.Ordinal));

        // 点击展开与收起正确切换状态。
        vm.ToggleIntroExpandedCommand.Execute(null);
        Assert.True(vm.IsIntroExpanded);
        Assert.False(vm.ShowIntroCollapsed);
        Assert.True(vm.ShowIntroExpanded);
        Assert.Equal("收起", vm.IntroToggleLabel);

        vm.ToggleIntroExpandedCommand.Execute(null);
        Assert.False(vm.IsIntroExpanded);
        Assert.True(vm.ShowIntroCollapsed);
        Assert.False(vm.ShowIntroExpanded);

        // 切到「介绍」页签后加载相似歌手，且反复切回只请求一次。
        await vm.LoadSimilarArtistsAsync(Ct);
        Assert.True(vm.HasSimilarArtists);
        Assert.Equal(10, vm.SimilarArtists.Count);
        Assert.Equal("林俊杰", vm.SimilarArtists[0].Name);

        await vm.LoadSimilarArtistsAsync(Ct);
        Assert.Equal(1, requestedUrls.Count(url => url.Contains("/api/service/artist/similar/336", StringComparison.Ordinal)));
    }

    [Fact]
    public void ArtistDetailViewModel_MultiLineKeyValueIntro_PreviewIncludesMultipleLines()
    {
        var vm = CreateViewModel(new Artist
        {
            Id = 2,
            Name = "周传雄",
            Description = "中文名：周传雄\n外文名：Steve Chou\n别名：小刚\n国籍：中国\n出生日期：1969年6月7日\n代表作品：黄昏、寂寞沙洲冷",
        });

        Assert.True(vm.HasIntro);
        Assert.True(vm.CanExpandIntro);
        Assert.Contains("外文名：Steve Chou", vm.IntroPreview, StringComparison.Ordinal);
        Assert.Contains("代表作品：黄昏、寂寞沙洲冷", vm.IntroPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void ArtistDetailViewModel_ShortIntro_NotCollapsible()
    {
        var vm = CreateViewModel(new Artist
        {
            Id = 1,
            Name = "测试歌手",
            Description = "独立音乐人，代表作若干。",
        });

        Assert.True(vm.HasIntro);
        Assert.False(vm.CanExpandIntro);
        Assert.True(vm.ShowIntroCollapsed);
        Assert.False(vm.ShowIntroExpanded);
        Assert.Equal("独立音乐人，代表作若干。", vm.IntroPreview);
    }

    [Fact]
    public void ArtistDetailViewModel_IntroArrives_RaisesPreviewVisibilityNotifications()
    {
        // 导航带过来的歌手没有简介，详情后到。短简介不会改变 CanExpandIntro，
        // 预览块的显隐只能靠 IntroLines 的通知刷新 —— 漏了它整段介绍会一直隐藏。
        var vm = CreateViewModel(new Artist { Id = 5, Name = "先无简介" });

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Artist = new Artist { Id = 5, Name = "后到简介", Description = "一段五行内排得完的简介。" };

        Assert.True(vm.HasIntro);
        Assert.False(vm.ShowEmptyIntro);
        Assert.True(vm.ShowIntroCollapsed);
        Assert.Contains(nameof(ArtistDetailViewModel.ShowIntroCollapsed), raised);
        Assert.Contains(nameof(ArtistDetailViewModel.ShowIntroExpanded), raised);
    }

    [Fact]
    public void ArtistDetailViewModel_IntroWithinPreviewLimit_NotCollapsibleUntilMeasuredOverflow()
    {
        // 300 字：超过原先的 200 字阈值，但没有触发 400 字预览截断 ——
        // 五行排得下时预览就是全文，不该显示「展开全部」。
        var vm = CreateViewModel(new Artist
        {
            Id = 3,
            Name = "长介绍歌手",
            Description = new string('好', 300),
        });

        Assert.True(vm.HasIntro);
        Assert.Equal(300, vm.IntroPreview.Length);
        Assert.False(vm.CanExpandIntro);
        Assert.True(vm.ShowIntroCollapsed);

        // 视图实测当前宽度下排不下 → 按钮出现。
        vm.UpdateIntroOverflow(true);
        Assert.True(vm.CanExpandIntro);
        Assert.Equal("展开全部", vm.IntroToggleLabel);

        // 展开后即使实测不再溢出，按钮也要留着，否则收不回去。
        vm.ToggleIntroExpandedCommand.Execute(null);
        Assert.True(vm.IsIntroExpanded);
        vm.UpdateIntroOverflow(false);
        Assert.True(vm.CanExpandIntro);
        Assert.Equal("收起", vm.IntroToggleLabel);

        // 收起后重新实测：排得下 → 按钮消失。
        vm.ToggleIntroExpandedCommand.Execute(null);
        Assert.False(vm.IsIntroExpanded);
        vm.UpdateIntroOverflow(false);
        Assert.False(vm.CanExpandIntro);
        Assert.True(vm.ShowIntroCollapsed);
    }

    [Fact]
    public void ArtistDetailViewModel_PreviewTruncated_AlwaysCollapsible()
    {
        // 超过 400 字预览被截断，展开一定还有正文；视图说「没溢出」也不能把按钮收掉。
        var vm = CreateViewModel(new Artist
        {
            Id = 4,
            Name = "长篇歌手",
            Description = new string('好', ArtistDetailViewModel.IntroPreviewMaxLength + 100),
        });

        Assert.True(vm.HasIntro);
        Assert.True(vm.CanExpandIntro);
        Assert.EndsWith("…", vm.IntroPreview, StringComparison.Ordinal);

        vm.UpdateIntroOverflow(false);
        Assert.True(vm.CanExpandIntro);
    }

    private ArtistDetailViewModel CreateViewModel(Artist artist)
    {
        var coordinator = new PlaybackCoordinator(_api, new FakePlaybackEngine(), new FakePlayHistoryStore());
        return new ArtistDetailViewModel(
            _api,
            coordinator,
            _session,
            new NullClipboardService(),
            artist,
            new NullNoticeSink(),
            new NullFollowedArtistsService());
    }

    private sealed class NullClipboardService : IClipboardService
    {
        public void SetText(string text) { }
        public Task SetImageAndTextAsync(byte[] png, string text) => Task.CompletedTask;
        public Task SetImageAsync(byte[] image) => Task.CompletedTask;
    }

    private sealed class NullNoticeSink : INoticeSink
    {
        public void Show(string message, NoticeSeverity severity = NoticeSeverity.Informational) { }
        public void ShowSticky(string message, NoticeSeverity severity = NoticeSeverity.Informational) { }
        public void Dismiss(string message) { }
    }

    private sealed class NullFollowedArtistsService : IFollowedArtistsService
    {
        public Task<bool?> IsFollowedAsync(long artistId, CancellationToken cancellationToken = default) => Task.FromResult<bool?>(false);
        public Task<FollowedArtistOutcome> SetFollowedAsync(long artistId, bool followed, CancellationToken cancellationToken = default)
            => Task.FromResult(FollowedArtistOutcome.Succeeded);
    }
}
