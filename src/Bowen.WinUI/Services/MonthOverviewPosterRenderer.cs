using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Text;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI;

namespace Bowen.WinUI.Services;

/// <summary>
/// 月度总览海报：绿色杂志风排版、主单曲焦点、无框数据条与专辑封面画廊。
/// </summary>
internal static class MonthOverviewPosterRenderer
{
    private const int Width = 1080;
    private const int Height = 1660;
    private const float Margin = 80;
    private const float ContentWidth = Width - (Margin * 2);

    public static async Task<byte[]> RenderAsync(
        MonthPosterContent content,
        bool dark,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var palette = dark ? MonthPosterPalette.Dark : MonthPosterPalette.Light;
        MonthPosterDrawing.ChineseFont = string.IsNullOrWhiteSpace(content.PosterFontFamily)
            ? "Microsoft YaHei UI"
            : content.PosterFontFamily;

        var device = CanvasDevice.GetSharedDevice();
        var bitmaps = new List<CanvasBitmap?>();

        try
        {
            var avatarTask = MonthPosterDrawing.TryLoadAsync(device, content.AvatarUri);
            var iconTask = MonthPosterDrawing.TryLoadBrandIconAsync(device, dark);
            var heroTask = MonthPosterDrawing.TryLoadAsync(device, content.TopSongCover);
            var coverTasks = content.AlbumCovers
                .Take(8)
                .Select(uri => MonthPosterDrawing.TryLoadAsync(device, uri))
                .ToArray();

            await Task.WhenAll(
                new Task[] { avatarTask, iconTask, heroTask }.Concat(coverTasks));
            cancellationToken.ThrowIfCancellationRequested();

            var avatar = avatarTask.Result;
            var footerIcon = iconTask.Result;
            var hero = heroTask.Result;
            var covers = coverTasks.Select(t => t.Result).ToList();

            bitmaps.Add(avatar);
            bitmaps.Add(footerIcon);
            bitmaps.Add(hero);
            bitmaps.AddRange(covers);

            using var target = new CanvasRenderTarget(device, Width, Height, 192f);
            using (var session = target.CreateDrawingSession())
            {
                session.TextAntialiasing = CanvasTextAntialiasing.Grayscale;
                DrawBackground(session, device, content.Month, palette);
                DrawHeader(session, device, content, avatar, palette);
                DrawHero(session, device, content, hero, palette);
                DrawStats(session, device, content, palette);
                DrawAlbumGallery(session, device, covers, palette);
                MonthPosterDrawing.DrawBrandFooter(
                    session, device, footerIcon, Width, Height, content.Year, content.Month,
                    palette.PrimaryText, palette.MutedText, content.UiFontFamily);
            }

            using var stream = new InMemoryRandomAccessStream();
            await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
            return await ReadBytesAsync(stream);
        }
        finally
        {
            foreach (var bitmap in bitmaps)
            {
                bitmap?.Dispose();
            }
        }
    }

    private static void DrawBackground(
        CanvasDrawingSession session,
        CanvasDevice device,
        int month,
        MonthPosterPalette palette)
    {
        using var background = MonthPosterDrawing.VerticalGradient(
            device, Height, palette.BackgroundTop, palette.BackgroundBottom);
        session.FillRectangle(new Rect(0, 0, Width, Height), background);

        // 左上角柔和翠绿光晕，烘托主封面
        using var heroGlow = new CanvasRadialGradientBrush(
            device,
            MonthPosterDrawing.WithAlpha(palette.Accent, 0x22),
            MonthPosterDrawing.WithAlpha(palette.Accent, 0x00))
        {
            Center = new Vector2(260, 420),
            RadiusX = 460,
            RadiusY = 460,
        };
        session.FillRectangle(new Rect(0, 0, Width, 920), heroGlow);

        // 右下角极柔和薄荷光晕
        using var bottomGlow = new CanvasRadialGradientBrush(
            device,
            MonthPosterDrawing.WithAlpha(palette.AccentSecondary, 0x12),
            MonthPosterDrawing.WithAlpha(palette.AccentSecondary, 0x00))
        {
            Center = new Vector2(Width - 180, Height - 320),
            RadiusX = 440,
            RadiusY = 440,
        };
        session.FillRectangle(new Rect(0, Height - 820, Width, 820), bottomGlow);

        // 右上角极淡月份水印数字
        using var watermarkFormat = MonthPosterDrawing.Text(
            240, MonthPosterDrawing.DisplayFont, bold: true,
            alignment: CanvasHorizontalAlignment.Right);
        MonthPosterDrawing.DrawTopRight(
            session, device, month.ToString("00", CultureInfo.InvariantCulture),
            Width - 46, 48, 360, watermarkFormat,
            MonthPosterDrawing.WithAlpha(palette.Accent, 0x0B));
    }

