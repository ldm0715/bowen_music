using Bowen.Core.Models;
using Bowen.Core.Tests.Support;
using Bowen.WinUI.Playback;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>
/// 下一首的预解析。
/// </summary>
/// <remarks>
/// 它省的是切歌时串行的那两跳 API 请求，所以验两件事：<b>下一首提前解析了</b>，
/// 以及<b>预取失败不能把一次正常的切歌变成「不能播放」</b>。
/// </remarks>
public sealed class PlaybackPrefetchTests
{
    private static Track Track(long id) => new()
    {
        Id = id, Title = $"Track {id}",
        AvailableQualities = [AudioQuality.Lossless, AudioQuality.High, AudioQuality.Standard],
    };

    private static PlaybackResolution Playable(Track track, AudioQuality quality) => new PlaybackResolution.Playable(
        new AudioSource
        {
            Url = new Uri($"https://audio.example.invalid/{track.Id}/{quality}"),
            RequestedQuality = quality, Format = AudioQualityTable.ExpectedFormat(quality),
            BitrateKbps = AudioQualityTable.ExpectedBitrateKbps(quality),
        });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NextTrack_IsResolvedWhileTheCurrentOnePlays()
    {
        var resolves = new List<long>();
        var api = new PlaybackApiStub
        {
            Resolve = (track, quality, _) =>
            {
                resolves.Add(track.Id);
                return Task.FromResult(Playable(track, quality));
            },
        };
        var engine = new FakePlaybackEngine();
        using var coordinator = new PlaybackCoordinator(api, engine, new FakePlayHistoryStore());

        await coordinator.PlayFromAsync([Track(1), Track(2)], 0, Ct);

        Assert.Equal([1L, 2L], resolves);

        await coordinator.NextAsync(Ct);

        // 切到第 2 首时用的是预取结果，没有再发一次请求。
        Assert.Equal([1L, 2L], resolves);
        Assert.Equal(2, coordinator.CurrentTrack!.Id);
        Assert.Equal(2, engine.LoadCount);
    }

    [Fact]
    public async Task PrefetchedSource_ThatFailsToLoad_IsResolvedAgain()
    {
        var resolves = 0;
        var api = new PlaybackApiStub
        {
            Resolve = (track, quality, _) =>
            {
                resolves++;
                return Task.FromResult(Playable(track, quality));
            },
        };
        var engine = new FakePlaybackEngine();
        using var coordinator = new PlaybackCoordinator(api, engine, new FakePlayHistoryStore());

        await coordinator.PlayFromAsync([Track(1), Track(2)], 0, Ct);
        var afterStart = resolves;

        // 模拟预取的直链已经过期：第一次加载抛错，协调器应当重新解析后重试一次。
        engine.FailOnce = true;
        await coordinator.NextAsync(Ct);

        Assert.Equal(afterStart + 1, resolves);
        Assert.Equal(2, coordinator.CurrentTrack!.Id);
        Assert.Equal(3, engine.LoadCount);
    }

    [Fact]
    public async Task LastTrack_IsNotFetchedAhead()
    {
        var resolves = 0;
        var api = new PlaybackApiStub
        {
            Resolve = (track, quality, _) =>
            {
                resolves++;
                return Task.FromResult(Playable(track, quality));
            },
        };
        var engine = new FakePlaybackEngine();
        using var coordinator = new PlaybackCoordinator(api, engine, new FakePlayHistoryStore());

        await coordinator.PlayFromAsync([Track(1)], 0, Ct);

        Assert.Equal(1, resolves);
    }

    [Fact]
    public async Task FailingPrefetch_DoesNotBlockPlayback()
    {
        var api = new PlaybackApiStub
        {
            Resolve = (track, quality, _) => track.Id == 1
                ? Task.FromResult(Playable(track, quality))
                : Task.FromException<PlaybackResolution>(new HttpRequestException("synthetic prefetch failure")),
        };
        var engine = new FakePlaybackEngine();
        using var coordinator = new PlaybackCoordinator(api, engine, new FakePlayHistoryStore());
        var blocked = 0;
        coordinator.Blocked += (_, _) => blocked++;

        await coordinator.PlayFromAsync([Track(1), Track(2)], 0, Ct);

        // 预取失败只是少了一份缓存，不应该动到正在播的那首。
        Assert.Equal(1, coordinator.CurrentTrack!.Id);
        Assert.Equal(1, engine.LoadCount);
        Assert.Equal(0, blocked);
    }

