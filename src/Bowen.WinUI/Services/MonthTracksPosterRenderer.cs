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
/// 月度歌曲总览海报：绿色主题极简音轨目录 + 顶部 #1 焦点 + 精简均衡器 Top 10 榜单。
/// </summary>
internal static class MonthTracksPosterRenderer
{
    private const int Width = 1080;
    private const int MaxTracks = 10;
    private const float Margin = 80;
    private const float HeroTop = 264;
    private const float ListTop = 532;
    private const float RowPitch = 94;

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
        var tracks = content.Tracks.Take(MaxTracks).ToArray();
        // 页脚上方留足呼吸空间，不画横线。
        var height = (int)Math.Max(1040, ListTop + (tracks.Length * RowPitch) + 250);

        CanvasBitmap? cover = null;
        CanvasBitmap? footerIcon = null;

        try
        {
            var coverTask = MonthPosterDrawing.TryLoadAsync(device, content.TopSongCover);
            var iconTask = MonthPosterDrawing.TryLoadBrandIconAsync(device, dark);
            await Task.WhenAll(coverTask, iconTask);
            cancellationToken.ThrowIfCancellationRequested();

            cover = coverTask.Result;
            footerIcon = iconTask.Result;

            using var target = new CanvasRenderTarget(device, Width, height, 192f);
            using (var session = target.CreateDrawingSession())
            {
                session.TextAntialiasing = CanvasTextAntialiasing.Grayscale;
                DrawBackground(session, device, height, content.Month, palette);
                DrawHeader(session, device, content, tracks.Length, palette);
                DrawHero(session, device, content, cover, palette);
                DrawTracks(session, device, tracks, palette);
                MonthPosterDrawing.DrawBrandFooter(
                    session, device, footerIcon, Width, height, content.Year, content.Month,
                    palette.PrimaryText, palette.MutedText, content.UiFontFamily);
            }

            using var stream = new InMemoryRandomAccessStream();
            await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
            return await ReadBytesAsync(stream);
        }
        finally
        {
            cover?.Dispose();
            footerIcon?.Dispose();
        }
    }

    private static void DrawBackground(
        CanvasDrawingSession session,
        CanvasDevice device,
        int height,
        int month,
        MonthPosterPalette palette)
    {
        using var background = MonthPosterDrawing.VerticalGradient(
            device, height, palette.BackgroundTop, palette.BackgroundBottom);
        session.FillRectangle(new Rect(0, 0, Width, height), background);

        // 右上角柔和翠绿光晕
        using var topGlow = new CanvasRadialGradientBrush(
            device,
            MonthPosterDrawing.WithAlpha(palette.Accent, 0x20),
            MonthPosterDrawing.WithAlpha(palette.Accent, 0x00))
        {
            Center = new Vector2(Width - 180, 260),
            RadiusX = 460,
            RadiusY = 460,
        };
        session.FillRectangle(new Rect(0, 0, Width, 860), topGlow);

        // 左下角极柔和薄荷光晕
        using var bottomGlow = new CanvasRadialGradientBrush(
            device,
            MonthPosterDrawing.WithAlpha(palette.AccentSecondary, 0x12),
            MonthPosterDrawing.WithAlpha(palette.AccentSecondary, 0x00))
        {
            Center = new Vector2(180, height - 320),
            RadiusX = 420,
            RadiusY = 420,
        };
        session.FillRectangle(new Rect(0, height - 780, Width, 780), bottomGlow);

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
        int trackCount,
        MonthPosterPalette palette)
    {
        using var kickerFormat = MonthPosterDrawing.Text(
            18, MonthPosterDrawing.DisplayFont, bold: true);
        MonthPosterDrawing.DrawTop(
            session, device, $"M O N T H L Y   T O P   {Math.Max(1, trackCount)}",
            Margin, 78, 520, kickerFormat, palette.Accent);

        using var dateFormat = MonthPosterDrawing.Text(
            42, MonthPosterDrawing.DisplayFont, bold: true,
            alignment: CanvasHorizontalAlignment.Right);
        MonthPosterDrawing.DrawTopRight(
            session, device, $"{content.Year}.{content.Month:00}",
            Width - Margin, 126, 320, dateFormat, palette.Accent);

        using var titleFormat = MonthPosterDrawing.Text(
            74, MonthPosterDrawing.ChineseFont, bold: true);
        MonthPosterDrawing.DrawTop(
            session, device, "月度歌单", Margin, 118, 520, titleFormat, palette.PrimaryText);
    }

    private static void DrawHero(
        CanvasDrawingSession session,
        CanvasDevice device,
        MonthPosterContent content,
        CanvasBitmap? cover,
        MonthPosterPalette palette)
    {
        const float coverSize = 196f;
        var coverRect = new Rect(Margin, HeroTop, coverSize, coverSize);

        session.FillRoundedRectangle(
            new Rect(Margin + 4, HeroTop + 10, coverSize, coverSize),
            22, 22, palette.Shadow);
        MonthPosterDrawing.DrawCover(session, device, cover, coverRect, 22, palette.Placeholder);

        var textX = Margin + coverSize + 40f;
        var textWidth = Width - Margin - textX;

        session.FillRoundedRectangle(new Rect(textX, HeroTop + 14, 4, 20), 2, 2, palette.Accent);
        using var labelFormat = MonthPosterDrawing.Text(
            17, MonthPosterDrawing.DisplayFont, bold: true);
        MonthPosterDrawing.DrawMiddle(
            session, device, "MONTHLY FAVOURITE",
            textX + 16, HeroTop + 14, 20, textWidth - 16, labelFormat, palette.Accent);

        using var titleFormat = MonthPosterDrawing.Text(
            36, MonthPosterDrawing.ChineseFont, bold: true);
        MonthPosterDrawing.DrawTop(
            session, device, content.TopSongTitle,
            textX, HeroTop + 52, textWidth, titleFormat, palette.PrimaryText);

        using var artistFormat = MonthPosterDrawing.Text(24, MonthPosterDrawing.ChineseFont);
        MonthPosterDrawing.DrawTop(
            session, device, content.TopSongArtist,
            textX, HeroTop + 106, textWidth, artistFormat, palette.MutedText);

        if (content.Tracks.Count > 0)
        {
            session.FillCircle(textX + 6, HeroTop + 162, 5, palette.Accent);
            using var countFormat = MonthPosterDrawing.Text(
                22, MonthPosterDrawing.ChineseFont, bold: true);
            MonthPosterDrawing.DrawMiddle(
                session, device, $"{content.Tracks[0].PlayCount} 次播放",
                textX + 22, HeroTop + 150, 24, textWidth - 22, countFormat, palette.Accent);
        }
    }

    private static void DrawTracks(
        CanvasDrawingSession session,
        CanvasDevice device,
        IReadOnlyList<MonthPosterTrack> tracks,
        MonthPosterPalette palette)
    {
        using var rankFormat = MonthPosterDrawing.Text(
            28, MonthPosterDrawing.MonoFont, bold: true);
        using var titleFormat = MonthPosterDrawing.Text(
            26, MonthPosterDrawing.ChineseFont, bold: true);
        using var artistFormat = MonthPosterDrawing.Text(
            20, MonthPosterDrawing.ChineseFont);
        using var countFormat = MonthPosterDrawing.Text(
            24, MonthPosterDrawing.MonoFont, bold: true,
            alignment: CanvasHorizontalAlignment.Right);

        var hairline = MonthPosterDrawing.WithAlpha(palette.PrimaryText, 0x10);

        for (var i = 0; i < tracks.Count; i++)
        {
            var track = tracks[i];
            var rowY = ListTop + (i * RowPitch);

            var rankColor = track.Rank == 1
                ? palette.Accent
                : track.Rank <= 3
                    ? palette.AccentSecondary
                    : palette.MutedText;

            MonthPosterDrawing.DrawMiddle(
                session, device, track.Rank.ToString("00", CultureInfo.InvariantCulture),
                Margin, rowY, RowPitch, 56, rankFormat, rankColor);

            MonthPosterDrawing.DrawTop(
                session, device, track.Title,
                Margin + 74, rowY + 18, 610, titleFormat, palette.PrimaryText);

            MonthPosterDrawing.DrawTop(
                session, device, track.Artist,
                Margin + 74, rowY + 54, 610, artistFormat, palette.MutedText);

            var rightEdge = Width - Margin;
            MonthPosterDrawing.DrawMiddle(
                session, device, $"{track.PlayCount} 次",
                rightEdge - 210, rowY, RowPitch, 118, countFormat,
                track.Rank <= 3 ? rankColor : palette.PrimaryText);

            // 精致纤细的绿色均衡器小柱，保留「波纹/音波」视觉符号
            MonthPosterDrawing.DrawEqualizer(
                session, rightEdge - 72, rowY + 62, 72, 32, track.PlayCount,
                MonthPosterDrawing.WithAlpha(
                    track.Rank <= 3 ? palette.Accent : palette.MutedText,
                    track.Rank <= 3 ? (byte)0xB0 : (byte)0x55));

            // 行间极淡细线（最后一行不画，避免页脚上方出现横线）
            if (i < tracks.Count - 1)
            {
                session.DrawLine(
                    Margin + 74, rowY + RowPitch, rightEdge, rowY + RowPitch,
                    hairline, 1);
            }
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
