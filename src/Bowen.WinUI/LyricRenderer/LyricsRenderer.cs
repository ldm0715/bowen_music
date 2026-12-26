using System.Numerics;
using Bowen.Core.Models;
using Bowen.Core.Models.Lyrics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Windows.Foundation;
using Windows.UI;

namespace Bowen.WinUI.LyricRenderer;

/// <summary>全屏歌词：稳定焦点、逐句弹簧滚动、连续字形渐变和长音发光。</summary>
internal sealed class LyricsRenderer(LyricsRenderSettings settings, ILogger<LyricsRenderer>? logger = null)
{
    private readonly ILogger<LyricsRenderer> _logger = logger ?? NullLogger<LyricsRenderer>.Instance;
    private readonly LyricsScrollAnimator _scroll = new();
    private LyricsDeviceResources? _device;
    private CanvasDevice? _creator;
    private LyricDocument _document = LyricDocument.Empty;
    private bool _layoutDirty = true;
    private readonly LinkedList<CachedLayout> _layouts = new();
    private bool _maskDirty = true;
    private double _width, _height;
    private float _dpi = 96;
    private double? _browseTarget;
    private TimeSpan _browseUntil;
    private double? _pointerY;
    private int _focusIndex = -1;
    private TimeSpan _position, _lastFrame;
    private long _lastJump = -1;
    private double[] _scales = [];
    private double[] _scaleVelocities = [];
    private readonly object _hitRectGate = new();
    private Rect[] _hitRects = [];
    private Rect[] _nextHitRects = [];
    private bool _scaleAnimating;
    private double[] _centers = [];
    private CanvasLinearGradientBrush? _edgeBrush;
    // 当前句若紧跟译文，译文跟随原文的演唱进度扫色。
    private bool _hasTranslation;
    private double _translationProgress;
    private LyricGap? _gap;
    private Vector3 _dotOpacities;
    private bool _dotsAnimating;
    private Color _played = Color.FromArgb(242, 255, 255, 255);
    // 当前行未唱文字的基准白；实际透明度在绘制时乘 InactiveLineOpacity，
    // 与未播放行保持一致，避免一行变成当前行时反而变暗。
    private Color _unplayed = Color.FromArgb(242, 255, 255, 255);

    // 未播放行固定用白色。高亮色只作用于当前行，不能让整首歌词跟着染色。
    private static readonly Color InactiveTextColor = Color.FromArgb(242, 255, 255, 255);

    // 选中底与侧栏一致：SelectionPillBrush 深色值 #1AFFFFFF + ControlCornerRadius 6。
    // 歌词页固定 RequestedTheme="Dark"，所以只用深色那一档。
    private static readonly Color SelectionPillColor = Color.FromArgb(0x1A, 255, 255, 255);
    private const float SelectionPillCornerRadius = 6;
    public int CurrentIndex { get; private set; } = -1;
    public bool IsBrowsing => _browseTarget.HasValue;

    public void SetDpi(float dpi)
    {
        if (Math.Abs(_dpi - dpi) < 0.1) return;
        _dpi = dpi;
        _maskDirty = true;
    }

    public void ScrollBy(double delta, TimeSpan now)
    {
        if (_device?.Snapshot is not { Count: > 0 } snapshot || _scroll.Count != snapshot.Count) return;
        var anchor = Math.Clamp(CurrentIndex, 0, snapshot.Count - 1);
        var focusY = _height * settings.PlayingLineTopOffsetFactor;
        var verticalOffset = VerticalOffsetPixels;
        var minimum = snapshot.UnitCenters[0] - focusY - verticalOffset;
        var maximum = snapshot.UnitCenters[^1] - focusY - verticalOffset;
        _browseTarget = Math.Clamp((_browseTarget ?? _scroll.OffsetAt(anchor)) + delta, minimum, Math.Max(minimum, maximum));
        _browseUntil = now + TimeSpan.FromSeconds(4);
        _scroll.Retarget(_browseTarget.Value, anchor, stagger: false);
    }

    public void ResumeFollowing() => _browseUntil = TimeSpan.Zero;

    public void SetPointerY(double? pointerY, TimeSpan now)
    {
        _pointerY = pointerY;
        if (IsBrowsing && pointerY.HasValue) _browseUntil = now + TimeSpan.FromSeconds(4);
    }

    public int LineIndexAt(double y)
    {
        lock (_hitRectGate)
        {
            for (var i = 0; i < _hitRects.Length; i++)
                if (_hitRects[i].Height > 0 && y >= _hitRects[i].Top && y <= _hitRects[i].Bottom) return i;
            return -1;
        }
    }

    public void RebuildDeviceResources(CanvasDevice device)
    {
        Dispose();
        _creator = device;
        _device = new LyricsDeviceResources(device, settings);
        _layoutDirty = _maskDirty = true;
    }

    public void SetColors(Color played, Color unplayed)
    {
        if (_played == played && _unplayed == unplayed) return;
        _played = played;
        _unplayed = unplayed;

        // 颜色只影响当前行的活动层与长音发光，未播放行固定白色。
        // 不重排整份文档，只释放活动层缓存，下一帧按新颜色重建。
        if (_device?.Snapshot is { } snapshot)
        {
            foreach (var line in snapshot.Lines) line.ReleaseActiveResources();
        }
    }

