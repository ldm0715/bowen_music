using System.Numerics;
using Bowen.Core.Models.Lyrics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Foundation;
using Windows.UI;

namespace Bowen.WinUI.LyricRenderer;

/// <summary>同一整行排版缓存字形；逐字只更新颜色，长音另用自己的排版做发光、放大与上浮。</summary>
internal sealed class LyricsActiveLineImage : IDisposable
{
    private readonly CanvasRenderTarget _colors, _result;
    private readonly AlphaMaskEffect _image;
    private readonly GaussianBlurEffect? _lineGlow;
    private readonly Rect _lineGlowBounds;
    private readonly CanvasLinearGradientBrush? _sweep;
    private readonly double[] _progress;
    private readonly List<(int Glyph, CanvasRenderTarget Image, GaussianBlurEffect Glow, Rect Bounds,
        LyricsLongSyllable Syllable)> _glows = [];
    private readonly LyricsRenderSettings _settings;
    private readonly Color _played, _unplayed;
    private readonly double _featherRatio;
    private readonly Rect _bounds;
    private readonly double _lineLeft, _lineWidth;
    private bool _painted;

    public LyricsActiveLineImage(CanvasDevice device, LyricsLineLayout line, LyricsRenderSettings settings,
        Color played, Color unplayed, float dpi)
    {
        Dpi = dpi;
        _settings = settings;
        _played = played;
        _unplayed = unplayed;
        _featherRatio = settings.SweepFeatherRatio;
        var mask = line.GlyphMask ?? throw new InvalidOperationException("歌词行必须先建立共同字形遮罩");
        _bounds = mask.Bounds;
        _colors = mask.CreateTarget();
        _result = mask.CreateTarget();
        _image = new AlphaMaskEffect { Source = _colors, AlphaMask = mask.Mask };
        if (settings.ActiveLineLiftEnabled && settings.ActiveLineGlowOpacity > 0.01f)
        {
            _lineGlow = new GaussianBlurEffect
            {
                Source = _result,
                BlurAmount = (float)(settings.BaseFontSize * settings.ActiveLineGlowRatio),
                BorderMode = EffectBorderMode.Soft,
            };
            _lineGlowBounds = _lineGlow.GetBounds(device, Matrix3x2.Identity);
        }
        // 译文没有逐字时间，按整行宽度扫色；这里预存行内字形范围。
        var lineLeft = double.PositiveInfinity;
        var lineRight = double.NegativeInfinity;
        foreach (var glyph in line.Glyphs)
        {
            lineLeft = Math.Min(lineLeft, glyph.Bounds.X);
            lineRight = Math.Max(lineRight, glyph.Bounds.Right);
        }
        _lineLeft = double.IsFinite(lineLeft) ? lineLeft : _bounds.X;
        _lineWidth = double.IsFinite(lineRight) ? Math.Max(0, lineRight - lineLeft) : _bounds.Width;
        _progress = new double[line.Glyphs.Length];
        Array.Fill(_progress, double.NaN);
        if (_progress.Length > 0) _sweep = new CanvasLinearGradientBrush(device, played, unplayed);
    }

    public float Dpi { get; }

    private void PrepareNextGlow(LyricsLineLayout line)
    {
        // 首次扫色前复用颜色层裁出长音字，避免为发光另分配一张整行纹理。
        if (_glows.Count == 0)
        {
            using var paint = _colors.CreateDrawingSession();
            paint.Clear(_played);
        }
        var device = line.GlyphMask!.Device;
        var syllable = line.LongSyllables[_glows.Count];
        var glyphIndex = Array.IndexOf(line.Glyphs, syllable.Glyph);
        var region = syllable.Bounds;
        var cropped = new CanvasRenderTarget(device, (float)Math.Max(1, region.Width),
            (float)Math.Max(1, region.Height), Dpi);
        using (var session = cropped.CreateDrawingSession())
        {
            session.Clear(Color.FromArgb(0, 0, 0, 0));
            session.DrawImage(_image, (float)(_bounds.Left - region.X), (float)(_bounds.Top - region.Y));
        }
        var glow = new GaussianBlurEffect
        {
            Source = cropped,
            BlurAmount = (float)(_settings.BaseFontSize * _settings.LongSyllableGlowRatio),
            BorderMode = EffectBorderMode.Soft,
            CacheOutput = true,
        };
        syllable.Brush ??= new CanvasLinearGradientBrush(device, _played, _unplayed);
        syllable.Layout.SetBrush(0, syllable.CharCount, syllable.Brush);
        _glows.Add((glyphIndex, cropped, glow, glow.GetBounds(device, Matrix3x2.Identity), syllable));
    }

