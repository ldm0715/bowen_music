using Bowen.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Bowen.WinUI.Controls;

public sealed partial class AudioEffectsPanel : UserControl
{
    private const double GridWidthSafetyMargin = 4;
    private const double ThreeColumnThreshold = 460;
    private const double TwoColumnThreshold = 260;

    private ItemsWrapGrid? _presetWrapGrid;
    private ItemsWrapGrid? _customWrapGrid;
    private ItemsWrapGrid? _ambientWrapGrid;
    private bool _isDialogOpen;

    public AudioEffectsPanel() => InitializeComponent();

    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel),
        typeof(AudioEffectsViewModel),
        typeof(AudioEffectsPanel),
        new PropertyMetadata(null, (sender, _) => ((AudioEffectsPanel)sender).Bindings.Update()));

    public AudioEffectsViewModel ViewModel
    {
        get => (AudioEffectsViewModel)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>打开自定义均衡器对话框前通知外层宿主收起 Flyout。</summary>
    public event EventHandler? FlyoutCloseRequested;

    private void OnPanelSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateMaxHeights();

    private void OnPresetGridSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateWrapGridWidth(PresetGridView, _presetWrapGrid);

    private void OnCustomGridSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateWrapGridWidth(CustomGridView, _customWrapGrid);

    private void OnAmbientGridSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateWrapGridWidth(AmbientGridView, _ambientWrapGrid);

    private void OnPresetWrapGridLoaded(object sender, RoutedEventArgs e)
    {
        _presetWrapGrid = sender as ItemsWrapGrid;
        UpdateWrapGridWidth(PresetGridView, _presetWrapGrid);
    }

    private void OnCustomWrapGridLoaded(object sender, RoutedEventArgs e)
    {
        _customWrapGrid = sender as ItemsWrapGrid;
        UpdateWrapGridWidth(CustomGridView, _customWrapGrid);
    }

    private void OnAmbientWrapGridLoaded(object sender, RoutedEventArgs e)
    {
        _ambientWrapGrid = sender as ItemsWrapGrid;
        UpdateWrapGridWidth(AmbientGridView, _ambientWrapGrid);
    }

    private static void UpdateWrapGridWidth(GridView gridView, ItemsWrapGrid? wrapGrid)
    {
        if (wrapGrid is null)
        {
            return;
        }

        var availableWidth = gridView.ActualWidth
            - gridView.Padding.Left
            - gridView.Padding.Right
            - GridWidthSafetyMargin;
        if (availableWidth <= 0)
        {
            return;
        }

        var columns = ResolveColumns(availableWidth);
        var itemWidth = Math.Floor(availableWidth / columns);
        if (itemWidth > 0)
        {
            wrapGrid.MaximumRowsOrColumns = columns;
            wrapGrid.ItemWidth = itemWidth;
        }
    }

    private void UpdateMaxHeights()
    {
        var viewportHeight = AppDialogs.GetViewportSize(XamlRoot).Height;
        var listMaxHeight = Math.Clamp(Math.Floor(viewportHeight * 0.42), 210, 380);
        PresetGridView.MaxHeight = listMaxHeight;
        CustomGridView.MaxHeight = listMaxHeight;
    }

    private static int ResolveColumns(double width) =>
        width >= ThreeColumnThreshold ? 3 : width >= TwoColumnThreshold ? 2 : 1;

    private void OnPresetClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AudioEffectPresetItem item)
        {
            ViewModel?.SelectPresetCommand.Execute(item);
        }
    }

    private void OnCustomPresetClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CustomEqPresetItem item)
        {
            ViewModel?.SelectCustomPresetCommand.Execute(item);
        }
    }

    private void OnAmbientClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AmbientSoundItem item)
        {
            ViewModel?.SelectAmbientCommand.Execute(item);
            AmbientFlyout.Hide();
        }
    }

    private void OnAmbientFlyoutOpening(object? sender, object e)
    {
        var viewport = AppDialogs.GetViewportSize(XamlRoot);
        var targetWidth = ActualWidth > 0 ? ActualWidth - 16 : 320;
        AmbientGridView.Width = Math.Clamp(Math.Floor(targetWidth), 300, 520);
        AmbientGridView.MaxHeight = Math.Clamp(Math.Floor(viewport.Height * 0.42), 200, 320);
        UpdateWrapGridWidth(AmbientGridView, _ambientWrapGrid);
    }

    private async void OnAddCustomClick(object sender, RoutedEventArgs e) =>
        await OpenCustomEqDialogAsync(isNew: true);

    private async void OnEditCustomClick(object sender, RoutedEventArgs e) =>
        await OpenCustomEqDialogAsync(isNew: false);

    private async Task OpenCustomEqDialogAsync(bool isNew)
    {
        if (_isDialogOpen || ViewModel is null || XamlRoot is null)
        {
            return;
        }

        // 先缓存宿主 XamlRoot 与主题，避免收起 Flyout 后面板脱离可视树导致取不到值。
        var xamlRoot = XamlRoot;
        var theme = ActualTheme;

        if (isNew)
        {
            ViewModel.AddCustomPresetCommand.Execute(null);
        }
        else
        {
            ViewModel.EditCustomPresetCommand.Execute(null);
        }

        // 达到数量上限或未选中自定义预设时不会进入编辑态，直接保留提示。
        if (!ViewModel.IsEditingCustomPreset)
        {
            return;
        }

        _isDialogOpen = true;
        FlyoutCloseRequested?.Invoke(this, EventArgs.Empty);

        try
        {
            var content = new CustomEqEditorDialogContent(ViewModel);
            var dialog = AppDialogs.Create(
                isNew ? "新建自定义音效" : "编辑自定义音效",
                xamlRoot,
                theme,
                maxWidth: 780);
            dialog.Resources["ContentDialogMaxWidth"] = 4000d;
            dialog.Resources["ContentDialogMaxHeight"] = 4000d;
            dialog.Content = content;
            dialog.PrimaryButtonText = "保存";
            dialog.CloseButtonText = "取消";
            dialog.DefaultButton = ContentDialogButton.Primary;

            content.UpdateAdaptiveBounds(AppDialogs.GetViewportSize(xamlRoot));
            using var viewportSubscription = AppDialogs.SubscribeViewportResize(
                xamlRoot,
                content.UpdateAdaptiveBounds,
                dialog);

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                ViewModel.SaveCustomPresetCommand.Execute(null);
            }
            else
            {
                ViewModel.CancelCustomEditCommand.Execute(null);
            }
        }
        catch (Exception)
        {
            if (ViewModel.IsEditingCustomPreset)
            {
                ViewModel.CancelCustomEditCommand.Execute(null);
            }
        }
        finally
        {
            _isDialogOpen = false;
        }
    }
}
