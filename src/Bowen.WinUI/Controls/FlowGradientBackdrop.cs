using System.ComponentModel;
using System.Numerics;
using Bowen.Core.Media;
using Bowen.Core.Models;
using Bowen.WinUI.Media;
using Bowen.WinUI.Services;
using Bowen.WinUI.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 封面驱动的流动渐变背景；全部由 Composition 合成器在 GPU 上驱动，稳态几乎零 CPU 占用。
/// </summary>
public sealed class FlowGradientBackdrop : UserControl
{
    private static readonly TimeSpan ColorTransitionDuration = TimeSpan.FromMilliseconds(850);

    private readonly record struct BlobSpec(
        Vector2 RelativeSize,
        Vector3 Offset0,
        Vector3 Offset1,
        Vector3 Offset2,
        float MaxScale,
        double PeriodSeconds);

    private static readonly BlobSpec[] BlobSpecs =
    [
        new(
            new Vector2(1.40f, 1.45f),
            new Vector3(-0.30f, -0.32f, 0f),
            new Vector3(-0.04f, -0.14f, 0f),
            new Vector3(-0.20f, 0.02f, 0f),
            1.12f,
            16),
        new(
            new Vector2(1.40f, 1.45f),
            new Vector3(0.06f, -0.22f, 0f),
            new Vector3(-0.18f, 0.04f, 0f),
            new Vector3(0.02f, 0.12f, 0f),
            1.10f,
            20),
        new(
            new Vector2(1.35f, 1.40f),
            new Vector3(-0.14f, 0.10f, 0f),
            new Vector3(0.08f, -0.06f, 0f),
            new Vector3(-0.24f, -0.04f, 0f),
            1.14f,
            14),
    ];

    private sealed class BlobLayer
    {
        public required SpriteVisual Visual { get; init; }
        public required CompositionColorGradientStop CenterStop { get; init; }
        public required CompositionColorGradientStop MidStop { get; init; }
        public required CompositionColorGradientStop OuterStop { get; init; }
        public required BlobSpec Spec { get; init; }
    }

    private readonly CoverPaletteLoader _loader;
    private FlowGradientPalette _paletteMode = FlowGradientPalette.Cover;
    private IReadOnlyList<RgbColor> _palette = ColorPalette.DefaultAmbient;
    private IReadOnlyList<RgbColor> _seeds = [];
    private PlayerViewModel? _player;
    private int _paletteRequest;
    private bool _loaded;
    private bool _isPaused;
    private bool _resourcesSuspended;
    private bool _motionRunning;

    private Compositor? _compositor;
    private ContainerVisual? _root;
    private CompositionColorGradientStop? _baseStartStop;
    private CompositionColorGradientStop? _baseEndStop;
    private BlobLayer[]? _blobs;

    public FlowGradientBackdrop()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsHitTestVisible = false;

        _loader = new CoverPaletteLoader(
            (Application.Current.Resources["BowenLoggerFactory"] as ILoggerFactory)?.CreateLogger<CoverPaletteLoader>());

