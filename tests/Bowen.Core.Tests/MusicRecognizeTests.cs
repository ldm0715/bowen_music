using System.Text.Json;
using Bowen.Core.Api;
using Bowen.Core.Audio;
using Bowen.Core.Models;
using Bowen.Core.Services.Implementations;
using Bowen.Core.Tests.Support;
using Xunit;

namespace Bowen.Core.Tests;

public sealed class MusicRecognizeTests : IDisposable
{
    private readonly ReplayHandler _handler = new();
    private readonly BodianSession _session = BodianSession.CreateAnonymous();
    private readonly BodianHttpTransport _transport;
    private readonly BodianApi _api;

    public MusicRecognizeTests()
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
    public async Task RecognizeMusic_EmptyPcm_DoesNotSendRequest()
    {
        var called = false;
        _handler.Responder = _ =>
        {
            called = true;
            return ReplayHandler.Json("""{"code":200,"msg":"success","data":{"musicList":[]}}""");
        };

        var result = await _api.RecognizeMusicAsync(ReadOnlyMemory<byte>.Empty, MusicRecognizeMode.Standard, Ct);

        Assert.Empty(result);
        Assert.False(called);
    }

    [Theory]
    [InlineData(MusicRecognizeMode.Standard, "0")]
    [InlineData(MusicRecognizeMode.Humming, "1")]
    public async Task RecognizeMusic_SendsExpectedPostBodyAndMapsTracks(MusicRecognizeMode mode, string expectedType)
    {
        HttpMethod? capturedMethod = null;
        string? capturedPath = null;
        string? capturedQuery = null;
        string? capturedBody = null;

        _handler.Responder = req =>
        {
            capturedMethod = req.Method;
            capturedPath = req.RequestUri?.AbsolutePath;
            capturedQuery = req.RequestUri?.Query;
            capturedBody = req.Content?.ReadAsStringAsync(Ct).GetAwaiter().GetResult();

            return ReplayHandler.Json("""
            {
              "code": 200,
              "msg": "success",
              "data": {
                "musicList": [
                  {
                    "id": 156518,
                    "name": "安静",
                    "albumId": 1287,
                    "album": "范特西",
                    "albumPic": "https://img4.kuwo.cn/star/albumcover/800/s4s36/70/1529234453.webp",
                    "artist": "周杰伦",
                    "artistId": 336,
                    "duration": 334,
                    "isMv": 1,
                    "vid": 8138682
                  }
                ]
              }
            }
            """);
        };

        byte[] samplePcm = [0x01, 0x02, 0x03, 0x04];
        var tracks = await _api.RecognizeMusicAsync(samplePcm, mode, Ct);

        Assert.Equal(HttpMethod.Post, capturedMethod);
        Assert.Equal("/api/service/music_match/v2/discern", capturedPath);
        Assert.Contains("sign=", capturedQuery);
        Assert.NotNull(capturedBody);

        using var doc = JsonDocument.Parse(capturedBody);
        var root = doc.RootElement;
        Assert.Equal(expectedType, root.GetProperty("type").GetString());
        Assert.Equal("1", root.GetProperty("libFlag").GetString());
        Assert.Equal("pcm", root.GetProperty("format").GetString());
        Assert.Equal("1", root.GetProperty("os").GetString());
        Assert.Equal(Convert.ToBase64String(samplePcm), root.GetProperty("trait").GetString());

        var track = Assert.Single(tracks);
        Assert.Equal(156518, track.Id);
        Assert.Equal("安静", track.Title);
        Assert.Equal("周杰伦", track.ArtistText);
        Assert.Equal("范特西", track.AlbumName);
        Assert.Equal(1287, track.AlbumId);
        Assert.True(track.HasMv);
    }

    [Fact]
    public async Task RecognizeMusic_NoMatch_ReturnsEmptyList()
    {
        _handler.Responder = _ => ReplayHandler.Json("""{"code":200,"msg":"success","data":{"musicList":[]}}""");

        byte[] samplePcm = [0x00, 0x00, 0x00, 0x00];
        var tracks = await _api.RecognizeMusicAsync(samplePcm, MusicRecognizeMode.Standard, Ct);

        Assert.Empty(tracks);
    }

