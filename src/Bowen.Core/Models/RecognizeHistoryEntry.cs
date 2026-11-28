namespace Bowen.Core.Models;

/// <summary>
/// 「听歌识曲」本地识别历史中的单条快照。
/// 与 <see cref="PlayHistoryEntry"/> 独立存放，互不耦合。
/// </summary>
public sealed record RecognizeHistoryEntry
{
    public required long MusicId { get; init; }

    public required DateTimeOffset RecognizedAt { get; init; }

    public required string Title { get; init; }

    public string ArtistText { get; init; } = "";

    public string? AlbumName { get; init; }

    public long AlbumId { get; init; }

    public Uri? CoverImage { get; init; }

    public int DurationSeconds { get; init; }

    public AudioQuality[] AvailableQualities { get; init; } = [];

    public AudioVariant[] AudioVariants { get; init; } = [];

    public bool RequiresVip { get; init; }

    public bool RequiresPurchase { get; init; }

    public bool HasMv { get; init; }

    public static RecognizeHistoryEntry From(Track track, DateTimeOffset recognizedAt)
    {
        ArgumentNullException.ThrowIfNull(track);

        return new RecognizeHistoryEntry
        {
            MusicId = track.Id,
            RecognizedAt = recognizedAt,
            Title = track.Title,
            ArtistText = track.ArtistText,
            AlbumName = track.AlbumName,
            AlbumId = track.AlbumId,
            CoverImage = track.CoverImage,
            DurationSeconds = (int)track.Duration.TotalSeconds,
            AvailableQualities = track.AvailableQualities.Where(q => Enum.IsDefined(q)).Distinct().OrderDescending().ToArray(),
            AudioVariants = track.AudioVariants.Where(AudioQualityTable.IsSupportedVariant).ToArray(),
            RequiresVip = track.RequiresVip,
            RequiresPurchase = track.RequiresPurchase,
            HasMv = track.HasMv,
        };
    }

    public Track ToTrack() => new()
    {
        Id = MusicId,
        Title = Title,
        ArtistText = ArtistText,
        AlbumName = AlbumName,
        AlbumId = AlbumId,
        CoverImage = CoverImage,
        Duration = TimeSpan.FromSeconds(DurationSeconds),
        AvailableQualities = AvailableQualities.Where(q => Enum.IsDefined(q)).Distinct().OrderDescending().ToArray(),
        AudioVariants = AudioVariants.Where(AudioQualityTable.IsSupportedVariant).ToArray(),
        RequiresVip = RequiresVip,
        RequiresPurchase = RequiresPurchase,
        HasMv = HasMv,
    };
}
