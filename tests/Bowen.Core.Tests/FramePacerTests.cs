using Bowen.WinUI.Services;
using Xunit;

namespace Bowen.Core.Tests;

public sealed class FramePacerTests
{
    [Theory]
    [InlineData(7, 8)]
    [InlineData(8, 8)]
    [InlineData(9, 9)]
    [InlineData(41, 41)]
    public void Motion_ResumesImmediatelyAfterMissingDeadline(double now, double expected)
    {
        var deadline = FramePacer.NextDeadline(0, now, 8, restartIfLate: true);
        Assert.Equal(expected, deadline);
        Assert.Equal(expected + 8, FramePacer.NextDeadline(deadline, expected + 1, 8, restartIfLate: true));
    }

    [Theory]
    [InlineData(7, 8)]
    [InlineData(8, 16)]
    [InlineData(9, 16)]
    [InlineData(41, 48)]
    public void DefaultPacing_KeepsOriginalTimeSlots(double now, double expected)
        => Assert.Equal(expected, FramePacer.NextDeadline(0, now, 8, restartIfLate: false));
}
