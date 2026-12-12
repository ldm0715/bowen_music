using Bowen.Core.Services;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>
/// 波点歌单链接提取与三级校验（链接正确性 / 是否波点 / 是否歌单）测试。
/// </summary>
public sealed class BodianPlaylistLinkParserTests
{
    [Fact]
    public void Parse_StandardWebShareLink_ExtractsPlaylistIdAndSource()
    {
        var url = "https://h5app.kuwo.cn/m/bodian/collection.html?uid=50303440&playlistId=2867496601&source=4";

        var result = BodianPlaylistLinkParser.Parse(url);

        Assert.True(result.IsSuccess);
        Assert.Equal(BodianPlaylistLinkError.None, result.Error);
        Assert.NotNull(result.Link);
        Assert.Equal(2867496601, result.Link.PlaylistId);
        Assert.Equal(4, result.Link.Source);
        Assert.True(result.Link.HasExplicitSource);
        Assert.Null(result.Link.OwnerId);
        Assert.Equal(url, result.Link.NormalizedUrl);
    }

    [Fact]
    public void Parse_WebShareLinkWithOwnerIdAndSurroundingText_ExtractsCleanUrl()
    {
        var text = "分享歌单：华语精选 https://h5app.kuwo.cn/m/bodian/collection.html?uid=123&playlistId=99980832&source=5&ownerId=50303440（来自波点音乐）";

        var result = BodianPlaylistLinkParser.Parse(text);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Link);
        Assert.Equal(99980832, result.Link.PlaylistId);
        Assert.Equal(5, result.Link.Source);
        Assert.Equal(50303440, result.Link.OwnerId);
        Assert.Equal(
            "https://h5app.kuwo.cn/m/bodian/collection.html?uid=123&playlistId=99980832&source=5&ownerId=50303440",
            result.Link.NormalizedUrl);
    }

    [Theory]
    [InlineData("https://h5app.kuwo.cn/m/bodian/collection.html?uid=1&playlistId=1001")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/collection.html?uid=1&playlistId=1001&source=")]
    [InlineData("http://H5APP.KUWO.CN/m/bodian/collection.html?PLAYLISTID=1001")]
    public void Parse_WebShareLinkWithoutExplicitSource_FallsBackToDefaultSource4(string input)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Link);
        Assert.Equal(1001, result.Link.PlaylistId);
        Assert.Equal(BodianPlaylistLinkParser.DefaultPlaylistSource, result.Link.Source);
        Assert.False(result.Link.HasExplicitSource);
    }

    [Theory]
    [InlineData("bodian.kuwo.cn://play?songlist=2867496601&source=13", 2867496601, 13)]
    [InlineData("bodianmusic://play?songlist=998877", 998877, 4)]
    [InlineData("https://bodian-oia.kuwo.cn/bodian/download.html?pageName=songlist&sId=556677&source=4", 556677, 4)]
    public void Parse_BodianSchemeAndDownloadPlaylistLinks_Succeed(string input, long expectedId, int expectedSource)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Link);
        Assert.Equal(expectedId, result.Link.PlaylistId);
        Assert.Equal(expectedSource, result.Link.Source);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\r\n  ")]
    public void Parse_EmptyOrWhitespace_ReturnsEmptyInput(string? input)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.False(result.IsSuccess);
        Assert.Equal(BodianPlaylistLinkError.EmptyInput, result.Error);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("随便一段普通文字，没有链接")]
    [InlineData("123456789")]
    [InlineData("ftp://h5app.kuwo.cn/m/bodian/collection.html?playlistId=123")]
    [InlineData("https://localhost/m/bodian/collection.html?playlistId=123")]
    [InlineData("https://")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/collection.html?playlistId=123&source=abc")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/collection.html?playlistId=123&source=0")]
    public void Parse_MalformedOrUnsupportedUrl_ReturnsInvalidLink(string input)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.False(result.IsSuccess);
        Assert.Equal(BodianPlaylistLinkError.InvalidLink, result.Error);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("https://music.163.com/#/playlist?id=123456")]
    [InlineData("https://www.kugou.com/yy/special/single/123456.html")]
    [InlineData("https://example.com/m/bodian/collection.html?playlistId=123")]
    public void Parse_UnsupportedPlatformLinks_ReturnsNotBodianLink(string input)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.False(result.IsSuccess);
        Assert.Equal(BodianPlaylistLinkError.NotBodianLink, result.Error);
        Assert.Contains("暂不支持", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://m.kuwo.cn/newh5app/playlist_detail/3693226479?t=plantform&from=ar", 3693226479)]
    [InlineData("https://www.kuwo.cn/playlist_detail/3693226479", 3693226479)]
    [InlineData("分享酷我歌单 https://m.kuwo.cn/newh5app/playlist_detail/12345678（来自酷我音乐）", 12345678)]
    public void Parse_KuwoPlaylistLinks_SucceedAsKuwoDirectImport(string input, long expectedId)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Link);
        Assert.Equal(PlaylistImportPlatform.Kuwo, result.Link.Platform);
        Assert.Equal(expectedId, result.Link.PlaylistId);
        Assert.Equal(4, result.Link.Source);
        Assert.False(result.Link.UsesServerImport);
    }

    [Theory]
    [InlineData("https://m.kuwo.cn/newh5app/play_detail/228908", "歌曲")]
    [InlineData("https://www.kuwo.cn/album_detail/1293", "专辑")]
    [InlineData("https://www.kuwo.cn/singer_detail/336", "歌手")]
    public void Parse_KuwoNonPlaylistLinks_ReturnsNotPlaylistLink(string input, string expectedKind)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.False(result.IsSuccess);
        Assert.Equal(BodianPlaylistLinkError.NotPlaylistLink, result.Error);
        Assert.Equal(expectedKind, result.DetectedLinkKind);
    }

    [Theory]
    [InlineData("https://i2.y.qq.com/n3/other/pages/details/playlist.html?platform=11&id=7526057833&appshare=android_qq", 7526057833)]
    [InlineData("https://i.y.qq.com/n2/m/share/details/taoge.html?id=7526057833", 7526057833)]
    [InlineData("https://y.qq.com/n/ryqq/playlist/7526057833", 7526057833)]
    [InlineData("https://y.qq.com/n/yqq/playlist/7526057833.html", 7526057833)]
    [InlineData("https://c6.y.qq.com/base/fcgi-bin/u?__=abc123XYZ", 0)]
    public void Parse_QqMusicPlaylistLinks_SucceedAsServerImport(string input, long expectedId)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Link);
        Assert.Equal(PlaylistImportPlatform.QqMusic, result.Link.Platform);
        Assert.Equal(expectedId, result.Link.PlaylistId);
        Assert.True(result.Link.UsesServerImport);
    }

    [Theory]
    [InlineData("https://y.qq.com/n/ryqq/songDetail/0039MnYb0qxYhV", "歌曲")]
    [InlineData("https://y.qq.com/n/ryqq/albumDetail/000MkMni19ClKG", "专辑")]
    [InlineData("https://y.qq.com/n/ryqq/singer/0025NhlN2yWrP4", "歌手")]
    [InlineData("https://i.y.qq.com/v8/playsong.html?songmid=123", null)]
    public void Parse_QqMusicNonPlaylistLinks_ReturnsNotPlaylistLink(string input, string? expectedKind)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.False(result.IsSuccess);
        Assert.Equal(BodianPlaylistLinkError.NotPlaylistLink, result.Error);
        Assert.Equal(expectedKind, result.DetectedLinkKind);
    }

    [Theory]
    [InlineData("https://h5app.kuwo.cn/m/bodian/playMusic.html?uid=1&musicId=228908&opusId=", "歌曲")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/album.html?uid=1&albumid=1293", "专辑")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/singer.html?uid=1&singerId=336", "歌手")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/rank.html?type=1&uid=1&title=热歌榜", "榜单")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/play.html?uid=1&mvId=99", "MV")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/topic.html?uid=1&id=12", "话题")]
    [InlineData("https://bodian-oia.kuwo.cn/bodian/download.html?pageName=playMv&sId=123", "MV")]
    [InlineData("bodian.kuwo.cn://play?album=1293", "专辑")]
    [InlineData("bodianmusic://play?singer=336", "歌手")]
    public void Parse_BodianNonPlaylistLinks_ReturnsNotPlaylistLinkWithKind(string input, string expectedKind)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.False(result.IsSuccess);
        Assert.Equal(BodianPlaylistLinkError.NotPlaylistLink, result.Error);
        Assert.Equal(expectedKind, result.DetectedLinkKind);
        Assert.Contains(expectedKind, result.ErrorMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://h5app.kuwo.cn/m/bodian/collection.html?uid=50303440&source=4")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/collection.html?uid=50303440&playlistId=&source=4")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/collection.html?uid=50303440&playlistId=0&source=4")]
    [InlineData("https://h5app.kuwo.cn/m/bodian/collection.html?uid=50303440&playlistId=abc&source=4")]
    public void Parse_CollectionPageWithoutValidPlaylistId_ReturnsMissingPlaylistId(string input)
    {
        var result = BodianPlaylistLinkParser.Parse(input);

        Assert.False(result.IsSuccess);
        Assert.Equal(BodianPlaylistLinkError.MissingPlaylistId, result.Error);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }
}