    public bool PrewarmStep(LyricLine text, LyricsLineLayout line, bool wordByWord)
    {
        if (_painted) return false;
        if (_glows.Count < line.LongSyllables.Length) PrepareNextGlow(line);
        else UpdateImage(text, line, text.Start, wordByWord, text.IsTranslation ? 0 : null);
        return true;
    }

    private void UpdateImage(LyricLine text, LyricsLineLayout line, TimeSpan position, bool wordByWord,
        double? lineProgress)
    {
        var changed = !_painted;
        for (var index = 0; index < line.Glyphs.Length; index++)
        {
            var glyph = line.Glyphs[index];
            var progress = lineProgress.HasValue
                ? LyricMotionMath.GlyphProgress(lineProgress.Value,
                    glyph.Bounds.X - _lineLeft, glyph.Bounds.Width, _lineWidth)
                : wordByWord && glyph.Syllable >= 0 && glyph.Syllable < text.Syllables.Count
                    ? LyricMotionMath.GlyphProgress(text.Syllables[glyph.Syllable].ProgressAt(position),
                        glyph.Offset, glyph.Bounds.Width, glyph.TotalWidth)
                    : 1;
            if (_progress[index] == progress) continue;
            _progress[index] = progress;
            changed = true;
        }
        if (changed)
        {
            using (var paint = _colors.CreateDrawingSession())
            {
                paint.Clear(wordByWord ? _unplayed : _played);
                paint.Antialiasing = CanvasAntialiasing.Aliased;
                paint.Blend = CanvasBlend.Copy;
                paint.Transform = Matrix3x2.CreateTranslation((float)-_bounds.X, (float)-_bounds.Y);
                for (var index = 0; index < line.Glyphs.Length; index++)
                {
                    var region = line.Glyphs[index].Bounds;
                    if (region.Width <= 0 || region.Height <= 0) continue;
                    // 只有扫色边界内的字需要渐变，其余字直接用端点颜色。
                    var progress = _progress[index];
                    if (progress <= 0 || progress >= 1)
                    {
                        paint.FillRectangle(region, progress <= 0 ? _unplayed : _played);
                        continue;
                    }
                    SetSweep(_sweep!, region, progress);
                    paint.FillRectangle(region, _sweep!);
                }
                // 正在缩放/上浮的长音字由独立排版绘制，先从主纹理里挖掉，避免原位留下重影。
                // 整个过程都在 changed 里，挖孔集合与当前进度一一对应。
                foreach (var (glyphIndex, _, _, _, _) in _glows)
                {
                    if (glyphIndex < 0) continue;
                    if (!(Math.Sin(Math.PI * _progress[glyphIndex]) > 0.01)) continue;
                    var region = line.Glyphs[glyphIndex].Bounds;
                    paint.FillRectangle(region, Color.FromArgb(0, 0, 0, 0));
                }
            }
            // 高亮也先提交成与未唱层相同 DPI、相同原点的位图，再进行窗口坐标变换。
            using (var paint = _result.CreateDrawingSession())
            {
                paint.Clear(Color.FromArgb(0, 0, 0, 0));
                paint.DrawImage(_image);
            }
            _painted = true;
        }
    }