        Loaded += (_, _) =>
        {
            _loaded = true;
            if (!_resourcesSuspended) Resume();
        };
        Unloaded += (_, _) =>
        {
            _loaded = false;
            Release();
        };
        ActualThemeChanged += (_, _) => RefreshTheme();
    }

    /// <summary>强制使用暗色基调（如全屏歌词页），忽略局部浅色主题。</summary>
    public bool ForceDark { get; set; }

    /// <summary>配色来源：跟随封面或固定预设。</summary>
    public FlowGradientPalette Palette
    {
        get => _paletteMode;
        set
        {
            if (_paletteMode == value) return;
            _paletteMode = value;
            if (!_loaded || _resourcesSuspended) return;
            if (FlowGradientPalettes.TryGetSeeds(value) is { } presetSeeds)
            {
                _paletteRequest++;
                _loader.CancelPending();
                ApplyResolvedPalette(ColorPalette.Ambient(presetSeeds, CurrentTheme), animate: AppMotion.IsEnabled);
            }
            else
            {
                _ = RefreshAsync();
            }
        }
    }

    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            if (_isPaused == value) return;
            _isPaused = value;
            UpdateMotionState();
        }
    }

    public bool IsResourceSuspended
    {
        get => _resourcesSuspended;
        set
        {
            if (_resourcesSuspended == value) return;
            _resourcesSuspended = value;
            if (value) Release();
            else if (_loaded) Resume();
        }
    }

    private AmbientTheme CurrentTheme
        => ForceDark || ActualTheme == ElementTheme.Dark ? AmbientTheme.Dark : AmbientTheme.Light;

    private void Resume()
    {
        EnsureVisualTree();
        if (FlowGradientPalettes.TryGetSeeds(_paletteMode) is { } presetSeeds)
        {
            _palette = ColorPalette.Ambient(presetSeeds, CurrentTheme);
        }
        ApplyPalette(_palette, animate: false);
        UpdateMotionState();

        if (_player is null && Application.Current.Resources["BowenNowPlaying"] is PlayerViewModel player)
        {
            _player = player;
            player.PropertyChanged += OnPlayerChanged;
        }

        if (_paletteMode == FlowGradientPalette.Cover)
        {
            _ = RefreshAsync();
        }
    }

    private void Release()
    {
        _paletteRequest++;
        _loader.CancelPending();

        if (_player is not null)
        {
            _player.PropertyChanged -= OnPlayerChanged;
            _player = null;
        }

        StopMotion();

        if (_root is not null)
        {
            ElementCompositionPreview.SetElementChildVisual(this, null);
            _root.Children.RemoveAll();
            _root.Dispose();
            _root = null;
        }

        _baseStartStop = null;
        _baseEndStop = null;
        _blobs = null;
        _compositor = null;
        _seeds = [];
    }

    private void EnsureVisualTree()
    {
        if (_root is not null) return;

        var hostVisual = ElementCompositionPreview.GetElementVisual(this);
        var compositor = hostVisual.Compositor;
        _compositor = compositor;

        var root = compositor.CreateContainerVisual();
        root.RelativeSizeAdjustment = Vector2.One;
        root.Clip = compositor.CreateInsetClip();

        var baseBrush = compositor.CreateLinearGradientBrush();
        baseBrush.MappingMode = CompositionMappingMode.Relative;
        baseBrush.StartPoint = new Vector2(0f, 0f);
        baseBrush.EndPoint = new Vector2(1f, 1f);
        _baseStartStop = compositor.CreateColorGradientStop(0f, Color.FromArgb(255, 18, 22, 30));
        _baseEndStop = compositor.CreateColorGradientStop(1f, Color.FromArgb(255, 12, 15, 22));
        baseBrush.ColorStops.Add(_baseStartStop);
        baseBrush.ColorStops.Add(_baseEndStop);

        var baseVisual = compositor.CreateSpriteVisual();
        baseVisual.RelativeSizeAdjustment = Vector2.One;
        baseVisual.Brush = baseBrush;
        root.Children.InsertAtBottom(baseVisual);

        var blobs = new BlobLayer[BlobSpecs.Length];
        for (var i = 0; i < BlobSpecs.Length; i++)
        {
            var spec = BlobSpecs[i];
            var radial = compositor.CreateRadialGradientBrush();
            radial.MappingMode = CompositionMappingMode.Relative;
            radial.EllipseCenter = new Vector2(0.5f, 0.5f);
            radial.EllipseRadius = new Vector2(0.5f, 0.5f);

            var centerStop = compositor.CreateColorGradientStop(0f, Color.FromArgb(0, 0, 0, 0));
            var midStop = compositor.CreateColorGradientStop(0.52f, Color.FromArgb(0, 0, 0, 0));
            var outerStop = compositor.CreateColorGradientStop(1f, Color.FromArgb(0, 0, 0, 0));
            radial.ColorStops.Add(centerStop);
            radial.ColorStops.Add(midStop);
            radial.ColorStops.Add(outerStop);

            var visual = compositor.CreateSpriteVisual();
            visual.RelativeSizeAdjustment = spec.RelativeSize;
            visual.RelativeOffsetAdjustment = spec.Offset0;
            visual.Brush = radial;
            root.Children.InsertAtTop(visual);

            blobs[i] = new BlobLayer
            {
                Visual = visual,
                CenterStop = centerStop,
                MidStop = midStop,
                OuterStop = outerStop,
                Spec = spec,
            };
        }

        _blobs = blobs;
        _root = root;
        ElementCompositionPreview.SetElementChildVisual(this, root);
    }

    private void UpdateMotionState()
    {
        if (_compositor is null || _blobs is null) return;
        var shouldRun = _loaded && !_resourcesSuspended && !_isPaused && AppMotion.IsEnabled;
        if (shouldRun == _motionRunning) return;

        if (shouldRun) StartMotion();
        else StopMotion();
    }

    private void StartMotion()
    {
        if (_compositor is not { } compositor || _blobs is null) return;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0f), new Vector2(0.58f, 1f));

        foreach (var blob in _blobs)
        {
            var spec = blob.Spec;
            var offsetAnim = compositor.CreateVector3KeyFrameAnimation();
            offsetAnim.InsertKeyFrame(0f, spec.Offset0);
            offsetAnim.InsertKeyFrame(0.35f, spec.Offset1, ease);
            offsetAnim.InsertKeyFrame(0.70f, spec.Offset2, ease);
            offsetAnim.InsertKeyFrame(1f, spec.Offset0, ease);
            offsetAnim.Duration = TimeSpan.FromSeconds(spec.PeriodSeconds);
            offsetAnim.IterationBehavior = AnimationIterationBehavior.Forever;
            blob.Visual.StartAnimation(nameof(Visual.RelativeOffsetAdjustment), offsetAnim);

            var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
            scaleAnim.InsertKeyFrame(0f, Vector3.One);
            scaleAnim.InsertKeyFrame(0.5f, new Vector3(spec.MaxScale, spec.MaxScale, 1f), ease);
            scaleAnim.InsertKeyFrame(1f, Vector3.One, ease);
            scaleAnim.Duration = TimeSpan.FromSeconds(spec.PeriodSeconds * 0.85);
            scaleAnim.IterationBehavior = AnimationIterationBehavior.Forever;
            blob.Visual.StartAnimation(nameof(Visual.Scale), scaleAnim);
        }

        _motionRunning = true;
    }

    private void StopMotion()
    {
        if (_blobs is not null)
        {
            foreach (var blob in _blobs)
            {
                blob.Visual.StopAnimation(nameof(Visual.RelativeOffsetAdjustment));
                blob.Visual.StopAnimation(nameof(Visual.Scale));
                blob.Visual.RelativeOffsetAdjustment = blob.Spec.Offset0;
                blob.Visual.Scale = Vector3.One;
            }
        }

        _motionRunning = false;
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_paletteMode != FlowGradientPalette.Cover) return;
        if (args.PropertyName is nameof(PlayerViewModel.CurrentCoverUri) or nameof(PlayerViewModel.CurrentTrackId))
            _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_paletteMode != FlowGradientPalette.Cover || _player is not { } player) return;
        var request = ++_paletteRequest;
        var trackId = player.CurrentTrackId ?? 0;
        var cover = player.CurrentCoverUri;
        var seeds = await _loader.LoadAsync(trackId, cover);
        if (request != _paletteRequest || _paletteMode != FlowGradientPalette.Cover || !_loaded || _resourcesSuspended
            || !ReferenceEquals(_player, player) || (player.CurrentTrackId ?? 0) != trackId
            || player.CurrentCoverUri != cover) return;

        _seeds = seeds;
        ApplyResolvedPalette(ColorPalette.Ambient(seeds, CurrentTheme), animate: AppMotion.IsEnabled);
    }

    private void RefreshTheme()
    {
        if (!_loaded || _resourcesSuspended) return;
        var seeds = FlowGradientPalettes.TryGetSeeds(_paletteMode) ?? _seeds;
        var palette = seeds.Count > 0 ? ColorPalette.Ambient(seeds, CurrentTheme) : ColorPalette.DefaultAmbient;
        _palette = palette;
        ApplyPalette(palette, animate: AppMotion.IsEnabled);
    }

    private void ApplyResolvedPalette(IReadOnlyList<RgbColor> palette, bool animate)
    {
        if (_palette.SequenceEqual(palette)) return;
        _palette = palette;
        ApplyPalette(palette, animate);
    }

    private void ApplyPalette(IReadOnlyList<RgbColor> palette, bool animate)
    {
        if (_compositor is not { } compositor || _baseStartStop is null || _baseEndStop is null || _blobs is null)
            return;

        var dark = CurrentTheme == AmbientTheme.Dark;
        var c0 = palette.Count > 0 ? palette[0] : ColorPalette.DefaultAmbient[0];
        var c1 = palette.Count > 1 ? palette[1] : c0;
        var c2 = palette.Count > 2 ? palette[2] : c1;

        var baseStart = dark
            ? Mix(new RgbColor(18, 22, 30), c0, 0.58)
            : Mix(new RgbColor(244, 246, 250), c0, 0.26);
        var baseEnd = dark
            ? Mix(new RgbColor(14, 18, 26), c1, 0.48)
            : Mix(new RgbColor(238, 242, 248), c1, 0.22);

        SetStopColor(compositor, _baseStartStop, ToColor(baseStart, 255), animate);
        SetStopColor(compositor, _baseEndStop, ToColor(baseEnd, 255), animate);

        RgbColor[] blobColors = [c0, c1, c2];
        byte centerAlpha = dark ? (byte)175 : (byte)135;
        byte midAlpha = dark ? (byte)78 : (byte)58;

        for (var i = 0; i < _blobs.Length; i++)
        {
            var rgb = blobColors[i % blobColors.Length];
            SetStopColor(compositor, _blobs[i].CenterStop, ToColor(rgb, centerAlpha), animate);
            SetStopColor(compositor, _blobs[i].MidStop, ToColor(rgb, midAlpha), animate);
            SetStopColor(compositor, _blobs[i].OuterStop, ToColor(rgb, 0), animate);
        }
    }

    private static void SetStopColor(Compositor compositor, CompositionColorGradientStop stop, Color target, bool animate)
    {
        if (!animate)
        {
            stop.StopAnimation(nameof(CompositionColorGradientStop.Color));
            stop.Color = target;
            return;
        }

        var anim = compositor.CreateColorKeyFrameAnimation();
        anim.InsertKeyFrame(1f, target);
        anim.Duration = ColorTransitionDuration;
        stop.StartAnimation(nameof(CompositionColorGradientStop.Color), anim);
    }

    private static RgbColor Mix(RgbColor a, RgbColor b, double t)
        => new(
            (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * t), 0, 255));

    private static Color ToColor(RgbColor rgb, byte alpha) => Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B);
}
