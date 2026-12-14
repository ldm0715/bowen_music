using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 叠在侧栏右边缘的水平拖拽调宽手柄。
/// 平时完全透明，悬停或拖拽时显示居中细竖线并切换左右缩放光标，双击可复位默认宽度。
/// </summary>
public sealed class SidebarResizeHandle : ContentControl
{
    public const double HitWidth = 8;

    private readonly InputSystemCursor _resizeCursor =
        InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);

    private readonly Border _indicator;
    private uint? _capturedPointerId;
    private bool _isPointerOver;
    private double _dragStartWindowX;

    public SidebarResizeHandle()
    {
        Width = HitWidth;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        IsTabStop = false;

        _indicator = new Border
        {
            Width = 2,
            CornerRadius = new CornerRadius(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 8, 0, 8),
            Opacity = 0,
            IsHitTestVisible = false,
            Background = ResolveIndicatorBrush(),
        };

        var root = new Grid
        {
            Background = new SolidColorBrush(Colors.Transparent),
        };
        root.Children.Add(_indicator);
        Content = root;

        ActualThemeChanged += (_, _) => _indicator.Background = ResolveIndicatorBrush();
        PointerEntered += OnPointerEntered;
        PointerExited += OnPointerExited;
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCanceled += OnPointerCanceled;
        PointerCaptureLost += OnPointerCaptureLost;
        DoubleTapped += OnDoubleTapped;
        Unloaded += OnUnloaded;
    }

    public event EventHandler? ResizeStarted;

    /// <summary>拖拽过程中的水平位移增量（相对拖拽起点的逻辑像素差值）。</summary>
    public event EventHandler<double>? ResizeDelta;

    public event EventHandler? ResizeCompleted;

    public event EventHandler? ResetRequested;

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = true;
        ProtectedCursor = _resizeCursor;
        UpdateIndicatorVisual();
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerOver = false;
        if (_capturedPointerId is null)
        {
            ProtectedCursor = null;
        }
        UpdateIndicatorVisual();
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(null);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (!CapturePointer(e.Pointer))
        {
            return;
        }

        _capturedPointerId = e.Pointer.PointerId;
        _dragStartWindowX = point.Position.X;
        ProtectedCursor = _resizeCursor;
        UpdateIndicatorVisual();
        ResizeStarted?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_capturedPointerId != e.Pointer.PointerId)
        {
            return;
        }

        var currentX = e.GetCurrentPoint(null).Position.X;
        ResizeDelta?.Invoke(this, currentX - _dragStartWindowX);
        e.Handled = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_capturedPointerId != e.Pointer.PointerId)
        {
            return;
        }

        EndDrag(e.Pointer);
        e.Handled = true;
    }

    private void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_capturedPointerId != e.Pointer.PointerId)
        {
            return;
        }

        EndDrag(e.Pointer);
    }

    private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_capturedPointerId != e.Pointer.PointerId)
        {
            return;
        }

        EndDrag(pointer: null);
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        ResetRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isPointerOver = false;
        if (_capturedPointerId is not null)
        {
            EndDrag(pointer: null);
        }
        else
        {
            ProtectedCursor = null;
            UpdateIndicatorVisual();
        }
    }

    private void EndDrag(Pointer? pointer)
    {
        _capturedPointerId = null;
        if (pointer is not null)
        {
            ReleasePointerCapture(pointer);
        }

        if (!_isPointerOver)
        {
            ProtectedCursor = null;
        }

        UpdateIndicatorVisual();
        ResizeCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateIndicatorVisual()
    {
        if (_capturedPointerId is not null)
        {
            _indicator.Opacity = 0.85;
        }
        else if (_isPointerOver)
        {
            _indicator.Opacity = 0.45;
        }
        else
        {
            _indicator.Opacity = 0;
        }
    }

    private Brush ResolveIndicatorBrush()
    {
        if (Resources.TryGetValue("ControlStrokeColorDefaultBrush", out var local) && local is Brush localBrush)
        {
            return localBrush;
        }

        if (Application.Current.Resources.TryGetValue("TextFillColorTertiaryBrush", out var app) && app is Brush appBrush)
        {
            return appBrush;
        }

        return new SolidColorBrush(ActualTheme == ElementTheme.Light ? Colors.Black : Colors.White);
    }
}
