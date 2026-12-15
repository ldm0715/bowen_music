using Bowen.Core.Playback;
using Bowen.Core.Tests.Support;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>
/// 歌词时钟：把 5Hz 的位置上报插值成每帧连续的位置。
/// </summary>
/// <remarks>
/// 用可以手动推进时间的 <see cref="ManualTimeProvider"/>，所以这些断言全是确定性的、
/// 不依赖真实时钟。断言的着力点是<b>跳变与回退</b>——渲染层最怕的就是高亮乱跳。
/// </remarks>
public sealed class LyricsPlaybackClockTests
{
    private static readonly TimeSpan Report = TimeSpan.FromMilliseconds(200);

    // ── 初始与暂停 ──────────────────────────────────────────────────────────

    [Fact]
    public void Initially_ReportsZero()
    {
        var (_, clock) = Create();

        Assert.Equal(TimeSpan.Zero, clock.Position);
        Assert.Equal(0, clock.JumpCount);
    }

    /// <summary>没在播的时候时间流逝不该动位置。</summary>
    [Fact]
    public void WhilePaused_TimeDoesNotMoveThePosition()
    {
        var (time, clock) = Create();

        time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.Zero, clock.Position);
    }

    [Fact]
    public void Playing_MakesThePositionAdvanceWithTime()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(TimeSpan.FromSeconds(1), clock.Position);
    }

    /// <summary>
    /// 暂停时用**当前输出位置**当锚点，不是引擎上报的位置 —— 后者可能滞后一个上报周期，
    /// 直接拿它当锚点会在暂停的瞬间看到回跳。
    /// </summary>
    [Fact]
    public void Pausing_FreezesAtTheCurrentOutputPosition()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromMilliseconds(1000));
        clock.Sync(TimeSpan.FromMilliseconds(1000));   // 引擎刚报过一次

        clock.SetPlaying(false);
        time.Advance(TimeSpan.FromSeconds(3));

        Assert.Equal(TimeSpan.FromMilliseconds(1000), clock.Position);
    }

    [Fact]
    public void Resuming_ContinuesFromWhereItFroze()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromMilliseconds(1000));
        clock.Sync(TimeSpan.FromMilliseconds(1000));
        clock.SetPlaying(false);

        time.Advance(TimeSpan.FromSeconds(3));
        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromMilliseconds(500));

        Assert.Equal(TimeSpan.FromMilliseconds(1500), clock.Position);
    }

    /// <summary>
    /// 暂停/恢复<b>不算</b>跳变：渲染层靠 <see cref="LyricsPlaybackClock.JumpCount"/>
    /// 决定要不要把滚动切成瞬移，暂停时瞬移一下是刺眼的。
    /// </summary>
    [Fact]
    public void PausingAndResuming_AreNotJumps()
    {
        var (_, clock) = Create();

        clock.SetPlaying(true);
        clock.SetPlaying(false);
        clock.SetPlaying(true);

        Assert.Equal(0, clock.JumpCount);
    }

    // ── 普通推进：平滑消化 ──────────────────────────────────────────────────

    /// <summary>小偏差保留当前已显示的位置，校正从这一位置连续接续。</summary>
    [Fact]
    public void SmallDeviation_DoesNotJumpTheDisplayedPosition()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromMilliseconds(500));
        clock.Sync(TimeSpan.FromMilliseconds(600));   // 引擎说 600，时钟预测 500

        Assert.Equal(TimeSpan.FromMilliseconds(500), clock.Position);
        Assert.Equal(0, clock.JumpCount);
    }

    /// <summary>校正逐渐加入时间推进，在限定速度内追上音频；完成后继续等速推进。</summary>
    [Fact]
    public void TheCorrection_ConvergesWithoutDroppingTheAudioOffset()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromMilliseconds(500));
        clock.Sync(TimeSpan.FromMilliseconds(600));

        time.Advance(LyricsPlaybackClock.SmoothWindow);

        Assert.Equal(TimeSpan.FromMilliseconds(750), clock.Position);
        time.Advance(LyricsPlaybackClock.SmoothWindow);
        Assert.Equal(TimeSpan.FromMilliseconds(1000), clock.Position);
        time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(TimeSpan.FromMilliseconds(1100), clock.Position);
    }

    /// <summary>
    /// <b>不会累积漂移。</b> 引擎按 200ms 节拍上报、每次都比预测晚 30ms，
    /// 十次之后位置仍然是「真实流逝 − 30ms」，没有越走越偏。
    /// </summary>
    [Fact]
    public void RepeatedReports_DoNotAccumulateDrift()
    {
        var (time, clock) = Create();
        clock.SetPlaying(true);

        for (var i = 1; i <= 10; i++)
        {
            time.Advance(Report);
            clock.Sync(TimeSpan.FromMilliseconds((200 * i) - 30));
        }

        Assert.Equal(TimeSpan.FromMilliseconds(1970), clock.Position);
        Assert.Equal(0, clock.JumpCount);
    }

    // ── 跳变：硬对齐 ────────────────────────────────────────────────────────

    /// <summary>拖动进度条造成的偏差远超阈值，直接换锚点。</summary>
    [Fact]
    public void LargeDeviation_IsAHardJump()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromMilliseconds(500));
        clock.Sync(TimeSpan.FromSeconds(60));

        Assert.Equal(TimeSpan.FromSeconds(60), clock.Position);
        Assert.Equal(1, clock.JumpCount);
    }

    /// <summary>阈值边界：恰好等于阈值不算跳变，超过才算（严格大于）。</summary>
    [Theory]
    [InlineData(400, 0)]
    [InlineData(401, 1)]
    public void TheJumpThreshold_IsStrictlyGreaterThan(int deviationMs, long expectedJumps)
    {
        var (_, clock) = Create();

        clock.SetPlaying(true);
        clock.Sync(TimeSpan.FromMilliseconds(deviationMs));

        Assert.Equal(expectedJumps, clock.JumpCount);
    }

    /// <summary>明确知道位置变了（拖动结束、切歌）时强制对齐，不走平滑消化。</summary>
    [Fact]
    public void ForcedSync_AlignsEvenForASmallDeviation()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromMilliseconds(100));
        clock.Sync(TimeSpan.FromMilliseconds(120), force: true);

        Assert.Equal(TimeSpan.FromMilliseconds(120), clock.Position);
        Assert.Equal(1, clock.JumpCount);
    }

    /// <summary>硬跳之后修正量必须归零，否则旧偏差会在新位置上继续拽一段。</summary>
    [Fact]
    public void AfterAHardJump_NoStaleCorrectionRemains()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromMilliseconds(100));
        clock.Sync(TimeSpan.FromMilliseconds(150));
        clock.Sync(TimeSpan.FromSeconds(30), force: true);   // 紧接着一次硬跳

        time.Advance(TimeSpan.FromMilliseconds(100));

        Assert.Equal(TimeSpan.FromMilliseconds(30100), clock.Position);
    }

    // ── 切歌与时长 ──────────────────────────────────────────────────────────

    [Fact]
    public void Reset_GoesBackToZeroAndCountsAsAJump()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromSeconds(30));
        clock.Sync(TimeSpan.FromSeconds(30));

        clock.Reset();

        Assert.Equal(TimeSpan.Zero, clock.Position);
        Assert.True(clock.JumpCount >= 1);
    }

    [Fact]
    public void Reset_AlsoPauses()
    {
        var (time, clock) = Create();

        clock.Reset();
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(TimeSpan.Zero, clock.Position);
    }

    [Fact]
    public void SetDuration_ClampsThePosition()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        clock.SetDuration(TimeSpan.FromSeconds(3));
        clock.Sync(TimeSpan.FromSeconds(30), force: true);
        time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.FromSeconds(3), clock.Position);
    }

    /// <summary>非正的时长表示「不限制」，不是「钳到零」。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositiveDurationMeansNoClamp(int seconds)
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        clock.SetDuration(TimeSpan.FromSeconds(seconds));
        time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(TimeSpan.FromSeconds(10), clock.Position);
    }

    /// <summary>位置永远不会是负的，哪怕修正量把它拽下去。</summary>
    [Fact]
    public void Position_NeverGoesNegative()
    {
        var (time, clock) = Create();

        clock.SetPlaying(true);
        time.Advance(TimeSpan.FromMilliseconds(10));
        clock.Sync(TimeSpan.Zero);   // 引擎说还在 0，时钟已经跑了 10ms

        Assert.True(clock.Position >= TimeSpan.Zero);
    }

    /// <summary>设置全局时间偏移：正值提前，负值延后，且变化时递增 JumpCount。</summary>
    [Fact]
    public void SetOffset_ShiftsPositionAndIncrementsJumpCount()
    {
        var (time, clock) = Create();
        clock.SetDuration(TimeSpan.FromSeconds(10));
        clock.Sync(TimeSpan.FromSeconds(5), force: true);
        var jumps = clock.JumpCount;

        clock.SetOffset(TimeSpan.FromMilliseconds(250));
        Assert.Equal(TimeSpan.FromMilliseconds(5250), clock.Position);
        Assert.Equal(jumps + 1, clock.JumpCount);

        clock.SetOffset(TimeSpan.FromMilliseconds(-300));
        Assert.Equal(TimeSpan.FromMilliseconds(4700), clock.Position);
        Assert.Equal(jumps + 2, clock.JumpCount);

        // 相同值不重复触发跳变
        clock.SetOffset(TimeSpan.FromMilliseconds(-300));
        Assert.Equal(jumps + 2, clock.JumpCount);
    }

    /// <summary>偏移叠加后仍受 [0, duration] 边界夹取。</summary>
    [Fact]
    public void SetOffset_IsClampedToZeroAndDuration()
    {
        var (_, clock) = Create();
        clock.SetDuration(TimeSpan.FromSeconds(5));

        clock.Sync(TimeSpan.FromMilliseconds(100), force: true);
        clock.SetOffset(TimeSpan.FromMilliseconds(-500));
        Assert.Equal(TimeSpan.Zero, clock.Position);

        clock.Sync(TimeSpan.FromMilliseconds(4800), force: true);
        clock.SetOffset(TimeSpan.FromMilliseconds(500));
        Assert.Equal(TimeSpan.FromSeconds(5), clock.Position);
    }

    private static (ManualTimeProvider Time, LyricsPlaybackClock Clock) Create()
    {
        var time = new ManualTimeProvider();

        return (time, new LyricsPlaybackClock(time));
    }
}
