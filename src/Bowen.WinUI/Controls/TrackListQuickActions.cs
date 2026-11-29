namespace Bowen.WinUI.Controls;

/// <summary>
/// 歌曲列表右下角快捷操作栏的状态判定与定位偏移算式。
/// </summary>
/// <remarks>
/// 不引用 WinUI 类型，便于在离线测试中覆盖边界条件。
/// </remarks>
internal static class TrackListQuickActions
{
    /// <summary>判定「已在顶部」的垂直偏移容差（DIP）。</summary>
    public const double TopOffsetTolerance = 1.0;

    /// <summary>计算操作栏可见性与两个按钮的可用态。</summary>
    public static TrackListQuickActionState Evaluate(
        bool showQuickActions,
        int rowCount,
        int currentRowIndex,
        double verticalOffset)
    {
        if (!showQuickActions || rowCount <= 0)
        {
            return new TrackListQuickActionState(false, false, false);
        }

        var canScrollTop = double.IsFinite(verticalOffset) && verticalOffset > TopOffsetTolerance;
        var canLocateCurrent = currentRowIndex >= 0 && currentRowIndex < rowCount;

        return new TrackListQuickActionState(true, canScrollTop, canLocateCurrent);
    }

    /// <summary>
    /// 计算把目标行摆到视口竖直正中所需的滚动偏移，并钳在合法可滚范围内。
    /// </summary>
    /// <param name="targetIndex">目标行下标。</param>
    /// <param name="rowCount">已加载行总数。</param>
    /// <param name="anchorIndex">任一已实现锚点行的下标。</param>
    /// <param name="anchorTop">锚点行顶边在列表内容坐标系中的 Y 值。</param>
    /// <param name="pitch">单行占高（含行间距）。</param>
    /// <param name="viewportHeight">列表可视区高度。</param>
    /// <param name="scrollableHeight">列表最大垂直可滚距离。</param>
    /// <returns>目标垂直偏移；输入无效时返回 <c>null</c>。</returns>
    public static double? ComputeCenterOffset(
        int targetIndex,
        int rowCount,
        int anchorIndex,
        double anchorTop,
        double pitch,
        double viewportHeight,
        double scrollableHeight)
    {
        if (rowCount <= 0
            || targetIndex < 0
            || targetIndex >= rowCount
            || anchorIndex < 0
            || anchorIndex >= rowCount
            || !double.IsFinite(anchorTop)
            || !double.IsFinite(pitch)
            || pitch <= 0
            || !double.IsFinite(viewportHeight)
            || viewportHeight <= 0
            || !double.IsFinite(scrollableHeight))
        {
            return null;
        }

        var rowTop = anchorTop + ((targetIndex - anchorIndex) * pitch);
        var centered = rowTop - ((viewportHeight - pitch) / 2);
        var maxOffset = Math.Max(0, scrollableHeight);

        return Math.Clamp(centered, 0, maxOffset);
    }
}

/// <summary>右下角快捷操作栏的 UI 状态快照。</summary>
internal readonly record struct TrackListQuickActionState(
    bool IsBarVisible,
    bool CanScrollTop,
    bool CanLocateCurrent);
