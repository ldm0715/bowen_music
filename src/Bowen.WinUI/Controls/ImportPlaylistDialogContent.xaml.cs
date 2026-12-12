using Bowen.Core.Services;
using Bowen.Core.Services.Abstractions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace Bowen.WinUI.Controls;

/// <summary>
/// 导入波点歌单对话框的内容控件。
/// 负责链接实时三级校验、歌单预览展示、目标名称/隐私设置以及导入进度反馈。
/// </summary>
public sealed partial class ImportPlaylistDialogContent : UserControl
{
    private readonly IPlaylistImportService _importService;
    private CancellationTokenSource? _previewCts;
    private bool _isParsing;
    private bool _isImporting;
    private BodianPlaylistLinkParseResult _lastParseResult = BodianPlaylistLinkParser.Parse(null);

    public ImportPlaylistDialogContent(IPlaylistImportService importService)
    {
        ArgumentNullException.ThrowIfNull(importService);

        _importService = importService;

        InitializeComponent();
        Unloaded += (_, _) => CancelPendingPreview();
    }

    /// <summary>输入或状态变化时触发，宿主据此更新主按钮可用性。</summary>
    public event EventHandler? StateChanged;

    /// <summary>当前已成功预览的波点歌单信息。</summary>
    internal PlaylistImportPreview? Preview { get; private set; }

    /// <summary>导入后的歌单名称。</summary>
    public string TargetPlaylistName => NameBox.Text.Trim();

    /// <summary>是否设为隐私歌单。</summary>
    public bool IsPrivate => PrivateSwitch.IsOn;

    /// <summary>当前是否正在执行导入。</summary>
    public bool IsImporting => _isImporting;

    /// <summary>主按钮「导入」是否可点击。</summary>
    public bool CanImport =>
        !_isParsing
        && !_isImporting
        && Preview is not null
        && (Preview.UsesServerImport || !string.IsNullOrWhiteSpace(NameBox.Text));

    /// <summary>将焦点移至链接输入框，便于打开后直接粘贴。</summary>
    public void FocusLinkBox() => LinkBox.Focus(FocusState.Programmatic);

    /// <summary>进入导入执行态：锁定编辑区并显示进度条。</summary>
    public void BeginImportUi()
    {
        CancelPendingPreview();
        _isImporting = true;
        LinkBox.IsEnabled = false;
        ParseButton.IsEnabled = false;
        NameBox.IsEnabled = false;
        PrivateSwitch.IsEnabled = false;
        HideFeedback();

        ImportProgressBar.IsIndeterminate = true;
        ImportProgressBar.Value = 0;
        ImportStatusText.Text = "正在读取波点歌单曲目...";
        ImportProgressPanel.Visibility = Visibility.Visible;
        RaiseStateChanged();
    }

    /// <summary>在 UI 线程上更新导入进度。</summary>
    public void ReportImportProgress(PlaylistImportProgress progress)
    {
        switch (progress.Stage)
        {
            case PlaylistImportStage.FetchingTracks:
                ImportProgressBar.IsIndeterminate = progress.Total <= 0;
                if (progress.Total > 0)
                {
                    ImportProgressBar.Maximum = progress.Total;
                    ImportProgressBar.Value = Math.Min(progress.Done, progress.Total);
                    ImportStatusText.Text = $"正在读取原歌单曲目（{progress.Done} / {progress.Total}）...";
                }
                else
                {
                    ImportStatusText.Text = progress.Done > 0
                        ? $"正在读取原歌单曲目（已读取 {progress.Done} 首）..."
                        : "正在读取原歌单曲目...";
                }

                break;

            case PlaylistImportStage.CreatingPlaylist:
                ImportProgressBar.IsIndeterminate = true;
                ImportStatusText.Text = "正在创建自建歌单...";
                break;

            case PlaylistImportStage.AddingTracks:
                ImportProgressBar.IsIndeterminate = progress.Total <= 0;
                if (progress.Total > 0)
                {
                    ImportProgressBar.Maximum = progress.Total;
                    ImportProgressBar.Value = Math.Min(progress.Done, progress.Total);
                    ImportStatusText.Text = $"正在写入曲目（{progress.Done} / {progress.Total}）...";
                }
                else
                {
                    ImportStatusText.Text = "正在写入曲目...";
                }

                break;

            case PlaylistImportStage.SubmittingServerTask:
                ImportProgressBar.IsIndeterminate = true;
                ImportStatusText.Text = "正在向波点服务端提交 QQ音乐歌单导入任务...";
                break;

            case PlaylistImportStage.WaitingServerTask:
                ImportProgressBar.IsIndeterminate = true;
                ImportStatusText.Text = "波点服务端正在解析 QQ音乐歌单并匹配曲目，请稍候...";
                break;
        }
    }

