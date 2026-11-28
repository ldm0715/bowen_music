using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 统一的加载中占位视图，与 <see cref="LoadErrorView"/> 共享重心与密度分级。
/// </summary>
public sealed partial class LoadingView : UserControl
{
    public static readonly DependencyProperty IsLoadingProperty =
        DependencyProperty.Register(
            nameof(IsLoading),
            typeof(bool),
            typeof(LoadingView),
            new PropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(
            nameof(Text),
            typeof(string),
            typeof(LoadingView),
            new PropertyMetadata("正在加载…", OnVisualStateChanged));

    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(
            nameof(IsCompact),
            typeof(bool),
            typeof(LoadingView),
            new PropertyMetadata(false, OnVisualStateChanged));

    public LoadingView()
    {
        InitializeComponent();
        SyncVisuals();
    }

    /// <summary>是否处于加载中。为 <c>false</c> 时隐藏并停止进度环动画。</summary>
    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    /// <summary>进度环下方/右侧的说明文案，默认「正在加载…」。</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>紧凑形态，用于侧栏与窄浮层。</summary>
    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    private static void OnVisualStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((LoadingView)d).SyncVisuals();

    private void SyncVisuals()
    {
        var active = IsLoading;
        var label = Text ?? "";
        var hasLabel = !string.IsNullOrWhiteSpace(label);

        if (!active)
        {
            FullHost.Visibility = Visibility.Collapsed;
            CompactHost.Visibility = Visibility.Collapsed;
            FullRing.IsActive = false;
            CompactRing.IsActive = false;
            return;
        }

        if (IsCompact)
        {
            FullHost.Visibility = Visibility.Collapsed;
            FullRing.IsActive = false;

            CompactHost.Visibility = Visibility.Visible;
            CompactRing.IsActive = true;
            CompactLabel.Text = label;
            CompactLabel.Visibility = hasLabel ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            CompactHost.Visibility = Visibility.Collapsed;
            CompactRing.IsActive = false;

            FullHost.Visibility = Visibility.Visible;
            FullRing.IsActive = true;
            FullLabel.Text = label;
            FullLabel.Visibility = hasLabel ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