    /// <summary>改已唱部分的高亮色。未唱部分保持白色半透明。</summary>
    public void SetPlayedColor(Color played) => SetColors(played, _unplayed);

    /// <summary>改行距。0 合法：文本自身行高仍由 LineHeight 提供，不会重叠。</summary>
    public void SetLineGap(double lineGap)
    {
        lineGap = double.IsFinite(lineGap)
            ? Math.Clamp(lineGap, LyricsSettings.MinimumLineGap, LyricsSettings.MaximumLineGap)
            : LyricsSettings.DefaultLineGap;
        if (Math.Abs(settings.LineGap - lineGap) < 0.01) return;
        settings.LineGap = lineGap;
        _layoutDirty = true;
    }

    /// <summary>改译文大小。字号参与排版，整份重排。</summary>
    public void SetTranslationFontScale(double scale)
    {
        scale = double.IsFinite(scale) && scale > 0
            ? Math.Clamp(scale, LyricsSettings.MinimumTranslationFontScale, LyricsSettings.MaximumTranslationFontScale)
            : LyricsSettings.DefaultTranslationFontScale;
        if (Math.Abs(settings.TranslationFontScale - scale) < 0.001) return;
        settings.TranslationFontScale = scale;
        _layoutDirty = true;
    }

    /// <summary>改译文与原文的间距。间距参与排版，整份重排。</summary>
    public void SetTranslationLineGap(double gap)
    {
        gap = double.IsFinite(gap)
            ? Math.Clamp(gap, LyricsSettings.MinimumTranslationLineGap, LyricsSettings.MaximumTranslationLineGap)
            : LyricsSettings.DefaultTranslationLineGap;
        if (Math.Abs(settings.TranslationLineGap - gap) < 0.01) return;
        settings.TranslationLineGap = gap;
        _layoutDirty = true;
    }

    /// <summary>切换译文同步高亮。只改绘制方式，不重排。</summary>
    public void SetSyncTranslationHighlight(bool enabled)
    {
        settings.SyncTranslationHighlight = enabled;
    }

    /// <summary>切换当前行高亮浮起与柔和辉光。释放活动层缓存，不重排文档。</summary>
    public void SetActiveLineLift(bool enabled)
    {
        if (settings.ActiveLineLiftEnabled == enabled) return;
        settings.ActiveLineLiftEnabled = enabled;
        if (_device?.Snapshot is { } snapshot)
        {
            foreach (var line in snapshot.Lines) line.ReleaseActiveResources();
        }
    }

    /// <summary>改视口边缘模糊范围。只影响绘制，不重排。</summary>
    public void SetEdgeBlurRatio(double ratio)
    {
        ratio = double.IsFinite(ratio)
            ? Math.Clamp(ratio, LyricsSettings.MinimumEdgeBlurRatio, LyricsSettings.MaximumEdgeBlurRatio)
            : LyricsSettings.DefaultEdgeBlurRatio;
        if (Math.Abs(settings.EdgeBlurRatio - ratio) < 0.001) return;
        settings.EdgeBlurRatio = ratio;
    }

    /// <summary>改未高亮歌词不透明度。只重画未播放行，不重排。</summary>
    /// <remarks>
    /// 未播放行的像素按旧不透明度烤进了 <c>PlainImage</c> / <c>BlurredImage</c>，
    /// 必须丢弃它们让下一帧按新值重画；字形遮罩与排版不受影响。
    /// </remarks>
    public void SetInactiveLineOpacity(double opacity)
    {
        opacity = double.IsFinite(opacity) && opacity > 0
            ? Math.Clamp(opacity, LyricsSettings.MinimumInactiveLineOpacity, LyricsSettings.MaximumInactiveLineOpacity)
            : LyricsSettings.DefaultInactiveLineOpacity;
        if (Math.Abs(settings.InactiveLineOpacity - opacity) < 0.001) return;
        settings.InactiveLineOpacity = opacity;

        if (_device?.Snapshot is { } snapshot)
        {
            foreach (var line in snapshot.Lines)
            {
                line.PlainImage?.Dispose();
                line.PlainImage = null;
                line.BlurredImage?.Dispose();
                line.BlurredImage = null;
                line.BlurredAmount = -1;

                // 当前行未唱部分的颜色也烤进了 ActiveImage，一起丢弃让下一帧按新透明度重建。
                line.ActiveImage?.Dispose();
                line.ActiveImage = null;
            }
        }
    }

    /// <summary>改横向对齐。文字排版与绘制原点都要跟着变，整份文档重排。</summary>
    public void SetAlignment(LyricsAlignment alignment)
    {
        if (!Enum.IsDefined(alignment)) alignment = LyricsAlignment.Left;
        if (settings.Alignment == alignment) return;
        settings.Alignment = alignment;
        _layoutDirty = true;
    }

    /// <summary>改水平偏移，占歌词区域宽度的百分比。偏移后收缩可用排版宽度以自动换行。</summary>
    public void SetHorizontalOffsetPercent(double percent)
    {
        percent = double.IsFinite(percent)
            ? Math.Clamp(percent, LyricsSettings.MinimumHorizontalOffsetPercent, LyricsSettings.MaximumHorizontalOffsetPercent)
            : LyricsSettings.DefaultOffsetPercent;
        if (Math.Abs(settings.HorizontalOffsetPercent - percent) < 0.01) return;
        settings.HorizontalOffsetPercent = percent;
        _layoutDirty = true;
    }

