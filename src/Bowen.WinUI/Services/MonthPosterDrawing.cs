using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI;

namespace Bowen.WinUI.Services;

/// <summary>两张月报海报共用的绘制小工具。</summary>
internal static class MonthPosterDrawing
{
    /// <summary>海报正文使用的字体。渲染前由 <see cref="MonthPosterContent.PosterFontFamily"/> 写入。</summary>
    public static string ChineseFont { get; set; } = "Microsoft YaHei UI";

    public const string DisplayFont = "Segoe UI";
    public const string MonoFont = "Consolas";

    public static CanvasTextFormat Text(
        float size,
        string? family = null,
        bool bold = false,
        CanvasHorizontalAlignment alignment = CanvasHorizontalAlignment.Left,
        CanvasWordWrapping wrapping = CanvasWordWrapping.NoWrap)
    {
        var format = new CanvasTextFormat
        {
            FontFamily = family ?? ChineseFont,
            FontSize = size,
            HorizontalAlignment = alignment,
            VerticalAlignment = CanvasVerticalAlignment.Top,
            WordWrapping = wrapping,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            TrimmingSign = CanvasTrimmingSign.Ellipsis,
            LineSpacingMode = CanvasLineSpacingMode.Uniform,
            LineSpacing = size * 1.22f,
        };

        if (bold)
        {
            format.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
        }

        return format;
    }

    public static void Draw(
        CanvasDrawingSession session,
        CanvasDevice device,
        string text,
        float x,
        float y,
        float width,
        CanvasTextFormat format,
        Color color)
    {
        using var layout = new CanvasTextLayout(device, text, format, width, 0);
        session.DrawTextLayout(layout, x, y, color);
    }

    public static void DrawRight(
        CanvasDrawingSession session,
        CanvasDevice device,
        string text,
        float right,
        float y,
        float width,
        CanvasTextFormat format,
        Color color)
    {
        format.HorizontalAlignment = CanvasHorizontalAlignment.Right;
        using var layout = new CanvasTextLayout(device, text, format, width, 0);
        session.DrawTextLayout(layout, right - width, y, color);
    }

    public static void DrawCenter(
        CanvasDrawingSession session,
        CanvasDevice device,
        string text,
        float centerX,
        float y,
        float width,
        CanvasTextFormat format,
        Color color)
    {
        format.HorizontalAlignment = CanvasHorizontalAlignment.Center;
        using var layout = new CanvasTextLayout(device, text, format, width, 0);
        session.DrawTextLayout(layout, centerX - (width / 2), y, color);
    }

    /// <summary>按文字实际墨迹顶部对齐绘制，避免 Uniform 行距导致的基线偏移。</summary>
    public static void DrawTop(
        CanvasDrawingSession session,
        CanvasDevice device,
        string text,
        float x,
        float topY,
        float width,
        CanvasTextFormat format,
        Color color)
    {
        using var layout = new CanvasTextLayout(device, text, format, width, 0);
        session.DrawTextLayout(layout, x, topY - (float)layout.DrawBounds.Y, color);
    }

    /// <summary>右对齐并按文字实际墨迹顶部对齐绘制。</summary>
    public static void DrawTopRight(
        CanvasDrawingSession session,
        CanvasDevice device,
        string text,
        float right,
        float topY,
        float width,
        CanvasTextFormat format,
        Color color)
    {
        format.HorizontalAlignment = CanvasHorizontalAlignment.Right;
        using var layout = new CanvasTextLayout(device, text, format, width, 0);
        session.DrawTextLayout(layout, right - width, topY - (float)layout.DrawBounds.Y, color);
    }

    /// <summary>按文字实际墨迹在指定纵向区间内垂直居中绘制。</summary>
    public static void DrawMiddle(
        CanvasDrawingSession session,
        CanvasDevice device,
        string text,
        float x,
        float boxTop,
        float boxHeight,
        float width,
        CanvasTextFormat format,
        Color color)
    {
        using var layout = new CanvasTextLayout(device, text, format, width, 0);
        var ink = layout.DrawBounds;
        var drawY = boxTop + ((boxHeight - (float)ink.Height) / 2f) - (float)ink.Y;
        session.DrawTextLayout(layout, x, drawY, color);
    }

    /// <summary>把图片按「居中裁切」画进指定矩形，圆角裁切。</summary>
    public static void DrawCover(
        CanvasDrawingSession session,
        CanvasDevice device,
        CanvasBitmap? bitmap,
        Rect rect,
        float radius,
        Color placeholder)
    {
        using var clip = radius > 0
            ? CanvasGeometry.CreateRoundedRectangle(device, rect, radius, radius)
            : CanvasGeometry.CreateRectangle(device, rect);
        using var layer = session.CreateLayer(1, clip);

        if (bitmap is null)
        {
            using var brush = new CanvasSolidColorBrush(device, placeholder);
            session.FillRectangle(rect, brush);
            return;
        }

        var source = bitmap.Size;
        var scale = Math.Max(rect.Width / source.Width, rect.Height / source.Height);
        var sourceWidth = rect.Width / scale;
        var sourceHeight = rect.Height / scale;
        var sourceRect = new Rect(
            (source.Width - sourceWidth) / 2,
            (source.Height - sourceHeight) / 2,
            sourceWidth,
            sourceHeight);

        session.DrawImage(bitmap, rect, sourceRect, 1, CanvasImageInterpolation.HighQualityCubic);
    }

