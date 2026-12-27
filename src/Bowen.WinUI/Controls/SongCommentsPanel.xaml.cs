using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using Bowen.Core.Models;
using Bowen.WinUI.ViewModels;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VirtualKey = Windows.System.VirtualKey;
using Windows.UI.Core;

namespace Bowen.WinUI.Controls;

/// <summary>评论图片的右键动作。</summary>
public enum CommentImageAction
{
    Copy,
    Save,
}

/// <summary>评论图片右键请求：图片地址与要执行的动作。</summary>
public sealed record CommentImageRequest(Uri ImageUri, CommentImageAction Action);

public sealed partial class SongCommentsPanel : UserControl
{
    private readonly HashSet<TextBlock> _pendingContent = [];
    private readonly DispatcherQueueTimer _scrollIdle;
    private static readonly TimeSpan ScrollIdleDelay = TimeSpan.FromMilliseconds(160);
    private long _lastScroll;
    private readonly Dictionary<ListViewBase, ScrollViewer> _scrollViewers = [];
    private bool _scrolling;
    private bool _resetScroll;
    private readonly MenuFlyout _imageMenu;
    private Uri? _contextImageUri;

    public SongCommentsPanel(SongCommentsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ViewModel = viewModel;
        InitializeComponent();
        // 同一首歌重新打开不重载列表，位置自然保留；换歌时把新列表退回顶部。
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.Items.CollectionChanged += OnCommentsChanged;
        _imageMenu = BuildImageMenu();
        _scrollIdle = DispatcherQueue.CreateTimer();
        _scrollIdle.IsRepeating = false;
        CommentsList.ContainerContentChanging += AttachScrollViewer;
        RepliesList.ContainerContentChanging += AttachScrollViewer;
        Loaded += (_, _) =>
        {
            TryAttachScrollViewer(CommentsList);
            TryAttachScrollViewer(RepliesList);
        };
        Unloaded += (_, _) =>
        {
            foreach (var viewer in _scrollViewers.Values) viewer.ViewChanged -= OnScrollChanged;
            _scrollViewers.Clear();
            SetScrolling(false);
        };
    }

    public SongCommentsViewModel ViewModel { get; }
    public event EventHandler? CloseRequested;
    public event EventHandler<bool>? ScrollingChanged;

    private void OnScrollChanged(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (!ViewModel.IsOpen) return;
        _lastScroll = Stopwatch.GetTimestamp();
        SetScrolling(true);
    }

    private void OnScrollIdle(DispatcherQueueTimer sender, object args)
    {
        if (!_scrolling) return;
        var remaining = ScrollIdleDelay - Stopwatch.GetElapsedTime(_lastScroll);
        if (remaining <= TimeSpan.FromMilliseconds(1))
        {
            SetScrolling(false);
            return;
        }
        sender.Interval = remaining;
        sender.Start();
    }