    /// <summary>改垂直偏移，占歌词区域高度的百分比。下一帧重新对齐滚动目标。</summary>
    public void SetVerticalOffsetPercent(double percent)
    {
        percent = double.IsFinite(percent)
            ? Math.Clamp(percent, LyricsSettings.MinimumVerticalOffsetPercent, LyricsSettings.MaximumVerticalOffsetPercent)
            : LyricsSettings.DefaultOffsetPercent;
        if (Math.Abs(settings.VerticalOffsetPercent - percent) < 0.01) return;
        settings.VerticalOffsetPercent = percent;

        // 调整版式时回到跟随状态，避免浏览位置压住新的偏移。
        if (IsBrowsing)
        {
            _browseTarget = null;
            _browseUntil = TimeSpan.Zero;
        }
    }

    public void SetDocument(LyricDocument document)
    {
        if (ReferenceEquals(_document, document)) return;
        _document = document;
        _layoutDirty = true;
        _lastJump = -1;
    }

    public void SetFontSize(double fontSize)
    {
        fontSize = double.IsFinite(fontSize)
            ? Math.Clamp(fontSize, LyricsSettings.MinimumFontSize,
                Math.Max(LyricsSettings.MaximumFullscreenFontSize, LyricsSettings.MaximumMaximizedFontSize))
            : LyricsSettings.DefaultFontSize;
        if (Math.Abs(settings.BaseFontSize - fontSize) < 0.5) return;
        settings.BaseFontSize = fontSize;
        _layoutDirty = true;
    }

    /// <summary>切换字体：改设置并标记整份文档重排。渲染线程内调用。</summary>
    public void SetFontFamily(string fontFamily)
    {
        fontFamily = string.IsNullOrWhiteSpace(fontFamily) ? LyricsRenderSettings.Default.FontFamily : fontFamily.Trim();
        if (string.Equals(settings.FontFamily, fontFamily, StringComparison.Ordinal)) return;
        settings.FontFamily = fontFamily;
        _layoutDirty = true;
    }

    public void SetViewport(double width, double height)
    {
        if (Math.Abs(width - _width) > 0.5) _layoutDirty = true;
        if (Math.Abs(width - _width) > 0.5 || Math.Abs(height - _height) > 0.5) _maskDirty = true;
        _width = width;
        _height = height;
    }

    public bool IsMotionAnimating => _scroll.IsAnimating || _scaleAnimating;
    public bool IsTransitionNear { get; private set; }

    public bool NeedsContinuousFrames(bool playing)
    {
        if (IsMotionAnimating || (playing && IsTransitionNear)) return true;
        if (_gap.HasValue) return playing && !IsBrowsing && _dotsAnimating;
        var snapshot = _device?.Snapshot;
        if (!playing || IsBrowsing || _document.Kind != LyricKind.WordByWord
            || snapshot is not { Count: > 0 } || CurrentIndex < 0 || CurrentIndex >= snapshot.Count) return false;
        var line = _document.Lines[CurrentIndex];
        // 译文没有自己的逐字时间，整段演唱窗口内都要连续出帧，否则扫色会在音节间隙里冻住。
        if (_position >= line.Start && _position < line.SpeechEnd()
            && settings.SyncTranslationHighlight
            && snapshot.UnitHasTranslation[snapshot.UnitOfLine[CurrentIndex]])
            return true;
        foreach (var syllable in line.Syllables)
            if (syllable.Duration > TimeSpan.Zero && _position >= syllable.Start && _position < syllable.End) return true;
        return false;
    }

