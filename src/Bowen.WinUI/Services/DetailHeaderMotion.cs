using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace Bowen.WinUI.Services;

/// <summary>
/// 详情页顶部信息栏在紧凑态与展开态切换时的 FLIP 过渡动画。
/// 利用 Composition 的 Scale + Translation 让封面尺寸变化和下方曲目区位移丝滑衔接，
/// 避免直接跳变。
/// </summary>
internal static class DetailHeaderMotion
{
    private static readonly TimeSpan ExpandDuration = TimeSpan.FromMilliseconds(260);
    private static readonly TimeSpan CollapseDuration = TimeSpan.FromMilliseconds(220);

    public readonly record struct Snapshot(double CoverWidth, double HeaderHeight);

    /// <summary>在切换状态前记录当前封面尺寸与头部（含简介）总高度。</summary>
    public static Snapshot Capture(FrameworkElement? cover, FrameworkElement header, FrameworkElement? description = null)
    {
        var coverWidth = cover?.ActualWidth ?? 0;
        var headerHeight = header.ActualHeight;
        if (description is { Visibility: Visibility.Visible })
        {
            headerHeight += description.ActualHeight + description.Margin.Top + description.Margin.Bottom;
        }

        return new Snapshot(coverWidth, headerHeight);
    }

    /// <summary>
    /// 在状态切完并完成新布局后播放过渡动画：
    /// 封面从旧尺寸缩放到新尺寸，新显示的信息块轻淡入，下方工具栏与曲目列表从旧位置平滑滑到新位置。
    /// </summary>
    public static void AnimateAfterToggle(
        FrameworkElement pageRoot,
        Snapshot before,
        bool nowCompact,
        FrameworkElement? cover,
        FrameworkElement header,
        FrameworkElement? description,
        FrameworkElement activeInfoBlock,
        params FrameworkElement[] belowElements)
    {
        if (!AppMotion.IsEnabled || !pageRoot.IsLoaded)
        {
            return;
        }

        // 先强制完成一次布局，拿到切换后的真实几何尺寸，避免首帧闪跳。
        pageRoot.UpdateLayout();

        var duration = nowCompact ? CollapseDuration : ExpandDuration;

        // 1. 封面按左上角基准从旧边长缩放到新边长（FLIP）。
        if (cover is not null && before.CoverWidth > 0 && cover.ActualWidth > 0)
        {
            var ratio = (float)(before.CoverWidth / cover.ActualWidth);
            if (Math.Abs(ratio - 1f) > 0.01f)
            {
                _ = AppMotion.PlayAsync(
                    cover,
                    Vector3.Zero,
                    Vector3.Zero,
                    1f,
                    1f,
                    new Vector3(ratio, ratio, 1f),
                    Vector3.One,
                    duration,
                    topLeftOrigin: true);
            }
        }

        // 2. 新显示的信息块轻微位移动画 + 淡入。
        if (activeInfoBlock.Visibility == Visibility.Visible)
        {
            var fromY = nowCompact ? -8f : 10f;
            _ = AppMotion.EnterAsync(activeInfoBlock, 0f, fromY, duration);
        }

        // 3. 展开态新出现的简介区域淡入。
        if (!nowCompact && description is { Visibility: Visibility.Visible })
        {
            _ = AppMotion.EnterAsync(description, 0f, -10f, duration);
        }

        // 4. 下方工具栏与曲目列表从旧 Y 位置滑到新 Y 位置，避免整块曲目瞬间跳动。
        var afterHeight = header.ActualHeight;
        if (description is { Visibility: Visibility.Visible })
        {
            afterHeight += description.ActualHeight + description.Margin.Top + description.Margin.Bottom;
        }

        var deltaY = (float)(before.HeaderHeight - afterHeight);
        if (Math.Abs(deltaY) > 1f)
        {
            foreach (var element in belowElements)
            {
                if (element.Visibility != Visibility.Visible)
                {
                    continue;
                }

                // 列表与工具栏保持不透明，只做平滑纵向位移。
                _ = AppMotion.PlayAsync(
                    element,
                    new Vector3(0f, deltaY, 0f),
                    Vector3.Zero,
                    1f,
                    1f,
                    Vector3.One,
                    Vector3.One,
                    duration);
            }
        }
    }
}