    private void AttachScrollViewer(ListViewBase list, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue) TryAttachScrollViewer(list);
    }

    private void TryAttachScrollViewer(ListViewBase list)
    {
        if (_scrollViewers.ContainsKey(list)) return;
        // 首个容器出现时列表模板已就绪，主评论和回复各订阅一次。
        for (DependencyObject? parent = list.ItemsPanelRoot; parent is not null && parent != list;
            parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ScrollViewer viewer) continue;
            _scrollViewers.Add(list, viewer);
            viewer.ViewChanged += OnScrollChanged;
            break;
        }
    }

    private void SetScrolling(bool scrolling)
    {
        if (_scrolling == scrolling) return;
        _scrolling = scrolling;
        if (scrolling)
        {
            _scrollIdle.Interval = ScrollIdleDelay;
            _scrollIdle.Tick += OnScrollIdle;
            _scrollIdle.Start();
        }
        else
        {
            _scrollIdle.Stop();
            _scrollIdle.Tick -= OnScrollIdle;
        }
        ScrollingChanged?.Invoke(this, scrolling);
    }

    /// <summary>请求分享某条评论；由宿主渲染卡片。</summary>
    public event EventHandler<SongCommentRow>? ShareRequested;

    /// <summary>请求复制或保存评论图片。</summary>
    public event EventHandler<CommentImageRequest>? ImageActionRequested;

    private MenuFlyout BuildImageMenu()
    {
        var menu = new MenuFlyout();
        var copy = new MenuFlyoutItem { Text = "复制图片", Icon = IconGeometry.CreatePathIcon("IconCopy") };
        copy.Click += (_, _) => RequestImageAction(CommentImageAction.Copy);
        var save = new MenuFlyoutItem { Text = "另存为…", Icon = IconGeometry.CreatePathIcon("IconDownload") };
        save.Click += (_, _) => RequestImageAction(CommentImageAction.Save);
        menu.Items.Add(copy);
        menu.Items.Add(save);
        return menu;
    }

    private void RequestImageAction(CommentImageAction action)
    {
        if (_contextImageUri is { } uri) ImageActionRequested?.Invoke(this, new CommentImageRequest(uri, action));
    }

    private void OnCommentImageContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: SongCommentRow { ImageUri: { } uri } } element) return;
        _contextImageUri = uri;
        var options = new FlyoutShowOptions();
        if (args.TryGetPosition(element, out var position)) options.Position = position;
        _imageMenu.Hide();
        _imageMenu.ShowAt(element, options);
        args.Handled = true;
    }

    private void OnCommentShareClick(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is SongCommentRow row) ShareRequested?.Invoke(this, row);
    }

    /// <summary>
    /// 把焦点移到关闭按钮。
    /// </summary>
    /// <remarks>
    /// <b>默认 Programmatic</b>：焦点框是给键盘用户的，鼠标点击之后也用 Keyboard 移焦点，
    /// 关闭按钮上会留下一圈白边，看着像选中态没清掉。键盘路径由调用方显式传 Keyboard。
    /// </remarks>
    public void FocusCloseButton(FocusState focusState = FocusState.Programmatic)
        => CloseButton.Focus(focusState);
    private void OnCloseClick(object sender, RoutedEventArgs args) => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>正文尺寸或绑定变化后，按最终布局同步展开按钮。</summary>
    private void OnCommentContentSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (sender is TextBlock block) ScheduleContentToggleUpdate(block);
    }

    private void OnCommentContentLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is TextBlock block) ScheduleContentToggleUpdate(block);
    }

    private void OnCommentContentDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is TextBlock block) ScheduleContentToggleUpdate(block);
    }

    private void ScheduleContentToggleUpdate(TextBlock block)
    {
        // 同一次容器复用可能同时触发加载、尺寸和数据变化，按最终绑定检查一次。
        if (!_pendingContent.Add(block)) return;
        if (!block.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _pendingContent.Remove(block);
            if (block.IsLoaded) UpdateContentToggle(block);
        })) _pendingContent.Remove(block);
    }

    private void UpdateContentToggle(TextBlock block)
    {
        if (block.DataContext is not SongCommentRow row || block.ActualWidth <= 0) return;

        // 短评论直接使用 XAML 的测量结果。仅在折叠边界可能漏报时补测全文。
        if (!row.IsContentExpanded)
        {
            row.IsContentTrimmed = block.IsTextTrimmed || row.ContentHasMoreLines
                || (block.ActualHeight + 1 >= block.LineHeight * Formats.CommentCollapsedLines && NeedsExpansion(block));
        }

        if (VisualTreeHelper.GetParent(block) is not Panel parent) return;
        var button = parent.FindName("ContentToggle") as HyperlinkButton
            ?? parent.Children.OfType<HyperlinkButton>().FirstOrDefault();
        var visibility = row.ShowContentToggle ? Visibility.Visible : Visibility.Collapsed;
        if (button is null || button.Visibility == visibility) return;
        button.Visibility = visibility;
        // 让列表在下一轮正常布局中更新行高，滚动期间不强制同步布局。
        for (DependencyObject? current = button; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is ListViewItem item)
            {
                item.InvalidateMeasure();
                break;
            }
            if (current is ListViewBase) break;
        }
    }

    private static bool NeedsExpansion(TextBlock block)
    {
        try
        {
            var device = CanvasDevice.GetSharedDevice();
            using var format = new CanvasTextFormat
            {
                FontFamily = block.FontFamily.Source,
                FontSize = (float)block.FontSize,
                FontWeight = block.FontWeight,
                FontStyle = block.FontStyle,
                WordWrapping = CanvasWordWrapping.Wrap,
            };

            // XAML 的 LineHeight 是固定行高；0 表示按字体自然行高，交给 Canvas 默认值。
            if (block.LineHeight > 0)
            {
                format.LineSpacing = (float)block.LineHeight;
                format.LineSpacingMode = CanvasLineSpacingMode.Uniform;
            }

            using var layout = new CanvasTextLayout(
                device, block.Text ?? "", format, (float)block.ActualWidth, 0);

            var collapsed = block.ActualHeight - block.Padding.Top - block.Padding.Bottom;
            var full = layout.LayoutBounds.Height;
            return full > collapsed + 1;
        }
        catch
        {
            return false;
        }
    }

    private async void OnRecommendedClick(object sender, RoutedEventArgs args)
    {
        // ToggleButton 会自行反转 IsChecked；同一排序再点一次时保持选中。
        RecommendedButton.IsChecked = true;
        LatestButton.IsChecked = false;
        await ViewModel.ChangeSortAsync(SongCommentSort.Recommended);
        ScrollToTop();
    }

    private async void OnLatestClick(object sender, RoutedEventArgs args)
    {
        LatestButton.IsChecked = true;
        RecommendedButton.IsChecked = false;
        await ViewModel.ChangeSortAsync(SongCommentSort.Latest);
        ScrollToTop();
    }

    private async void OnEditorKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter
            && (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & CoreVirtualKeyStates.Down) != 0)
        {
            args.Handled = true;
            if (ViewModel.PublishCommand.CanExecute(null)) await ViewModel.PublishCommand.ExecuteAsync(null);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SongCommentsViewModel.MusicId)) _resetScroll = true;
        if (args.PropertyName == nameof(SongCommentsViewModel.IsOpen) && !ViewModel.IsOpen) SetScrolling(false);
    }

    /// <summary>换歌后的第一批评论进列表时把位置退回顶部。</summary>
    private void OnCommentsChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (!_resetScroll || ViewModel.Items.Count == 0) return;
        _resetScroll = false;
        ScrollToTop();
    }

    private void ScrollToTop()
    {
        var first = ViewModel.Items.FirstOrDefault();
        if (first is null) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ViewModel.IsOpen && ViewModel.IsListOpen && ReferenceEquals(first, ViewModel.Items.FirstOrDefault()))
                CommentsList.ScrollIntoView(first, ScrollIntoViewAlignment.Leading);
        });
    }
}