    public bool Update(TimeSpan position, TimeSpan now, long jumpCount)
    {
        var previousPosition = _position;
        var previousIndex = CurrentIndex;
        var wasBrowsing = IsBrowsing;
        var changed = _layoutDirty || _maskDirty;
        _position = LyricMotionMath.AdvanceHighlight(_position, position, _lastJump != jumpCount);
        var rebuilt = EnsureLayout();
        if (_device?.Snapshot is not { Count: > 0 } snapshot || _height <= 0)
        {
            IsTransitionNear = false;
            _gap = null;
            CurrentIndex = -1;
            _scaleAnimating = false;
            if (_scroll.Count > 0) _scroll.Reset([], [], [], 0);
            EnsureMask();
            return changed;
        }
        var current = Math.Max(0, snapshot.Document.IndexOfLineAt(_position));
        // 原文与译文时间戳相同，二分查找取文档里靠后的一行；译文可能在原文之后，
        // 不归到原文行就会把译文自己当成当前行整行染色。
        current = snapshot.SourceOfLine[current];
        // 锚点对齐整个滚动单元的中心：双行歌词绕焦点线居中，单行时与行中心相同。
        // 垂直偏移按歌词区域高度换算成 DIP，叠加在焦点线上。
        var focusY = _height * settings.PlayingLineTopOffsetFactor;
        var verticalOffset = VerticalOffsetPixels;
        var wasAnimating = IsMotionAnimating;
        var seconds = _lastFrame == default ? 1.0 / 60 : Math.Clamp((now - _lastFrame).TotalSeconds, 0, 1);
        _lastFrame = now;
        var reset = rebuilt || _lastJump != jumpCount || _scroll.Count != snapshot.Count;
        if (reset || now >= _browseUntil) _browseTarget = null;

        var previousGap = _gap;
        _gap = IsBrowsing ? null : LyricGap.At(snapshot.Document, current, _position);
        IsTransitionNear = !IsBrowsing && LyricRefreshSchedule.IsTransitionNear(_document, current, _position, _gap);
        var start = snapshot.Document.Lines[current].Start;
        changed |= previousPosition < start && _position >= start;
        changed |= previousGap != _gap;
        var dots = Vector3.Zero;
        var anchor = _gap?.NextLine ?? current;
        var unit = snapshot.UnitOfLine[anchor];
        var target = snapshot.UnitCenters[unit] - focusY - verticalOffset;
        var gapBeforeUnit = -1;
        var gapHeight = 0.0;
        // 临近开唱先收起圆点，让下一句滑到焦点，仍按原时间戳开始高亮。
        if (_gap is { } gap && gap.ShowDotsAt(_position))
        {
            gapBeforeUnit = unit;
            var rowHeight = settings.BaseFontSize * settings.LineHeight;
            gapHeight = rowHeight + settings.LineGap;
            target = snapshot.UnitTops[unit] - rowHeight / 2 - settings.LineGap - focusY - verticalOffset;
            for (var dot = 0; dot < 3; dot++) dots[dot] = (float)gap.DotOpacity(dot, _position);
        }
        _dotsAnimating = dots != _dotOpacities;
        _dotOpacities = dots;
        changed |= _dotsAnimating;

        if (reset)
        {
            _scroll.Reset(snapshot.UnitOfLine, snapshot.UnitTops, snapshot.UnitHeights, target, gapBeforeUnit, gapHeight);
            _lastJump = jumpCount;
        }
        else if (!IsBrowsing)
        {
            _scroll.Retarget(target, anchor, gapBeforeUnit: gapBeforeUnit, gapHeight: gapHeight);
        }
        CurrentIndex = current;
        // 从静止/休眠刚起步的新动画不把休眠累积的间隔灌进弹簧，防止首帧跳变并吞掉错峰延迟。
        var stepSeconds = !wasAnimating && seconds > 1.0 / 60 ? 1.0 / 120 : seconds;
        _scroll.Update(stepSeconds);
        var centers = _centers;
        for (var index = 0; index < snapshot.Count; index++)
            centers[index] = snapshot.Tops[index] + snapshot.Lines[index].Height / 2 - _scroll.OffsetAt(index);
        _focusIndex = IsBrowsing
            ? LyricMotionMath.NearestLine(centers, focusY + verticalOffset)
            : current;
        var rects = _nextHitRects;
        _scaleAnimating = false;
        var activeScale = settings.ActiveLineLiftEnabled ? settings.ActiveLineLiftScale : settings.CurrentLineScale;
        for (var i = 0; i < snapshot.Count; i++)
        {
            // 浏览时不放大任何行：焦点只归鼠标，行本身不再承担强调。
            var active = !IsBrowsing && !_gap.HasValue && i == current && _position >= snapshot.Document.Lines[i].Start;
            var scaleTarget = active ? activeScale : settings.InactiveLineScale;
            var previousScale = _scales[i];
            (_scales[i], _scaleVelocities[i]) = LyricMotionMath.AdvanceSpring(
                _scales[i], _scaleVelocities[i], scaleTarget, stepSeconds, 16, 1);
            if (Math.Abs(_scales[i] - scaleTarget) < 0.0001 && Math.Abs(_scaleVelocities[i]) < 0.0001)
                (_scales[i], _scaleVelocities[i]) = (scaleTarget, 0);
            else _scaleAnimating = true;
            changed |= previousScale != _scales[i];
            var height = snapshot.Lines[i].Height;
            var top = snapshot.Tops[i] - _scroll.OffsetAt(i);
            rects[i] = new Rect(0, top + height * (1 - _scales[i]) / 2 - settings.LineGap / 2,
                _width, height * _scales[i] + settings.LineGap);
        }
        // 点击使用这一帧各行的实际位置。
        lock (_hitRectGate) Array.Copy(rects, _hitRects, rects.Length);
        // 包含音节结束的最后一帧；跨过短音节或停在间隙也要提交正确的颜色。
        if (!IsBrowsing && _document.Kind == LyricKind.WordByWord && previousPosition != _position)
            foreach (var syllable in _document.Lines[current].Syllables)
                if (syllable.ProgressAt(previousPosition) != syllable.ProgressAt(_position)) { changed = true; break; }
        // 译文跟读原文的整句进度：进度每帧变化都要提交，否则行内没有音节可触发重绘。
        var hadTranslation = _hasTranslation;
        var previousTranslationProgress = _translationProgress;
        _hasTranslation = !IsBrowsing && !_gap.HasValue && current >= 0
            && snapshot.UnitHasTranslation[snapshot.UnitOfLine[current]];
        _translationProgress = _hasTranslation
            ? TranslationProgress(snapshot.Document.Lines[current], _position)
            : 0;
        if (_hasTranslation != hadTranslation
            || (_hasTranslation && _translationProgress != previousTranslationProgress))
            changed = true;
        return changed || rebuilt || _scroll.HasMoved || current != previousIndex || wasBrowsing != IsBrowsing;
    }