    [Fact]
    public async Task EnqueueSameTrackWhileLoading_ReusesInFlightRequest()
    {
        var resolves = 0;
        var gate = new TaskCompletionSource<PlaybackResolution>(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new PlaybackApiStub
        {
            Resolve = (_, _, _) =>
            {
                resolves++;
                return gate.Task;
            },
        };
        var engine = new FakePlaybackEngine();
        using var coordinator = new PlaybackCoordinator(api, engine, new FakePlayHistoryStore());
        var loadingHistory = new List<long?>();
        coordinator.LoadingChanged += (_, e) => loadingHistory.Add(e.Track?.Id);

        var track = Track(10);
        var first = coordinator.EnqueueAndPlayAsync(track, Ct);
        Assert.True(coordinator.IsLoading);
        Assert.Equal(10, coordinator.LoadingTrack!.Id);

        // 同一首歌还在解析时再点一次：应当复用进行中的请求，不取消重发。
        var second = coordinator.EnqueueAndPlayAsync(track, Ct);
        Assert.Equal(1, resolves);

        gate.SetResult(Playable(track, coordinator.PreferredQuality));
        await Task.WhenAll(first, second);

        Assert.Equal(1, resolves);
        Assert.Equal(1, engine.LoadCount);
        Assert.Equal(10, coordinator.CurrentTrack!.Id);
        Assert.False(coordinator.IsLoading);
        Assert.Null(coordinator.LoadingTrack);
        Assert.Equal([10L, null], loadingHistory);
    }

    [Fact]
    public async Task SwitchToAnotherTrackWhileLoading_CancelsPreviousAndUpdatesLoadingTrack()
    {
        var firstGate = new TaskCompletionSource<PlaybackResolution>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCanceled = false;
        var api = new PlaybackApiStub
        {
            Resolve = (track, quality, ct) =>
            {
                if (track.Id == 1)
                {
                    ct.Register(() =>
                    {
                        firstCanceled = true;
                        firstGate.TrySetCanceled(ct);
                    });
                    return firstGate.Task;
                }

                return Task.FromResult(Playable(track, quality));
            },
        };
        var engine = new FakePlaybackEngine();
        using var coordinator = new PlaybackCoordinator(api, engine, new FakePlayHistoryStore());
        var loadingHistory = new List<long?>();
        coordinator.LoadingChanged += (_, e) => loadingHistory.Add(e.Track?.Id);

        var first = coordinator.EnqueueAndPlayAsync(Track(1), Ct);
        Assert.Equal(1, coordinator.LoadingTrack!.Id);

        var second = coordinator.EnqueueAndPlayAsync(Track(2), Ct);
        await Task.WhenAll(first, second);

        Assert.True(firstCanceled);
        Assert.Equal(2, coordinator.CurrentTrack!.Id);
        Assert.Equal(1, engine.LoadCount);
        Assert.False(coordinator.IsLoading);
        Assert.Equal([1L, 2L, null], loadingHistory);
    }

    [Fact]
    public async Task FailedLoad_ClearsLoadingState()
    {
        var api = new PlaybackApiStub
        {
            Resolve = (_, _, _) => Task.FromException<PlaybackResolution>(new HttpRequestException("synthetic failure")),
        };
        var engine = new FakePlaybackEngine();
        using var coordinator = new PlaybackCoordinator(api, engine, new FakePlayHistoryStore());
        var loadingHistory = new List<long?>();
        coordinator.LoadingChanged += (_, e) => loadingHistory.Add(e.Track?.Id);

        await coordinator.EnqueueAndPlayAsync(Track(99), Ct);

        Assert.False(coordinator.IsLoading);
        Assert.Null(coordinator.LoadingTrack);
        Assert.Equal([99L, null], loadingHistory);
    }
}