    public static void DrawCircleImage(
        CanvasDrawingSession session,
        CanvasDevice device,
        CanvasBitmap? bitmap,
        float centerX,
        float centerY,
        float radius,
        Color placeholder,
        string? fallbackInitial)
    {
        using var clip = CanvasGeometry.CreateCircle(
            device, new System.Numerics.Vector2(centerX, centerY), radius);
        using var layer = session.CreateLayer(1, clip);

        if (bitmap is not null)
        {
            var rect = new Rect(centerX - radius, centerY - radius, radius * 2, radius * 2);
            var source = bitmap.Size;
            var scale = Math.Max(rect.Width / source.Width, rect.Height / source.Height);
            var sourceWidth = rect.Width / scale;
            var sourceHeight = rect.Height / scale;
            var sourceRect = new Rect(
                (source.Width - sourceWidth) / 2,
                (source.Height - sourceHeight) / 2,
                sourceWidth,
                sourceHeight);
            session.DrawImage(bitmap, rect, sourceRect, 1, CanvasImageInterpolation.HighQualityCubic);
            return;
        }

        using var brush = new CanvasSolidColorBrush(device, placeholder);
        session.FillCircle(centerX, centerY, radius, brush);

        if (string.IsNullOrWhiteSpace(fallbackInitial))
        {
            return;
        }

        using var format = Text(radius * 0.95f, ChineseFont, bold: true, CanvasHorizontalAlignment.Center);
        DrawCenter(
            session, device, fallbackInitial, centerX, centerY - (radius * 0.62f), radius * 2,
            format, Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
    }

    /// <summary>
    /// 从 exe 目录的 Assets 读取应用图标（深色版）。
    /// </summary>
    /// <remarks>
    /// 不用 <c>ms-appx</c>：本项目是未打包 WinUI，Win2D 的 URI 加载在未打包环境下不可靠。
    /// Asset 已通过 <c>CopyToOutputDirectory</c> 落在 exe 旁边。
    /// </remarks>
    public static async Task<CanvasBitmap?> TryLoadBrandIconAsync(CanvasDevice device, bool dark)
    {
        var fileName = dark ? "RippleLight.png" : "Ripple.png";
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);

        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            using var stream = new InMemoryRandomAccessStream();

            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }

            stream.Seek(0);
            return await CanvasBitmap.LoadAsync(device, stream);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static Color WithAlpha(Color color, byte alpha)
        => Color.FromArgb(alpha, color.R, color.G, color.B);

    /// <summary>两张海报共用的页脚：应用图标 + 品牌 + 标语 + 日期。</summary>
    public static void DrawBrandFooter(
        CanvasDrawingSession session,
        CanvasDevice device,
        CanvasBitmap? icon,
        float width,
        float height,
        int year,
        int month,
        Color textColor,
        Color mutedColor,
        string? fontFamily)
        => DrawBrandFooter(
            session, device, icon, width, height, $"{year}.{month:00}",
            textColor, mutedColor, fontFamily);

    /// <summary>海报通用页脚：应用图标 + 品牌 + 标语 + 右侧日期文案。</summary>
    public static void DrawBrandFooter(
        CanvasDrawingSession session,
        CanvasDevice device,
        CanvasBitmap? icon,
        float width,
        float height,
        string rightLabel,
        Color textColor,
        Color mutedColor,
        string? fontFamily)
    {
        var brandY = height - 136;
        var taglineY = height - 96;
        var brandFont = string.IsNullOrWhiteSpace(fontFamily) ? ChineseFont : fontFamily;

        // 图标高度与「品牌 + 标语」两行文字的总高对齐。
        using var brandFormat = Text(26, brandFont);
        using var brandLayout = new CanvasTextLayout(device, "波纹音乐", brandFormat, 260, 0);
        using var taglineFormat = Text(18, brandFont);
        using var taglineLayout = new CanvasTextLayout(device, "用音乐记录时光的波纹", taglineFormat, 320, 0);

        var brandInk = brandLayout.DrawBounds;
        var taglineInk = taglineLayout.DrawBounds;
        var visualTop = brandY + (float)brandInk.Y;
        var visualBottom = taglineY + (float)(taglineInk.Y + taglineInk.Height);
        var iconSize = Math.Max(44f, visualBottom - visualTop);

        if (icon is not null)
        {
            DrawCover(
                session, device, icon,
                new Rect(80, visualTop, iconSize, iconSize), 14,
                Color.FromArgb(0, 0, 0, 0));
        }

        session.DrawTextLayout(brandLayout, 160, brandY, textColor);
        session.DrawTextLayout(taglineLayout, 160, taglineY, mutedColor);

        using var dateFormat = Text(
            18, DisplayFont, alignment: CanvasHorizontalAlignment.Right);
        DrawRight(
            session, device, rightLabel,
            width - 80, height - 130, 320, dateFormat, mutedColor);
    }

