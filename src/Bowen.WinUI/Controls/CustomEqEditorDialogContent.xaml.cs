using Bowen.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 自定义十段均衡器的独立对话框内容，随主窗口视口实时自适应宽高。
/// </summary>
public sealed partial class CustomEqEditorDialogContent : UserControl
{
    private const int BandCount = 10;
    private const double MinBandWidth = 28;
    private const double BandLabelVerticalPadding = 40;

    private ItemsWrapGrid? _bandsWrapGrid;
    private double _bandRowHeight = 204;

    public CustomEqEditorDialogContent(AudioEffectsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ViewModel = viewModel;
        InitializeComponent();
    }

    public AudioEffectsViewModel ViewModel { get; }

    public void UpdateAdaptiveBounds(Size viewport)
    {
        var maxWidthByViewport = Math.Max(340, viewport.Width - 112);
        var targetWidth = Math.Clamp(viewport.Width * 0.50, 440, 740);
        var nextWidth = Math.Round(Math.Min(targetWidth, maxWidthByViewport));

        var maxHeight = Math.Clamp(viewport.Height * 0.78 - 120, 280, 620);
        var nextMaxHeight = Math.Round(Math.Min(maxHeight, Math.Max(260, viewport.Height - 160)));

        var nextBandRowHeight = Math.Round(Math.Clamp(viewport.Height * 0.28, 172, 260));
        var scaleHeight = Math.Max(100, nextBandRowHeight - BandLabelVerticalPadding);

        var changed = Math.Abs(RootGrid.Width - nextWidth) >= 0.5
            || Math.Abs(RootGrid.MaxHeight - nextMaxHeight) >= 0.5
            || Math.Abs(_bandRowHeight - nextBandRowHeight) >= 0.5;

        if (!changed)
        {
            return;
        }

        _bandRowHeight = nextBandRowHeight;
        RootGrid.Width = nextWidth;
        RootGrid.MaxHeight = nextMaxHeight;
        ScaleGrid.Height = scaleHeight;

        if (_bandsWrapGrid is not null)
        {
            _bandsWrapGrid.ItemHeight = nextBandRowHeight;
        }

        UpdateBandColumnWidth();
        RootGrid.InvalidateMeasure();
        InvalidateMeasure();
    }

    private void OnBandsWrapGridLoaded(object sender, RoutedEventArgs e)
    {
        _bandsWrapGrid = sender as ItemsWrapGrid;
        if (_bandsWrapGrid is not null)
        {
            _bandsWrapGrid.ItemHeight = _bandRowHeight;
        }

        UpdateBandColumnWidth();
    }

    private void OnBandsHostSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateBandColumnWidth();

    private void UpdateBandColumnWidth()
    {
        if (_bandsWrapGrid is null || BandsHost.ActualWidth <= 0)
        {
            return;
        }

        var availableWidth = Math.Max(0, BandsHost.ActualWidth - 2);
        _bandsWrapGrid.ItemWidth = Math.Max(MinBandWidth, Math.Floor(availableWidth / BandCount));
    }
}
