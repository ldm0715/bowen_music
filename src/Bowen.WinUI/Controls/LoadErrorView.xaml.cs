using System.Windows.Input;
using Bowen.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 统一的加载失败占位视图：展示错误图标、中文摘要、简要错误代码/原因，并提供「重试」与「查看详情」。
/// </summary>
public sealed partial class LoadErrorView : UserControl
{
    public static readonly DependencyProperty ErrorProperty =
        DependencyProperty.Register(
            nameof(Error),
            typeof(LoadErrorInfo),
            typeof(LoadErrorView),
            new PropertyMetadata(null, OnVisualStateChanged));

    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(
            nameof(IsCompact),
            typeof(bool),
            typeof(LoadErrorView),
            new PropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty RetryCommandProperty =
        DependencyProperty.Register(
            nameof(RetryCommand),
            typeof(ICommand),
            typeof(LoadErrorView),
            new PropertyMetadata(null));

    private bool _dialogOpen;

    public LoadErrorView()
    {
        InitializeComponent();
        SyncVisuals();
    }

    /// <summary>用户点了「重试」。没有挂 <see cref="RetryCommand"/> 时由宿主订阅这个事件。</summary>
    public event EventHandler? RetryRequested;

    /// <summary>当前要显示的错误。为 <c>null</c> 时控件整体收起。</summary>
    public LoadErrorInfo? Error
    {
        get => (LoadErrorInfo?)GetValue(ErrorProperty);
        set => SetValue(ErrorProperty, value);
    }

    /// <summary>紧凑形态，用于侧栏与窄浮层。</summary>
    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>点击「重试」时执行的命令。</summary>
    public ICommand? RetryCommand
    {
        get => (ICommand?)GetValue(RetryCommandProperty);
        set => SetValue(RetryCommandProperty, value);
    }

    private static void OnVisualStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((LoadErrorView)d).SyncVisuals();

    private void SyncVisuals()
    {
        var error = Error;
        if (error is null)
        {
            FullHost.Visibility = Visibility.Collapsed;
            CompactHost.Visibility = Visibility.Collapsed;
            return;
        }

        var iconKey = error.Kind switch
        {
            LoadErrorKind.Network => "IconNetworkOff",
            LoadErrorKind.Timeout => "IconTimeout",
            _ => "IconErrorCircle",
        };

        var iconPath = IconGeometry.Paths(iconKey);
        var brief = error.BriefText;

        if (IsCompact)
        {
            FullHost.Visibility = Visibility.Collapsed;
            CompactHost.Visibility = Visibility.Visible;
            CompactIcon.Data = iconPath;
            CompactTitleText.Text = error.Title;
            CompactBriefText.Text = brief;
            CompactBriefText.Visibility = string.IsNullOrWhiteSpace(brief) ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            CompactHost.Visibility = Visibility.Collapsed;
            FullHost.Visibility = Visibility.Visible;
            FullIcon.Data = iconPath;
            FullTitleText.Text = error.Title;
            FullSummaryText.Text = error.Summary;
            FullBriefText.Text = brief;
            FullBriefHost.Visibility = string.IsNullOrWhiteSpace(brief) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        if (RetryCommand is { } command && command.CanExecute(null))
        {
            command.Execute(null);
        }

        RetryRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void OnDetailClick(object sender, RoutedEventArgs e)
    {
        if (_dialogOpen || Error is not { } error || XamlRoot is null)
        {
            return;
        }

        _dialogOpen = true;
        try
        {
            var dialog = AppDialogs.Create("错误详情", XamlRoot, ActualTheme, maxWidth: 560);
            dialog.PrimaryButtonText = "复制详情";
            dialog.CloseButtonText = "关闭";
            dialog.DefaultButton = ContentDialogButton.Close;

            var detailText = new TextBlock
            {
                Text = error.DetailText,
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                LineHeight = 18,
            };

            var scroller = new ScrollViewer
            {
                Content = detailText,
                MaxHeight = 360,
                Padding = new Thickness(12, 10, 12, 10),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };

            var container = new Border
            {
                Child = scroller,
                Style = (Style)Resources["DetailContainerStyle"],
            };

            dialog.Content = container;

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                TryCopyToClipboard(error.DetailText);
            }
        }
        catch (Exception)
        {
            // 对话框已存在或窗口关闭时不打崩界面。
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private static void TryCopyToClipboard(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch (Exception)
        {
            // 剪贴板占用时静默忽略。
        }
    }
}