    private static void DrawHeader(
        CanvasDrawingSession session,
        CanvasDevice device,
        MonthPosterContent content,
        CanvasBitmap? avatar,
        MonthPosterPalette palette)
    {
        var nickname = string.IsNullOrWhiteSpace(content.Nickname) ? "听歌的人" : content.Nickname.Trim();
        var initial = string.IsNullOrEmpty(nickname) ? null : StringInfo.GetNextTextElement(nickname);

        const float avatarRadius = 40f;
        const float avatarCenterX = Margin + avatarRadius;
        const float avatarCenterY = 118f;

        session.DrawCircle(
            avatarCenterX, avatarCenterY, avatarRadius + 4,
            MonthPosterDrawing.WithAlpha(palette.Accent, 0x88), 2);
        MonthPosterDrawing.DrawCircleImage(
            session, device, avatar, avatarCenterX, avatarCenterY, avatarRadius,
            palette.AvatarFallback, initial);

        using var kickerFormat = MonthPosterDrawing.Text(
            16, MonthPosterDrawing.DisplayFont, bold: true);
        MonthPosterDrawing.DrawTop(
            session, device, "M O N T H L Y   R E P O R T",
            Margin + 102, 84, 420, kickerFormat, palette.Accent);

        using var nameFormat = MonthPosterDrawing.Text(
            32, MonthPosterDrawing.ChineseFont, bold: true);
        MonthPosterDrawing.DrawTop(
            session, device, nickname,
            Margin + 102, 114, 460, nameFormat, palette.PrimaryText);

        using var dateFormat = MonthPosterDrawing.Text(
            42, MonthPosterDrawing.DisplayFont, bold: true,
            alignment: CanvasHorizontalAlignment.Right);
        MonthPosterDrawing.DrawTopRight(
            session, device, $"{content.Year}.{content.Month:00}",
            Width - Margin, 96, 320, dateFormat, palette.PrimaryText);
    }

    private static void DrawHero(
        CanvasDrawingSession session,
        CanvasDevice device,
        MonthPosterContent content,
        CanvasBitmap? hero,
        MonthPosterPalette palette)
    {
        const float coverSize = 336f;
        const float coverY = 228f;
        var coverRect = new Rect(Margin, coverY, coverSize, coverSize);

        // 柔和阴影 + 利落圆角大图（无同心圆、无外框卡片）
        session.FillRoundedRectangle(
            new Rect(Margin + 4, coverY + 12, coverSize, coverSize),
            24, 24, palette.Shadow);
        MonthPosterDrawing.DrawCover(session, device, hero, coverRect, 24, palette.Placeholder);

        var textX = Margin + coverSize + 48f;
        var textWidth = Width - Margin - textX;

        // 绿色竖条 + 本月最爱标识
        session.FillRoundedRectangle(new Rect(textX, coverY + 28, 4, 22), 2, 2, palette.Accent);
        using var labelFormat = MonthPosterDrawing.Text(
            18, MonthPosterDrawing.DisplayFont, bold: true);
        MonthPosterDrawing.DrawMiddle(
            session, device, "NO.01  本月单曲循环",
            textX + 16, coverY + 28, 22, textWidth - 16, labelFormat, palette.Accent);

        // 歌名（最多两行，安全不重叠）
        using var titleFormat = MonthPosterDrawing.Text(
            44, MonthPosterDrawing.ChineseFont, bold: true,
            wrapping: CanvasWordWrapping.Wrap);
        using var titleLayout = new CanvasTextLayout(device, content.TopSongTitle, titleFormat, textWidth, 128);
        session.DrawTextLayout(
            titleLayout, textX, coverY + 74 - (float)titleLayout.DrawBounds.Y, palette.PrimaryText);

        var artistY = coverY + 74 + Math.Min(124f, (float)titleLayout.DrawBounds.Height + 24f);
        using var artistFormat = MonthPosterDrawing.Text(24, MonthPosterDrawing.ChineseFont);
        MonthPosterDrawing.DrawTop(
            session, device, content.TopSongArtist,
            textX, artistY, textWidth, artistFormat, palette.MutedText);

        if (content.Tracks.Count > 0)
        {
            var countY = artistY + 56f;
            session.FillCircle(textX + 6, countY + 12, 5, palette.Accent);
            using var countFormat = MonthPosterDrawing.Text(
                22, MonthPosterDrawing.ChineseFont, bold: true);
            MonthPosterDrawing.DrawMiddle(
                session, device, $"{content.Tracks[0].PlayCount} 次播放",
                textX + 22, countY, 24, textWidth - 22, countFormat, palette.Accent);
        }
    }

