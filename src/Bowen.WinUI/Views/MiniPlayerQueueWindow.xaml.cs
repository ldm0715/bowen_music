using Bowen.Core.Models;
using Bowen.WinUI.Controls;
using Bowen.WinUI.Services;
using Bowen.WinUI.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace Bowen.WinUI.Views;

/// <summary>小窗的独立透明伴随队列窗口：紧贴小窗正上方或正下方，避免展开时重排内容条窗口。</summary>
public sealed partial class MiniPlayerQueueWindow : Window
{
    private const double CornerRadiusDip = 12;

    private readonly PlayQueueViewModel _queue;
    private readonly ILogger _logger;
    private readonly nint _handle;

    private PlayQueuePanel? _queueView;
    private bool _everShown;
    private bool _isOpen;
    private WindowPlacement _rect = new(0, 0, 0, 0);

    public ThemeViewModel Theme { get; }

    public event EventHandler? CloseRequested;

    public MiniPlayerQueueWindow(PlayQueueViewModel queue, ThemeViewModel theme, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(theme);

        _queue = queue;
        Theme = theme;
        _logger = logger ?? NullLogger.Instance;

        InitializeComponent();

        _handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ConfigureWindowForm();

        Closed += (_, _) => ReleaseQueueView();
    }

    public bool IsOpen => _isOpen;

    public WindowPlacement CurrentRect => _rect;

    public void ShowPanel(WindowPlacement bounds, MiniPlayerPanelSide side)
    {
        _rect = bounds;
        _isOpen = true;

        ApplyChrome(side);
        EnsureQueueView();

        var position = AppWindow.Position;
        var size = AppWindow.Size;
        if (position.X != bounds.X || position.Y != bounds.Y || size.Width != bounds.Width || size.Height != bounds.Height)
        {
            AppWindow.MoveAndResize(new RectInt32(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        }

        PlayingBars.SetWindowRendering(Root.XamlRoot, true);

        if (_everShown)
        {
            AppWindow.Show(activateWindow: false);
        }
        else
        {
            _everShown = true;
            Activate();
        }

        KeepOnTop();
    }

    public void HidePanel()
    {
        if (!_isOpen && !_everShown)
        {
            return;
        }

        _isOpen = false;
        PlayingBars.SetWindowRendering(Root.XamlRoot, false);
        ReleaseQueueView();
        AppWindow.Hide();
    }

    public void KeepOnTop()
    {
        if (!_isOpen)
        {
            return;
        }

        var style = (long)NativeMethods.GetWindowLongPtr(_handle, NativeMethods.GwlExStyle);
        if ((style & NativeMethods.WsExTopmost) != 0)
        {
            return;
        }

        NativeMethods.SetWindowPos(_handle, NativeMethods.HwndTopmost, 0, 0, 0, 0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
    }

    private void ConfigureWindowForm()
    {
        SystemBackdrop = new TransparentBackdrop(_handle, _logger);

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        var exStyle = (long)NativeMethods.GetWindowLongPtr(_handle, NativeMethods.GwlExStyle);
        NativeMethods.SetWindowLongPtr(
            _handle,
            NativeMethods.GwlExStyle,
            (nint)(exStyle | NativeMethods.WsExLayered | NativeMethods.WsExToolWindow));

        var style = (long)NativeMethods.GetWindowLongPtr(_handle, NativeMethods.GwlStyle);
        NativeMethods.SetWindowLongPtr(
            _handle,
            NativeMethods.GwlStyle,
            (nint)(style & ~(NativeMethods.WsCaption | NativeMethods.WsThickFrame)));

        NativeMethods.SetWindowPos(
            _handle,
            0,
            0,
            0,
            0,
            0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder
                | NativeMethods.SwpNoActivate | NativeMethods.SwpFrameChanged);

        var corner = NativeMethods.DwmcpDoNotRound;
        _ = NativeMethods.DwmSetWindowAttribute(
            _handle,
            NativeMethods.DwmwaWindowCornerPreference,
            ref corner,
            sizeof(int));
    }

    private void ApplyChrome(MiniPlayerPanelSide side)
    {
        if (side == MiniPlayerPanelSide.Down)
        {
            QueueCard.CornerRadius = new CornerRadius(0, 0, CornerRadiusDip, CornerRadiusDip);
            QueueCard.Padding = new Thickness(0, 0, 0, 6);
        }
        else
        {
            QueueCard.CornerRadius = new CornerRadius(CornerRadiusDip, CornerRadiusDip, 0, 0);
            QueueCard.Padding = new Thickness(0);
        }
    }

    private void EnsureQueueView()
    {
        if (_queueView is not null)
        {
            return;
        }

        _queueView = new PlayQueuePanel { ViewModel = _queue };
        _queueView.ClearRequested += OnClearQueueRequested;
        _queueView.CloseRequested += OnCloseQueueRequested;
        QueueCard.Child = _queueView;
    }

    private void ReleaseQueueView()
    {
        if (_queueView is null)
        {
            return;
        }

        _queueView.ClearRequested -= OnClearQueueRequested;
        _queueView.CloseRequested -= OnCloseQueueRequested;
        QueueCard.Child = null;
        _queueView.ClearValue(PlayQueuePanel.ViewModelProperty);
        _queueView = null;
    }

    private void OnCloseQueueRequested(object? sender, EventArgs args) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private async void OnClearQueueRequested(object? sender, EventArgs args)
    {
        var dialog = AppDialogs.Create("清空播放列表？", Root.XamlRoot, Root.ActualTheme);
        dialog.Content = "只会清掉这一份播放队列，正在播的这首会继续放完。";
        dialog.PrimaryButtonText = "清空";
        dialog.CloseButtonText = "取消";
        dialog.DefaultButton = ContentDialogButton.Close;

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _queue.Clear();
    }
}
