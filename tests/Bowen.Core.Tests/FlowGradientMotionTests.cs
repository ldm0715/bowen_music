using System.Numerics;
using Bowen.WinUI.Controls;
using Xunit;

namespace Bowen.Core.Tests;

public sealed class FlowGradientMotionTests
{
    private static readonly FlowGradientMotion Motion = new(
        Vector2.One, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, 1.12f, 20);

    [Fact]
    public void OffsetFollowsKeyframesAndWrapsAfterLongDelays()
    {
        Assert.Equal(Motion.Offset0, Motion.Sample(0).Offset);
        Assert.Equal(Motion.Offset1, Motion.Sample(7).Offset);
        Assert.Equal(Motion.Offset2, Motion.Sample(14).Offset);
        Assert.Equal(Motion.Offset0, Motion.Sample(20).Offset);
        Assert.Equal(Motion.Sample(3.5).Offset, Motion.Sample(3603.5).Offset);
    }

    [Fact]
    public void ScaleKeepsItsOwnPeriod()
    {
        Assert.Equal(Vector3.One, Motion.Sample(0).Scale);
        Assert.Equal(new Vector3(Motion.MaxScale, Motion.MaxScale, 1), Motion.Sample(8.5).Scale);
        Assert.Equal(Vector3.One, Motion.Sample(17).Scale);
        Assert.NotEqual(Motion.Offset0, Motion.Sample(17).Offset);
    }

    [Fact]
    public void MovementIsContinuousAcrossKeyframes()
    {
        foreach (var boundary in new[] { 7.0, 8.5, 14, 17, 20 })
        {
            var before = Motion.Sample(boundary - 0.1);
            var after = Motion.Sample(boundary + 0.1);
            Assert.True(Vector3.Distance(before.Offset, after.Offset) < 0.07f);
            Assert.True(Vector3.Distance(before.Scale, after.Scale) < 0.01f);
        }
    }
}
