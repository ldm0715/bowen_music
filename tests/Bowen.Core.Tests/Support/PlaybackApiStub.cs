using Bowen.Core.Api;
using Bowen.Core.Api.Paging;
using Bowen.Core.Models;
using Bowen.Core.Models.Account;
using Bowen.Core.Models.AudioMemory;
using Bowen.Core.Models.Home;
using Bowen.Core.Models.Lyrics;

namespace Bowen.Core.Tests.Support;

internal sealed class PlaybackApiStub : IBodianApi
    {
        public Task<string> GetLyricAsync(long musicId, int lrcx = 1, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<LyricDocument> GetLyricsAsync(Track track, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<MvInfo?> GetMvInfoAsync(long musicId, MvQuality quality = MvQuality.High,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<SongCommentPage> GetSongCommentRepliesAsync(long musicId, long parentId, int page = 1,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<long?> PublishSongCommentAsync(long musicId, string content, long parentId = 0, long replyId = 0,
            bool anonymous = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetSongCommentLikeAsync(long musicId, long commentId, bool liked, long parentId = 0,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SongCommentPage> GetSongCommentsAsync(long musicId, SongCommentSort sort, int page = 1,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SearchResultSection>> SearchComprehensiveAsync(string keyword, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<Album>> SearchAlbumsAsync(string keyword, PagedCursor cursor, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<Playlist>> SearchPlaylistsAsync(string keyword, PagedCursor cursor, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<Artist>> SearchArtistsAsync(string keyword, PagedCursor cursor, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetSearchSuggestionsAsync(string keyword, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SearchHotWord>> GetSearchHotWordsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<Track>> GetArtistTracksAsync(long artistId, PagedCursor cursor, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<Album>> GetArtistAlbumsAsync(long artistId, PagedCursor cursor, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Artist?> GetArtistInfoAsync(long artistId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Artist>> GetSimilarArtistsAsync(long artistId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ArtistCategoryDimension>> GetArtistCategoriesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<Artist>> GetArtistsByCategoryAsync(ArtistCategoryFilter filter, PagedCursor cursor, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PagedResult<Track>> SearchAsync(
            string keyword,
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Func<long, CancellationToken, Task<Track?>> GetTrack { get; set; } = (_, _) => throw new NotSupportedException();
        public Task<Track?> GetTrackAsync(long musicId, CancellationToken cancellationToken = default)
            => GetTrack(musicId, cancellationToken);

        public Func<Track, AudioQuality, CancellationToken, Task<PlaybackResolution>> Resolve { get; set; } =
            (_, _, _) => throw new NotSupportedException();
        public Task<PlaybackResolution> ResolvePlaybackAsync(Track track, CancellationToken cancellationToken = default)
            => Resolve(track, AudioQuality.Lossless, cancellationToken);
        public Task<PlaybackResolution> ResolvePlaybackAsync(Track track, AudioQuality quality, CancellationToken cancellationToken = default)
            => Resolve(track, quality, cancellationToken);

        public Func<CancellationToken, Task<IReadOnlyList<Playlist>>> GetCreatedPlaylists { get; set; } =
            _ => throw new NotSupportedException();
        public Task<IReadOnlyList<Playlist>> GetCreatedPlaylistsAsync(
            CancellationToken cancellationToken = default)
            => GetCreatedPlaylists(cancellationToken);

        public Func<string, bool, CancellationToken, Task<long>> CreatePlaylist { get; set; } =
            (_, _, _) => throw new NotSupportedException();
        public Task<long> CreatePlaylistAsync(string name, bool isPrivate,
            CancellationToken cancellationToken = default)
            => CreatePlaylist(name, isPrivate, cancellationToken);

        public Func<long, CancellationToken, Task> DeletePlaylist { get; set; } =
            (_, _) => throw new NotSupportedException();
        public Task DeletePlaylistAsync(long playlistId, CancellationToken cancellationToken = default)
            => DeletePlaylist(playlistId, cancellationToken);

        public Func<long, string, string, string, IReadOnlyList<int>, CancellationToken, Task> UpdatePlaylist
            { get; set; } = (_, _, _, _, _, _) => throw new NotSupportedException();
        public Task UpdatePlaylistAsync(long playlistId, string name, string description, string pic,
            IReadOnlyList<int> categoryIds, CancellationToken cancellationToken = default)
            => UpdatePlaylist(playlistId, name, description, pic, categoryIds, cancellationToken);

        public Func<long, byte[], string, string, CancellationToken, Task<string>> UploadPlaylistCover
            { get; set; } = (_, _, _, _, _) => throw new NotSupportedException();
        public Task<string> UploadPlaylistCoverAsync(long playlistId, byte[] imageBytes, string fileName,
            string contentType, CancellationToken cancellationToken = default)
            => UploadPlaylistCover(playlistId, imageBytes, fileName, contentType, cancellationToken);

        public Func<CancellationToken, Task<Playlist?>> GetLikedPlaylist { get; set; } =
            _ => throw new NotSupportedException();
        public Task<Playlist?> GetLikedPlaylistAsync(CancellationToken cancellationToken = default)
            => GetLikedPlaylist(cancellationToken);

        public Func<long, int, PagedCursor, CancellationToken, Task<PagedResult<Track>>> GetPlaylistTracks { get; set; } =
            (_, _, _, _) => throw new NotSupportedException();
        public Task<PagedResult<Track>> GetPlaylistTracksAsync(
            long playlistId,
            int source,
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => GetPlaylistTracks(playlistId, source, cursor, cancellationToken);

        public Func<long, IReadOnlyList<long>, CancellationToken, Task> AddPlaylistMusic { get; set; } =
            (_, _, _) => throw new NotSupportedException();
        public Task AddPlaylistMusicAsync(long playlistId, IReadOnlyList<long> musicIds,
            CancellationToken cancellationToken = default)
            => AddPlaylistMusic(playlistId, musicIds, cancellationToken);

        public Func<long, IReadOnlyList<long>, CancellationToken, Task> RemovePlaylistMusic { get; set; } =
            (_, _, _) => throw new NotSupportedException();
        public Task RemovePlaylistMusicAsync(long playlistId, IReadOnlyList<long> musicIds,
            CancellationToken cancellationToken = default)
            => RemovePlaylistMusic(playlistId, musicIds, cancellationToken);

        public Func<long, IReadOnlyList<long>, CancellationToken, Task> SortPlaylistMusic { get; set; } =
            (_, _, _) => throw new NotSupportedException();
        public Task SortPlaylistMusicAsync(long playlistId, IReadOnlyList<long> musicIds,
            CancellationToken cancellationToken = default)
            => SortPlaylistMusic(playlistId, musicIds, cancellationToken);

        public Func<long, CancellationToken, Task<ShareOutcome>> ReportShare { get; set; } =
            (_, _) => throw new NotSupportedException();
        public Task<ShareOutcome> ReportTrackShareAsync(long musicId, CancellationToken cancellationToken = default)
            => ReportShare(musicId, cancellationToken);

        public Task<PagedResult<Track>> GetPurchasedSinglesAsync(
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PagedResult<Album>> GetPurchasedAlbumsAsync(
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PagedResult<Album>> GetCollectedAlbumsAsync(
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PagedResult<Playlist>> GetCollectedPlaylistsAsync(
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Func<CancellationToken, Task<IReadOnlyList<Artist>>> GetFollowedArtists { get; set; } =
            _ => throw new NotSupportedException();
        public Task<IReadOnlyList<Artist>> GetFollowedArtistsAsync(CancellationToken cancellationToken = default)
            => GetFollowedArtists(cancellationToken);

        public Func<long, bool, CancellationToken, Task> SetArtistFollowed { get; set; } =
            (_, _, _) => throw new NotSupportedException();
        public Task SetArtistFollowedAsync(long artistId, bool followed, CancellationToken cancellationToken = default)
            => SetArtistFollowed(artistId, followed, cancellationToken);

        public Task<bool?> IsAlbumCollectedAsync(long albumId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Func<long, bool, CancellationToken, Task> SetAlbumCollected { get; set; } =
            (_, _, _) => throw new NotSupportedException();
        public Task SetAlbumCollectedAsync(long albumId, bool collected, CancellationToken cancellationToken = default)
            => SetAlbumCollected(albumId, collected, cancellationToken);

        public Func<long, int, CancellationToken, Task<Playlist?>> GetPlaylistInfo { get; set; } =
            (_, _, _) => throw new NotSupportedException();
        public Task<Playlist?> GetPlaylistInfoAsync(long playlistId, int source,
            CancellationToken cancellationToken = default)
            => GetPlaylistInfo(playlistId, source, cancellationToken);

        public Task SetPlaylistCollectedAsync(long playlistId, int source, bool collected,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<HomeModule>> GetHomeModulesAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<HomeFeed?> GetHomeModuleAsync(
            HomeModule module,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AiPlaylist?> GetAiPlaylistAsync(
            int index,
            string passRecName,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Album?> GetAlbumAsync(long albumId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PagedResult<Track>> GetAlbumTracksAsync(
            long albumId,
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PagedResult<Album>> GetMusicLibraryAlbumsAsync(
            string pTypeId,
            string cTypeId,
            MusicLibSort sort,
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<MusicCategoryGroup>> GetMusicLibraryAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<CategoryGroup>> GetCategoriesAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PagedResult<Playlist>> GetCategoryPlaylistsAsync(
            long categoryId,
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<BangSection>> GetBangSectionsAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PagedResult<Track>> GetBangTracksAsync(
            long bangId,
            PagedCursor cursor,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AccountMetadata?> GetAccountMetadataAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AccountPlayData?> GetAccountPlayDataAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AccountVipInfo?> GetAccountVipInfoAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<PlayRankingEntry>?> GetWeeklyPlayRankingAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<MonthReportSummary?> GetMonthReportSummaryAsync(
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<MonthReport?> GetMonthReportAsync(
            MonthPeriod month,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> CreateMonthReportPlaylistAsync(
            MonthPeriod month,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task AddSongPlayHistoryAsync(long musicId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task AddCollectionPlayHistoryAsync(int historySourceType, long sourceId, int playlistType,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<Track>> RecognizeMusicAsync(
            ReadOnlyMemory<byte> pcm8kMono16Bit,
            MusicRecognizeMode mode = MusicRecognizeMode.Standard,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Func<string, CancellationToken, Task> SubmitExternalPlaylistImport { get; set; } =
            (_, _) => throw new NotSupportedException();
        public Task SubmitExternalPlaylistImportAsync(string url, CancellationToken cancellationToken = default)
            => SubmitExternalPlaylistImport(url, cancellationToken);

        public Func<CancellationToken, Task<ExternalPlaylistImportSnapshot>> GetExternalPlaylistImports { get; set; } =
            _ => throw new NotSupportedException();
        public Task<ExternalPlaylistImportSnapshot> GetExternalPlaylistImportsAsync(CancellationToken cancellationToken = default)
            => GetExternalPlaylistImports(cancellationToken);
    }
