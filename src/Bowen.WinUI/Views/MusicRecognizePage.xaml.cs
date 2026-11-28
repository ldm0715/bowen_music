using System.ComponentModel;
using Bowen.Core.Models;
using Bowen.WinUI.Recognition;
using Bowen.WinUI.Services;
using Bowen.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace Bowen.WinUI.Views;

/// <summary>
/// 听歌识曲独立页。支持系统音频内录、麦克风（含哼唱开关）与本地声音文件输入。
/// </summary>
public sealed partial class MusicRecognizePage : Page, INavigationAware, IAccountScopedView
{
    private readonly IWindowHandleProvider _windowHandles;

    public MusicRecognizePage(
        MusicRecognizeViewModel viewModel,
        IWindowHandleProvider windowHandles)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(windowHandles);

        ViewModel = viewModel;
        _windowHandles = windowHandles;

        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public MusicRecognizeViewModel ViewModel { get; }

    public void OnNavigatedTo()
    {
        _ = ViewModel.LoadHistoryAsync();
    }

    /// <summary>离开页面时立即停止采集与取消在途识曲请求，避免后台持续占用音频设备。</summary>
    public void OnNavigatedFrom()
    {
        ViewModel.CancelCurrent();
    }

    public Task OnAccountSwitchedAsync() => ViewModel.LoadHistoryAsync();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MusicRecognizeViewModel.AudioLevel) or nameof(MusicRecognizeViewModel.State))
        {
            UpdatePulseVisual();
        }
    }

    private void UpdatePulseVisual()
    {
        if (ViewModel.State != RecognizeSessionState.Capturing)
        {
            PulseRingOuter.Opacity = 0;
            PulseRingScale.ScaleX = 1;
            PulseRingScale.ScaleY = 1;
            return;
        }

        var level = Math.Clamp(ViewModel.AudioLevel, 0, 1);
        PulseRingOuter.Opacity = 0.14 + level * 0.24;
        var scale = 0.88 + level * 0.24;
        PulseRingScale.ScaleX = scale;
        PulseRingScale.ScaleY = scale;
    }

    private async void OnPickFileClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsRunning)
        {
            return;
        }

        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.MusicLibrary,
        };

        foreach (var ext in AudioFileDecoder.SupportedExtensions)
        {
            picker.FileTypeFilter.Add(ext);
        }

        WinRT.Interop.InitializeWithWindow.Initialize(picker, _windowHandles.WindowHandle);

        var file = await picker.PickSingleFileAsync();
        if (file is null || string.IsNullOrWhiteSpace(file.Path))
        {
            return;
        }

        await ViewModel.RecognizeFileAsync(file.Path);
    }

    private void OnCancelFileClick(object sender, RoutedEventArgs e)
        => ViewModel.CancelCurrent();

    private void OnPageDragOver(object sender, DragEventArgs e)
    {
        if (ViewModel.IsRunning || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "释放以识别该音频文件";
    }

    private async void OnPageDrop(object sender, DragEventArgs e)
    {
        if (ViewModel.IsRunning || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();
        if (items.FirstOrDefault() is StorageFile file && !string.IsNullOrWhiteSpace(file.Path))
        {
            await ViewModel.RecognizeFileAsync(file.Path);
        }
    }

    private async void OnOpenMicSettingsClick(object sender, RoutedEventArgs e)
    {
        await Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-microphone"));
    }

    private void OnTrackInvoked(object? sender, Track track)
        => ViewModel.PlayTrackCommand.Execute(track);

    private async void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "清空识曲历史？",
            Content = "将清除本机保存的听歌识曲记录，无法撤销。",
            PrimaryButtonText = "清空",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        await ViewModel.ClearHistoryCommand.ExecuteAsync(null);
    }
}
