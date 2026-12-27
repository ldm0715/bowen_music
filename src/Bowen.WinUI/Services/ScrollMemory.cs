using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Bowen.WinUI.Services;

/// <summary>页面离屏前记住它滚到哪，回到这一页时放回原处。</summary>
/// <remarks>
/// <para>
/// 保留在宿主里的列表通常还在原位。页面被移出宿主或列表模板重建时，才需要恢复偏移。
/// </para>
/// <para>
/// <b>只记像素偏移，不碰数据源。</b> 早先那套离屏资源释放顺带清空了列表的 <c>ItemsSource</c>，
/// 造成歌单与专辑曲目显示为空的回归（记录见 <c>docs/performance.md</c>）。
/// 滚动位置是纯呈现状态，恢复它不必重建列表，也不调用 <c>ScrollIntoView</c>，
/// 所以不会动到用户没滚过的那部分内容。
/// </para>
/// <para>
/// <b>落位之前这些容器不显示（<see cref="AppMotion.Hide"/>）。</b> 否则列表会先按「顶部」画一帧、
/// 再跳到原位置。利用正常布局在 <see cref="RevealWindow"/> 内恢复，超时按当前落点显示。
/// </para>
/// </remarks>
internal static class ScrollMemory
{
    /// <summary>落位判定的容差；差不到一个像素就算到了。</summary>
    private const double Tolerance = 0.5;

    /// <summary>
    /// 遮挡窗口：这么久还没落位就先显示出来，剩下的偏移不再追。
    /// </summary>
    /// <remarks>
    /// 追得久了会变成另一种毛病 —— 列表已经显示出来，它还在几帧里继续挪位置，
    /// 那是用户正盯着的时候在动。宁可停在差一点的地方。
    /// </remarks>
    private static readonly TimeSpan RevealWindow = TimeSpan.FromMilliseconds(250);

    private static readonly bool Diagnostics = Environment.GetEnvironmentVariable("BODIAN_LYRICS_DIAGNOSTICS") == "1";
    private static readonly ConditionalWeakTable<Page, State> States = new();
    private static readonly ILogger Logger = (Application.Current.Resources["BowenLoggerFactory"] as ILoggerFactory
        ?? NullLoggerFactory.Instance).CreateLogger("ScrollMemory");

    /// <summary>页面即将离屏：记下它各处滚到哪。</summary>
    public static void Capture(Page? page)
    {
        // 歌词页与 MV 页换的是沉浸宿主，常规页留在外壳里当背景，位置本来就没丢。
        if (page is null or Views.LyricsPage or Views.MvPage) return;
        var state = States.GetValue(page, static _ => new State());
        state.Version++;
        state.CancelRestore?.Invoke();
        state.Entries.Clear();
        Collect(page, state.Entries);
        if (Diagnostics && state.Entries.Count > 0)
            Logger.LogInformation("滚动位置记录：{Page}，{Count} 处", page.GetType().Name, state.Entries.Count);
    }

    public static void Discard(Page page)
    {
        if (!States.TryGetValue(page, out var state)) return;
        state.Version++;
        state.CancelRestore?.Invoke();
        States.Remove(page);
    }

    /// <summary>保留的列表仍在原位时跳过遮挡、计时器和二次淡入。</summary>
    public static Task RestoreAsync(Page page, bool retained)
    {
        if (!States.TryGetValue(page, out var state) || state.Entries.Count == 0) return Task.CompletedTask;
        if (retained)
        {
            state.Entries.RemoveAll(static entry =>
                entry.PreviousViewer.TryGetTarget(out var viewer) && viewer.IsLoaded
                && Near(viewer.HorizontalOffset, entry.Horizontal) && Near(viewer.VerticalOffset, entry.Vertical));
            if (state.Entries.Count == 0) return Task.CompletedTask;
        }
        var pending = state.Entries.ToList();
        state.Entries.Clear();
        var started = Stopwatch.GetTimestamp();
        var version = ++state.Version;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer = page.DispatcherQueue.CreateTimer();
        timer.Interval = RevealWindow;
        timer.IsRepeating = false;
        EventHandler<object>? layout = null;
        RoutedEventHandler? loaded = null;
        var checking = false;

        // 落位前先遮住：列表会先按「顶部」画一帧、再跳到原位置，那一下就是看得见的「闪」。
        foreach (var entry in pending) AppMotion.Hide(entry.Host);

        void Reveal(Entry entry)
        {
            if (entry.Viewer is { } viewer) viewer.ViewChanged -= OnViewChanged;
            if (version == state.Version) _ = AppMotion.RevealAsync(entry.Host);
            else AppMotion.Reset(entry.Host);
        }

        void Finish()
        {
            if (completion.Task.IsCompleted) return;
            state.CancelRestore = null;
            timer.Stop();
            timer.Tick -= OnTimeout;
            page.LayoutUpdated -= layout;
            page.Loaded -= loaded;
            foreach (var entry in pending) Reveal(entry);
            if (Diagnostics)
                Logger.LogInformation("滚动位置恢复：{Page}，耗时 {Elapsed:F2} ms，剩 {Pending} 处未落位",
                    page.GetType().Name, Stopwatch.GetElapsedTime(started).TotalMilliseconds, pending.Count);
            completion.TrySetResult();
        }

        void Check()
        {
            if (checking || completion.Task.IsCompleted) return;
            // 期间又发生了一次导航：这一页已经不是当前页，记下的位置留到下次回来再用。
            if (version != state.Version)
            {
                Finish();
                return;
            }
            if (!page.IsLoaded) return;
            // 等正常布局给出可滚范围，避免在加载回调中同步测量整页。
            checking = true;
            try
            {
                for (var index = pending.Count - 1; index >= 0; index--)
                {
                    var entry = pending[index];
                    if (entry.Host.XamlRoot is not null)
                    {
                        if (entry.Viewer is null)
                        {
                            if (ScrollOf(entry.Host) is not { } viewer) continue;
                            entry.Viewer = viewer;
                            viewer.ViewChanged += OnViewChanged;
                        }
                        if (!Place(entry, entry.Viewer)) continue;
                    }
                    // 已落位的列表立即显示，不等待同页隐藏的其他页签。
                    pending.RemoveAt(index);
                    Reveal(entry);
                }
            }
            finally { checking = false; }
            if (pending.Count == 0) Finish();
        }

        void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs args)
        {
            if (!args.IsIntermediate) Check();
        }

