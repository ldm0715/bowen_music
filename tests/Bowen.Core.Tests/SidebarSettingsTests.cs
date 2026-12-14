using System.Text;
using System.Text.Json;
using Bowen.Core.Models;
using Bowen.Core.Services;
using Bowen.Core.Services.Implementations;
using Xunit;

namespace Bowen.Core.Tests;

public sealed class SidebarSettingsTests
{
    [Fact]
    public void Normalized_WhenShortcutsIsNull_ReturnsDefaultThreeFeatures()
    {
        var settings = new SidebarSettings { Shortcuts = null }.Normalized();

        Assert.NotNull(settings.Shortcuts);
        Assert.Equal(
            [SidebarFeatures.Discover, SidebarFeatures.Bangs, SidebarFeatures.Library],
            settings.Shortcuts.Select(s => s.Key));
        Assert.All(settings.Shortcuts, s => Assert.Equal(SidebarShortcutKind.Feature, s.Kind));
    }

    [Fact]
    public void Normalized_WhenShortcutsIsEmpty_PreservesEmpty()
    {
        var settings = new SidebarSettings { Shortcuts = [] }.Normalized();

        Assert.NotNull(settings.Shortcuts);
        Assert.Empty(settings.Shortcuts);
    }

    [Fact]
    public void Normalized_FiltersInvalidDeduplicatesAndCapsAtSix()
    {
        var settings = new SidebarSettings
        {
            Shortcuts =
            [
                SidebarShortcut.Feature("DISCOVER"),
                SidebarShortcut.Feature("discover"),
                SidebarShortcut.Feature("unknown-feature"),
                SidebarShortcut.Artist(0, "无效歌手"),
                SidebarShortcut.Artist(-5, "负数歌手"),
                SidebarShortcut.Artist(101, " 周杰伦 ", new Uri("https://example.com/a.jpg")),
                SidebarShortcut.Artist(101, "重复歌手"),
                SidebarShortcut.Feature(SidebarFeatures.Bangs),
                SidebarShortcut.Feature(SidebarFeatures.Library),
                SidebarShortcut.Feature(SidebarFeatures.CollectedAlbums),
                SidebarShortcut.Feature(SidebarFeatures.FollowedArtists),
                SidebarShortcut.Feature(SidebarFeatures.AudioMemory),
            ],
        }.Normalized();

        Assert.NotNull(settings.Shortcuts);
        Assert.Equal(SidebarSettings.MaxShortcuts, settings.Shortcuts.Length);
        Assert.Equal("discover", settings.Shortcuts[0].Key);
        Assert.Equal(SidebarShortcutKind.Artist, settings.Shortcuts[1].Kind);
        Assert.Equal("101", settings.Shortcuts[1].Key);
        Assert.Equal("周杰伦", settings.Shortcuts[1].Name);
        Assert.Equal("https://example.com/a.jpg", settings.Shortcuts[1].AvatarUrl);
        Assert.Equal(
            ["discover", "101", SidebarFeatures.Bangs, SidebarFeatures.Library, SidebarFeatures.CollectedAlbums, SidebarFeatures.FollowedArtists],
            settings.Shortcuts.Select(s => s.Key));
    }

    [Fact]
    public void AppSettings_EmptyJson_DefaultsSidebarToThreeFeatures()
    {
        var parsed = JsonAppSettingsStore.Deserialize(Encoding.UTF8.GetBytes("{}"), out var usedFallback);

        Assert.False(usedFallback);
        Assert.NotNull(parsed.Sidebar.Shortcuts);
        Assert.Equal(
            [SidebarFeatures.Discover, SidebarFeatures.Bangs, SidebarFeatures.Library],
            parsed.Sidebar.Shortcuts.Select(s => s.Key));
    }

