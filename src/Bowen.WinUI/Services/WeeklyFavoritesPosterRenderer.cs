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
/// 本周最爱海报：绿色主题杂志风排版 + 黑胶唱片 #1 焦点 + 无卡片感 Top 10 榜单。
/// </summary>
internal static class WeeklyFavoritesPosterRenderer
{
    private const int Width = 1080;
    private const int MaxTracks = 10;
    private const float Margin = 80;
    private const float ContentWidth = Width - (Margin * 2);
    private const float HeroTop = 276;
    private const float ListTop = 584;
    private const float RowPitch = 92;

    private sealed record WeeklyPalette(
        Color BackgroundTop,
        Color BackgroundBottom,
        Color PrimaryText,
        Color MutedText,
        Color Accent,
        Color AccentSecondary,
        Color VinylBody,
        Color VinylGroove,
        Color Placeholder,
        Color BarTrack,
        Color Hairline,
        Color Shadow);

    private static readonly WeeklyPalette DarkPalette = new(
        BackgroundTop: Color.FromArgb(0xFF, 0x07, 0x11, 0x0D),
        BackgroundBottom: Color.FromArgb(0xFF, 0x0D, 0x1E, 0x17),
        PrimaryText: Color.FromArgb(0xFF, 0xF4, 0xFA, 0xF7),
        MutedText: Color.FromArgb(0xFF, 0x8A, 0xA3, 0x97),
        Accent: Color.FromArgb(0xFF, 0x34, 0xD3, 0x99),
        AccentSecondary: Color.FromArgb(0xFF, 0x86, 0xEF, 0xAC),
        VinylBody: Color.FromArgb(0xFF, 0x11, 0x18, 0x15),
        VinylGroove: Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF),
        Placeholder: Color.FromArgb(0xFF, 0x16, 0x2B, 0x22),
        BarTrack: Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF),
        Hairline: Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF),
        Shadow: Color.FromArgb(0x66, 0x00, 0x00, 0x00));

    private static readonly WeeklyPalette LightPalette = new(
        BackgroundTop: Color.FromArgb(0xFF, 0xF5, 0xFB, 0xF8),
        BackgroundBottom: Color.FromArgb(0xFF, 0xE6, 0xF2, 0xEC),
        PrimaryText: Color.FromArgb(0xFF, 0x0E, 0x1F, 0x18),
        MutedText: Color.FromArgb(0xFF, 0x5B, 0x73, 0x67),
        Accent: Color.FromArgb(0xFF, 0x05, 0x96, 0x69),
        AccentSecondary: Color.FromArgb(0xFF, 0x34, 0xD3, 0x99),
        VinylBody: Color.FromArgb(0xFF, 0x18, 0x24, 0x1F),
        VinylGroove: Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF),
        Placeholder: Color.FromArgb(0xFF, 0xD3, 0xE5, 0xDC),
        BarTrack: Color.FromArgb(0x16, 0x0E, 0x1F, 0x18),
        Hairline: Color.FromArgb(0x10, 0x0E, 0x1F, 0x18),
        Shadow: Color.FromArgb(0x24, 0x0E, 0x1F, 0x18));

    public static async Task<byte[]> RenderAsync(
        MonthPosterContent content,
        bool dark,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var palette = dark ? DarkPalette : LightPalette;
        MonthPosterDrawing.ChineseFont = string.IsNullOrWhiteSpace(content.PosterFontFamily)
            ? "Microsoft YaHei UI"
            : content.PosterFontFamily;

        var device = CanvasDevice.GetSharedDevice();
        var tracks = content.Tracks.Take(MaxTracks).ToArray();
        var restCount = Math.Max(0, tracks.Length - 1);
        // 页脚上方留足呼吸空间，不画横线。
        var height = (int)Math.Max(980, ListTop + (restCount * RowPitch) + 260);

        CanvasBitmap?[] covers = new CanvasBitmap?[tracks.Length];
        CanvasBitmap? footerIcon = null;

        try
        {
            var coverTasks = tracks
                .Select(track => MonthPosterDrawing.TryLoadAsync(device, track.Cover))
                .ToArray();
            var iconTask = MonthPosterDrawing.TryLoadBrandIconAsync(device, dark);

            await Task.WhenAll(coverTasks.Cast<Task>().Append(iconTask));
            cancellationToken.ThrowIfCancellationRequested();

            for (var i = 0; i < coverTasks.Length; i++)
            {
                covers[i] = coverTasks[i].Result;
            }

            footerIcon = iconTask.Result;

            var today = DateOnly.FromDateTime(DateTime.Now);
            var weekStart = today.AddDays(-6);
            var rangeLabel = $"{weekStart:MM.dd} — {today:MM.dd}";
            var footerDateLabel = $"{today:yyyy.MM.dd}";

            using var target = new CanvasRenderTarget(device, Width, height, 192f);
            using (var session = target.CreateDrawingSession())
            {
                session.TextAntialiasing = CanvasTextAntialiasing.Grayscale;
                DrawBackground(session, device, height, palette);
                DrawHeader(session, device, content, tracks, rangeLabel, palette);

                if (tracks.Length > 0)
                {
                    DrawHeroVinyl(session, device, tracks[0], covers[0], palette);
                    DrawRestTracks(session, device, tracks, covers, palette);
                }

                MonthPosterDrawing.DrawBrandFooter(
                    session, device, footerIcon, Width, height, footerDateLabel,
                    palette.PrimaryText, palette.MutedText, content.UiFontFamily);
            }

            using var stream = new InMemoryRandomAccessStream();
            await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
            return await ReadBytesAsync(stream);
        }
        finally
        {
            foreach (var bitmap in covers)
            {
                bitmap?.Dispose();
            }

            footerIcon?.Dispose();
        }
    }

    private static void DrawBackground(
        CanvasDrawingSession session,
        CanvasDevice device,
        int height,
        WeeklyPalette palette)
    {
        using var background = MonthPosterDrawing.VerticalGradient(
            device, height, palette.BackgroundTop, palette.BackgroundBottom);
        session.FillRectangle(new Rect(0, 0, Width, height), background);

        // 榜首黑胶背后的柔和翠绿氛围光晕
        using var heroGlow = new CanvasRadialGradientBrush(
            device,
            MonthPosterDrawing.WithAlpha(palette.Accent, 0x24),
            MonthPosterDrawing.WithAlpha(palette.Accent, 0x00))
        {
            Center = new Vector2(280, HeroTop + 115),
            RadiusX = 440,
            RadiusY = 440,
        };
        session.FillRectangle(new Rect(0, 0, Width, 860), heroGlow);

        // 右下角极柔和的薄荷光晕
        using var lowerGlow = new CanvasRadialGradientBrush(
            device,
            MonthPosterDrawing.WithAlpha(palette.AccentSecondary, 0x14),
            MonthPosterDrawing.WithAlpha(palette.AccentSecondary, 0x00))
        {
            Center = new Vector2(Width - 160, height - 340),
            RadiusX = 420,
            RadiusY = 420,
        };
        session.FillRectangle(new Rect(0, height - 800, Width, 800), lowerGlow);

        // 右上角极淡的大号杂志水印数字
        using var watermarkFormat = MonthPosterDrawing.Text(
            240, MonthPosterDrawing.DisplayFont, bold: true,
            alignment: CanvasHorizontalAlignment.Right);
        DrawTopRight(
            session, device, "10",
            Width - 46, 54, 360, watermarkFormat,
            MonthPosterDrawing.WithAlpha(palette.Accent, 0x0C));
    }

    private static void DrawHeader(
        CanvasDrawingSession session,
        CanvasDevice device,
        MonthPosterContent content,
        IReadOnlyList<MonthPosterTrack> tracks,
        string rangeLabel,
        WeeklyPalette palette)
    {
        // 左上角绿色眉标
        using var kickerFormat = MonthPosterDrawing.Text(
            18, MonthPosterDrawing.DisplayFont, bold: true);
        DrawTop(
            session, device, "W E E K L Y   F A V O R I T E S",
            Margin, 78, 520, kickerFormat, palette.Accent);

        // 右上角近 7 天日期区间
        using var rangeFormat = MonthPosterDrawing.Text(
            18, MonthPosterDrawing.MonoFont, alignment: CanvasHorizontalAlignment.Right);
        DrawTopRight(
            session, device, rangeLabel,
            Width - Margin, 78, 280, rangeFormat, palette.MutedText);

        // 主标题
        using var titleFormat = MonthPosterDrawing.Text(
            74, MonthPosterDrawing.ChineseFont, bold: true);
        DrawTop(
            session, device, "本周最爱", Margin, 118, 520, titleFormat, palette.PrimaryText);

        // 右侧与主标题底部齐平的精简统计
        var totalSongs = content.SongCount ?? tracks.Count;
        var totalPlays = content.PlayCount ?? (int)tracks.Sum(t => t.PlayCount);
        using var statFormat = MonthPosterDrawing.Text(
            22, MonthPosterDrawing.ChineseFont, alignment: CanvasHorizontalAlignment.Right);
        DrawTopRight(
            session, device, $"{totalSongs} 首  ·  {totalPlays} 次播放",
            Width - Margin, 166, 420, statFormat, palette.MutedText);
    }

    private static void DrawHeroVinyl(
        CanvasDrawingSession session,
        CanvasDevice device,
        MonthPosterTrack top,
        CanvasBitmap? cover,
        WeeklyPalette palette)
    {
        const float coverSize = 224f;
        const float coverX = Margin;
        const float coverY = HeroTop;

        // 唱片从封面右侧探出半边，增加音乐海报设计感
        var vinylCenter = new Vector2(coverX + coverSize - 24f, coverY + (coverSize / 2f));
        const float vinylRadius = 104f;

        session.FillCircle(vinylCenter.X + 4, vinylCenter.Y + 8, vinylRadius, palette.Shadow);
        session.FillCircle(vinylCenter, vinylRadius, palette.VinylBody);
        session.DrawCircle(vinylCenter, vinylRadius - 14, palette.VinylGroove, 1);
        session.DrawCircle(vinylCenter, vinylRadius - 28, palette.VinylGroove, 1);
        session.DrawCircle(vinylCenter, vinylRadius - 42, palette.VinylGroove, 1);
        session.FillCircle(vinylCenter, 32, MonthPosterDrawing.WithAlpha(palette.Accent, 0xCC));
        session.FillCircle(vinylCenter, 9, palette.BackgroundTop);

        // 封面阴影 + 利落圆角方形封面（无外框卡片）
        var coverRect = new Rect(coverX, coverY, coverSize, coverSize);
        session.FillRoundedRectangle(
            new Rect(coverX + 4, coverY + 10, coverSize, coverSize),
            16, 16, palette.Shadow);
        MonthPosterDrawing.DrawCover(session, device, cover, coverRect, 16, palette.Placeholder);

        // 右侧杂志风排版信息
        var textX = Margin + 324f;
        var textWidth = Width - Margin - textX;

        // 绿色竖条 + NO.01 标识
        session.FillRoundedRectangle(new Rect(textX, coverY + 20, 4, 22), 2, 2, palette.Accent);
        using var noFormat = MonthPosterDrawing.Text(
            18, MonthPosterDrawing.DisplayFont, bold: true);
        DrawMiddle(
            session, device, "NO.01  本周单曲循环",
            textX + 16, coverY + 20, 22, textWidth - 16, noFormat, palette.Accent);

        // 歌名
        using var titleFormat = MonthPosterDrawing.Text(
            38, MonthPosterDrawing.ChineseFont, bold: true);
        DrawTop(
            session, device, top.Title,
            textX, coverY + 64, textWidth, titleFormat, palette.PrimaryText);

        // 歌手
        using var artistFormat = MonthPosterDrawing.Text(24, MonthPosterDrawing.ChineseFont);
        DrawTop(
            session, device, top.Artist,
            textX, coverY + 124, textWidth, artistFormat, palette.MutedText);

        // 播放次数（纯净排版，无胶囊框）
        session.FillCircle(textX + 6, coverY + 186, 5, palette.Accent);
        using var countFormat = MonthPosterDrawing.Text(
            22, MonthPosterDrawing.ChineseFont, bold: true);
        DrawMiddle(
            session, device, $"{top.PlayCount} 次播放",
            textX + 22, coverY + 172, 28, textWidth - 22, countFormat, palette.Accent);
    }

    private static void DrawRestTracks(
        CanvasDrawingSession session,
        CanvasDevice device,
        IReadOnlyList<MonthPosterTrack> tracks,
        CanvasBitmap?[] covers,
        WeeklyPalette palette)
    {
        if (tracks.Count <= 1)
        {
            return;
        }

        var maxPlays = Math.Max(1L, tracks[0].PlayCount);

        using var rankFormat = MonthPosterDrawing.Text(
            26, MonthPosterDrawing.MonoFont, bold: true);
        using var titleFormat = MonthPosterDrawing.Text(
            26, MonthPosterDrawing.ChineseFont, bold: true);
        using var artistFormat = MonthPosterDrawing.Text(
            20, MonthPosterDrawing.ChineseFont);
        using var countFormat = MonthPosterDrawing.Text(
            22, MonthPosterDrawing.MonoFont, bold: true,
            alignment: CanvasHorizontalAlignment.Right);

        const float barWidth = 196f;
        const float barHeight = 5f;

        for (var i = 1; i < tracks.Count; i++)
        {
            var track = tracks[i];
            var rowY = ListTop + ((i - 1) * RowPitch);

            var isTopThree = track.Rank <= 3;
            var rankColor = track.Rank == 2
                ? palette.Accent
                : track.Rank == 3
                    ? palette.AccentSecondary
                    : palette.MutedText;

            DrawMiddle(
                session, device, track.Rank.ToString("00"),
                Margin, rowY, RowPitch, 50, rankFormat, rankColor);

            var thumbY = rowY + ((RowPitch - 56f) / 2f);
            var thumbRect = new Rect(Margin + 58, thumbY, 56, 56);
            MonthPosterDrawing.DrawCover(
                session, device, covers[i], thumbRect, 10, palette.Placeholder);

            DrawTop(
                session, device, track.Title,
                Margin + 136, rowY + 18, 520, titleFormat, palette.PrimaryText);

            DrawTop(
                session, device, track.Artist,
                Margin + 136, rowY + 54, 520, artistFormat, palette.MutedText);

            var rightEdge = Width - Margin;
            DrawTopRight(
                session, device, $"{track.PlayCount} 次",
                rightEdge, rowY + 20, 160, countFormat,
                isTopThree ? rankColor : palette.PrimaryText);

            // 纤细绿色渐变占比条
            var barX = rightEdge - barWidth;
            var barY = rowY + 60;
            session.FillRoundedRectangle(
                new Rect(barX, barY, barWidth, barHeight),
                barHeight / 2, barHeight / 2, palette.BarTrack);

            var ratio = Math.Clamp((float)track.PlayCount / maxPlays, 0.08f, 1f);
            var fillWidth = barWidth * ratio;
            using var barBrush = new CanvasLinearGradientBrush(
                device, palette.Accent, palette.AccentSecondary)
            {
                StartPoint = new Vector2(barX, barY),
                EndPoint = new Vector2(barX + barWidth, barY),
            };
            session.FillRoundedRectangle(
                new Rect(barX, barY, fillWidth, barHeight),
                barHeight / 2, barHeight / 2, barBrush);

            // 行间极淡缩进细线（最后一行不画，避免页脚上方出现横线）
            if (i < tracks.Count - 1)
            {
                session.DrawLine(
                    Margin + 136, rowY + RowPitch, Width - Margin, rowY + RowPitch,
                    palette.Hairline, 1);
            }
        }
    }

    private static void DrawTop(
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

    private static void DrawTopRight(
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

    private static void DrawMiddle(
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