    private static void DrawStats(
        CanvasDrawingSession session,
        CanvasDevice device,
        MonthPosterContent content,
        MonthPosterPalette palette)
    {
        // 无卡片框的开放式四列数据排版
        const float topY = 636f;
        const float colWidth = ContentWidth / 4f;

        var items = new (string Label, string Value, Color Color)[]
        {
            ("听歌时长", content.ListenTimeText, palette.Accent),
            ("播放次数", content.PlayCount is { } pc ? $"{pc} 次" : "—", palette.PrimaryText),
            ("听过曲目", content.SongCount is { } sc ? $"{sc} 首" : "—", palette.PrimaryText),
            ("超过用户", content.TimeRank is { } rank ? $"{rank}%" : "—", palette.AccentSecondary),
        };

        using var labelFormat = MonthPosterDrawing.Text(18, MonthPosterDrawing.ChineseFont);
        using var valueFormat = MonthPosterDrawing.Text(
            38, MonthPosterDrawing.DisplayFont, bold: true);

        for (var i = 0; i < items.Length; i++)
        {
            var x = Margin + (i * colWidth);
            if (i > 0)
            {
                session.DrawLine(
                    x - 16, topY + 6, x - 16, topY + 84,
                    MonthPosterDrawing.WithAlpha(palette.PrimaryText, 0x14), 1);
            }

            MonthPosterDrawing.DrawTop(
                session, device, items[i].Label,
                x, topY, colWidth - 24, labelFormat, palette.MutedText);

            MonthPosterDrawing.DrawTop(
                session, device, items[i].Value,
                x, topY + 38, colWidth - 24, valueFormat, items[i].Color);
        }
    }

    private static void DrawAlbumGallery(
        CanvasDrawingSession session,
        CanvasDevice device,
        IReadOnlyList<CanvasBitmap?> covers,
        MonthPosterPalette palette)
    {
        if (covers.Count == 0)
        {
            return;
        }

        const float headerY = 796f;
        using var sectionFormat = MonthPosterDrawing.Text(
            18, MonthPosterDrawing.ChineseFont, bold: true);
        MonthPosterDrawing.DrawTop(
            session, device, "本月听过的专辑",
            Margin, headerY, 300, sectionFormat, palette.MutedText);

        const float gridTop = 842f;
        const float gap = 24f;
        const float size = (ContentWidth - (gap * 3)) / 4f;

        for (var i = 0; i < covers.Count && i < 8; i++)
        {
            var col = i % 4;
            var row = i / 4;
            var x = Margin + (col * (size + gap));
            var y = gridTop + (row * (size + gap));
            var rect = new Rect(x, y, size, size);

            session.FillRoundedRectangle(
                new Rect(x + 2, y + 8, size, size), 16, 16, palette.Shadow);
            MonthPosterDrawing.DrawCover(session, device, covers[i], rect, 16, palette.Placeholder);
        }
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
}
