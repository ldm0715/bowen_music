using Bowen.Core.Models.AudioMemory;

namespace Bowen.Core.Models;

/// <summary>聚合出的常听歌手。</summary>
public sealed record FrequentArtist(
    long Id,
    string Name,
    Uri? Avatar,
    int TrackCount,
    DateTimeOffset LastPlayedAt);

/// <summary>从周播放排行或本地播放历史聚合常听歌手的纯函数。</summary>
public static class FrequentArtists
{
    public const int DefaultMaxCount = 6;

    /// <summary>
    /// 从服务端「本周最爱」周播放排行按真实播放次数加权聚合常听歌手，上限 maxCount。
    /// 排序：累计播放次数降序、涉及曲目数降序、ID 升序。
    /// </summary>
    public static IReadOnlyList<FrequentArtist> FromWeeklyRanking(
        IEnumerable<PlayRankingEntry> entries,
        IReadOnlyDictionary<long, Uri?>? knownAvatars = null,
        int maxCount = DefaultMaxCount)
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (maxCount <= 0)
        {
            return [];
        }

        var buckets = new Dictionary<long, WeeklyBucket>();
        var seenTracks = new HashSet<long>();

        foreach (var entry in entries)
        {
            var track = entry?.Track;
            if (track is null || track.Artists.Count == 0)
            {
                continue;
            }

            if (track.Id > 0 && !seenTracks.Add(track.Id))
            {
                continue;
            }

            var weight = entry!.PlayCount > 0 ? entry.PlayCount : 1;
            var seenArtistsInTrack = new HashSet<long>();

            foreach (var artist in track.Artists)
            {
                if (artist is null || artist.Id <= 0 || string.IsNullOrWhiteSpace(artist.Name))
                {
                    continue;
                }

                if (!seenArtistsInTrack.Add(artist.Id))
                {
                    continue;
                }

                if (!buckets.TryGetValue(artist.Id, out var bucket))
                {
                    bucket = new WeeklyBucket(artist.Id, artist.Name.Trim());
                    buckets[artist.Id] = bucket;
                }

                bucket.PlayScore += weight;
                bucket.TrackCount++;
                bucket.ArtistAvatar ??= artist.Avatar;
                bucket.FallbackCover ??= track.CoverImage;
            }
        }

        if (buckets.Count == 0)
        {
            return [];
        }

        return buckets.Values
            .OrderByDescending(b => b.PlayScore)
            .ThenByDescending(b => b.TrackCount)
            .ThenBy(b => b.Id)
            .Take(maxCount)
            .Select(b =>
            {
                Uri? resolvedAvatar = null;
                if (knownAvatars is not null && knownAvatars.TryGetValue(b.Id, out var known) && known is not null)
                {
                    resolvedAvatar = known;
                }
                else
                {
                    resolvedAvatar = b.ArtistAvatar ?? b.FallbackCover;
                }

                return new FrequentArtist(b.Id, b.Name, resolvedAvatar, b.TrackCount, DateTimeOffset.MinValue);
            })
            .ToArray();
    }

    /// <summary>
    /// 按不同历史曲目中的出现频次聚合常听歌手，按曲目数降序、最近播放时间降序、ID 升序排列。
    /// 头像优先级：knownAvatars（如已关注歌手肖像）> TrackArtist.Avatar > 最近播放曲目封面。
    /// </summary>
    public static IReadOnlyList<FrequentArtist> FromHistory(
        IEnumerable<PlayHistoryEntry> entries,
        IReadOnlyDictionary<long, Uri?>? knownAvatars = null,
        int maxCount = DefaultMaxCount)
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (maxCount <= 0)
        {
            return [];
        }

        var buckets = new Dictionary<long, Bucket>();
        var seenTracks = new HashSet<long>();

        foreach (var entry in entries)
        {
            if (entry is null || entry.Artists is not { Length: > 0 })
            {
                continue;
            }

            if (entry.MusicId > 0 && !seenTracks.Add(entry.MusicId))
            {
                continue;
            }

            var seenArtistsInTrack = new HashSet<long>();

            foreach (var artist in entry.Artists)
            {
                if (artist is null || artist.Id <= 0 || string.IsNullOrWhiteSpace(artist.Name))
                {
                    continue;
                }

                if (!seenArtistsInTrack.Add(artist.Id))
                {
                    continue;
                }

                if (!buckets.TryGetValue(artist.Id, out var bucket))
                {
                    bucket = new Bucket(artist.Id, artist.Name.Trim(), entry.PlayedAt);
                    buckets[artist.Id] = bucket;
                }

                bucket.TrackCount++;

                if (entry.PlayedAt >= bucket.LastPlayedAt)
                {
                    bucket.LastPlayedAt = entry.PlayedAt;
                    bucket.Name = artist.Name.Trim();

                    if (artist.Avatar is not null)
                    {
                        bucket.ArtistAvatar = artist.Avatar;
                    }

                    if (entry.CoverImage is not null)
                    {
                        bucket.FallbackCover = entry.CoverImage;
                    }
                }
                else
                {
                    bucket.ArtistAvatar ??= artist.Avatar;
                    bucket.FallbackCover ??= entry.CoverImage;
                }
            }
        }

        if (buckets.Count == 0)
        {
            return [];
        }

        return buckets.Values
            .OrderByDescending(b => b.TrackCount)
            .ThenByDescending(b => b.LastPlayedAt)
            .ThenBy(b => b.Id)
            .Take(maxCount)
            .Select(b =>
            {
                Uri? resolvedAvatar = null;
                if (knownAvatars is not null && knownAvatars.TryGetValue(b.Id, out var known) && known is not null)
                {
                    resolvedAvatar = known;
                }
                else
                {
                    resolvedAvatar = b.ArtistAvatar ?? b.FallbackCover;
                }

                return new FrequentArtist(b.Id, b.Name, resolvedAvatar, b.TrackCount, b.LastPlayedAt);
            })
            .ToArray();
    }

    private sealed class WeeklyBucket(long id, string name)
    {
        public long Id { get; } = id;
        public string Name { get; } = name;
        public long PlayScore { get; set; }
        public int TrackCount { get; set; }
        public Uri? ArtistAvatar { get; set; }
        public Uri? FallbackCover { get; set; }
    }

    private sealed class Bucket(long id, string name, DateTimeOffset lastPlayedAt)
    {
        public long Id { get; } = id;
        public string Name { get; set; } = name;
        public int TrackCount { get; set; }
        public DateTimeOffset LastPlayedAt { get; set; } = lastPlayedAt;
        public Uri? ArtistAvatar { get; set; }
        public Uri? FallbackCover { get; set; }
    }
}
