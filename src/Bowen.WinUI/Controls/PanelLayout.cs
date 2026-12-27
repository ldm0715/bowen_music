namespace Bowen.WinUI.Controls;

/// <summary>按窗口可用空间安排弹层，尺寸使用 DIP。</summary>
internal static class PanelLayout
{
    public const double SidebarMaxWidth = 1056;
    public const double SidebarMaxHeight = 700;
    public const double EffectsMaxWidth = 404;
    public const double EffectsInset = 22;

    internal readonly record struct SidebarBounds(double Width, double Height, double PinnedWidth,
        double Gap, int FeatureColumns, int ArtistColumns, double PinnedHeight, double AvatarSize);

    public static SidebarBounds Sidebar(double viewportWidth, double viewportHeight, bool signedIn)
    {
        // 宽屏优先给候选区增加列数，固定项始终保留足够的拖动和移除空间。
        var width = Math.Floor(Math.Min(Math.Max(0, viewportWidth - 100),
            Math.Clamp(744 * Math.Sqrt(viewportWidth / 1280), 560, SidebarMaxWidth)));
        var pinnedWidth = width >= 592 ? Math.Round(Math.Clamp(width * 0.28, 184, 260)) : 0;
        var gap = pinnedWidth == 0 ? 0 : Math.Round(Math.Clamp(width / 40, 14, 24));
        var candidates = width - pinnedWidth - gap;
        var featureColumns = candidates >= 600 ? 3 : candidates >= 340 ? 2 : 1;
        var artistColumns = candidates >= 486 ? 3 : candidates >= 300 ? 2 : 1;
        var heightLimit = signedIn ? SidebarMaxHeight : 504;
        var height = Math.Floor(Math.Min(Math.Max(0, viewportHeight - 128),
            Math.Clamp(viewportHeight * 0.78 - 64, 260, heightLimit)));
        var pinnedHeight = Math.Floor(Math.Clamp((height - 166) / 6, 34, 52));
        var avatarSize = Math.Round(Math.Clamp(Math.Min(width / 22, height / 14), 28, 44));
        return new(width, height, pinnedWidth, gap, featureColumns, artistColumns, pinnedHeight, avatarSize);
    }

    public static (double Width, double Height) Effects(double viewportWidth, double viewportHeight)
    {
        // 以 1280 × 720 为基准，宽度缓慢增长，矮窗口由可用高度约束宽度。
        var reference = 0.65 * viewportWidth / 1280 + 0.35 * viewportHeight / 720;
        var availableHeight = Math.Max(0, viewportHeight * 0.68);
        var width = Math.Min(Math.Clamp(340 * Math.Cbrt(reference), 300, EffectsMaxWidth),
            Math.Max(284, availableHeight * 0.82));
        width = Math.Floor(Math.Min(width, viewportWidth - 32));
        var height = Math.Min(availableHeight, width + 118);
        return (Math.Max(0, width - EffectsInset), Math.Max(0, Math.Floor(height) - EffectsInset));
    }

    public static double PresetHeight(double availableHeight) =>
        Math.Clamp(Math.Floor(availableHeight / 4), 70, 88);
}