    [Fact]
    public void AppSettings_RoundTrip_PreservesCustomShortcutsIncludingEmpty()
    {
        var original = new AppSettings
        {
            Sidebar = new SidebarSettings
            {
                Shortcuts =
                [
                    SidebarShortcut.Artist(336, "林俊杰", new Uri("https://example.com/jj.jpg")),
                    SidebarShortcut.Feature(SidebarFeatures.AudioMemory),
                ],
            },
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(original, AppSettingsJsonContext.Default.AppSettings);
        var restored = JsonAppSettingsStore.Deserialize(bytes, out var usedFallback);

        Assert.False(usedFallback);
        Assert.NotNull(restored.Sidebar.Shortcuts);
        Assert.Equal(2, restored.Sidebar.Shortcuts.Length);
        Assert.Equal(SidebarShortcutKind.Artist, restored.Sidebar.Shortcuts[0].Kind);
        Assert.Equal("336", restored.Sidebar.Shortcuts[0].Key);
        Assert.Equal("林俊杰", restored.Sidebar.Shortcuts[0].Name);
        Assert.Equal("https://example.com/jj.jpg", restored.Sidebar.Shortcuts[0].AvatarUrl);
        Assert.Equal(SidebarFeatures.AudioMemory, restored.Sidebar.Shortcuts[1].Key);

        var cleared = new AppSettings { Sidebar = new SidebarSettings { Shortcuts = [] } };
        var clearedBytes = JsonSerializer.SerializeToUtf8Bytes(cleared, AppSettingsJsonContext.Default.AppSettings);
        var restoredCleared = JsonAppSettingsStore.Deserialize(clearedBytes, out _);
        Assert.NotNull(restoredCleared.Sidebar.Shortcuts);
        Assert.Empty(restoredCleared.Sidebar.Shortcuts);
    }

    [Fact]
    public void AppSettings_CorruptSidebarSection_FallsBackOnlySidebar()
    {
        var json = """
        {
          "schemaVersion": 1,
          "volume": { "level": 42 },
          "sidebar": "not-an-object"
        }
        """;

        var parsed = JsonAppSettingsStore.Deserialize(Encoding.UTF8.GetBytes(json), out var usedFallback);

        Assert.True(usedFallback);
        Assert.Equal(42, parsed.Volume.Level);
        Assert.NotNull(parsed.Sidebar.Shortcuts);
        Assert.Equal(
            [SidebarFeatures.Discover, SidebarFeatures.Bangs, SidebarFeatures.Library],
            parsed.Sidebar.Shortcuts.Select(s => s.Key));
    }

    [Fact]
    public void PlayHistoryEntry_LegacyJsonWithoutArtists_DeserializesAsEmptyArray()
    {
        var json = """
        [
          {
            "MusicId": 1001,
            "PlayedAt": "2026-10-01T00:00:00Z",
            "Title": "晴天",
            "ArtistText": "周杰伦"
          }
        ]
        """;

        var list = JsonSerializer.Deserialize(json, PlayHistoryJsonContext.Default.ListPlayHistoryEntry);

        var entry = Assert.Single(list!);
        Assert.Empty(entry.Artists);
        Assert.Empty(entry.ToTrack().Artists);
    }

    [Fact]
    public void PlayHistoryEntry_RoundTripsTrackArtists()
    {
        var track = new Track
        {
            Id = 2001,
            Title = "珊瑚海",
            ArtistText = "周杰伦 / 梁心颐",
            Artists =
            [
                new TrackArtist(336, "周杰伦", new Uri("https://example.com/jay.jpg")),
                new TrackArtist(336, "周杰伦", null),
                new TrackArtist(0, "无效", null),
                new TrackArtist(888, "梁心颐", null),
            ],
        };

        var entry = PlayHistoryEntry.From(track, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(2, entry.Artists.Length);
        Assert.Equal([336L, 888L], entry.Artists.Select(a => a.Id));

        var restored = entry.ToTrack();
        Assert.Equal([336L, 888L], restored.Artists.Select(a => a.Id));
    }

    [Fact]
    public void FrequentArtists_AggregatesRanksAndResolvesAvatars()
    {
        var t0 = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var entries = new[]
        {
            new PlayHistoryEntry
            {
                MusicId = 1,
                PlayedAt = t0.AddMinutes(1),
                Title = "旧格式曲目",
                ArtistText = "无ID歌手",
                Artists = [],
            },
            new PlayHistoryEntry
            {
                MusicId = 2,
                PlayedAt = t0.AddMinutes(2),
                Title = "歌A",
                CoverImage = new Uri("https://example.com/cover-a.jpg"),
                Artists = [new TrackArtist(10, "歌手甲", null)],
            },
            new PlayHistoryEntry
            {
                MusicId = 3,
                PlayedAt = t0.AddMinutes(3),
                Title = "歌B",
                CoverImage = new Uri("https://example.com/cover-b.jpg"),
                Artists = [new TrackArtist(10, "歌手甲", null), new TrackArtist(20, "歌手乙", new Uri("https://example.com/artist-b.jpg"))],
            },
            new PlayHistoryEntry
            {
                MusicId = 4,
                PlayedAt = t0.AddMinutes(4),
                Title = "歌C",
                CoverImage = new Uri("https://example.com/cover-c.jpg"),
                Artists = [new TrackArtist(30, "歌手丙", null)],
            },
        };

        var knownAvatars = new Dictionary<long, Uri?>
        {
            [10] = new Uri("https://example.com/followed-a.jpg"),
        };

        var result = FrequentArtists.FromHistory(entries, knownAvatars, maxCount: 2);

        Assert.Equal(2, result.Count);
        // 歌手甲 2 首排第 1，优先使用 knownAvatars 里的真实肖像
        Assert.Equal(10, result[0].Id);
        Assert.Equal(2, result[0].TrackCount);
        Assert.Equal(new Uri("https://example.com/followed-a.jpg"), result[0].Avatar);

        // 歌手丙与歌手乙都是 1 首，歌手丙播放时间更新，排第 2，头像用曲目封面兜底
        Assert.Equal(30, result[1].Id);
        Assert.Equal(1, result[1].TrackCount);
        Assert.Equal(new Uri("https://example.com/cover-c.jpg"), result[1].Avatar);
    }

    [Fact]
    public void FrequentArtists_FromWeeklyRanking_WeightsByPlayCountAndCapsAtSix()
    {
        var entries = new[]
        {
            new Bowen.Core.Models.AudioMemory.PlayRankingEntry(
                new Track
                {
                    Id = 101,
                    Title = "单曲1",
                    CoverImage = new Uri("https://example.com/c1.jpg"),
                    Artists = [new TrackArtist(1, "歌手A", null)],
                },
                PlayCount: 2),
            new Bowen.Core.Models.AudioMemory.PlayRankingEntry(
                new Track
                {
                    Id = 102,
                    Title = "单曲2",
                    CoverImage = new Uri("https://example.com/c2.jpg"),
                    Artists = [new TrackArtist(2, "歌手B", new Uri("https://example.com/b.jpg"))],
                },
                PlayCount: 15),
            new Bowen.Core.Models.AudioMemory.PlayRankingEntry(
                new Track
                {
                    Id = 103,
                    Title = "单曲3",
                    CoverImage = new Uri("https://example.com/c3.jpg"),
                    Artists = [new TrackArtist(1, "歌手A", null)],
                },
                PlayCount: 20),
        };

        var known = new Dictionary<long, Uri?>
        {
            [1] = new Uri("https://example.com/known-a.jpg"),
        };

        var result = FrequentArtists.FromWeeklyRanking(entries, known);

        Assert.Equal(2, result.Count);
        // 歌手A 累计播放 22 次 > 歌手B 15 次
        Assert.Equal(1, result[0].Id);
        Assert.Equal(2, result[0].TrackCount);
        Assert.Equal(new Uri("https://example.com/known-a.jpg"), result[0].Avatar);

        Assert.Equal(2, result[1].Id);
        Assert.Equal(1, result[1].TrackCount);
        Assert.Equal(new Uri("https://example.com/b.jpg"), result[1].Avatar);
    }

    [Fact]
    public void NormalizeWidth_ClampsAndHandlesInvalidValues()
    {
        Assert.Equal(SidebarSettings.DefaultWidth, SidebarSettings.NormalizeWidth(null));
        Assert.Equal(SidebarSettings.DefaultWidth, SidebarSettings.NormalizeWidth(double.NaN));
        Assert.Equal(SidebarSettings.DefaultWidth, SidebarSettings.NormalizeWidth(double.PositiveInfinity));
        Assert.Equal(SidebarSettings.MinWidth, SidebarSettings.NormalizeWidth(120));
        Assert.Equal(SidebarSettings.MaxWidth, SidebarSettings.NormalizeWidth(500));
        Assert.Equal(248, SidebarSettings.NormalizeWidth(247.6));
    }

    [Fact]
    public void AppSettings_RoundTrip_PreservesSidebarWidth()
    {
        var original = new AppSettings
        {
            Sidebar = new SidebarSettings
            {
                Shortcuts = [SidebarShortcut.Feature(SidebarFeatures.Discover)],
                Width = 264,
            },
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(original, AppSettingsJsonContext.Default.AppSettings);
        var restored = JsonAppSettingsStore.Deserialize(bytes, out var usedFallback);

        Assert.False(usedFallback);
        Assert.Equal(264, restored.Sidebar.Width);
        Assert.Equal(264, SidebarSettings.NormalizeWidth(restored.Sidebar.Width));
    }
}
