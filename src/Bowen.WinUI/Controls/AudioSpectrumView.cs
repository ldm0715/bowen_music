using System.Numerics;
using Bowen.Core.Playback;
using Bowen.WinUI.Playback;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace Bowen.WinUI.Controls;

public sealed class AudioSpectrumView : UserControl
{
    private const int MinBarCount = 48;
    private const int MaxBarCount = 220;
    private const float BaseBarPitch = 7.5f;
    private const float PitchWidthFactor = 0.0024f;
    private const float MinBarPitch = 8.5f;
    private const float MaxBarPitch = 14.0f;
    private const float BarFillRatio = 0.28f;
    private const float MinBarWidth = 1.6f;
    private const float MaxBarWidth = 4.0f;
    private readonly IPlaybackService _engine;
    private readonly AudioSpectrumSource _source;
    private readonly CompositionCanvasHost _canvas;
    private bool _loaded;
    private bool _paused;
    private volatile bool _playing;

    public AudioSpectrumView(IPlaybackService engine, AudioSpectrumSource source)
    {
        _engine = engine;
        _source = source;
        IsHitTestVisible = false;
        _canvas = new CompositionCanvasHost("频谱", (device, _) => new SpectrumRenderer(device, source, () => _playing),
            framesPerSecond: 60);
        Content = _canvas;
        Loaded += (_, _) => { _loaded = true; _engine.StateChanged += OnStateChanged; UpdatePlayback(); };
        Unloaded += (_, _) => { _loaded = false; _engine.StateChanged -= OnStateChanged; _source.Stop(); };
    }

    public bool IsResourceSuspended
    {
        get => _canvas.IsResourceSuspended;
        set { _canvas.IsResourceSuspended = value; UpdatePlayback(); }
    }

    public bool IsPaused
    {
        get => _paused;
        set { if (_paused == value) return; _paused = value; UpdatePlayback(); }
    }

    private void OnStateChanged(object? sender, PlaybackStateChangedEventArgs args) => UpdatePlayback();
    private void UpdatePlayback()
    {
        _playing = _engine.State == PlaybackState.Playing;
        if (_loaded && !_paused && !_canvas.IsResourceSuspended && _playing) _source.Start();
        else _source.Stop();
        _canvas.IsPaused = _paused;
        _canvas.Invalidate();
    }

    private sealed class SpectrumRenderer(CanvasDevice device, AudioSpectrumSource source, Func<bool> isPlaying) : ICompositionCanvasRenderer
    {
        private readonly float[] _bands = new float[AudioSpectrumAnalyzer.BandCount];
        private readonly float[] _display = new float[MaxBarCount];
        private readonly float[] _resampleBuffer = new float[MaxBarCount];
        private int _activeBarCount;
        private CanvasLinearGradientBrush? _gradient;
        private TimeSpan _lastDraw;
        private static CanvasLinearGradientBrush CreateGradient(CanvasDevice device)
            => new(device, new CanvasGradientStop[]
            {
                new() { Position = 0, Color = Color.FromArgb(220, 184, 219, 236) },
                new() { Position = 0.45f, Color = Color.FromArgb(255, 137, 183, 207) },
                new() { Position = 1, Color = Color.FromArgb(184, 95, 145, 174) },
            });

        private void ResizeDisplay(int barCount)
        {
            if (_activeBarCount == barCount) return;
            if (_activeBarCount > 1 && barCount > 1)
            {
                var oldLast = _activeBarCount - 1;
                var newLast = (float)(barCount - 1);
                for (var index = 0; index < barCount; index++)
                {
                    var sourcePosition = index / newLast * oldLast;
                    var left = (int)sourcePosition;
                    var right = Math.Min(left + 1, oldLast);
                    _resampleBuffer[index] = _display[left] + (_display[right] - _display[left]) * (sourcePosition - left);
                }
                Array.Copy(_resampleBuffer, _display, barCount);
            }
            if (barCount < _activeBarCount)
                Array.Clear(_display, barCount, _activeBarCount - barCount);
            _activeBarCount = barCount;
        }

        public bool Draw(CanvasDrawingSession session, double viewportWidth, double viewportHeight, TimeSpan now)
        {
            _gradient ??= CreateGradient(device);
            source.CopyLevels(_bands);
            var playing = isPlaying();
            var elapsed = _lastDraw == default ? 1.0 / 120 : Math.Clamp((now - _lastDraw).TotalSeconds, 0, 0.25);
            _lastDraw = now;
            var width = (float)viewportWidth;
            var height = (float)viewportHeight;
            if (width <= 0 || height <= 0) return playing;
            var targetPitch = Math.Clamp(BaseBarPitch + width * PitchWidthFactor, MinBarPitch, MaxBarPitch);
            var barCount = Math.Clamp((int)Math.Round(width / targetPitch), MinBarCount, MaxBarCount);
            ResizeDisplay(barCount);
            var baseline = height - 2;
            var pitch = width / barCount;
            var barWidth = Math.Clamp(pitch * BarFillRatio, MinBarWidth, MaxBarWidth);
            var gap = barCount > 1 ? Math.Max(0, (width - barWidth * barCount) / (barCount - 1)) : 0;
            var anyActive = false;
            for (var index = 0; index < barCount; index++)
            {
                var position = index / (float)(barCount - 1);
                var sourcePosition = position * (AudioSpectrumAnalyzer.BandCount - 1);
                var left = (int)sourcePosition;
                var right = Math.Min(left + 1, AudioSpectrumAnalyzer.BandCount - 1);
                var level = _bands[left] + (_bands[right] - _bands[left]) * (sourcePosition - left);
                var target = playing ? Math.Min(1, Math.Pow(level, 0.72) * (1.12 - position * 0.28)) : 0;
                var timeConstant = target > _display[index] ? 0.055 : 0.16;
                _display[index] += (float)((target - _display[index]) * (1 - Math.Exp(-elapsed / timeConstant)));
                anyActive |= _display[index] > 0.002;
                var edgeDistance = Math.Abs(position - 0.5) * 2;
                var edgeOpacity = (float)Math.Clamp(Math.Min(position, 1 - position) / 0.015, 0, 1);
                var barHeight = (float)Math.Max(3, _display[index] * height * 0.88 * (1 - edgeDistance * edgeDistance * 0.16));
                var top = baseline - barHeight;
                _gradient.StartPoint = new Vector2(0, top);
                _gradient.EndPoint = new Vector2(0, baseline);
                _gradient.Opacity = (playing ? 0.36f + _display[index] * 0.42f : 0.2f) * edgeOpacity;
                session.FillRoundedRectangle(index * (barWidth + gap), top, barWidth, barHeight,
                    barWidth / 2, barWidth / 2, _gradient);
            }
            return playing || anyActive;
        }

        public void Dispose() => _gradient?.Dispose();
    }
}
