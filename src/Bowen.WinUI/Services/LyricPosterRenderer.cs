using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Bowen.Core.Media;
using Bowen.Core.Models;
using Bowen.Core.Models.Lyrics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI;

namespace Bowen.WinUI.Services;

/// <summary>选中的歌词放不进画布。</summary>
/// <remarks>
/// 高度按内容自适应；只有选中内容长到超过 Direct2D 纹理上限时才会出现。
/// </remarks>
internal sealed class LyricPosterOverflowException : Exception
{
    public LyricPosterOverflowException(string message) : base(message)
    {
    }
}

/// <summary>渲染一张歌词海报所需的数据。</summary>
public sealed record LyricPosterContent(
    Track Track,
    string ShareLink,
    IReadOnlyList<LyricPosterLine> Lines,
    LyricPosterStyle? Style = null);

/// <summary>
/// 把选中的歌词与曲目信息画成一张白底 PNG。
/// </summary>
/// <remarks>
/// <para>
/// <b>预览与导出共用这里。</b> 预览只是把同一份 PNG 按比例显示，不另外做一套 XAML 版式。
/// </para>
/// <para>
/// <b>宽度固定 1080，高度按歌词内容增长。</b> 歌词少时卡片自动变矮，不会在中间留一大片空白；
/// 长句按 1080 宽的正文区折行，折行后的高度计入总高。
/// </para>
/// <para>
/// 使用 <see cref="CanvasRenderTarget"/> 而不是 <c>RenderTargetBitmap</c>：后者只能拿到显示分辨率。
/// 字体固定，不读歌词页的字体设置 —— 分享图换一次花体就会失控。
/// </para>
/// </remarks>
internal static class LyricPosterRenderer
{
    /// <summary>画布宽度上限。实际宽度按内容收缩，最多到这里。</summary>
    public const int MaxWidth = 960;

    /// <summary>画布宽度下限。低于它页脚歌名与二维码会挤在一起。</summary>
    private const int MinWidth = 780;

    /// <summary>画布高度上限。超过就不出图，避免生成无法解码的超长纹理。</summary>
    private const int MaxHeight = 16000;

    /// <summary>歌词很少时也不至于缩成一条，给一个下限。</summary>
    private const int MinHeight = 720;

    private const float Margin = 108;
    private const float CoverTop = 96;
    private const float CoverToAccentGap = 64;
    private const float AccentBarWidth = 44;
    private const float AccentBarHeight = 4;
    private const float AccentToLyricsGap = 40;
    private const float CoverToLyricsGap = CoverToAccentGap + AccentBarHeight + AccentToLyricsGap;
    private const float MaxLyricsWidth = MaxWidth - (Margin * 2);

    /// <summary>封面随选中行数收缩：行少时更大，行多时更小。</summary>
    private const float MaxCoverSize = 560;
    private const float MinCoverSize = 280;
    private const float CoverDecreasePerLine = 12;
    private const float CoverCornerRadius = 18;
    private const float MaxCoverCornerRadius = 30;

    /// <summary>自适应字号的参考值与上下限。</summary>
    private const float ReferenceLyricFontSize = 40;

    /// <summary>最小字号。低于它就把长行折行，不再继续缩字。</summary>
    private const float MinLyricFontSize = 40;
    private const float MaxLyricFontSize = 46;
    private const float FontDecreasePerLine = 1f;
    private const float LyricLineSpacing = 1.65f;
    private const float TranslationScale = 0.80f;
    private const float TranslationLineSpacing = 1.55f;
    private const float StanzaExtraGap = 14f;
    private const float TranslationPairGap = 4f;

    private const string DefaultFontFamily = "Microsoft YaHei UI";

    private readonly record struct Typography(float FontSize, float LineHeight);
    private readonly record struct RenderedLyricLine(
        CanvasTextLayout Layout,
        bool IsSubduedTranslation,
        float BottomGap);

