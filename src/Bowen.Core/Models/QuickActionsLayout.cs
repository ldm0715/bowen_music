namespace Bowen.Core.Models;

/// <summary>
/// 歌曲列表右下角快捷操作栏的排列方向。
/// </summary>
/// <remarks>
/// 只影响形态，不影响按钮顺序：两种排列下都是「回到顶部」在前、「定位当前播放歌曲」在后。
/// </remarks>
public enum QuickActionsLayout
{
    /// <summary>竖排成一列，只占一颗按钮的宽度，对列表内容的横向遮挡更少。</summary>
    Vertical,

    /// <summary>横排成一行，更矮，适合窗口下方空间紧张时。</summary>
    Horizontal,
}
