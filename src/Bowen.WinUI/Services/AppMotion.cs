using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;

namespace Bowen.WinUI.Services;

/// <summary>统一的合成动画；同一元素的新动画会终止旧动画，卸载时恢复视觉状态。</summary>
internal static class AppMotion
{
    private static readonly UISettings Settings = new();
    private static readonly ConditionalWeakTable<FrameworkElement, MotionState> States = new();
    public static bool IsEnabled => Settings.AnimationsEnabled;
    public static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(150);

    /// <summary>遮挡解除时的淡入。比页面入场快：它是一块内容补进来，不是整页换新。</summary>
    public static readonly TimeSpan FadeIn = TimeSpan.FromMilliseconds(120);
    public static readonly TimeSpan Standard = TimeSpan.FromMilliseconds(260);
    public static readonly TimeSpan Expand = TimeSpan.FromMilliseconds(440);
    public static readonly TimeSpan Collapse = TimeSpan.FromMilliseconds(340);

    /// <summary>左右侧滑抽屉的位移与进出时长。</summary>
    public const float SidePanelSlideDistance = 28;
    public static readonly TimeSpan SidePanelEnterDuration = TimeSpan.FromMilliseconds(220);
    public static readonly TimeSpan SidePanelExitDuration = TimeSpan.FromMilliseconds(180);

    /// <summary>打开侧滑面板：恢复命中、显示覆盖层并从指定水平偏移滑入淡入。</summary>
    public static void OpenSidePanel(FrameworkElement overlay, FrameworkElement pane, float fromX)
    {
        overlay.IsHitTestVisible = true;
        overlay.Visibility = Visibility.Visible;
        _ = EnterAsync(pane, fromX, 0, SidePanelEnterDuration);
    }

    /// <summary>
    /// 关闭侧滑面板：反向滑回并淡出，完成后再收起覆盖层并复位合成状态。
    /// 若退场中途再次打开，<see cref="ExitAsync"/> 返回 false，后续收起自动放弃。
    /// </summary>
    public static async Task CloseSidePanelAsync(
        FrameworkElement overlay,
        FrameworkElement pane,
        float toX,
        bool immediate = false,
        Action? onCollapsed = null)
    {
        if (overlay.Visibility != Visibility.Visible)
        {
            onCollapsed?.Invoke();
            return;
        }

        if (immediate || !IsEnabled)
        {
            CollapseSidePanel(overlay, pane, onCollapsed);
            return;
        }

        // 退场期间不拦截指针，避免遮罩挡住底下交互或重复触发关闭。
        overlay.IsHitTestVisible = false;
        if (!await ExitAsync(pane, toX, 0, SidePanelExitDuration))
            return;

        CollapseSidePanel(overlay, pane, onCollapsed);
    }

    private static void CollapseSidePanel(FrameworkElement overlay, FrameworkElement pane, Action? onCollapsed)
    {
        // 先收树再复位，防止透明度瞬间写回 1 导致收起时闪回一帧。
        overlay.Visibility = Visibility.Collapsed;
        overlay.IsHitTestVisible = true;
        Reset(pane);
        onCollapsed?.Invoke();
    }

    private sealed class MotionState
    {
        public Action? Cancel;
    }

    private static MotionState State(FrameworkElement element) => States.GetValue(element, target =>
    {
        target.Unloaded += OnUnloaded;
        return new MotionState();
    });

    private static void OnUnloaded(object sender, RoutedEventArgs args) => Reset((FrameworkElement)sender);

    public static void Reset(FrameworkElement element)
    {
        var state = State(element);
        state.Cancel?.Invoke();
        state.Cancel = null;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Translation");
        visual.StopAnimation("Scale");
        visual.StopAnimation("Opacity");
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
        visual.Scale = Vector3.One;
        visual.Opacity = 1;
    }

    /// <summary>
    /// 定位落位前的遮挡：不参与动画地把元素藏起来（或放出来）。
    /// </summary>
    /// <remarks>
    /// 用于「先按初始位置画了一帧、随后才滑到目标位置」这类中间态：
    /// 遮挡期间元素照常参与布局（不占位变化），只是不画出来，落位后再 <see cref="RevealAsync"/> 淡入。
    /// 元素卸载时 <see cref="Reset"/> 会把透明度还原，所以不存在一直藏着的元素。
    /// </remarks>
    public static void Hide(FrameworkElement element) =>
        ElementCompositionPreview.GetElementVisual(element).Opacity = 0;