    public bool Draw(CanvasDrawingSession session)
    {
        if (_creator is null || _device?.Snapshot is not { Count: > 0 } snapshot || _height <= 0) return false;
        EnsureMask();
        var hovered = _pointerY.HasValue ? LineIndexAt(_pointerY.Value) : -1;
        // 选中底按「句」铺：鼠标划过原文或译文，整句（原文 + 译文）一起被包住。
        // 非浏览时播放中的那一句本身已有逐字扫色，不再叠底。
        var selectedUnit = -1;
        if (hovered >= 0)
        {
            selectedUnit = snapshot.UnitOfLine[hovered];
            var activeUnit = !IsBrowsing && !_gap.HasValue && CurrentIndex >= 0 && CurrentIndex < snapshot.Count
                && _position >= snapshot.Document.Lines[CurrentIndex].Start
                ? snapshot.UnitOfLine[CurrentIndex]
                : -1;
            if (!IsBrowsing && selectedUnit == activeUnit) selectedUnit = -1;
        }
        var pillDrawn = false;
        var previousTransform = session.Transform;
        var originX = TextOriginX;
        var currentUnit = !IsBrowsing && CurrentIndex >= 0 && CurrentIndex < snapshot.Count
            ? snapshot.UnitOfLine[CurrentIndex]
            : -1;
        var createdResources = false;
        using (session.CreateLayer(_edgeBrush!))
        {
            for (var index = 0; index < snapshot.Count; index++)
            {
                var line = snapshot.Lines[index];
                var top = snapshot.Tops[index] - _scroll.OffsetAt(index);
                var lineUnit = snapshot.UnitOfLine[index];
                // 上一句留到提交后分行释放。连续跳句时仍限制缓存范围。
                if (line.ActivePrepared && (IsBrowsing || Math.Abs(lineUnit - currentUnit) > 1))
                    line.ReleaseActiveResources();
                // 只保留视口附近的纹理；已经播放过的行不会累积整首歌的 GPU 位图和长音缓存。
                if (top + line.Height < -settings.BaseFontSize || top > _height + settings.BaseFontSize)
                {
                    var margin = settings.BaseFontSize * settings.ViewportMarginLines;
                    if (line.GlyphMask is not null && (top + line.Height < -margin || top > _height + margin))
                        line.ReleaseDrawingResources();
                    continue;
                }
                createdResources |= EnsurePlainImage(line);
                var active = !_gap.HasValue && index == CurrentIndex && _position >= snapshot.Document.Lines[index].Start;
                // 译文紧跟在原文后面，跟着当前句一起扫色，避免被误认成下一句。
                // 不能要求位置已到译文行行首：译文的时间戳借的是下一句原文的行首，
                // 原文演唱期间它自己的 Start 还没到。
                var translation = !active && !IsBrowsing && _hasTranslation
                    && settings.SyncTranslationHighlight
                    && snapshot.Document.Lines[index].IsTranslation
                    && snapshot.SourceOfLine[index] == CurrentIndex;
                var layoutWidth = EffectiveLayoutWidth;
                var scaleOriginX = settings.Alignment switch
                {
                    LyricsAlignment.Center => originX + (float)(layoutWidth / 2),
                    LyricsAlignment.Right => originX + (float)layoutWidth,
                    _ => originX,
                };
                var center = new Vector2(scaleOriginX, (float)(top + line.Height / 2));
                var liftY = 0f;
                if (settings.ActiveLineLiftEnabled && _scales[index] > settings.InactiveLineScale)
                {
                    var span = Math.Max(0.001, settings.ActiveLineLiftScale - settings.InactiveLineScale);
                    var liftFactor = Math.Clamp((_scales[index] - settings.InactiveLineScale) / span, 0, 1);
                    liftY = (float)(settings.ActiveLineLiftPixels * liftFactor);
                }
                session.Transform = Matrix3x2.CreateTranslation(originX, (float)top - liftY)
                    * Matrix3x2.CreateScale((float)_scales[index], center) * previousTransform;
                // 每句只铺一次底，覆盖单元内所有行；即使单元第一行被视口裁掉也照样铺。
                if (!pillDrawn && selectedUnit >= 0 && lineUnit == selectedUnit)
                {
                    DrawSelectionPill(session, snapshot, index);
                    pillDrawn = true;
                }
                if (active && !IsBrowsing)
                {
                    createdResources |= DrawActiveLine(session, snapshot, index, null);
                }
                else if (translation)
                {
                    createdResources |= DrawActiveLine(session, snapshot, index, _translationProgress);
                }
                else
                {
                    // 模糊按离视口边缘的距离算：中部保持清晰，接近上下边缘才逐渐模糊。
                    // 浏览时锚点行与鼠标悬停行始终清晰，方便拖到边缘后选句。
                    var blurAmount = IsBrowsing && (index == _focusIndex || index == hovered)
                        ? 0
                        : EdgeBlurAmount(top, line.Height);
                    if (blurAmount < 0.01)
                        session.DrawImage(line.PlainImage!, (float)line.GlyphMask!.Bounds.X, (float)line.GlyphMask.Bounds.Y);
                    else
                    {
                        createdResources |= EnsureBlurredImage(line, blurAmount);
                        var bounds = line.GlyphMask!.Bounds;
                        session.DrawImage(line.BlurredImage,
                            new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
                    }
                }
            }
            session.Transform = previousTransform;
            if (_dotOpacities != Vector3.Zero) DrawGapDots(session);
        }

        return createdResources;
    }

    private void DrawGapDots(CanvasDrawingSession session)
    {
        var (origin, width) = HorizontalLayoutBounds;
        var radius = (float)Math.Min(settings.BaseFontSize / 8, width / 8);
        var spacing = radius * 3;
        var center = settings.Alignment switch
        {
            LyricsAlignment.Center => origin + (float)width / 2,
            LyricsAlignment.Right => origin + (float)width - spacing - radius,
            _ => origin + spacing + radius,
        };
        var y = (float)(_height * settings.PlayingLineTopOffsetFactor + VerticalOffsetPixels);
        for (var dot = 0; dot < 3; dot++)
        {
            var color = WithOpacity(_played, _dotOpacities[dot]);
            session.FillCircle(center + (dot - 1) * spacing, y, radius, color);
        }
    }

    /// <summary>
    /// 结合对齐方式与水平偏移计算实际排版宽度与绘制起点，保证偏移后文字留在视口内并自动换行。
    /// </summary>
    private (float OriginX, double LayoutWidth) HorizontalLayoutBounds
    {
        get
        {
            var baseWidth = Math.Max(1, _width - 28);
            var dx = HorizontalOffsetPixels;
            var minWidth = Math.Min(baseWidth, Math.Max(1, settings.BaseFontSize * 2));
            return settings.Alignment switch
            {
                LyricsAlignment.Center => ComputeCenteredBounds(baseWidth, dx, minWidth),
                LyricsAlignment.Right => ComputeRightBounds(baseWidth, dx, minWidth),
                _ => ComputeLeftBounds(baseWidth, dx, minWidth),
            };
        }
    }

    private static (float OriginX, double LayoutWidth) ComputeLeftBounds(double baseWidth, double dx, double minWidth)
    {
        var originX = Math.Clamp(8.0 + dx, 8.0, Math.Max(8.0, 8.0 + baseWidth - minWidth));
        var width = Math.Max(minWidth, 8.0 + baseWidth - originX);
        return ((float)originX, width);
    }

    private static (float OriginX, double LayoutWidth) ComputeRightBounds(double baseWidth, double dx, double minWidth)
    {
        var rightEdge = Math.Clamp(20.0 + baseWidth + dx, 20.0 + minWidth, 20.0 + baseWidth);
        var width = Math.Max(minWidth, rightEdge - 20.0);
        return (20f, width);
    }

    private static (float OriginX, double LayoutWidth) ComputeCenteredBounds(double baseWidth, double dx, double minWidth)
    {
        var maxShift = Math.Max(0, (baseWidth - minWidth) / 2);
        var clampedDx = Math.Clamp(dx, -maxShift, maxShift);
        var width = Math.Max(minWidth, baseWidth - 2 * Math.Abs(clampedDx));
        var originX = 14.0 + baseWidth / 2 + clampedDx - width / 2;
        return ((float)originX, width);
    }

    /// <summary>实际绘制原点。</summary>
    private float TextOriginX => HorizontalLayoutBounds.OriginX;

    /// <summary>扣除水平偏移后可用于排版的宽度。</summary>
    private double EffectiveLayoutWidth => HorizontalLayoutBounds.LayoutWidth;

    private double HorizontalOffsetPixels => _width * settings.HorizontalOffsetPercent / 100.0;

    private double VerticalOffsetPixels => _height * settings.VerticalOffsetPercent / 100.0;

    /// <summary>整句铺底：横向占满歌词列，纵向覆盖整个滚动单元加半个行距。</summary>
    private void DrawSelectionPill(CanvasDrawingSession session, LyricsLayoutSnapshot snapshot, int lineIndex)
    {
        // 底块始终铺满歌词列，不跟随文字的水平偏移；局部 x 抵消当前绘制原点的平移。
        var unit = snapshot.UnitOfLine[lineIndex];
        var unitTop = snapshot.UnitTops[unit] - snapshot.Tops[lineIndex];
        session.FillRoundedRectangle(
            new Rect(-TextOriginX, unitTop - settings.LineGap / 2, (float)_width,
                snapshot.UnitHeights[unit] + settings.LineGap),
            SelectionPillCornerRadius, SelectionPillCornerRadius, SelectionPillColor);
    }

    private bool EnsurePlainImage(LyricsLineLayout line)
    {
        if (line.PlainImage is not null && line.GlyphMask?.Dpi == _dpi) return false;

        // 只有 DPI 变了才重建字形遮罩；改不透明度时遮罩可复用，只重画一次像素。
        if (line.GlyphMask?.Dpi != _dpi)
        {
            line.GlyphMask?.Dispose();
            line.GlyphMask = new LyricsLineGlyphMask(_creator!, line, _dpi);
        }

        line.PlainImage?.Dispose();
        line.PlainImage = line.GlyphMask.Paint(WithOpacity(InactiveTextColor, settings.InactiveLineOpacity));
        return true;
    }

    /// <summary>
    /// 按行中心离视口上下边缘的距离取模糊量：中间清晰，越靠近边缘越糊。
    /// </summary>
    /// <remarks>
    /// 结果是整数级。<b>不要用连续值</b>：滚动时同一行的边缘距离每帧都在变，
    /// 连续值会让每一行每帧都重建半分辨率位图与模糊效果，把缓存优势全丢掉。
    /// </remarks>
    private float EdgeBlurAmount(double top, double height)
    {
        var range = settings.EdgeBlurRatio * _height;
        if (range <= 1) return 0;

        var center = top + (height / 2);
        var edge = Math.Min(center, _height - center);
        var t = Math.Clamp(1 - (edge / range), 0, 1);

        // 在设定范围内线性加深模糊，避免靠近清晰区的几行取整后都变为零。
        return (float)Math.Round(t * settings.FarBlurAmount, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 生成远景模糊的半分辨率位图。模糊级变化时原地复用已有目标与效果对象，避免滚动期反复分配纹理。
    /// </summary>
    private bool EnsureBlurredImage(LyricsLineLayout line, float blurAmount)
    {
        const float scale = 0.5f;
        var targetDpi = _dpi * scale;
        if (line.BlurredImage is not null
            && Math.Abs(line.BlurredAmount - blurAmount) < 0.01
            && Math.Abs(line.BlurredImage.Dpi - targetDpi) < 0.1f)
            return false;
        if (line.PlainImage is not { } plain || line.GlyphMask is not { } mask || _device is null) return false;

        var target = line.BlurredImage;
        if (target is null || Math.Abs(target.Dpi - targetDpi) >= 0.1f)
        {
            target?.Dispose();
            var bounds = mask.Bounds;
            target = new CanvasRenderTarget(_creator!, (float)bounds.Width, (float)bounds.Height, targetDpi);
            line.BlurredImage = target;
        }

        var blur = _device.Blur;
        blur.Source = plain;
        blur.BlurAmount = blurAmount;
        try
        {
            using var session = target.CreateDrawingSession();
            session.Clear(Color.FromArgb(0, 0, 0, 0));
            session.DrawImage(blur);
        }
        finally
        {
            blur.Source = null;
        }
        line.BlurredAmount = blurAmount;
        return true;
    }

    private bool DrawActiveLine(CanvasDrawingSession session, LyricsLayoutSnapshot snapshot, int index,
        double? lineProgress)
    {
        var rendered = snapshot.Lines[index];
        var text = snapshot.Document.Lines[index];
        var wordByWord = snapshot.Document.Kind == LyricKind.WordByWord;
        var created = EnsureActivePrepared(rendered, text, wordByWord);
        created |= EnsureActiveImage(rendered);
        rendered.ActiveImage!.Draw(session, text, rendered, _position, wordByWord, lineProgress);
        return created;
    }

    private bool EnsureActivePrepared(LyricsLineLayout rendered, LyricLine text, bool wordByWord)
    {
        if (rendered.ActivePrepared) return false;
        if (wordByWord) _device!.LayoutEngine.PrepareGlyphs(_creator!, text, rendered);
        rendered.ActivePrepared = true;
        return true;
    }

    private bool EnsureActiveImage(LyricsLineLayout rendered)
    {
        if (rendered.ActiveImage is not null && rendered.ActiveImage.Dpi == _dpi) return false;
        rendered.ActiveImage?.Dispose();
        rendered.ActiveImage = new LyricsActiveLineImage(_creator!, rendered, settings,
            _played, WithOpacity(_unplayed, settings.InactiveLineOpacity), _dpi);
        return true;
    }

    /// <summary>
    /// 在提交后或静止时，每次只回收一行或准备一项绘制资源。
    /// </summary>
    public void MaintainCache()
    {
        if (IsBrowsing || _device?.Snapshot is not { Count: > 0 } snapshot || CurrentIndex < 0) return;
        var currentUnit = snapshot.UnitOfLine[CurrentIndex];
        for (var i = CurrentIndex - 1; i >= 0 && snapshot.UnitOfLine[i] >= currentUnit - 1; i--)
        {
            if (snapshot.UnitOfLine[i] == currentUnit || !snapshot.Lines[i].ActivePrepared) continue;
            snapshot.Lines[i].ReleaseActiveResources();
            return;
        }

        // 前奏期间 CurrentIndex 已指向第一句，先准备它自身。
        var nextUnit = _position < snapshot.Document.Lines[CurrentIndex].Start ? currentUnit : currentUnit + 1;
        if (nextUnit >= snapshot.UnitTops.Length) return;
        var wordByWord = snapshot.Document.Kind == LyricKind.WordByWord;
        var margin = settings.BaseFontSize * settings.ViewportMarginLines;
        for (var index = 0; index < snapshot.Count && snapshot.UnitOfLine[index] <= nextUnit; index++)
        {
            if (snapshot.UnitOfLine[index] != nextUnit) continue;
            var text = snapshot.Document.Lines[index];
            if (text.IsTranslation && !settings.SyncTranslationHighlight) continue;
            var line = snapshot.Lines[index];
            var top = snapshot.Tops[index] - _scroll.OffsetAt(index);
            // 与裁剪区对齐，避免超出 margin 的下一句被反复预热又立刻释放。
            if (top + line.Height < -margin || top > _height + margin) continue;
            if (EnsurePlainImage(line)) return;
            if (EnsureActivePrepared(line, text, wordByWord)) return;
            if (EnsureActiveImage(line)) return;
            if (line.ActiveImage!.PrewarmStep(text, line, wordByWord)) return;
        }

        var warmed = 0;
        for (var index = 0; index < snapshot.Count && warmed < 2; index++)
        {
            var line = snapshot.Lines[index];
            var top = snapshot.Tops[index] - _scroll.OffsetAt(index);
            if (top <= _height + settings.BaseFontSize || top > _height + margin) continue;
            warmed++;
            if (EnsurePlainImage(line)) return;
            var blurAmount = EdgeBlurAmount(top, line.Height);
            if (blurAmount > 0 && EnsureBlurredImage(line, blurAmount)) return;
        }
    }

    /// <summary>
    /// 译文跟读的整句进度：原文行首到最后一个音节结束，而不是到下一行行首。
    /// </summary>
    private static double TranslationProgress(LyricLine source, TimeSpan position)
    {
        var end = source.SpeechEnd();
        var span = end - source.Start;
        if (span <= TimeSpan.Zero) return position >= source.Start ? 1 : 0;
        return Math.Clamp((position - source.Start) / span, 0, 1);
    }

    private bool EnsureLayout()
    {
        if (!_layoutDirty || _creator is null || _device is null || _width <= 0) return false;
        var key = new LayoutKey(_document, EffectiveLayoutWidth, settings.BaseFontSize,
            settings.FontFamily, settings.Alignment, settings.LineGap,
            settings.TranslationFontScale, settings.TranslationLineGap);
        if (_device.Snapshot is { } previous)
            foreach (var line in previous.Lines) line.ReleaseDrawingResources();
        _device.Snapshot = null;
        for (var node = _layouts.First; node is not null;)
        {
            var next = node.Next;
            if (!ReferenceEquals(node.Value.Key.Document, _document))
            {
                _layouts.Remove(node);
                node.Value.Snapshot.Dispose();
            }
            node = next;
        }
        var cached = _layouts.First;
        while (cached is not null && cached.Value.Key != key) cached = cached.Next;
        if (cached is not null)
        {
            _layouts.Remove(cached);
            _layouts.AddFirst(cached);
            _device.Snapshot = cached.Value.Snapshot;
        }
        else
        {
            var snapshot = _device.LayoutEngine.Build(_creator, _document, key.Width);
            _layouts.AddFirst(new CachedLayout(key, snapshot));
            _device.Snapshot = snapshot;
            // 保留普通窗口、全屏和一个最近尺寸，反复切换无需重新排版整首歌。
            if (_layouts.Count > 3 && _layouts.Last is { } oldest)
            {
                _layouts.RemoveLast();
                oldest.Value.Snapshot.Dispose();
            }
        }
        _scales = new double[_device.Snapshot.Count];
        Array.Fill(_scales, settings.InactiveLineScale);
        _scaleVelocities = new double[_scales.Length];
        _centers = new double[_scales.Length];
        _nextHitRects = new Rect[_scales.Length];
        lock (_hitRectGate) _hitRects = new Rect[_scales.Length];
        _layoutDirty = false;
        _logger.LogInformation("全屏歌词排版：{Count} 行，字号 {FontSize:F1}，视口 {Width:F0}×{Height:F0}",
            _scales.Length, settings.BaseFontSize, _width, _height);
        return true;
    }

    private void EnsureMask()
    {
        if (!_maskDirty || _creator is null) return;
        _edgeBrush?.Dispose();
        _edgeBrush = new CanvasLinearGradientBrush(_creator, new CanvasGradientStop[]
        {
            new() { Position = 0, Color = Color.FromArgb(0, 255, 255, 255) },
            new() { Position = 0.08f, Color = Color.FromArgb(61, 255, 255, 255) },
            new() { Position = 0.12f, Color = Color.FromArgb(255, 255, 255, 255) },
            new() { Position = 0.88f, Color = Color.FromArgb(255, 255, 255, 255) },
            new() { Position = 0.92f, Color = Color.FromArgb(61, 255, 255, 255) },
            new() { Position = 1, Color = Color.FromArgb(0, 255, 255, 255) },
        }) { StartPoint = Vector2.Zero, EndPoint = new Vector2(0, (float)_height) };
        _maskDirty = false;
    }

    public void Dispose()
    {
        _edgeBrush?.Dispose();
        _edgeBrush = null;
        if (_device is not null) _device.Snapshot = null;
        foreach (var cached in _layouts) cached.Snapshot.Dispose();
        _layouts.Clear();
        _device?.Dispose();
        _device = null;
        _creator = null;
        lock (_hitRectGate) _hitRects = [];
        _nextHitRects = [];
        _lastFrame = default;
        _browseTarget = null;
        _pointerY = null;
        _focusIndex = -1;
        CurrentIndex = -1;
    }

    private sealed record LayoutKey(LyricDocument Document, double Width, double FontSize,
        string FontFamily, LyricsAlignment Alignment, double LineGap,
        double TranslationFontScale, double TranslationLineGap);
    private sealed record CachedLayout(LayoutKey Key, LyricsLayoutSnapshot Snapshot);

    private static Color WithOpacity(Color color, double opacity)
        => Color.FromArgb((byte)Math.Clamp(color.A * opacity, 0, 255), color.R, color.G, color.B);
}