    [Fact]
    public void PcmAudioConverter_MixToMonoAndQuantize_ProducesExpectedBytes()
    {
        float[] stereo = [1.5f, -0.5f, -2.0f, -2.0f, 0f, 0f];
        var mono = new float[3];
        var writtenFrames = PcmAudioConverter.MixToMono(stereo, 2, mono);

        Assert.Equal(3, writtenFrames);
        Assert.Equal(0.5f, mono[0], 3);
        Assert.Equal(-2.0f, mono[1], 3);
        Assert.Equal(0f, mono[2], 3);

        var pcm = new byte[6];
        var bytes = PcmAudioConverter.FloatToPcm16Le(mono, pcm);

        Assert.Equal(6, bytes);
        Assert.Equal(16384, BitConverter.ToInt16(pcm, 0));
        Assert.Equal(short.MinValue, BitConverter.ToInt16(pcm, 2));
        Assert.Equal(0, BitConverter.ToInt16(pcm, 4));
        Assert.False(PcmAudioConverter.IsSilentPcm16(pcm));
        Assert.True(PcmAudioConverter.IsSilentPcm16(new byte[64]));
    }

    [Fact]
    public void BuildSampleWindows_ShortAudio_UsesWholeClip()
    {
        var windows = PcmAudioConverter.BuildSampleWindows(TimeSpan.FromSeconds(12));

        var single = Assert.Single(windows);
        Assert.Equal(TimeSpan.Zero, single.Start);
        Assert.Equal(TimeSpan.FromSeconds(12), single.Duration);
    }

    [Fact]
    public void BuildSampleWindows_LongAudio_ProducesThreeNonOverlappingMidOffsets()
    {
        var windows = PcmAudioConverter.BuildSampleWindows(TimeSpan.FromSeconds(200));

        Assert.Equal(3, windows.Count);
        Assert.Equal(TimeSpan.FromSeconds(80), windows[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(130), windows[1].Start);
        Assert.Equal(TimeSpan.FromSeconds(40), windows[2].Start);
        Assert.All(windows, w => Assert.Equal(TimeSpan.FromSeconds(PcmAudioConverter.FileWindowSeconds), w.Duration));
    }

    [Fact]
    public async Task RecognizeHistoryStore_DeduplicatesRespectsCapacityAndIsolatesByAccount()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "bowen-rec-hist-" + Guid.NewGuid().ToString("N"));
        try
        {
            var account = new FakeCurrentAccount { Uid = "1001" };
            var store = new JsonRecognizeHistoryStore(
                clock: FixedTimeProvider.Golden,
                capacity: 2,
                account: account,
                rootDirectory: tempDir);

            var t1 = new Track { Id = 1, Title = "Song 1", ArtistText = "A" };
            var t2 = new Track { Id = 2, Title = "Song 2", ArtistText = "B" };
            var t3 = new Track { Id = 3, Title = "Song 3", ArtistText = "C" };

            await store.RecordAsync([t1], Ct);
            await store.RecordAsync([t2], Ct);
            await store.RecordAsync([t1], Ct);

            var recent = await store.GetRecentAsync(10, Ct);
            Assert.Equal([1L, 2L], recent.Select(x => x.MusicId).ToArray());

            await store.RecordAsync([t3], Ct);
            recent = await store.GetRecentAsync(10, Ct);
            Assert.Equal([3L, 1L], recent.Select(x => x.MusicId).ToArray());

            await store.RemoveAsync(1, Ct);
            recent = await store.GetRecentAsync(10, Ct);
            Assert.Equal([3L], recent.Select(x => x.MusicId).ToArray());

            // 切账号后读到的是空历史，不串号。
            account.SignIn("2002");
            Assert.Empty(await store.GetRecentAsync(10, Ct));

            account.SignIn("1001");
            await store.ClearAsync(Ct);
            Assert.Empty(await store.GetRecentAsync(10, Ct));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