    /// <summary>导入前置失败时恢复编辑态并展示错误说明。</summary>
    public void EndImportUiWithError(string message)
    {
        _isImporting = false;
        LinkBox.IsEnabled = true;
        NameBox.IsEnabled = true;
        PrivateSwitch.IsEnabled = true;
        ImportProgressPanel.Visibility = Visibility.Collapsed;
        ParseButton.IsEnabled = _lastParseResult.IsSuccess && _lastParseResult.Link?.UsesServerImport != true;
        ShowError(message);
        RaiseStateChanged();
    }

    private void OnLinkTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isImporting)
        {
            return;
        }

        CancelPendingPreview();
        ClearPreview();

        var input = LinkBox.Text;
        _lastParseResult = BodianPlaylistLinkParser.Parse(input);

        if (_lastParseResult.Error == BodianPlaylistLinkError.EmptyInput)
        {
            ParseButton.Visibility = Visibility.Visible;
            ParseButton.IsEnabled = false;
            HideFeedback();
            RaiseStateChanged();
            return;
        }

        if (!_lastParseResult.IsSuccess || _lastParseResult.Link is null)
        {
            ParseButton.Visibility = Visibility.Visible;
            ParseButton.IsEnabled = false;
            ShowError(_lastParseResult.ErrorMessage ?? "歌单链接无效。");
            RaiseStateChanged();
            return;
        }

        if (_lastParseResult.Link.UsesServerImport)
        {
            // QQ音乐歌单走波点服务端匹配，不需要本地点「解析」，直接隐藏解析按钮并就绪「导入」。
            ParseButton.Visibility = Visibility.Collapsed;
            ParseButton.IsEnabled = false;
            ApplyPreview(new PlaylistImportPreview
            {
                Link = _lastParseResult.Link,
                EffectiveSource = 0,
                Name = _lastParseResult.Link.PlaylistId > 0
                    ? $"QQ音乐歌单 {_lastParseResult.Link.PlaylistId}"
                    : "QQ音乐歌单",
                HasMetadata = false,
            });
            return;
        }

        ParseButton.Visibility = Visibility.Visible;
        ParseButton.IsEnabled = true;
        ShowHint($"已识别为{_lastParseResult.Link.PlatformDisplayName}歌单链接，点击「解析」获取歌单信息。");
        RaiseStateChanged();
    }

    private async void OnLinkBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || _isImporting || _isParsing)
        {
            return;
        }

        if (!_lastParseResult.IsSuccess)
        {
            return;
        }

        // QQ音乐走服务端导入：直接跳过本地解析，回车即可保持焦点或交给主按钮处理。
        if (_lastParseResult.Link?.UsesServerImport == true)
        {
            return;
        }

        e.Handled = true;
        await ParseCurrentLinkAsync();
    }

    private async void OnParseClick(object sender, RoutedEventArgs e)
    {
        if (_isImporting || _isParsing)
        {
            return;
        }

        await ParseCurrentLinkAsync();
    }

    private void OnNameTextChanged(object sender, TextChangedEventArgs e) => RaiseStateChanged();

    private async Task ParseCurrentLinkAsync()
    {
        CancelPendingPreview();
        ClearPreview();

        var cts = new CancellationTokenSource();
        _previewCts = cts;
        _isParsing = true;
        ParseButton.IsEnabled = false;
        HideFeedback();
        ParsingPanel.Visibility = Visibility.Visible;
        RaiseStateChanged();

        try
        {
            var result = await _importService.PreviewAsync(LinkBox.Text, cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (!result.IsSuccess || result.Preview is null)
            {
                ShowError(result.ErrorMessage ?? "解析歌单失败，请检查链接后重试。");
                return;
            }

            ApplyPreview(result.Preview);
        }
        catch (OperationCanceledException)
        {
            // 输入变化或关闭对话框取消了上一次解析，不展示错误。
        }
        catch (Exception)
        {
            if (!cts.IsCancellationRequested)
            {
                ShowError("获取歌单信息失败，请检查网络后重试。");
            }
        }
        finally
        {
            if (ReferenceEquals(_previewCts, cts))
            {
                _previewCts = null;
            }

            cts.Dispose();
            _isParsing = false;
            ParsingPanel.Visibility = Visibility.Collapsed;
            ParseButton.IsEnabled = !_isImporting && _lastParseResult.IsSuccess;
            RaiseStateChanged();
        }
    }

    private void ApplyPreview(PlaylistImportPreview preview)
    {
        Preview = preview;
        PreviewTitleText.Text = preview.Name;

        if (preview.UsesServerImport)
        {
            PreviewSubtitleText.Text = "将提交给波点服务端解析并匹配曲目，自动创建为自建歌单";
            DirectImportOptionsPanel.Visibility = Visibility.Collapsed;
            CoverImage.Source = null;
            CoverImage.Visibility = Visibility.Collapsed;
            CoverPlaceholder.Visibility = Visibility.Visible;
            PreviewPanel.Visibility = Visibility.Visible;
            HideFeedback();
            RaiseStateChanged();
            return;
        }

        DirectImportOptionsPanel.Visibility = Visibility.Visible;
        var parts = new List<string>(3);
        parts.Add($"{preview.Link.PlatformDisplayName}歌单");
        if (!string.IsNullOrWhiteSpace(preview.CreatorName))
        {
            parts.Add(preview.CreatorName);
        }

        parts.Add($"共 {preview.MusicCount} 首");
        if (!preview.HasMetadata)
        {
            parts.Add("可自定义名称");
        }

        PreviewSubtitleText.Text = string.Join(" · ", parts);

        if (preview.CoverImage is not null)
        {
            CoverImage.Source = new BitmapImage(preview.CoverImage);
            CoverImage.Visibility = Visibility.Visible;
            CoverPlaceholder.Visibility = Visibility.Collapsed;
        }
        else
        {
            CoverImage.Source = null;
            CoverImage.Visibility = Visibility.Collapsed;
            CoverPlaceholder.Visibility = Visibility.Visible;
        }

        NameBox.Text = preview.Name;
        PreviewPanel.Visibility = Visibility.Visible;
        HideFeedback();
        RaiseStateChanged();
    }

    private void ClearPreview()
    {
        Preview = null;
        PreviewPanel.Visibility = Visibility.Collapsed;
        CoverImage.Source = null;
        CoverImage.Visibility = Visibility.Collapsed;
        CoverPlaceholder.Visibility = Visibility.Visible;
    }

    private void CancelPendingPreview()
    {
        var cts = _previewCts;
        _previewCts = null;
        if (cts is not null)
        {
            cts.Cancel();
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        HintText.Visibility = Visibility.Collapsed;
    }

    private void ShowHint(string message)
    {
        HintText.Text = message;
        HintText.Visibility = Visibility.Visible;
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void HideFeedback()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        HintText.Visibility = Visibility.Collapsed;
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