        void OnTimeout(DispatcherQueueTimer sender, object args) => Finish();
        state.CancelRestore = Finish;
        layout = (_, _) => Check();
        loaded = (_, _) => Check();
        page.LayoutUpdated += layout;
        page.Loaded += loaded;
        timer.Tick += OnTimeout;
        timer.Start();
        Check();
        return completion.Task;
    }

    /// <summary>把一处偏移放回去；已经到位或这一处已经不在这页上时返回 <c>true</c>。</summary>
    private static bool Place(Entry entry, ScrollViewer scroll)
    {
        if (!scroll.IsLoaded || scroll.ViewportWidth <= 0 || scroll.ViewportHeight <= 0) return false;
        // 列表刚加载时可滚范围可能仍为零，等布局完成再恢复。
        if (entry.Horizontal > Tolerance && scroll.ScrollableWidth <= 0
            || entry.Vertical > Tolerance && scroll.ScrollableHeight <= 0) return false;
        var x = Math.Min(entry.Horizontal, scroll.ScrollableWidth);
        var y = Math.Min(entry.Vertical, scroll.ScrollableHeight);
        if (!Near(scroll.HorizontalOffset, x) || !Near(scroll.VerticalOffset, y))
            scroll.ChangeView(x, y, null, true);
        return Near(scroll.HorizontalOffset, x) && Near(scroll.VerticalOffset, y);
    }

    private static void Collect(DependencyObject root, List<Entry> entries)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            // 列表自带滚动：模板里的 ScrollViewer 会随重新挂树重建，所以记的键是列表这个稳定实例。
            // 列表内部不再往下走 —— 行模板与条目会被虚拟化回收，记下来的位置会张冠李戴。
            if (child is ListViewBase list)
            {
                if (ScrollOf(list) is { } inner) Record(list, inner, entries);
                continue;
            }
            if (child is ScrollViewer viewer)
            {
                Record(viewer, viewer, entries);
                continue;
            }
            Collect(child, entries);
        }
    }

    private static void Record(FrameworkElement host, ScrollViewer scroll, List<Entry> entries)
    {
        // 没滚动过的容器不必记：绝大多数列表离屏时就停在顶上。
        if (Near(scroll.HorizontalOffset, 0) && Near(scroll.VerticalOffset, 0)) return;
        entries.Add(new Entry(host, new WeakReference<ScrollViewer>(scroll), scroll.HorizontalOffset, scroll.VerticalOffset));
    }

    /// <summary>容器自己的滚动视图；列表没有它，独立 <see cref="ScrollViewer"/> 就是它自己。</summary>
    private static ScrollViewer? ScrollOf(DependencyObject element)
    {
        if (element is ScrollViewer viewer) return viewer;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            if (ScrollOf(VisualTreeHelper.GetChild(element, index)) is { } found) return found;
        return null;
    }

    private static bool Near(double left, double right) => Math.Abs(left - right) <= Tolerance;

    private sealed class State
    {
        public int Version;
        public Action? CancelRestore;
        public List<Entry> Entries { get; } = [];
    }

    /// <summary>一处待恢复的位置：<paramref name="Host"/> 是重新挂树后仍然可用的那个元素。</summary>
    private sealed record Entry(FrameworkElement Host, WeakReference<ScrollViewer> PreviousViewer,
        double Horizontal, double Vertical)
    {
        public ScrollViewer? Viewer { get; set; }
    }
}
