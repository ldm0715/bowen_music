using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Bowen.Core.Api;
using Bowen.Core.Api.Paging;
using Bowen.Core.Models;
using Bowen.Core.Services;
using Bowen.Core.Services.Abstractions;
using Bowen.Core.Services.Implementations;
using Bowen.Core.Tests.Support;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>
/// 波点歌单导入服务测试：验证链接前置拒绝、预览兜底、分页拉取去重、建单与写入结果统计。
/// </summary>
public sealed class PlaylistImportServiceTests
{
    [Fact]
    public async Task PreviewAsync_InvalidLink_FailsWithoutCallingApi()
    {
        var ct = TestContext.Current.CancellationToken;
        var infoCalls = 0;
        var tracksCalls = 0;
        var api = new PlaybackApiStub
        {
            GetPlaylistInfo = (_, _, _) =>
            {
                infoCalls++;
                return Task.FromResult<Playlist?>(null);
            },
            GetPlaylistTracks = (_, _, _, _) =>
            {
                tracksCalls++;
                throw new InvalidOperationException("Should not call tracks API");
            },
        };
        var service = new PlaylistImportService(api);

        var result = await service.PreviewAsync("https://music.163.com/#/playlist?id=123", ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(BodianPlaylistLinkError.NotBodianLink, result.ParseResult.Error);
        Assert.Equal(0, infoCalls);
        Assert.Equal(0, tracksCalls);
    }

    [Fact]
    public async Task PreviewAsync_ValidLink_ReturnsMetadataFromPlaylistInfo()
    {
        var ct = TestContext.Current.CancellationToken;
        var infoCalls = 0;
        var api = new PlaybackApiStub
        {
            GetPlaylistInfo = (id, source, _) =>
            {
                infoCalls++;
                if (id == 2867496601 && source == 4)
                {
                    return Task.FromResult<Playlist?>(new Playlist
                    {
                        Id = 2867496601,
                        Name = "周杰伦精选",
                        MusicCount = 42,
                        CreatorName = "波点用户",
                        CoverImage = new Uri("https://img.kuwo.cn/cover.jpg"),
                        Description = "经典收藏",
                    });
                }

                return Task.FromResult<Playlist?>(null);
            },
        };
        var service = new PlaylistImportService(api);

        var result = await service.PreviewAsync(
            "https://h5app.kuwo.cn/m/bodian/collection.html?uid=1&playlistId=2867496601&source=4",
            ct);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Preview);
        Assert.Equal("周杰伦精选", result.Preview.Name);
        Assert.Equal("波点用户", result.Preview.CreatorName);
        Assert.Equal(42, result.Preview.MusicCount);
        Assert.Equal(4, result.Preview.EffectiveSource);
        Assert.True(result.Preview.HasMetadata);
        Assert.Equal(1, infoCalls);
    }

