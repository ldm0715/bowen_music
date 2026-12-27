namespace Bowen.Core.Models.Lyrics;

/// <summary>歌词页的前奏或句间停顿。只用于显示，不占用歌词行号。</summary>
public readonly record struct LyricGap(int NextLine, TimeSpan Start, TimeSpan End)
{
    private static readonly TimeSpan MinimumGap = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LineHold = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan UntimedLineDuration = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan ScrollLead = TimeSpan.FromMilliseconds(350);

    public static LyricGap? At(LyricDocument document, int sourceIndex, TimeSpan position)
    {
        var lines = document.Lines;
        if (sourceIndex < 0 || sourceIndex >= lines.Count || position < TimeSpan.Zero) return null;
        var source = lines[sourceIndex];
        if (source.IsTranslation) return null;
        if (position < source.Start)
            return source.Start >= MinimumGap ? new(sourceIndex, TimeSpan.Zero, source.Start) : null;

        var next = sourceIndex + 1;
        while (next < lines.Count && lines[next].IsTranslation) next++;
        if (next == lines.Count) return null;

        var end = lines[next].Start;
        if (position >= end || end - source.Start < MinimumGap) return null;
        var sungUntil = SingingEnd(document.Kind, source, end);
        if (end - sungUntil < MinimumGap || position < sungUntil + LineHold) return null;
        return new(next, sungUntil + LineHold, end);
    }

    private static TimeSpan SingingEnd(LyricKind kind, LyricLine line, TimeSpan nextStart)
    {
        if (kind == LyricKind.WordByWord)
        {
            // 末尾的空白音节有时延伸到下一句，不能把它当成持续演唱。
            for (var i = line.Syllables.Count - 1; i >= 0; i--)
            {
                var syllable = line.Syllables[i];
                if (syllable.Duration > TimeSpan.Zero && !string.IsNullOrWhiteSpace(syllable.Text))
                    return syllable.End;
            }
        }

        // 逐行歌词通常只有行首。优先使用空行标记的结束时间，否则给这一句留足六秒。
        return line.End < nextStart ? line.End : line.Start + UntimedLineDuration;
    }

    public TimeSpan ScrollStart => End - ScrollLead;

    public bool ShowDotsAt(TimeSpan position) => position < ScrollStart;

    public double DotOpacity(int index, TimeSpan position)
    {
        const double fadeSeconds = 0.3;
        const double holdSeconds = 0.2;
        var elapsed = (position - Start).TotalSeconds;
        var remaining = (ScrollStart - position).TotalSeconds;
        var fadeIn = Start == TimeSpan.Zero ? 1 : Smooth((elapsed - 0.2) / fadeSeconds);
        var fadeOut = Smooth(remaining / fadeSeconds);
        // 从滚动时刻倒推最后一点的亮起时间，给全亮停留和整体淡出留出时间。
        var lastOnset = (ScrollStart - Start).TotalSeconds - 2 * fadeSeconds - holdSeconds;
        var onset = lastOnset * index / 2;
        var light = index == 0 ? 1 : Smooth((elapsed - onset) / fadeSeconds);
        return fadeIn * fadeOut * (0.25 + 0.75 * light);
    }

    private static double Smooth(double value)
    {
        var t = Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
