using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 造一个跟随应用主题、并且收紧了内边距的对话框。
/// </summary>
/// <remarks>
/// <para>
/// <b>主题：</b>代码构造的 <see cref="ContentDialog"/> 不在可视树里，
/// <b>不会继承外壳上那个 <c>RequestedTheme</c></b> —— 不显式设就永远跟随系统，
/// 应用内切成深色时它还是一块白板。所以调用方必须把当前主题传进来
/// （外壳页面用 <c>Theme.RequestedTheme</c>，页面用 <c>ActualTheme</c>）。
/// </para>
/// <para>
/// <b>内边距：</b>WinUI 的对话框模板（<c>generic.xaml</c> 的 <c>DefaultContentDialogStyle</c>）
/// 给内容区与按钮区<b>各</b>留了一份 <c>ContentDialogPadding</c>（<c>24</c> 四边），
/// 两段叠起来，内容底下就凭空多出 48 的空档，按钮区自己也撑到 80 高 ——
/// 而里面只有两个扁按钮。这里收到上下 12。
/// </para>
/// <para>
/// 同一个模板还给了 <c>ContentDialogMinHeight = 184</c>：内容不够高时它会把对话框整个撑起来，
/// 多出的高度全堆在内容下方，看着就是「这一行下面怎么这么空」。一并解掉。
/// 宽度也一并收到 360（默认 <c>MaxWidth</c> 是 548，内容只有一栏时左右空一大片）。
/// </para>
/// <para>
/// <b>窄对话框用这个，宽内容自己覆写 <c>ContentDialogMaxWidth</c></b> ——
/// 编辑歌单那种带标签网格的内容 360 摆不下。
/// </para>
/// </remarks>
internal static class AppDialogs
{
    /// <summary>默认宽度上限。</summary>
    public const double DefaultMaxWidth = 360;

    /// <param name="title">
    /// 标题。为 <c>null</c> 时不设标题 —— 内容自带标题的对话框（例如登录：页签本身就是标题）
    /// 再加一行是重复的，而且会把顶部留白撑开。
    /// </param>
    public static ContentDialog Create(string? title, XamlRoot xamlRoot, ElementTheme theme, double maxWidth = DefaultMaxWidth)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = theme,
        };

        if (!string.IsNullOrEmpty(title))
        {
            dialog.Title = title;
        }

        dialog.Resources["ContentDialogPadding"] = new Thickness(24, 12, 24, 12);
        dialog.Resources["ContentDialogMinHeight"] = 0d;
        dialog.Resources["ContentDialogMinWidth"] = 320d;
        dialog.Resources["ContentDialogMaxWidth"] = maxWidth;

        return dialog;
    }

    /// <summary>
    /// 读取当前视口逻辑尺寸，优先取根元素的实际宽高以实时反映窗口缩放。
    /// </summary>
    public static Size GetViewportSize(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null)
        {
            return new Size(1200, 800);
        }

        if (xamlRoot.Content is FrameworkElement host
            && host.ActualWidth > 0
            && host.ActualHeight > 0)
        {
            return new Size(host.ActualWidth, host.ActualHeight);
        }

        var size = xamlRoot.Size;
        return size.Width > 0 && size.Height > 0 ? size : new Size(1200, 800);
    }

    /// <summary>
    /// 监听窗口视口尺寸变化（同时挂 ContentDialog.SizeChanged、根元素 SizeChanged 与 XamlRoot.Changed）。
    /// </summary>
    public static IDisposable SubscribeViewportResize(
        XamlRoot xamlRoot,
        Action<Size> onSizeChanged,
        ContentDialog? dialog = null)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(onSizeChanged);

        return new ViewportResizeSubscription(xamlRoot, dialog, onSizeChanged);
    }

    private sealed class ViewportResizeSubscription : IDisposable
    {
        private readonly XamlRoot _xamlRoot;
        private readonly ContentDialog? _dialog;
        private readonly FrameworkElement? _host;
        private readonly Action<Size> _onSizeChanged;
        private Size? _lastViewport;
        private bool _closing;
        private bool _disposed;

        public ViewportResizeSubscription(XamlRoot xamlRoot, ContentDialog? dialog, Action<Size> onSizeChanged)
        {
            _xamlRoot = xamlRoot;
            _dialog = dialog;
            _host = xamlRoot.Content as FrameworkElement;
            _onSizeChanged = onSizeChanged;

            _xamlRoot.Changed += OnXamlRootChanged;
            if (_host is not null)
            {
                _host.SizeChanged += OnHostSizeChanged;
            }
            if (_dialog is not null)
            {
                _dialog.SizeChanged += OnDialogSizeChanged;
                _dialog.Closing += OnDialogClosing;
            }
        }

        private void Notify(Size size)
        {
            if (_disposed || _closing)
            {
                return;
            }

            if (_lastViewport is { } last
                && Math.Abs(last.Width - size.Width) < 0.5
                && Math.Abs(last.Height - size.Height) < 0.5)
            {
                return;
            }

            _lastViewport = size;
            _onSizeChanged(size);
            _dialog?.InvalidateMeasure();
        }

        private void OnDialogClosing(ContentDialog sender, ContentDialogClosingEventArgs args) =>
            _closing = true;

        private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) =>
            Notify(GetViewportSize(_xamlRoot));

        private void OnHostSizeChanged(object sender, SizeChangedEventArgs args)
        {
            var size = args.NewSize.Width > 0 && args.NewSize.Height > 0
                ? args.NewSize
                : GetViewportSize(_xamlRoot);
            Notify(size);
        }

        private void OnDialogSizeChanged(object sender, SizeChangedEventArgs args) =>
            Notify(GetViewportSize(_xamlRoot));

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _xamlRoot.Changed -= OnXamlRootChanged;
            if (_host is not null)
            {
                _host.SizeChanged -= OnHostSizeChanged;
            }
            if (_dialog is not null)
            {
                _dialog.SizeChanged -= OnDialogSizeChanged;
                _dialog.Closing -= OnDialogClosing;
            }
        }
    }
}
