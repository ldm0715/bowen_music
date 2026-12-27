using Bowen.Core.Lyrics;
using Bowen.Core.Models.Lyrics;
using Xunit;

namespace Bowen.Core.Tests;

public sealed class LyricGapTests
{
    private static TimeSpan At(int ms) => TimeSpan.FromMilliseconds(ms);

    private static LyricLine Line(int start, int end) =>
        new(At(start), At(end - start), "line", [new LyricSyllable("line", At(start), At(end - start))]);

    [Theory]
    [InlineData(4999, false)]
    [InlineData(5000, true)]
    [InlineData(17000, true)]
    public void Intro_RequiresFiveSeconds(int firstStart, bool expected)
    {
        var document = new LyricDocument([Line(firstStart, 20000)], LyricKind.LineByLine);
        Assert.Equal(expected, LyricGap.At(document, 0, At(1000)).HasValue);
        Assert.Null(LyricGap.At(document, 0, At(firstStart)));
        Assert.Null(LyricGap.At(document, 0, At(30000)));
        Assert.Null(LyricGap.At(LyricDocument.Empty, -1, At(1000)));
    }

    [Fact]
    public void Interlude_HoldsLastWordAndSkipsTranslationAndTrailingSpace()
    {
        var line = new LyricLine(At(0), At(9000), "line ",
            [new("line", At(0), At(4000)), new(" ", At(4000), At(5000))]);
        var translation = Line(9000, 10000) with { IsTranslation = true };
        var document = new LyricDocument([line, translation, Line(9000, 10200)], LyricKind.WordByWord);
        Assert.Null(LyricGap.At(document, 0, At(4399)));
        var gap = LyricGap.At(document, 0, At(4400));
        Assert.Equal(new LyricGap(2, At(4400), At(9000)), gap);
        Assert.Equal(1, LyricGap.At(document.WithoutTranslations(), 0, At(6000))?.NextLine);
        Assert.Null(LyricGap.At(document, 0, At(9000)));
        Assert.Null(LyricGap.At(document, 2, At(14000)));
    }

    [Fact]
    public void LongSustainedWord_DoesNotTriggerAnInterlude()
    {
        var document = new LyricDocument([Line(0, 12500), Line(16000, 17000)], LyricKind.WordByWord);
        Assert.Null(LyricGap.At(document, 0, At(11000)));
        Assert.Null(LyricGap.At(document, 0, At(14000)));
    }

    [Fact]
    public void LineTiming_UsesBlankMarkerOrConservativeFallback()
    {
        var marked = BodianLyricParser.Parse("[00:00.000]one\n[00:02.000]\n[00:08.000]two").WithoutBlankLines();
        Assert.Equal(At(2400), LyricGap.At(marked, 0, At(3000))?.Start);
        var longLine = BodianLyricParser.Parse("[00:00.000]one\n[00:09.000]\n[00:16.000]two").WithoutBlankLines();
        Assert.Null(LyricGap.At(longLine, 0, At(8000)));
        Assert.Equal(At(9400), LyricGap.At(longLine, 0, At(10000))?.Start);
        var unmarked = BodianLyricParser.Parse("[00:00.000]one\n[00:12.000]two\n[00:20.000]three");
        Assert.Null(LyricGap.At(unmarked, 0, At(6000)));
        Assert.Equal(At(6400), LyricGap.At(unmarked, 0, At(7000))?.Start);
        Assert.Null(LyricGap.At(unmarked, 1, At(19000)));
    }

    [Fact]
    public void Dots_FollowPlaybackTimeAndFadeBeforeNextLine()
    {
        var gap = new LyricGap(0, At(0), At(9000));
        Assert.Equal(1, gap.DotOpacity(0, At(1000)));
        Assert.Equal(0.25, gap.DotOpacity(1, At(1000)));
        Assert.Equal(1, gap.DotOpacity(1, At(4500)));
        Assert.Equal(0.25, gap.DotOpacity(2, At(4000)));
        Assert.Equal(0.25, gap.DotOpacity(2, At(7000)));
        Assert.InRange(gap.DotOpacity(2, At(8500)), 0.49, 0.51);
        Assert.False(gap.ShowDotsAt(At(8650)));
        Assert.Equal(0, gap.DotOpacity(0, At(8700)));
        Assert.Equal(0.25, gap.DotOpacity(2, At(1000)));
    }

    [Theory]
    [InlineData(0, 5000)]
    [InlineData(0, 30000)]
    [InlineData(4400, 9000)]
    [InlineData(12400, 72400)]
    public void LastDot_LightsJustBeforeNextLine(int start, int end)
    {
        var gap = new LyricGap(1, At(start), At(end));
        Assert.Equal(0.25, gap.DotOpacity(2, At(end - 1200)));
        Assert.Equal(0.625, gap.DotOpacity(2, At(end - 1000)), 6);
        Assert.Equal(1, gap.DotOpacity(2, At(end - 850)), 6);
        Assert.Equal(1, gap.DotOpacity(2, At(end - 650)), 6);
        Assert.Equal(0, gap.DotOpacity(2, gap.ScrollStart));
    }
}