    /// <summary>渲染 PNG 字节。封面或二维码失败只少画一块，不中断导出。</summary>
    public static async Task<byte[]> RenderAsync(
        LyricPosterContent content,
        string? footerFontFamily = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(content.Lines);

        var device = CanvasDevice.GetSharedDevice();
        var style = content.Style ?? LyricPosterStyle.Default;

        using var cover = await TryLoadCoverAsync(device, content.Track.CoverImage);
        using var footer = await PosterFooterRenderer.LoadAsync(device, content.ShareLink, style.UseLightLogo);

        cancellationToken.ThrowIfCancellationRequested();

        // 封面与字号共用同一把「内容量」尺子：行少则都大，行多则都小。
        var coverSize = ResolveCoverSize(content.Lines.Count);
        var coverRadius = ResolveCoverRadius(coverSize);
        var hasMixedTranslations = HasMixedTranslations(content.Lines);
        var typography = ResolveTypography(device, content.Lines, style.FontFamily, hasMixedTranslations);

        // 画布宽度按内容收缩：右侧只保留与左边一致的边距，不再固定 1080。
        var lyricContentWidth = MeasureMaxNaturalWidth(device, content.Lines, typography, style.FontFamily, hasMixedTranslations);
        var width = (int)Math.Clamp(
            Math.Ceiling(Math.Max(coverSize, lyricContentWidth) + (Margin * 2)),
            MinWidth,
            MaxWidth);
        var lyricsTop = CoverTop + coverSize + CoverToLyricsGap;

        var layouts = BuildLyricLayouts(device, content.Lines, typography, style.FontFamily, hasMixedTranslations);

        try
        {
            var height = CalculateHeight(Measure(layouts), footer.Qr is not null, lyricsTop);
            var dpi = height <= MaxHeight / 2 ? 192f : 96f;
            using var target = new CanvasRenderTarget(device, width, height, dpi);

            using (var session = target.CreateDrawingSession())
            {
                session.TextAntialiasing = CanvasTextAntialiasing.Grayscale;
                DrawBackground(session, device, width, height, coverSize, style);

                using var textBrush = new CanvasSolidColorBrush(device, style.TextColor);
                using var secondaryBrush = new CanvasSolidColorBrush(device, WithAlpha(style.TextColor, 0x99));
                using var translationBrush = new CanvasSolidColorBrush(device, WithAlpha(style.TextColor, 0xAD));

                DrawCover(session, device, cover, coverSize, coverRadius, style);
                DrawAccentRule(session, device, CoverTop + coverSize + CoverToAccentGap, style);
                DrawLyrics(session, layouts, lyricsTop, textBrush, translationBrush);
                PosterFooterRenderer.Draw(
                    session, device, content.Track, width, footer, style, textBrush, secondaryBrush, height,
                    footerFontFamily);
            }

            using var stream = new InMemoryRandomAccessStream();
            await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
            return await ReadBytesAsync(stream);
        }
        finally
        {
            Dispose(layouts);
        }
    }

    private static float ResolveCoverSize(int lineCount)
        => Math.Clamp(
            MaxCoverSize - ((lineCount - 1) * CoverDecreasePerLine),
            MinCoverSize,
            MaxCoverSize);

    private static float ResolveCoverRadius(float coverSize)
        => Math.Clamp(
            coverSize * (CoverCornerRadius / 240f),
            CoverCornerRadius,
            MaxCoverCornerRadius);

    private static int CalculateHeight(float lyricsHeight, bool hasQr, float lyricsTop)
    {
        var footerHeight = PosterFooterRenderer.Height(hasQr);
        var height = (int)Math.Ceiling(lyricsTop + lyricsHeight + PosterFooterRenderer.Gap + footerHeight + PosterFooterRenderer.BottomMargin);

        if (height > MaxHeight)
        {
            throw new LyricPosterOverflowException("歌词折行后超过画布高度上限。");
        }

        return Math.Max(height, MinHeight);
    }