    public static CanvasLinearGradientBrush VerticalGradient(
        CanvasDevice device,
        float height,
        Color top,
        Color bottom) => new(device, top, bottom)
    {
        StartPoint = new System.Numerics.Vector2(0, 0),
        EndPoint = new System.Numerics.Vector2(0, height),
    };

    /// <summary>画一条正弦波。用于背景的「波纹」。</summary>
    public static void DrawWave(
        CanvasDrawingSession session,
        CanvasDevice device,
        float width,
        float centerY,
        float amplitude,
        float wavelength,
        float phase,
        Color color,
        float strokeWidth)
    {
        using var path = new CanvasPathBuilder(device);
        path.BeginFigure(new System.Numerics.Vector2(0, centerY + ((float)Math.Sin(phase) * amplitude)));

        for (var x = 8f; x <= width; x += 8f)
        {
            var y = centerY + ((float)Math.Sin((x / wavelength) + phase) * amplitude);
            path.AddLine(new System.Numerics.Vector2(x, y));
        }

        path.EndFigure(CanvasFigureLoop.Open);
        using var geometry = CanvasGeometry.CreatePath(path);
        session.DrawGeometry(geometry, color, strokeWidth);
    }

    /// <summary>一排均衡器小柱，用播放次数做种子，保证每次导出形状一致。</summary>
    public static void DrawEqualizer(
        CanvasDrawingSession session,
        float x,
        float baseline,
        float width,
        float height,
        long seed,
        Color color)
    {
        const int bars = 5;
        const float gap = 4f;
        var barWidth = (width - (gap * (bars - 1))) / bars;

        for (var i = 0; i < bars; i++)
        {
            var ratio = 0.28f + (((seed * 37) + (i * 53)) % 70) / 100f;
            var barHeight = height * ratio;

            session.FillRoundedRectangle(
                new Rect(x + (i * (barWidth + gap)), baseline - barHeight, barWidth, barHeight),
                barWidth / 2,
                barWidth / 2,
                color);
        }
    }

    public static void DrawGlassPanel(
        CanvasDrawingSession session, Rect rect, float radius, Color fill, Color stroke)
    {
        session.FillRoundedRectangle(rect, radius, radius, fill);
        session.DrawRoundedRectangle(rect, radius, radius, stroke, 1);
    }

    public static async Task<CanvasBitmap?> TryLoadAsync(CanvasDevice device, Uri? uri)
    {
        if (uri is null)
        {
            return null;
        }

        try
        {
            return await CanvasBitmap.LoadAsync(device, uri);
        }
        catch (Exception)
        {
            // 某张图失败只少画一块，不中断整张海报。
            return null;
        }
    }
}

/// <summary>海报的明暗两套配色。</summary>
internal sealed record MonthPosterPalette(
    Color BackgroundTop,
    Color BackgroundBottom,
    Color PrimaryText,
    Color MutedText,
    Color Accent,
    Color AccentSecondary,
    Color Placeholder,
    Color AvatarFallback,
    Color GlassFill,
    Color GlassStroke,
    Color Shadow)
{
    public static MonthPosterPalette Dark { get; } = new(
        Color.FromArgb(0xFF, 0x07, 0x11, 0x0D),
        Color.FromArgb(0xFF, 0x0D, 0x1E, 0x17),
        Color.FromArgb(0xFF, 0xF4, 0xFA, 0xF7),
        Color.FromArgb(0xFF, 0x8A, 0xA3, 0x97),
        Color.FromArgb(0xFF, 0x34, 0xD3, 0x99),
        Color.FromArgb(0xFF, 0x86, 0xEF, 0xAC),
        Color.FromArgb(0xFF, 0x16, 0x2B, 0x22),
        Color.FromArgb(0xFF, 0x12, 0x38, 0x2A),
        Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
        Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF),
        Color.FromArgb(0x55, 0x00, 0x00, 0x00));

    public static MonthPosterPalette Light { get; } = new(
        Color.FromArgb(0xFF, 0xF5, 0xFB, 0xF8),
        Color.FromArgb(0xFF, 0xE6, 0xF2, 0xEC),
        Color.FromArgb(0xFF, 0x0E, 0x1F, 0x18),
        Color.FromArgb(0xFF, 0x5B, 0x73, 0x67),
        Color.FromArgb(0xFF, 0x05, 0x96, 0x69),
        Color.FromArgb(0xFF, 0x34, 0xD3, 0x99),
        Color.FromArgb(0xFF, 0xD3, 0xE5, 0xDC),
        Color.FromArgb(0xFF, 0x2B, 0x6E, 0x56),
        Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF),
        Color.FromArgb(0x18, 0x0E, 0x1F, 0x18),
        Color.FromArgb(0x20, 0x0E, 0x1F, 0x18));
}
