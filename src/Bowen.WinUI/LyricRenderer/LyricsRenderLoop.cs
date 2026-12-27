using System.Collections.Concurrent;
using System.Diagnostics;
using Bowen.Core.Models.Lyrics;
using Bowen.Core.Playback;
using Bowen.WinUI.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Composition;
using Microsoft.UI.Composition;
using Windows.Foundation;

namespace Bowen.WinUI.LyricRenderer;

/// <summary>歌词表面、排版和绘制由一个后台循环独占；UI 只发布最新输入，不等待绘制。</summary>
internal sealed class LyricsRenderLoop
{
    private static readonly TimeSpan ResizeDelay = TimeSpan.FromMilliseconds(120);
    private readonly CanvasDevice _device;
    private readonly CompositionGraphicsDevice _graphicsDevice;
    private readonly CompositionDrawingSurface _surface;
    private readonly LyricsRenderer _renderer;
    private readonly LyricsPlaybackClock _clock;
    private readonly ILogger _logger;
    private readonly Action<bool> _browsingChanged;
    private readonly Action _failed;
    private readonly Action _releaseGraphics;
    private readonly ConcurrentQueue<Action<LyricsRenderer>> _commands = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly object _lifetimeGate = new();
    private readonly AutoResetEvent _resume = new(false);
    private readonly Stopwatch _animationClock;
    private readonly bool _diagnostics = Environment.GetEnvironmentVariable("BODIAN_LYRICS_DIAGNOSTICS") == "1";
    private RenderInput _input = new(LyricDocument.Empty, 0, 0, 1, 40, 0);
    private int _paused = 1;
    private volatile bool _backgroundScrolling;
    private int _forceResize;
    private int _stopped;
    private int _dirty = 1;
    private bool _browsing;

    /// <summary>上一帧的文档。换歌时要让常驻设备归还旧文档留下的缓存。</summary>
    private object? _document;
    private double _width, _height, _scale, _fontSize = 40;
    private long _statsStarted, _previousDraw;
    private int _statsFrames;
    private double _statsDrawMilliseconds, _statsMaxMilliseconds, _statsMaxFrameInterval;
    private readonly List<double> _frameIntervals = new(650);
    private readonly List<double> _drawTimes = new(650);

    public LyricsRenderLoop(CanvasDevice device, CompositionGraphicsDevice graphicsDevice,
        CompositionDrawingSurface surface, LyricsPlaybackClock clock, Stopwatch animationClock, ILoggerFactory factory,
        Action<bool> browsingChanged, Action failed, Action releaseGraphics)
    {
        _device = device;
        _graphicsDevice = graphicsDevice;
        _surface = surface;
        _clock = clock;
        _animationClock = animationClock;
        _logger = factory.CreateLogger<LyricsRenderLoop>();
        _renderer = new LyricsRenderer(LyricsRenderSettings.Default, factory.CreateLogger<LyricsRenderer>());
        _browsingChanged = browsingChanged;
        _failed = failed;
        _releaseGraphics = releaseGraphics;
    }

