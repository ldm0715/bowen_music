using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Bowen.Core.Models;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI;

namespace Bowen.WinUI.Services;

/// <summary>评论内容长到超过画布上限。</summary>
internal sealed class CommentPosterOverflowException : Exception
{
    public CommentPosterOverflowException(string message) : base(message)
    {
    }
}

/// <summary>渲染一张评论分享卡片所需的数据。</summary>
public sealed record CommentPosterContent(
    Track Track,
    string ShareLink,
    string Nickname,
    Uri? AvatarUri,
    string Content,
    Uri? ImageUri,
    string PublishTime,
    string Location,
    long LikeCount,
    string ReplyCaption);

/// <summary>
/// 把一条评论画成高质感杂志摘录风 PNG，底部复用歌词海报的页脚。
/// </summary>
internal static class CommentPosterRenderer
{
    private const int Width = 900;
    private const float Margin = 88;
    private const float ContentWidth = Width - (Margin * 2);
    private const float TopMargin = 92;
    private const float AvatarSize = 76;
    private const float AvatarGap = 22;
    private const float AvatarToTextGap = 4;
    private const float NicknameFontSize = 30;
    private const float NicknameLineHeight = 40;
    private const float MetaFontSize = 20;
    private const float MetaLineHeight = 28;
    private const float HeaderToBodyGap = 52;
    private const float BodyFontSize = 35;
    private const float BodyLineHeight = 58;
    private const float TextToImageGap = 42;
    private const float ContentToMetaGap = 36;
    private const float MetaBarHeight = 28;
    private const float MetaToFooterGap = 64;
    private const float ImageCornerRadius = 20;
    private const int MaxHeight = 16000;

    private const string DefaultFontFamily = "Microsoft YaHei UI";