    public void Draw(CanvasDrawingSession session, LyricLine text, LyricsLineLayout line,
        TimeSpan position, bool wordByWord, double? lineProgress = null)
    {
        // 跳转可能直接命中尚未预热完的行。
        while (_glows.Count < line.LongSyllables.Length) PrepareNextGlow(line);
        UpdateImage(text, line, position, wordByWord, lineProgress);
        foreach (var (glyphIndex, _, glow, glowBounds, _) in _glows)
        {
            if (glyphIndex < 0) continue;
            var pulse = Math.Sin(Math.PI * _progress[glyphIndex]);
            if (!(pulse > 0.01)) continue;
            var region = line.Glyphs[glyphIndex].Bounds;
            var previous = session.Transform;
            session.Transform = LiftTransform(region, pulse) * previous;
            // 图层收在模糊输出自己的范围内：既保住光晕，又不会像不带矩形的 CreateLayer
            // 那样每帧按整块表面开中间位图。
            var layerBounds = new Rect(region.X + glowBounds.X, region.Y + glowBounds.Y,
                Math.Max(1, glowBounds.Width), Math.Max(1, glowBounds.Height));
            using (session.CreateLayer((float)(pulse * 0.55), layerBounds))
                session.DrawImage(glow, (float)region.X, (float)region.Y);
            session.Transform = previous;
        }
        if (_lineGlow is not null)
        {
            var glowLayerBounds = new Rect(
                _bounds.X + _lineGlowBounds.X,
                _bounds.Y + _lineGlowBounds.Y,
                Math.Max(1, _lineGlowBounds.Width),
                Math.Max(1, _lineGlowBounds.Height));
            using (session.CreateLayer(_settings.ActiveLineGlowOpacity, glowLayerBounds))
                session.DrawImage(_lineGlow, (float)_bounds.X, (float)_bounds.Y);
        }
        session.DrawImage(_result, (float)_bounds.X, (float)_bounds.Y);
        foreach (var (glyphIndex, _, _, _, syllable) in _glows)
        {
            if (glyphIndex < 0) continue;
            var progress = _progress[glyphIndex];
            var pulse = Math.Sin(Math.PI * progress);
            if (!(pulse > 0.01)) continue;
            DrawLiftedSyllable(session, syllable, progress, pulse);
        }
    }

    /// <summary>长音字的缩放与上浮按进度起伏，唱完落回原位。</summary>
    private Matrix3x2 LiftTransform(Rect bounds, double pulse)
    {
        var center = new Vector2((float)(bounds.X + bounds.Width / 2), (float)(bounds.Y + bounds.Height / 2));
        var scale = 1 + (_settings.LongSyllableScale - 1) * pulse;
        var lift = -_settings.BaseFontSize * _settings.FloatRatio * pulse;
        return Matrix3x2.CreateScale((float)scale, center)
            * Matrix3x2.CreateTranslation(0, (float)lift);
    }

    private void SetSweep(CanvasLinearGradientBrush brush, Rect bounds, double progress)
    {
        var feather = Math.Max(1, bounds.Width * _featherRatio);
        var edge = bounds.X - feather / 2 + progress * (bounds.Width + feather);
        brush.StartPoint = new Vector2((float)(edge - feather / 2), 0);
        brush.EndPoint = new Vector2((float)(edge + feather / 2), 0);
    }

    private void DrawLiftedSyllable(CanvasDrawingSession session, LyricsLongSyllable syllable,
        double progress, double pulse)
    {
        if (syllable.Brush is not { } brush) return;
        var bounds = syllable.Bounds;
        SetSweep(brush, bounds, progress);
        var previous = session.Transform;
        session.Transform = LiftTransform(bounds, pulse) * previous;
        var origin = syllable.Layout.LayoutBounds;
        session.DrawTextLayout(syllable.Layout, (float)(bounds.X - origin.X), (float)(bounds.Y - origin.Y), _played);
        session.Transform = previous;
    }

    public void Dispose()
    {
        foreach (var (_, image, glow, _, _) in _glows)
        {
            glow.Dispose();
            image.Dispose();
        }
        _sweep?.Dispose();
        _lineGlow?.Dispose();
        _image.Dispose();
        _colors.Dispose();
        _result.Dispose();
    }
}