    public void Start()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "Bowen lyrics renderer" };
        thread.Start();
    }
    public int LineIndexAt(double y) => _renderer.LineIndexAt(y);
    public void SetBackgroundScrolling(bool scrolling) => _backgroundScrolling = scrolling;
    public void Send(Action<LyricsRenderer> command)
    {
        lock (_lifetimeGate)
        {
            if (_stopped != 0) return;
            _commands.Enqueue(command);
            Invalidate();
        }
    }
    public void Invalidate()
    {
        lock (_lifetimeGate)
        {
            if (_stopped != 0) return;
            Volatile.Write(ref _dirty, 1);
            _resume.Set();
        }
    }
    public void SetDocument(LyricDocument document)
    {
        Volatile.Write(ref _input, _input with { Document = document });
        Invalidate();
    }
    public void SetViewport(double width, double height, double scale, double fontSize)
    {
        var input = _input;
        if (input.Width == width && input.Height == height && input.Scale == scale && input.FontSize == fontSize) return;
        Volatile.Write(ref _input, input with
        {
            Width = width, Height = height, Scale = scale, FontSize = fontSize,
            ResizeTimestamp = Stopwatch.GetTimestamp(),
        });
        Invalidate();
    }

    public void SetPaused(bool paused)
    {
        if (!paused) Volatile.Write(ref _forceResize, 1);
        Volatile.Write(ref _paused, paused ? 1 : 0);
        Invalidate();
    }

    public void Stop()
    {
        lock (_lifetimeGate)
        {
            if (_stopped != 0) return;
            _stopped = 1;
            _stop.Cancel();
        }
    }

    private void Run()
    {
        try
        {
            _renderer.RebuildDeviceResources(_device);
            using var timer = new FramePacer(120, _stop.Token.WaitHandle);
            WaitHandle[] wakeHandles = [_stop.Token.WaitHandle, _resume];
            var animated = false;
            var wokeFromIdle = false;
            while (!_stop.IsCancellationRequested)
            {
                var paused = Volatile.Read(ref _paused) != 0;
                if (paused || (!animated && Volatile.Read(ref _dirty) == 0))
                {
                    // 静止时保留已提交的合成表面。播放或浏览期间只低频检查下一句/返回跟随。
                    var timeout = !paused && (_clock.IsPlaying || _browsing) ? 50 : Timeout.Infinite;
                    if (WaitHandle.WaitAny(wakeHandles, timeout) == 0) break;
                    timer.Reset();
                    ResetStatistics();
                    wokeFromIdle = true;
                }
                if (Volatile.Read(ref _paused) != 0) continue;
                // 换行前提前提高采样频率，画面没变化时仍跳过提交。
                if (!wokeFromIdle)
                {
                    var fast = _renderer.IsMotionAnimating || _renderer.IsTransitionNear;
                    var scrolling = _backgroundScrolling;
                    timer.SetFrameRate(scrolling ? 30 : fast ? 120 : 60);
                    if (!timer.WaitForNextFrame(restartIfLate: fast && !scrolling) || _stop.IsCancellationRequested) break;
                    if (Volatile.Read(ref _paused) != 0) continue;
                }
                wokeFromIdle = false;
                Interlocked.Exchange(ref _dirty, 0);
                DrawFrame();
                animated = _renderer.NeedsContinuousFrames(_clock.IsPlaying);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception exception)
        {
            _logger.LogCritical(exception, "歌词后台渲染失败，已暂停绘制");
            if (Volatile.Read(ref _stopped) == 0) _failed();
        }
        finally
        {
            // 不能在 UI 线程等待这个循环或与 DrawFrame 并发释放原生资源。
            try
            {
                _renderer.Dispose();
                // Composition 对象的 Close 必须回到创建它们的 UI 线程。
                // 回调只在最后一帧结束后投递，UI 不等待这个线程。
                _releaseGraphics();
            }
            catch (Exception exception) { _logger.LogWarning(exception, "释放歌词绘制资源失败"); }
            finally
            {
                lock (_lifetimeGate)
                {
                    _stopped = 1;
                    _commands.Clear();
                    _resume.Dispose();
                    _stop.Dispose();
                }
            }
        }
    }

    private void DrawFrame()
    {
        var input = Volatile.Read(ref _input);
        if (input.Width <= 0 || input.Height <= 0) return;

        // 字号只影响排版，不改绘制表面尺寸。拖字号滑块时不能每帧重建同一尺寸的表面。
        var resized = _width != input.Width || _height != input.Height || _scale != input.Scale;
        // 合并表面重建，期间继续用已提交的尺寸绘制动画，合成器负责连续缩放。
        if (resized && _width > 0 && Volatile.Read(ref _forceResize) == 0
            && Stopwatch.GetElapsedTime(input.ResizeTimestamp) < ResizeDelay) resized = false;
        var drawStarted = Stopwatch.GetTimestamp();
        if (resized)
        {
            Interlocked.Exchange(ref _forceResize, 0);
            CanvasComposition.Resize(_surface, new Size(Math.Ceiling(input.Width * input.Scale),
                Math.Ceiling(input.Height * input.Scale)));
            _width = input.Width;
            _height = input.Height;
            _scale = input.Scale;
            _renderer.SetDpi((float)(input.Scale * 96));
            _renderer.SetViewport(input.Width, input.Height);
        }
        _fontSize = input.FontSize;
        _renderer.SetFontSize(_fontSize);
        var documentChanged = !ReferenceEquals(_document, input.Document);
        _document = input.Document;
        _renderer.SetDocument(input.Document);
        var commanded = false;
        while (_commands.TryDequeue(out var command)) { command(_renderer); commanded = true; }
        var previousIndex = _renderer.CurrentIndex;
        var wasNear = _renderer.IsTransitionNear;
        var changed = _renderer.Update(_clock.Position, _animationClock.Elapsed, _clock.JumpCount);
        var switched = previousIndex != _renderer.CurrentIndex;

        // 换歌：EnsureLayout 已经把旧文档的排版与逐行位图释放掉，再让常驻设备
        // 把这些不再使用的缓存还给驱动。不这么做的话，切一首涨一首，页面开着就一直往上走。
        if (documentChanged) BackgroundCanvasDeviceLease.TrimShared();

        var draw = resized || commanded || changed;
        var created = false;
        if (draw)
        {
            using var session = CanvasComposition.CreateDrawingSession(_surface,
                new Rect(0, 0, Math.Ceiling(_width * _scale), Math.Ceiling(_height * _scale)), (float)(_scale * 96));
            session.Clear(Windows.UI.Color.FromArgb(0, 0, 0, 0));
            created = _renderer.Draw(session);
        }

        // 提交当前画面后再做缓存维护，留出至少半帧余量。换行前后优先保证出帧。
        var submitted = Stopwatch.GetTimestamp();
        var budget = 1000.0 / (_renderer.IsMotionAnimating ? 120 : 60);
        if (!switched && !wasNear && !_renderer.IsTransitionNear && !created
            && Stopwatch.GetElapsedTime(drawStarted, submitted).TotalMilliseconds < budget / 2)
            _renderer.MaintainCache();
        if (!draw) return;
        if (_diagnostics) RecordFrame(drawStarted, submitted, switched, created);
        if (_browsing == _renderer.IsBrowsing) return;
        _browsing = _renderer.IsBrowsing;
        _browsingChanged(_browsing);
    }

    private void RecordFrame(long drawStarted, long submitted, bool switched, bool created)
    {
        if (_statsStarted == 0) _statsStarted = drawStarted;
        var elapsed = Stopwatch.GetElapsedTime(drawStarted).TotalMilliseconds;
        var interval = _previousDraw == 0 ? 0 : Stopwatch.GetElapsedTime(_previousDraw, drawStarted).TotalMilliseconds;
        if (switched || elapsed > 16 || (_renderer.IsMotionAnimating && interval > 20))
        {
            _logger.LogInformation("歌词行 {Line}，换行 {Switched}，帧间隔 {Interval:F2} ms，提交耗时 {Draw:F2} ms，缓存维护 {Cache:F2} ms，绘制时更新资源 {Created}",
                _renderer.CurrentIndex, switched, interval, Stopwatch.GetElapsedTime(drawStarted, submitted).TotalMilliseconds,
                Stopwatch.GetElapsedTime(submitted).TotalMilliseconds, created);
        }
        _statsDrawMilliseconds += elapsed;
        _drawTimes.Add(elapsed);
        _statsMaxMilliseconds = Math.Max(_statsMaxMilliseconds, elapsed);
        if (_previousDraw != 0)
        {
            _statsMaxFrameInterval = Math.Max(_statsMaxFrameInterval, interval);
            _frameIntervals.Add(interval);
        }
        _previousDraw = drawStarted;
        _statsFrames++;
        var window = Stopwatch.GetElapsedTime(_statsStarted).TotalSeconds;
        if (window < 5) return;
        _logger.LogInformation("歌词后台绘制统计：{Fps:F1} fps，平均绘制 {Average:F2} ms，最慢绘制 {Maximum:F2} ms，最大帧间隔 {Interval:F2} ms",
            _statsFrames / window, _statsDrawMilliseconds / _statsFrames, _statsMaxMilliseconds, _statsMaxFrameInterval);
        _frameIntervals.Sort();
        _drawTimes.Sort();
        _logger.LogInformation("歌词帧预算：绘制 P95 {DrawP95:F2} ms、P99 {DrawP99:F2} ms；帧间隔 P95 {IntervalP95:F2} ms、P99 {IntervalP99:F2} ms",
            Percentile(_drawTimes, 0.95), Percentile(_drawTimes, 0.99),
            Percentile(_frameIntervals, 0.95), Percentile(_frameIntervals, 0.99));
        ResetStatistics();
    }

    private static double Percentile(List<double> values, double percentile)
        => values.Count == 0 ? 0 : values[Math.Clamp((int)Math.Ceiling(values.Count * percentile) - 1, 0, values.Count - 1)];

    private void ResetStatistics()
    {
        _statsStarted = _previousDraw = 0;
        _statsFrames = 0;
        _statsDrawMilliseconds = _statsMaxMilliseconds = _statsMaxFrameInterval = 0;
        _frameIntervals.Clear();
        _drawTimes.Clear();
    }

    private sealed record RenderInput(LyricDocument Document, double Width, double Height,
        double Scale, double FontSize, long ResizeTimestamp);
}