    [Fact]
    public async Task PreviewAsync_WhenPrimarySourceInfoMissing_FallsBackToAlternativeSource()
    {
        var ct = TestContext.Current.CancellationToken;
        var api = new PlaybackApiStub
        {
            GetPlaylistInfo = (id, source, _) =>
            {
                if (id == 1001 && source == 4)
                {
                    return Task.FromResult<Playlist?>(new Playlist
                    {
                        Id = 1001,
                        Name = "公开歌单",
                        MusicCount = 10,
                    });
                }

                return Task.FromResult<Playlist?>(null);
            },
        };
        var service = new PlaylistImportService(api);

        var result = await service.PreviewAsync(
            "https://h5app.kuwo.cn/m/bodian/collection.html?uid=1&playlistId=1001&source=5",
            ct);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Preview);
        Assert.Equal(4, result.Preview.EffectiveSource);
        Assert.Equal("公开歌单", result.Preview.Name);
    }

    [Fact]
    public async Task PreviewAsync_WhenInfoEmptyButTracksExist_FallsBackToTracksProbe()
    {
        var ct = TestContext.Current.CancellationToken;
        var tracks = new List<Track> { MakeTrack(101), MakeTrack(102), MakeTrack(103) };
        var api = new PlaybackApiStub
        {
            GetPlaylistInfo = (_, _, _) => Task.FromResult<Playlist?>(null),
            GetPlaylistTracks = (id, source, cursor, _) =>
            {
                if (id == 888 && source == 13)
                {
                    return Task.FromResult(TakePage(tracks, cursor));
                }

                cursor.Advance(0);
                return Task.FromResult(new PagedResult<Track>([], cursor.Offset, cursor.PageSize, 0));
            },
        };
        var service = new PlaylistImportService(api);

        var result = await service.PreviewAsync(
            "https://h5app.kuwo.cn/m/bodian/collection.html?uid=1&playlistId=888&source=13",
            ct);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Preview);
        Assert.False(result.Preview.HasMetadata);
        Assert.Equal(13, result.Preview.EffectiveSource);
        Assert.Equal(3, result.Preview.MusicCount);
        Assert.Equal("波点歌单 888", result.Preview.Name);
    }

    [Fact]
    public async Task PreviewAsync_WhenNeitherInfoNorTracksFound_ReturnsFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var api = new PlaybackApiStub
        {
            GetPlaylistInfo = (_, _, _) => Task.FromResult<Playlist?>(null),
            GetPlaylistTracks = (_, _, cursor, _) =>
            {
                cursor.Advance(0);
                return Task.FromResult(new PagedResult<Track>([], cursor.Offset, cursor.PageSize, 0));
            },
        };
        var service = new PlaylistImportService(api);

        var result = await service.PreviewAsync(
            "https://h5app.kuwo.cn/m/bodian/collection.html?uid=1&playlistId=999999&source=4",
            ct);

        Assert.False(result.IsSuccess);
        Assert.Contains("未找到", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImportAsync_FetchesMultiplePagesDeduplicatesCreatesAndWritesTracks()
    {
        var ct = TestContext.Current.CancellationToken;
        var rawTracks = new List<Track>();
        for (var i = 1; i <= 102; i++)
        {
            rawTracks.Add(MakeTrack(i));
        }

        rawTracks.Add(MakeTrack(5));
        rawTracks.Add(MakeTrack(0));
        rawTracks.Add(MakeTrack(103));

        (string Name, bool IsPrivate)? lastCreate = null;
        var addedMusicIds = new List<long>();

        var api = new PlaybackApiStub
        {
            GetPlaylistTracks = (id, source, cursor, _) =>
            {
                Assert.Equal(500, id);
                Assert.Equal(4, source);
                return Task.FromResult(TakePage(rawTracks, cursor));
            },
            CreatePlaylist = (name, isPrivate, _) =>
            {
                lastCreate = (name.Trim(), isPrivate);
                return Task.FromResult(777001L);
            },
            AddPlaylistMusic = (playlistId, musicIds, _) =>
            {
                Assert.Equal(777001L, playlistId);
                addedMusicIds.AddRange(musicIds);
                return Task.CompletedTask;
            },
        };
        var service = new PlaylistImportService(api);
        var preview = MakePreview(500, 4, "原歌单", rawTracks.Count);

        var result = await service.ImportAsync(preview, "  我的导入歌单  ", isPrivate: true, cancellationToken: ct);

        Assert.Equal(777001, result.NewPlaylistId);
        Assert.Equal("我的导入歌单", result.PlaylistName);
        Assert.True(result.IsPrivate);
        Assert.Equal(103, result.TotalTracks);
        Assert.Equal(103, result.AddedTracks);
        Assert.Equal(0, result.FailedTracks);
        Assert.False(result.Canceled);

        Assert.Equal(("我的导入歌单", true), lastCreate);
        Assert.Equal(103, addedMusicIds.Count);
        Assert.Equal(1, addedMusicIds[0]);
        Assert.Equal(103, addedMusicIds[^1]);
    }

    [Fact]
    public async Task ImportAsync_PartialTrackWriteFailure_ReportsSucceededAndFailedCounts()
    {
        var ct = TestContext.Current.CancellationToken;
        var tracks = new List<Track> { MakeTrack(10), MakeTrack(20), MakeTrack(30) };
        var api = new PlaybackApiStub
        {
            GetPlaylistTracks = (_, _, cursor, _) => Task.FromResult(TakePage(tracks, cursor)),
            CreatePlaylist = (_, _, _) => Task.FromResult(900001L),
            AddPlaylistMusic = (_, musicIds, _) =>
            {
                if (musicIds.Contains(20))
                {
                    throw new BodianApiException(BodianErrorCode.Unknown, 500, "单曲不可添加", "service/playlist/music", "req-1");
                }

                return Task.CompletedTask;
            },
        };
        var service = new PlaylistImportService(api);
        var preview = MakePreview(700, 4, "部分失败", 3);

        var result = await service.ImportAsync(preview, "部分失败", isPrivate: false, cancellationToken: ct);

        Assert.Equal(900001, result.NewPlaylistId);
        Assert.Equal(3, result.TotalTracks);
        Assert.Equal(2, result.AddedTracks);
        Assert.Equal(1, result.FailedTracks);
        Assert.False(result.Canceled);
    }

    [Fact]
    public async Task ImportAsync_CanceledDuringTrackWrite_ReturnsCreatedPlaylistAndProgress()
    {
        var tracks = new List<Track> { MakeTrack(1), MakeTrack(2), MakeTrack(3) };
        using var cts = new CancellationTokenSource();
        var api = new PlaybackApiStub
        {
            GetPlaylistTracks = (_, _, cursor, _) => Task.FromResult(TakePage(tracks, cursor)),
            CreatePlaylist = (_, _, _) => Task.FromResult(900002L),
            AddPlaylistMusic = (_, musicIds, _) =>
            {
                if (musicIds.Contains(1))
                {
                    cts.Cancel();
                }

                return Task.CompletedTask;
            },
        };
        var service = new PlaylistImportService(api);
        var preview = MakePreview(701, 4, "中途取消", 3);

        var result = await service.ImportAsync(preview, "中途取消", isPrivate: false, cancellationToken: cts.Token);

        Assert.Equal(900002, result.NewPlaylistId);
        Assert.Equal(3, result.TotalTracks);
        Assert.Equal(1, result.AddedTracks);
        Assert.True(result.Canceled);
    }

    [Fact]
    public async Task ImportAsync_EmptyPlaylist_CreatesPlaylistWithoutWritingTracks()
    {
        var ct = TestContext.Current.CancellationToken;
        var addedMusicIds = new List<long>();
        var api = new PlaybackApiStub
        {
            GetPlaylistTracks = (_, _, cursor, _) =>
            {
                cursor.Advance(0);
                return Task.FromResult(new PagedResult<Track>([], cursor.Offset, cursor.PageSize, 0));
            },
            CreatePlaylist = (_, _, _) => Task.FromResult(888001L),
            AddPlaylistMusic = (_, musicIds, _) =>
            {
                addedMusicIds.AddRange(musicIds);
                return Task.CompletedTask;
            },
        };
        var service = new PlaylistImportService(api);
        var preview = MakePreview(600, 4, "空歌单", 0);

        var result = await service.ImportAsync(preview, "空歌单", isPrivate: false, cancellationToken: ct);

        Assert.Equal(888001, result.NewPlaylistId);
        Assert.Equal(0, result.TotalTracks);
        Assert.Equal(0, result.AddedTracks);
        Assert.Empty(addedMusicIds);
    }

    [Fact]
    public async Task ImportAsync_BlankTargetName_ThrowsArgumentException()
    {
        var ct = TestContext.Current.CancellationToken;
        var api = new PlaybackApiStub();
        var service = new PlaylistImportService(api);
        var preview = MakePreview(600, 4, "测试", 0);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ImportAsync(preview, "   ", isPrivate: false, cancellationToken: ct));
    }

    [Fact]
    public async Task ImportAsync_WithOriginalCoverAndDescription_SyncsMetadataAfterAddingTracks()
    {
        var ct = TestContext.Current.CancellationToken;
        var tracks = new List<Track> { MakeTrack(101), MakeTrack(102) };
        var callOrder = new List<string>();
        (long Id, string Name, string Desc, string Pic, IReadOnlyList<int> Categories)? updated = null;

        var api = new PlaybackApiStub
        {
            GetPlaylistTracks = (_, _, cursor, _) => Task.FromResult(TakePage(tracks, cursor)),
            CreatePlaylist = (_, _, _) =>
            {
                callOrder.Add("create");
                return Task.FromResult(910001L);
            },
            AddPlaylistMusic = (_, _, _) =>
            {
                callOrder.Add("add");
                return Task.CompletedTask;
            },
            UpdatePlaylist = (id, name, desc, pic, categories, _) =>
            {
                callOrder.Add("update");
                updated = (id, name, desc, pic, categories);
                return Task.CompletedTask;
            },
        };
        var service = new PlaylistImportService(api);
        var preview = new PlaylistImportPreview
        {
            Link = new BodianPlaylistLink
            {
                PlaylistId = 900,
                Source = 4,
                NormalizedUrl = "https://h5app.kuwo.cn/m/bodian/collection.html?playlistId=900&source=4",
            },
            EffectiveSource = 4,
            Name = "原歌单",
            CoverImage = new Uri("https://img.kuwo.cn/original.jpg"),
            CoverRawUrl = "https://img.kuwo.cn/original.jpg",
            Description = "原歌单简介",
            CategoryIds = [1, 2],
            MusicCount = 2,
            HasMetadata = true,
        };

        var result = await service.ImportAsync(preview, "导入后歌单", isPrivate: false, cancellationToken: ct);

        Assert.Equal(910001L, result.NewPlaylistId);
        Assert.NotNull(updated);
        Assert.Equal(910001L, updated.Value.Id);
        Assert.Equal("导入后歌单", updated.Value.Name);
        Assert.Equal("原歌单简介", updated.Value.Desc);
        Assert.Equal("https://img.kuwo.cn/original.jpg", updated.Value.Pic);
        Assert.Equal([1, 2], updated.Value.Categories);
        Assert.Equal("update", callOrder[^1]);
    }

    [Fact]
    public async Task ImportAsync_WithCoverHandler_DownloadsReuploadsAndUpdatesWithUploadedUrl()
    {
        var ct = TestContext.Current.CancellationToken;
        var tracks = new List<Track> { MakeTrack(101) };
        var fakeBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02 };
        using var coverHandler = new StubHttpHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(fakeBytes),
            };
            resp.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            return resp;
        });

        byte[]? uploadedBytes = null;
        string? uploadedContentType = null;
        string? updatedPic = null;

        var api = new PlaybackApiStub
        {
            GetPlaylistTracks = (_, _, cursor, _) => Task.FromResult(TakePage(tracks, cursor)),
            CreatePlaylist = (_, _, _) => Task.FromResult(920001L),
            AddPlaylistMusic = (_, _, _) => Task.CompletedTask,
            UploadPlaylistCover = (playlistId, bytes, _, contentType, _) =>
            {
                Assert.Equal(920001L, playlistId);
                uploadedBytes = bytes;
                uploadedContentType = contentType;
                return Task.FromResult("https://bodianimgcdn.kuwo.cn/images/reuploaded.jpg");
            },
            UpdatePlaylist = (_, _, _, pic, _, _) =>
            {
                updatedPic = pic;
                return Task.CompletedTask;
            },
        };

        using var service = new PlaylistImportService(api, coverHandler);
        var preview = new PlaylistImportPreview
        {
            Link = new BodianPlaylistLink
            {
                PlaylistId = 90233419,
                Source = 5,
                NormalizedUrl = "https://h5app.kuwo.cn/m/bodian/collection.html?playlistId=90233419&source=5",
            },
            EffectiveSource = 5,
            Name = "仙剑奇侠传",
            CoverImage = new Uri("http://p.qpic.cn/music_cover/abc/600?n=1"),
            CoverRawUrl = "http://p.qpic.cn/music_cover/abc/600?n=1",
            Description = "简介",
            MusicCount = 1,
            HasMetadata = true,
        };

        var result = await service.ImportAsync(preview, "仙剑奇侠传", isPrivate: true, cancellationToken: ct);

        Assert.Equal(fakeBytes, uploadedBytes);
        Assert.Equal("image/jpeg", uploadedContentType);
        Assert.Equal("https://bodianimgcdn.kuwo.cn/images/reuploaded.jpg", updatedPic);
        Assert.Equal(new Uri("https://bodianimgcdn.kuwo.cn/images/reuploaded.jpg"), result.CoverImage);
    }

    [Fact]
    public async Task ImportAsync_QqMusicLink_SubmitsToServerAndPollsUntilCompleted()
    {
        var ct = TestContext.Current.CancellationToken;
        var pollCount = 0;
        string? submittedUrl = null;

        var api = new PlaybackApiStub
        {
            SubmitExternalPlaylistImport = (url, _) =>
            {
                submittedUrl = url;
                return Task.CompletedTask;
            },
            GetExternalPlaylistImports = _ =>
            {
                pollCount++;
                return pollCount switch
                {
                    1 => Task.FromResult(new ExternalPlaylistImportSnapshot
                    {
                        Completed = [new ExternalPlaylistImportTask { Id = 100, PlaylistId = 1, Name = "旧任务" }],
                    }),
                    2 => Task.FromResult(new ExternalPlaylistImportSnapshot
                    {
                        InProgress = [new ExternalPlaylistImportTask { Id = 200, Name = "链接导入" }],
                        Completed = [new ExternalPlaylistImportTask { Id = 100, PlaylistId = 1, Name = "旧任务" }],
                    }),
                    _ => Task.FromResult(new ExternalPlaylistImportSnapshot
                    {
                        Completed =
                        [
                            new ExternalPlaylistImportTask
                            {
                                Id = 200,
                                Name = "抖音热门丨刷屏神曲",
                                PlaylistId = 103807633,
                                Total = 480,
                                CoverImage = new Uri("https://img4.kuwo.cn/cover.webp"),
                            },
                            new ExternalPlaylistImportTask { Id = 100, PlaylistId = 1, Name = "旧任务" },
                        ],
                    }),
                };
            },
        };

        using var service = new PlaylistImportService(api, serverPollInterval: TimeSpan.Zero);
        var qqUrl = "https://i2.y.qq.com/n3/other/pages/details/playlist.html?id=7526057833";
        var previewResult = await service.PreviewAsync(qqUrl, ct);

        Assert.True(previewResult.IsSuccess);
        Assert.NotNull(previewResult.Preview);
        Assert.True(previewResult.Preview.UsesServerImport);

        var result = await service.ImportAsync(previewResult.Preview, "", isPrivate: false, cancellationToken: ct);

        Assert.Equal(qqUrl, submittedUrl);
        Assert.Equal(103807633, result.NewPlaylistId);
        Assert.Equal("抖音热门丨刷屏神曲", result.PlaylistName);
        Assert.Equal(480, result.AddedTracks);
        Assert.Equal(new Uri("https://img4.kuwo.cn/cover.webp"), result.CoverImage);
        Assert.False(result.QueuedInBackground);
    }

    [Fact]
    public async Task PreviewAsync_KuwoPlaylistLink_QueriesSource4Directly()
    {
        var ct = TestContext.Current.CancellationToken;
        var queriedSources = new List<int>();
        var api = new PlaybackApiStub
        {
            GetPlaylistInfo = (id, source, _) =>
            {
                queriedSources.Add(source);
                if (id == 3693226479 && source == 4)
                {
                    return Task.FromResult<Playlist?>(new Playlist
                    {
                        Id = 3693226479,
                        Name = "仙剑奇侠传",
                        MusicCount = 49,
                        CreatorName = "kw3209298297",
                    });
                }

                return Task.FromResult<Playlist?>(null);
            },
        };

        using var service = new PlaylistImportService(api);
        var result = await service.PreviewAsync(
            "https://m.kuwo.cn/newh5app/playlist_detail/3693226479?t=plantform&from=ar",
            ct);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Preview);
        Assert.Equal([4], queriedSources);
        Assert.Equal(PlaylistImportPlatform.Kuwo, result.Preview.Link.Platform);
        Assert.Equal("仙剑奇侠传", result.Preview.Name);
        Assert.Equal(49, result.Preview.MusicCount);
    }

    [Fact]
    public void ExternalPlaylistImportListPayload_DeserializesWithSourceGeneratedContext()
    {
        const string json = """
            {
              "importNow": 1,
              "importDone": 1,
              "importNowList": [
                {
                  "id": 4051127,
                  "pic": "https://bodianimgcdn.kuwo.cn/images/a.png",
                  "name": "2026-12-12 22:09:04 链接导入",
                  "importType": 3,
                  "errMsg": "",
                  "repeatable": 0
                }
              ],
              "importDoneList": [
                {
                  "id": 4029578,
                  "pic": "https://img4.kuwo.cn/cover.webp",
                  "name": "抖音热门",
                  "playListId": 103807633,
                  "total": 480
                }
              ]
            }
            """;

        var payload = JsonSerializer.Deserialize(json, BodianJsonContext.Default.ExternalPlaylistImportListPayload);

        Assert.NotNull(payload);
        Assert.Equal(1, payload.ImportNow);
        Assert.Equal(1, payload.ImportDone);
        Assert.NotNull(payload.ImportNowList);
        Assert.Single(payload.ImportNowList);
        Assert.Equal(4051127L, payload.ImportNowList[0].Id);
        Assert.NotNull(payload.ImportDoneList);
        Assert.Single(payload.ImportDoneList);
        Assert.Equal(103807633L, payload.ImportDoneList[0].PlayListId);
        Assert.Equal(480, payload.ImportDoneList[0].Total);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private static PlaylistImportPreview MakePreview(long id, int source, string name, int count) => new()
    {
        Link = new BodianPlaylistLink
        {
            PlaylistId = id,
            Source = source,
            NormalizedUrl = $"https://h5app.kuwo.cn/m/bodian/collection.html?playlistId={id}&source={source}",
        },
        EffectiveSource = source,
        Name = name,
        MusicCount = count,
        HasMetadata = true,
    };

    private static PagedResult<Track> TakePage(IReadOnlyList<Track> all, PagedCursor cursor)
    {
        var offset = cursor.Offset;
        var pageItems = all.Skip(offset).Take(cursor.PageSize).ToArray();
        cursor.Advance(pageItems.Length);
        return new PagedResult<Track>(pageItems, offset, cursor.PageSize, all.Count);
    }

    private static Track MakeTrack(long id) => new()
    {
        Id = id,
        Title = $"Song {id}",
        ArtistText = "Artist",
        Duration = TimeSpan.FromMinutes(3),
    };
}