    /// <summary>解除 <see cref="Hide"/>，淡入显示；动画关闭时直接显示。</summary>
    public static Task<bool> RevealAsync(FrameworkElement element, TimeSpan? duration = null) =>
        PlayAsync(element, Vector3.Zero, Vector3.Zero, 0, 1, Vector3.One, Vector3.One,
            duration ?? FadeIn);

    public static Task<bool> EnterAsync(FrameworkElement element, float x = 0, float y = 18,
        TimeSpan? duration = null, float scale = 1, bool bottomOrigin = false)
        => PlayAsync(element, new Vector3(x, y, 0), Vector3.Zero, 0, 1,
            new Vector3(scale, scale, 1), Vector3.One, duration ?? Standard, bottomOrigin: bottomOrigin);

    public static Task<bool> ExitAsync(FrameworkElement element, float x = 0, float y = 0,
        TimeSpan? duration = null, float scale = 1, bool bottomOrigin = false)
        => PlayAsync(element, Vector3.Zero, new Vector3(x, y, 0), 1, 0,
            Vector3.One, new Vector3(scale, scale, 1), duration ?? Quick,
            accelerating: true, bottomOrigin: bottomOrigin);

    public static async Task SwapAsync(FrameworkElement element, Action replace, int direction)
    {
        if (!element.IsLoaded || !IsEnabled)
        {
            Reset(element);
            replace();
            return;
        }
        // 先淡出旧内容再换数据；下一次请求或布局变化会让旧请求返回 false。
        if (!await ExitAsync(element, -direction * 38, 0)) return;
        replace();
        await EnterAsync(element, direction * 56, 0);
    }

    public static Task<bool> PlayAsync(FrameworkElement element, Vector3 from, Vector3 to,
        float fromOpacity, float toOpacity, Vector3 fromScale, Vector3 toScale, TimeSpan duration,
        bool accelerating = false, bool bottomOrigin = false, bool topLeftOrigin = false)
    {
        Reset(element);
        if (!IsEnabled)
            return Task.FromResult(true);

        var state = State(element);
        var result = new TaskCompletionSource<bool>();
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.Properties.InsertVector3("Translation", from);
        visual.Scale = fromScale;
        visual.Opacity = fromOpacity;
        RoutedEventHandler? loaded = null;

        void Start()
        {
            if (loaded is not null) element.Loaded -= loaded;
            visual.CenterPoint = topLeftOrigin ? Vector3.Zero : new Vector3(
                (float)element.ActualWidth / 2,
                (float)element.ActualHeight * (bottomOrigin ? 1 : 0.5f), 0);
            var compositor = visual.Compositor;
            using var easing = compositor.CreateCubicBezierEasingFunction(
                accelerating ? new Vector2(0.55f, 0) : new Vector2(0.16f, 1),
                accelerating ? new Vector2(0.9f, 0.55f) : new Vector2(0.3f, 1));
            using var translation = compositor.CreateVector3KeyFrameAnimation();
            translation.InsertKeyFrame(0, from);
            translation.InsertKeyFrame(1, to, easing);
            translation.Duration = duration;
            using var opacity = compositor.CreateScalarKeyFrameAnimation();
            opacity.InsertKeyFrame(0, fromOpacity);
            if (accelerating) opacity.InsertKeyFrame(0.6f, fromOpacity * 0.85f);
            opacity.InsertKeyFrame(1, toOpacity, easing);
            opacity.Duration = duration;
            using var scale = compositor.CreateVector3KeyFrameAnimation();
            scale.InsertKeyFrame(0, fromScale);
            scale.InsertKeyFrame(1, toScale, easing);
            scale.Duration = duration;
            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            Windows.Foundation.TypedEventHandler<object, CompositionBatchCompletedEventArgs>? completed = null;

            void Finish(bool finished)
            {
                batch.Completed -= completed;
                batch.Dispose();
                state.Cancel = null;
                result.TrySetResult(finished);
            }
            completed = (_, _) => Finish(true);
            state.Cancel = () => Finish(false);
            batch.Completed += completed;
            // 把终值作为底值，动画正常结束后不会回弹到起点。
            visual.Properties.InsertVector3("Translation", to);
            visual.Opacity = toOpacity;
            visual.Scale = toScale;
            visual.StartAnimation("Translation", translation);
            visual.StartAnimation("Opacity", opacity);
            visual.StartAnimation("Scale", scale);
            batch.End();
        }

        if (element.IsLoaded) Start();
        else
        {
            loaded = (_, _) => Start();
            state.Cancel = () =>
            {
                element.Loaded -= loaded;
                state.Cancel = null;
                result.TrySetResult(false);
            };
            element.Loaded += loaded;
        }
        return result.Task;
    }
}