    private static void DrawBackground(
        CanvasDrawingSession session,
        CanvasDevice device,
        int width,
        int height,
        float coverSize,
        LyricPosterStyle style)
    {
        var baseColor = style.Background;
        var isDark = style.UseLightLogo;

        // 保留用户选定的主色调，仅做极克制的纵向微渐变与氛围光晕，避免纯平单调。
        var topColor = isDark
            ? Blend(baseColor, Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), 0.04f)
            : Blend(baseColor, Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), 0.16f);
        var bottomColor = isDark
            ? Blend(baseColor, Color.FromArgb(0xFF, 0x00, 0x00, 0x00), 0.14f)
            : Blend(baseColor, Color.FromArgb(0xFF, 0x00, 0x00, 0x00), 0.045f);

        using var gradient = new CanvasLinearGradientBrush(device, topColor, bottomColor)
        {
            StartPoint = new Vector2(0, 0),
            EndPoint = new Vector2(0, height),
        };
        session.FillRectangle(new Rect(0, 0, width, height), gradient);

        var glowCenter = new Vector2(Margin + (coverSize * 0.45f), CoverTop + (coverSize * 0.45f));
        var glowRadius = Math.Max(coverSize * 1.15f, 420f);
        var glowColor = isDark
            ? Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF);
        using var glow = new CanvasRadialGradientBrush(device, glowColor, WithAlpha(glowColor, 0x00))
        {
            Center = glowCenter,
            RadiusX = glowRadius,
            RadiusY = glowRadius,
        };
        session.FillRectangle(new Rect(0, 0, width, Math.Min(height, CoverTop + coverSize + 360)), glow);

        // 右上角极淡黑胶 / 波纹同心圆弧水印，呼应「波纹音乐」与唱片质感，与月报数字、评论引号区分开。
        var rippleCenter = new Vector2(width - 28f, 44f);
        var rippleRadii = new[] { 24f, 52f, 84f, 120f, 160f, 204f };
        var rippleAlphas = isDark
            ? new byte[] { 0x16, 0x13, 0x10, 0x0D, 0x09, 0x06 }
            : new byte[] { 0x12, 0x0F, 0x0C, 0x0A, 0x07, 0x05 };

        for (var i = 0; i < rippleRadii.Length; i++)
        {
            var strokeWidth = i == 0 ? 2.2f : (i < 3 ? 1.6f : 1.2f);
            session.DrawCircle(
                rippleCenter,
                rippleRadii[i],
                WithAlpha(style.TextColor, rippleAlphas[i]),
                strokeWidth);
        }

        session.FillCircle(
            rippleCenter,
            5f,
            WithAlpha(style.TextColor, isDark ? (byte)0x18 : (byte)0x14));
    }

    private static void DrawCover(
        CanvasDrawingSession session,
        CanvasDevice device,
        CanvasBitmap? cover,
        float size,
        float radius,
        LyricPosterStyle style)
    {
        // 封面与歌词、品牌共用同一条左边线，不做水平居中。
        var rect = new Rect(Margin, CoverTop, size, size);

        // 双层柔和落影，让封面浮起于背景之上。
        var shadowBase = style.UseLightLogo
            ? Color.FromArgb(0xFF, 0x00, 0x00, 0x00)
            : Color.FromArgb(0xFF, 0x0F, 0x17, 0x1A);
        var ambientShadow = new Rect(rect.X - 4, rect.Y + 22, rect.Width + 8, rect.Height + 4);
        var contactShadow = new Rect(rect.X, rect.Y + 10, rect.Width, rect.Height);
        using (var ambientBrush = new CanvasSolidColorBrush(device, WithAlpha(shadowBase, style.UseLightLogo ? (byte)0x38 : (byte)0x14)))
        {
            session.FillRoundedRectangle(ambientShadow, radius + 4, radius + 4, ambientBrush);
        }

        using (var contactBrush = new CanvasSolidColorBrush(device, WithAlpha(shadowBase, style.UseLightLogo ? (byte)0x48 : (byte)0x1C)))
        {
            session.FillRoundedRectangle(contactShadow, radius, radius, contactBrush);
        }

        if (cover is null)
        {
            using var brush = new CanvasSolidColorBrush(device, WithAlpha(style.TextColor, 0x12));
            session.FillRoundedRectangle(rect, radius, radius, brush);
            return;
        }

        using (var clip = CanvasGeometry.CreateRoundedRectangle(device, rect, radius, radius))
        using (var layer = session.CreateLayer(1, clip))
        {
            // 居中裁切：封面比例不一定是正方形，不能直接拉伸变形。
            var source = cover.Size;
            var scale = Math.Max(size / source.Width, size / source.Height);
            var sourceWidth = size / scale;
            var sourceHeight = size / scale;
            var sourceRect = new Rect(
                (source.Width - sourceWidth) / 2,
                (source.Height - sourceHeight) / 2,
                sourceWidth,
                sourceHeight);

            session.DrawImage(cover, rect, sourceRect, 1, CanvasImageInterpolation.HighQualityCubic);
        }

        // 极细半透明描边，确保浅色封面贴浅底或深色封面贴深底时边界依然清晰。
        var borderColor = style.UseLightLogo
            ? Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x18, 0x00, 0x00, 0x00);
        using var borderBrush = new CanvasSolidColorBrush(device, borderColor);
        session.DrawRoundedRectangle(rect, radius, radius, borderBrush, 1.25f);
    }

    private static void DrawAccentRule(
        CanvasDrawingSession session,
        CanvasDevice device,
        float top,
        LyricPosterStyle style)
    {
        using var ruleBrush = new CanvasSolidColorBrush(device, WithAlpha(style.TextColor, 0x2E));
        session.FillRoundedRectangle(
            new Rect(Margin, top, AccentBarWidth, AccentBarHeight),
            AccentBarHeight / 2f,
            AccentBarHeight / 2f,
            ruleBrush);
    }

    private static bool HasMixedTranslations(IReadOnlyList<LyricPosterLine> lines)
    {
        var hasOriginal = false;
        var hasTranslation = false;
        foreach (var line in lines)
        {
            if (line.IsTranslation)
            {
                hasTranslation = true;
            }
            else
            {
                hasOriginal = true;
            }

            if (hasOriginal && hasTranslation)
            {
                return true;
            }
        }

        return false;
    }

    private static Typography ResolveTypography(
        CanvasDevice device, IReadOnlyList<LyricPosterLine> lines, string fontFamily, bool hasMixedTranslations)
    {
        var reference = new Typography(
            ReferenceLyricFontSize,
            ReferenceLyricFontSize * LyricLineSpacing);

        var maxNaturalWidth = MeasureMaxNaturalWidth(device, lines, reference, fontFamily, hasMixedTranslations);
        var countBased = Math.Clamp(
            MaxLyricFontSize - ((lines.Count - 1) * FontDecreasePerLine),
            MinLyricFontSize,
            MaxLyricFontSize);

        var widthFit = maxNaturalWidth > 0
            ? ReferenceLyricFontSize * MaxLyricsWidth / maxNaturalWidth
            : MaxLyricFontSize;

        // 字号有下限：放不下就折行，不继续缩小。
        var fontSize = Math.Clamp(Math.Min(countBased, widthFit), MinLyricFontSize, MaxLyricFontSize);

        return new Typography(fontSize, fontSize * LyricLineSpacing);
    }

    /// <summary>按参考字号量每行不折行时的自然宽度，取最大值。</summary>
    private static float MeasureMaxNaturalWidth(
        CanvasDevice device,
        IReadOnlyList<LyricPosterLine> lines,
        Typography typography,
        string fontFamily,
        bool hasMixedTranslations)
    {
        var maxWidth = 0f;

        var resolvedFont = string.IsNullOrWhiteSpace(fontFamily) ? DefaultFontFamily : fontFamily.Trim();
        using var primaryFormat = CreateAutoWidthFormat(typography.FontSize, typography.LineHeight, resolvedFont, semiBold: hasMixedTranslations);
        var transSize = typography.FontSize * TranslationScale;
        using var translationFormat = CreateAutoWidthFormat(transSize, transSize * TranslationLineSpacing, resolvedFont, semiBold: false);

        foreach (var line in lines)
        {
            var format = hasMixedTranslations && line.IsTranslation ? translationFormat : primaryFormat;
            using var layout = new CanvasTextLayout(device, line.Text, format, 0, 0);
            maxWidth = Math.Max(maxWidth, (float)layout.LayoutBounds.Width);
        }

        return maxWidth;
    }

    private static List<RenderedLyricLine> BuildLyricLayouts(
        CanvasDevice device,
        IReadOnlyList<LyricPosterLine> lines,
        Typography typography,
        string fontFamily,
        bool hasMixedTranslations)
    {
        var layouts = new List<RenderedLyricLine>(lines.Count);

        var resolvedFont = string.IsNullOrWhiteSpace(fontFamily) ? DefaultFontFamily : fontFamily.Trim();
        using var primaryFormat = CreateWrappedFormat(typography.FontSize, typography.LineHeight, resolvedFont, semiBold: hasMixedTranslations);
        var transSize = typography.FontSize * TranslationScale;
        using var translationFormat = CreateWrappedFormat(transSize, transSize * TranslationLineSpacing, resolvedFont, semiBold: false);

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var isSubdued = hasMixedTranslations && line.IsTranslation;
            var format = isSubdued ? translationFormat : primaryFormat;
            var layout = new CanvasTextLayout(device, line.Text, format, MaxLyricsWidth, 0);

            var bottomGap = 0f;
            if (i < lines.Count - 1)
            {
                var next = lines[i + 1];
                if (hasMixedTranslations)
                {
                    // 原文紧跟译文时间距紧凑，不同乐句之间留出段落呼吸感。
                    bottomGap = !line.IsTranslation && next.IsTranslation
                        ? TranslationPairGap
                        : StanzaExtraGap;
                }
                else
                {
                    bottomGap = 6f;
                }
            }

            layouts.Add(new RenderedLyricLine(layout, isSubdued, bottomGap));
        }

        return layouts;
    }

    private static float Measure(IReadOnlyList<RenderedLyricLine> layouts)
    {
        var height = 0f;
        foreach (var item in layouts)
        {
            height += (float)item.Layout.LayoutBounds.Height + item.BottomGap;
        }

        return height;
    }

    private static void DrawLyrics(
        CanvasDrawingSession session,
        IReadOnlyList<RenderedLyricLine> layouts,
        float lyricsTop,
        CanvasSolidColorBrush textBrush,
        CanvasSolidColorBrush translationBrush)
    {
        var y = lyricsTop;

        foreach (var item in layouts)
        {
            var brush = item.IsSubduedTranslation ? translationBrush : textBrush;
            session.DrawTextLayout(item.Layout, Margin, y, brush);
            y += (float)item.Layout.LayoutBounds.Height + item.BottomGap;
        }
    }

    /// <summary>量自然宽度用：不折行、不截断，配合 <c>requestedWidth = 0</c> 取整行宽度。</summary>
    private static CanvasTextFormat CreateAutoWidthFormat(float fontSize, float lineHeight, string fontFamily, bool semiBold) => new()
    {
        FontFamily = fontFamily,
        FontSize = fontSize,
        FontWeight = semiBold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        LineSpacing = lineHeight,
        LineSpacingMode = CanvasLineSpacingMode.Uniform,
        WordWrapping = CanvasWordWrapping.NoWrap,
        TrimmingGranularity = CanvasTextTrimmingGranularity.None,
        HorizontalAlignment = CanvasHorizontalAlignment.Left,
        VerticalAlignment = CanvasVerticalAlignment.Top,
    };

    /// <summary>正文用：允许折行，不设截断。</summary>
    private static CanvasTextFormat CreateWrappedFormat(float fontSize, float lineHeight, string fontFamily, bool semiBold) => new()
    {
        FontFamily = fontFamily,
        FontSize = fontSize,
        FontWeight = semiBold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        LineSpacing = lineHeight,
        LineSpacingMode = CanvasLineSpacingMode.Uniform,
        WordWrapping = CanvasWordWrapping.Wrap,
        TrimmingGranularity = CanvasTextTrimmingGranularity.None,
        HorizontalAlignment = CanvasHorizontalAlignment.Left,
        VerticalAlignment = CanvasVerticalAlignment.Top,
    };

    private static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        0xFF,
        (byte)Math.Clamp(a.R + ((b.R - a.R) * t), 0, 255),
        (byte)Math.Clamp(a.G + ((b.G - a.G) * t), 0, 255),
        (byte)Math.Clamp(a.B + ((b.B - a.B) * t), 0, 255));

    private static Color WithAlpha(Color color, byte alpha)
        => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static async Task<CanvasBitmap?> TryLoadCoverAsync(CanvasDevice device, Uri? cover)
    {
        if (cover is null)
        {
            return null;
        }

        // 2x 画布上封面最大 560 DIP（1120 物理像素），优先请求 1000px 高清封面，失败自动回退 640px。
        var highRes = CoverArtUrl.Jpeg(cover, 1000);
        var bitmap = await PosterImageLoader.TryLoadAsync(device, highRes);
        if (bitmap is not null)
        {
            return bitmap;
        }

        var fallback = CoverArtUrl.Jpeg(cover, 640);
        if (fallback is not null && fallback != highRes)
        {
            return await PosterImageLoader.TryLoadAsync(device, fallback);
        }

        return null;
    }

    private static async Task<byte[]> ReadBytesAsync(InMemoryRandomAccessStream stream)
    {
        stream.Seek(0);
        var bytes = new byte[stream.Size];

        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size);
        reader.ReadBytes(bytes);

        return bytes;
    }

    private static void Dispose(List<RenderedLyricLine> layouts)
    {
        foreach (var item in layouts)
        {
            item.Layout.Dispose();
        }

        layouts.Clear();
    }
}