    private static readonly Color DarkAccent = Color.FromArgb(0xFF, 0x34, 0xD3, 0x99);
    private static readonly Color DarkAccentSecondary = Color.FromArgb(0xFF, 0x86, 0xEF, 0xAC);
    private static readonly Color LightAccent = Color.FromArgb(0xFF, 0x05, 0x96, 0x69);
    private static readonly Color LightAccentSecondary = Color.FromArgb(0xFF, 0x34, 0xD3, 0x99);
    private static readonly Color AvatarFallbackColor = Color.FromArgb(0xFF, 0x05, 0x96, 0x69);
    private static readonly Color White = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);

    public static async Task<byte[]> RenderAsync(
        CommentPosterContent content,
        LyricPosterStyle? style = null,
        string? fontFamily = null,
        string? uiFontFamily = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var device = CanvasDevice.GetSharedDevice();
        style ??= LyricPosterStyle.Default;
        var isDark = style.UseLightLogo;
        var accent = isDark ? DarkAccent : LightAccent;
        var accentSecondary = isDark ? DarkAccentSecondary : LightAccentSecondary;
        var font = string.IsNullOrWhiteSpace(fontFamily) ? DefaultFontFamily : fontFamily.Trim();

        using var avatar = await TryLoadAsync(device, content.AvatarUri);
        using var image = await TryLoadAsync(device, content.ImageUri);
        using var footer = await PosterFooterRenderer.LoadAsync(device, content.ShareLink, style.UseLightLogo);

        cancellationToken.ThrowIfCancellationRequested();

        using var textBrush = new CanvasSolidColorBrush(device, style.TextColor);
        using var secondaryBrush = new CanvasSolidColorBrush(device, WithAlpha(style.TextColor, 0x8C));

        var textWidth = ContentWidth - AvatarSize - AvatarGap - 140;
        using var nicknameFormat = CreateEllipsisFormat(NicknameFontSize, NicknameLineHeight, font);
        nicknameFormat.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        using var nickname = new CanvasTextLayout(device, content.Nickname, nicknameFormat, textWidth, 0);

        var replyCaption = string.IsNullOrWhiteSpace(content.ReplyCaption) ? null : content.ReplyCaption;
        using var replyFormat = CreateEllipsisFormat(MetaFontSize, MetaLineHeight, font);
        using var reply = replyCaption is null ? null : new CanvasTextLayout(device, replyCaption, replyFormat, textWidth, 0);

        // 顶部只放头像 + 昵称（及可选回复对象），按可见墨迹与头像垂直居中对齐。
        var headerInkTop = (float)nickname.DrawBounds.Y;
        var headerInkBottom = reply is null
            ? (float)nickname.DrawBounds.Bottom
            : (float)nickname.LayoutBounds.Height + AvatarToTextGap + (float)reply.DrawBounds.Bottom;
        var headerInkHeight = headerInkBottom - headerInkTop;
        var headerHeight = Math.Max(AvatarSize, headerInkHeight);
        var headerTextTop = TopMargin + ((headerHeight - headerInkHeight) / 2f) - headerInkTop;
        var bodyTop = TopMargin + headerHeight + HeaderToBodyGap;

        using var bodyFormat = CreateWrappedFormat(font);
        using var body = string.IsNullOrWhiteSpace(content.Content)
            ? null
            : new CanvasTextLayout(device, content.Content, bodyFormat, ContentWidth, 0);

        var bodyInkTop = (float)(body?.DrawBounds.Y ?? 0);
        var bodyInkHeight = (float)(body?.DrawBounds.Height ?? 0);
        var y = bodyTop + bodyInkHeight;
        var imageTop = 0f;
        var imageHeight = 0f;
        if (image is not null)
        {
            imageTop = y + (body is null ? 0 : TextToImageGap);
            imageHeight = ContentWidth * (float)(image.Size.Height / image.Size.Width);
            y = imageTop + imageHeight;
        }

        var timeLocationText = BuildTimeLocation(content);
        var hasMetaBar = !string.IsNullOrWhiteSpace(timeLocationText) || content.LikeCount > 0;
        var metaBarTop = y + (hasMetaBar ? ContentToMetaGap : 0);
        var footerTop = metaBarTop + (hasMetaBar ? MetaBarHeight : 0) + MetaToFooterGap;
        var height = (int)Math.Ceiling(
            footerTop + PosterFooterRenderer.Gap + PosterFooterRenderer.Height(footer.Qr is not null) + PosterFooterRenderer.BottomMargin);
        if (height > MaxHeight)
        {
            throw new CommentPosterOverflowException("评论内容过长，暂时无法生成卡片。");
        }

        var dpi = height <= MaxHeight / 2 ? 192f : 96f;
        using var target = new CanvasRenderTarget(device, Width, height, dpi);
        using (var session = target.CreateDrawingSession())
        {
            session.TextAntialiasing = CanvasTextAntialiasing.Grayscale;
            DrawBackground(session, device, height, style.Background, isDark, accent, accentSecondary);
            DrawQuoteMark(session, device, accent, isDark);

            DrawAvatar(session, device, avatar, content.Nickname, top: TopMargin, font, accent, isDark);
            DrawHeader(session, nickname, reply, nicknameTop: headerTextTop, textBrush, secondaryBrush);
            if (body is not null)
            {
                session.DrawTextLayout(body, Margin, bodyTop - bodyInkTop, textBrush);
            }

            if (image is not null)
            {
                DrawImage(session, device, image, imageTop, imageHeight, isDark);
            }

            if (hasMetaBar)
            {
                DrawMetaBar(
                    session, device, timeLocationText, content.LikeCount,
                    metaBarTop, font, accent, secondaryBrush);
            }

            PosterFooterRenderer.Draw(
                session, device, content.Track, Width, footer, style, textBrush, secondaryBrush, height, uiFontFamily);
        }

        using var stream = new InMemoryRandomAccessStream();
        await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
        return await ReadBytesAsync(stream);
    }

    private static void DrawBackground(
        CanvasDrawingSession session,
        CanvasDevice device,
        int height,
        Color baseColor,
        bool isDark,
        Color accent,
        Color accentSecondary)
    {
        var topColor = isDark
            ? Blend(baseColor, Color.FromArgb(0xFF, 0x0B, 0x15, 0x11), 0.45f)
            : Blend(baseColor, Color.FromArgb(0xFF, 0xF7, 0xFB, 0xF9), 0.55f);
        var bottomColor = isDark
            ? Blend(baseColor, Color.FromArgb(0xFF, 0x0D, 0x1E, 0x17), 0.55f)
            : Blend(baseColor, Color.FromArgb(0xFF, 0xEA, 0xF2, 0xEE), 0.65f);

        using var gradient = new CanvasLinearGradientBrush(device, topColor, bottomColor)
        {
            StartPoint = new Vector2(0, 0),
            EndPoint = new Vector2(0, height),
        };
        session.FillRectangle(new Rect(0, 0, Width, height), gradient);

        // 左上角柔和翠绿氛围光晕，提升画布层次与质感
        using var topGlow = new CanvasRadialGradientBrush(
            device,
            WithAlpha(accent, isDark ? (byte)0x20 : (byte)0x16),
            WithAlpha(accent, 0x00))
        {
            Center = new Vector2(180, 180),
            RadiusX = 460,
            RadiusY = 460,
        };
        session.FillRectangle(new Rect(0, 0, Width, Math.Min(height, 760)), topGlow);

        // 右下角极淡薄荷光晕，呼应底部歌曲与二维码区
        using var bottomGlow = new CanvasRadialGradientBrush(
            device,
            WithAlpha(accentSecondary, isDark ? (byte)0x14 : (byte)0x12),
            WithAlpha(accentSecondary, 0x00))
        {
            Center = new Vector2(Width - 150, height - 180),
            RadiusX = 380,
            RadiusY = 380,
        };
        session.FillRectangle(new Rect(0, Math.Max(0, height - 640), Width, Math.Min(height, 640)), bottomGlow);
    }

    private static void DrawQuoteMark(
        CanvasDrawingSession session,
        CanvasDevice device,
        Color accent,
        bool isDark)
    {
        // 右上角极淡的大号编辑风引号水印，强化“音乐评论摘录”视觉识别
        using var format = new CanvasTextFormat
        {
            FontFamily = "Georgia",
            FontSize = 220,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            HorizontalAlignment = CanvasHorizontalAlignment.Right,
            VerticalAlignment = CanvasVerticalAlignment.Top,
        };
        using var layout = new CanvasTextLayout(device, "“", format, 220, 0);
        session.DrawTextLayout(
            layout,
            Width - Margin - 208,
            TopMargin - 42,
            WithAlpha(accent, isDark ? (byte)0x1C : (byte)0x18));
    }

    private static void DrawAvatar(
        CanvasDrawingSession session,
        CanvasDevice device,
        CanvasBitmap? avatar,
        string nickname,
        float top,
        string font,
        Color accent,
        bool isDark)
    {
        var centerX = Margin + (AvatarSize / 2);
        var centerY = top + (AvatarSize / 2);
        var radius = AvatarSize / 2;
        var rect = new Rect(Margin, top, AvatarSize, AvatarSize);

        // 柔和阴影 + 精致绿色细环
        session.FillCircle(
            centerX, centerY + 4, radius,
            Color.FromArgb(isDark ? (byte)0x55 : (byte)0x20, 0x00, 0x00, 0x00));
        session.DrawCircle(
            centerX, centerY, radius + 3.5f,
            WithAlpha(accent, isDark ? (byte)0x7A : (byte)0x66), 1.5f);

        if (avatar is not null)
        {
            using var clip = CanvasGeometry.CreateCircle(device, new Vector2(centerX, centerY), radius);
            using var layer = session.CreateLayer(1, clip);

            // 居中裁切：头像比例不一定是正方形。
            var source = avatar.Size;
            var scale = Math.Max(AvatarSize / source.Width, AvatarSize / source.Height);
            var sourceWidth = AvatarSize / scale;
            var sourceHeight = AvatarSize / scale;
            var sourceRect = new Rect(
                (source.Width - sourceWidth) / 2,
                (source.Height - sourceHeight) / 2,
                sourceWidth,
                sourceHeight);
            session.DrawImage(avatar, rect, sourceRect, 1, CanvasImageInterpolation.HighQualityCubic);
            return;
        }

        using var brush = new CanvasSolidColorBrush(device, AvatarFallbackColor);
        session.FillCircle(centerX, centerY, radius, brush);

        if (string.IsNullOrWhiteSpace(nickname)) return;

        var initial = StringInfo.GetNextTextElement(nickname.Trim());
        using var format = new CanvasTextFormat
        {
            FontFamily = font,
            FontSize = 32,
            HorizontalAlignment = CanvasHorizontalAlignment.Center,
            VerticalAlignment = CanvasVerticalAlignment.Center,
        };
        using var layout = new CanvasTextLayout(device, initial, format, AvatarSize, AvatarSize);
        using var white = new CanvasSolidColorBrush(device, White);
        session.DrawTextLayout(layout, Margin, top, white);
    }

    private static void DrawHeader(
        CanvasDrawingSession session,
        CanvasTextLayout nickname,
        CanvasTextLayout? reply,
        float nicknameTop,
        CanvasSolidColorBrush textBrush,
        CanvasSolidColorBrush secondaryBrush)
    {
        var x = Margin + AvatarSize + AvatarGap;
        var y = nicknameTop;
        session.DrawTextLayout(nickname, x, y, textBrush);

        if (reply is not null)
        {
            y += (float)nickname.LayoutBounds.Height + AvatarToTextGap;
            session.DrawTextLayout(reply, x, y, secondaryBrush);
        }
    }

    private static void DrawMetaBar(
        CanvasDrawingSession session,
        CanvasDevice device,
        string timeLocationText,
        long likeCount,
        float top,
        string font,
        Color accent,
        CanvasSolidColorBrush secondaryBrush)
    {
        // 左侧：时间与归属地；右侧：绿色爱心图标 + 点赞数，左右呼应不拥挤。
        if (!string.IsNullOrWhiteSpace(timeLocationText))
        {
            using var metaFormat = CreateEllipsisFormat(MetaFontSize, MetaLineHeight, font);
            using var metaLayout = new CanvasTextLayout(device, timeLocationText, metaFormat, ContentWidth - 180, 0);
            var ink = metaLayout.DrawBounds;
            var drawY = top + ((MetaBarHeight - (float)ink.Height) / 2f) - (float)ink.Y;
            session.DrawTextLayout(metaLayout, Margin, drawY, secondaryBrush);
        }

        if (likeCount > 0)
        {
            var likeText = likeCount.ToString("N0", CultureInfo.InvariantCulture);
            using var likeFormat = CreateEllipsisFormat(MetaFontSize, MetaLineHeight, font);
            likeFormat.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            likeFormat.HorizontalAlignment = CanvasHorizontalAlignment.Right;
            using var likeLayout = new CanvasTextLayout(device, likeText, likeFormat, 160, 0);
            var ink = likeLayout.DrawBounds;
            var rightEdge = Width - Margin;
            var textDrawY = top + ((MetaBarHeight - (float)ink.Height) / 2f) - (float)ink.Y;
            session.DrawTextLayout(likeLayout, rightEdge - 160, textDrawY, accent);

            // 在点赞数字左侧画一枚精致矢量实心爱心
            var textLeft = rightEdge - (float)ink.Width;
            var heartCenterX = textLeft - 18f;
            var heartCenterY = top + (MetaBarHeight / 2f);
            DrawHeartIcon(session, device, heartCenterX, heartCenterY, 17f, accent);
        }
    }

    private static void DrawHeartIcon(
        CanvasDrawingSession session,
        CanvasDevice device,
        float cx,
        float cy,
        float size,
        Color color)
    {
        var s = size / 2f;
        using var path = new CanvasPathBuilder(device);
        path.BeginFigure(new Vector2(cx, cy + (s * 0.85f)));
        path.AddCubicBezier(
            new Vector2(cx - (s * 1.15f), cy + (s * 0.15f)),
            new Vector2(cx - (s * 1.1f), cy - (s * 0.85f)),
            new Vector2(cx, cy - (s * 0.25f)));
        path.AddCubicBezier(
            new Vector2(cx + (s * 1.1f), cy - (s * 0.85f)),
            new Vector2(cx + (s * 1.15f), cy + (s * 0.15f)),
            new Vector2(cx, cy + (s * 0.85f)));
        path.EndFigure(CanvasFigureLoop.Closed);

        using var geometry = CanvasGeometry.CreatePath(path);
        session.FillGeometry(geometry, color);
    }

    private static void DrawImage(
        CanvasDrawingSession session,
        CanvasDevice device,
        CanvasBitmap image,
        float top,
        float height,
        bool isDark)
    {
        var rect = new Rect(Margin, top, ContentWidth, height);

        // 柔和层次阴影，让配图更有纸面/照片质感
        session.FillRoundedRectangle(
            new Rect(Margin, top + 10, ContentWidth, height),
            ImageCornerRadius, ImageCornerRadius,
            Color.FromArgb(isDark ? (byte)0x60 : (byte)0x22, 0x00, 0x00, 0x00));

        using (var clip = CanvasGeometry.CreateRoundedRectangle(device, rect, ImageCornerRadius, ImageCornerRadius))
        using (var layer = session.CreateLayer(1, clip))
        {
            session.DrawImage(image, rect, new Rect(0, 0, image.Size.Width, image.Size.Height), 1,
                CanvasImageInterpolation.HighQualityCubic);
        }

        // 极细高光描边，收敛图片边缘
        session.DrawRoundedRectangle(
            rect, ImageCornerRadius, ImageCornerRadius,
            isDark
                ? Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x14, 0x00, 0x00, 0x00),
            1);
    }

    private static string BuildTimeLocation(CommentPosterContent content)
    {
        var parts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(content.PublishTime)) parts.Add(content.PublishTime);
        if (!string.IsNullOrWhiteSpace(content.Location)) parts.Add(content.Location);
        return string.Join(" · ", parts);
    }

    private static CanvasTextFormat CreateEllipsisFormat(float fontSize, float lineHeight, string font) => new()
    {
        FontFamily = font,
        FontSize = fontSize,
        LineSpacing = lineHeight,
        LineSpacingMode = CanvasLineSpacingMode.Uniform,
        WordWrapping = CanvasWordWrapping.NoWrap,
        TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
        TrimmingSign = CanvasTrimmingSign.Ellipsis,
        HorizontalAlignment = CanvasHorizontalAlignment.Left,
        VerticalAlignment = CanvasVerticalAlignment.Top,
    };

    private static CanvasTextFormat CreateWrappedFormat(string font) => new()
    {
        FontFamily = font,
        FontSize = BodyFontSize,
        LineSpacing = BodyLineHeight,
        LineSpacingMode = CanvasLineSpacingMode.Uniform,
        WordWrapping = CanvasWordWrapping.Wrap,
        TrimmingGranularity = CanvasTextTrimmingGranularity.None,
        HorizontalAlignment = CanvasHorizontalAlignment.Left,
        VerticalAlignment = CanvasVerticalAlignment.Top,
    };

    private static async Task<CanvasBitmap?> TryLoadAsync(CanvasDevice device, Uri? uri)
    {
        if (uri is null) return null;

        try
        {
            return await CanvasBitmap.LoadAsync(device, uri);
        }
        catch (Exception)
        {
            // 头像或配图失败只少画一块，不中断导出。
            return null;
        }
    }

    private static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        0xFF,
        (byte)Math.Clamp(a.R + ((b.R - a.R) * t), 0, 255),
        (byte)Math.Clamp(a.G + ((b.G - a.G) * t), 0, 255),
        (byte)Math.Clamp(a.B + ((b.B - a.B) * t), 0, 255));

    private static Color WithAlpha(Color color, byte alpha)
        => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static async Task<byte[]> ReadBytesAsync(InMemoryRandomAccessStream stream)
    {
        stream.Seek(0);
        var bytes = new byte[stream.Size];

        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size);
        reader.ReadBytes(bytes);

        return bytes;
    }
}
