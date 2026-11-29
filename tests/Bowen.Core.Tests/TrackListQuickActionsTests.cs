using Bowen.WinUI.Controls;
using Xunit;

namespace Bowen.Core.Tests;

public sealed class TrackListQuickActionsTests
{
    [Fact]
    public void Evaluate_HidesBar_WhenDisabled()
    {
        var state = TrackListQuickActions.Evaluate(
            showQuickActions: false,
            rowCount: 20,
            currentRowIndex: 5,
            verticalOffset: 300);

        Assert.False(state.IsBarVisible);
        Assert.False(state.CanScrollTop);
        Assert.False(state.CanLocateCurrent);
    }

    [Fact]
    public void Evaluate_HidesBar_WhenListEmpty()
    {
        var state = TrackListQuickActions.Evaluate(
            showQuickActions: true,
            rowCount: 0,
            currentRowIndex: -1,
            verticalOffset: 0);

        Assert.False(state.IsBarVisible);
        Assert.False(state.CanScrollTop);
        Assert.False(state.CanLocateCurrent);
    }

    [Fact]
    public void Evaluate_DisablesLocateAndScrollTop_AtTopWithoutCurrentTrack()
    {
        var state = TrackListQuickActions.Evaluate(
            showQuickActions: true,
            rowCount: 15,
            currentRowIndex: -1,
            verticalOffset: 0.5);

        Assert.True(state.IsBarVisible);
        Assert.False(state.CanScrollTop);
        Assert.False(state.CanLocateCurrent);
    }

    [Fact]
    public void Evaluate_EnablesLocateAtTop_WhenCurrentTrackExists()
    {
        var state = TrackListQuickActions.Evaluate(
            showQuickActions: true,
            rowCount: 15,
            currentRowIndex: 8,
            verticalOffset: 0);

        Assert.True(state.IsBarVisible);
        Assert.False(state.CanScrollTop);
        Assert.True(state.CanLocateCurrent);
    }

    [Fact]
    public void Evaluate_EnablesScrollTopOnly_WhenScrolledWithoutCurrentTrack()
    {
        var state = TrackListQuickActions.Evaluate(
            showQuickActions: true,
            rowCount: 15,
            currentRowIndex: -1,
            verticalOffset: 120);

        Assert.True(state.IsBarVisible);
        Assert.True(state.CanScrollTop);
        Assert.False(state.CanLocateCurrent);
    }

    [Fact]
    public void Evaluate_HandlesNonFiniteOffsetAndOutOfRangeIndex()
    {
        var state = TrackListQuickActions.Evaluate(
            showQuickActions: true,
            rowCount: 10,
            currentRowIndex: 10,
            verticalOffset: double.NaN);

        Assert.True(state.IsBarVisible);
        Assert.False(state.CanScrollTop);
        Assert.False(state.CanLocateCurrent);
    }

    [Fact]
    public void ComputeCenterOffset_CentersMiddleRow()
    {
        // 行高 64，第 10 行顶边在 640，视口高 640，可滚最大 2000：
        // 居中目标 = 640 - (640 - 64) / 2 = 352。
        var offset = TrackListQuickActions.ComputeCenterOffset(
            targetIndex: 10,
            rowCount: 50,
            anchorIndex: 0,
            anchorTop: 0,
            pitch: 64,
            viewportHeight: 640,
            scrollableHeight: 2000);

        Assert.Equal(352, offset);
    }

    [Fact]
    public void ComputeCenterOffset_ClampsNearTopAndBottom()
    {
        var topOffset = TrackListQuickActions.ComputeCenterOffset(
            targetIndex: 1,
            rowCount: 50,
            anchorIndex: 10,
            anchorTop: 640,
            pitch: 64,
            viewportHeight: 640,
            scrollableHeight: 2560);

        var bottomOffset = TrackListQuickActions.ComputeCenterOffset(
            targetIndex: 49,
            rowCount: 50,
            anchorIndex: 40,
            anchorTop: 2560,
            pitch: 64,
            viewportHeight: 640,
            scrollableHeight: 2560);

        Assert.Equal(0, topOffset);
        Assert.Equal(2560, bottomOffset);
    }

    [Fact]
    public void ComputeCenterOffset_ReturnsNull_WhenInputsInvalid()
    {
        Assert.Null(TrackListQuickActions.ComputeCenterOffset(0, 0, 0, 0, 64, 400, 100));
        Assert.Null(TrackListQuickActions.ComputeCenterOffset(-1, 10, 0, 0, 64, 400, 100));
        Assert.Null(TrackListQuickActions.ComputeCenterOffset(2, 10, 0, 0, 0, 400, 100));
        Assert.Null(TrackListQuickActions.ComputeCenterOffset(2, 10, 0, 0, 64, 0, 100));
        Assert.Null(TrackListQuickActions.ComputeCenterOffset(2, 10, 0, double.NaN, 64, 400, 100));
    }
}
