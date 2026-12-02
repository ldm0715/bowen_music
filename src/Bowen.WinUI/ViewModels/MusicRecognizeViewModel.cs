using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Bowen.Core.Api;
using Bowen.Core.Audio;
using Bowen.Core.Models;
using Bowen.Core.Services.Abstractions;
using Bowen.WinUI.Playback;
using Bowen.WinUI.Recognition;
using Bowen.WinUI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bowen.WinUI.ViewModels;

/// <summary>听歌识曲页面的三种输入源。</summary>
public enum RecognizeInputKind
{
    SystemAudio = 0,
    Microphone = 1,
    AudioFile = 2,
}

/// <summary>识曲流程状态。</summary>
public enum RecognizeSessionState
{
    Idle,
    Capturing,
    ProcessingFile,
    Matched,
    NoMatch,
    Error,
}

/// <summary>
/// 听歌识曲页的状态机与协调逻辑：管理实时采集（系统内录 / 麦克风）、本地文件解码抽样、
/// 3 秒轮询识别、结果展示与按账号隔离的本地识别历史。
/// </summary>
public sealed partial class MusicRecognizeViewModel : ObservableObject, IDisposable
{
    private const int HistoryLimit = 200;
    private const int PollIntervalSeconds = 3;
    private const int MaxLiveAttempts = 5;

    private readonly IBodianApi _api;
    private readonly IRecognizeHistoryStore _historyStore;
    private readonly PlaybackCoordinator _coordinator;
    private readonly PlayerViewModel _player;
    private readonly AudioFileDecoder _fileDecoder;
    private readonly ILogger<MusicRecognizeViewModel> _logger;
    private readonly ILoggerFactory _loggerFactory;

    private CancellationTokenSource? _runCts;
    private WasapiRecognizeCapture? _capture;

    public MusicRecognizeViewModel(
        IBodianApi api,
        IRecognizeHistoryStore historyStore,
        PlaybackCoordinator coordinator,
        PlayerViewModel player,
        AudioFileDecoder fileDecoder,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(historyStore);
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(fileDecoder);

        _api = api;
        _historyStore = historyStore;
        _coordinator = coordinator;
        _player = player;
        _fileDecoder = fileDecoder;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<MusicRecognizeViewModel>();
    }

    public ObservableCollection<Track> MatchedTracks { get; } = [];

    public ObservableCollection<Track> HistoryTracks { get; } = [];

    public IReadOnlyList<string> InputTabs { get; } = ["系统音频", "麦克风", "本地文件"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedInputIndex))]
    [NotifyPropertyChangedFor(nameof(IsSystemAudioMode))]
    [NotifyPropertyChangedFor(nameof(IsMicrophoneMode))]
    [NotifyPropertyChangedFor(nameof(IsFileMode))]
    [NotifyPropertyChangedFor(nameof(IsLiveMode))]
    [NotifyPropertyChangedFor(nameof(ModeHintText))]
    public partial RecognizeInputKind SelectedInput { get; set; } = RecognizeInputKind.SystemAudio;

    public int SelectedInputIndex
    {
        get => (int)SelectedInput;
        set
        {
            if (value is >= 0 and <= 2)
            {
                SelectInput((RecognizeInputKind)value);
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeHintText))]
    public partial bool IsHummingEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(CanSwitchInput))]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    [NotifyPropertyChangedFor(nameof(ShowNoMatch))]
    [NotifyPropertyChangedFor(nameof(ShowError))]
    [NotifyPropertyChangedFor(nameof(PrimaryActionLabel))]
    public partial RecognizeSessionState State { get; set; } = RecognizeSessionState.Idle;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "点击开始识别电脑正在播放的音乐";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailHint))]
    public partial string DetailHintText { get; set; } = "";

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowMicrophoneSettingsAction { get; set; }

    [ObservableProperty]
    public partial string SelectedFileName { get; set; } = "";

    [ObservableProperty]
    public partial int ElapsedSeconds { get; set; }

    [ObservableProperty]
    public partial double AudioLevel { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHistory))]
    [NotifyPropertyChangedFor(nameof(HistorySummaryText))]
    public partial int HistoryCount { get; set; }

    public bool IsSystemAudioMode => SelectedInput == RecognizeInputKind.SystemAudio;

    public bool IsMicrophoneMode => SelectedInput == RecognizeInputKind.Microphone;

    public bool IsFileMode => SelectedInput == RecognizeInputKind.AudioFile;

    public bool IsLiveMode => SelectedInput is RecognizeInputKind.SystemAudio or RecognizeInputKind.Microphone;

    public bool IsRunning => State is RecognizeSessionState.Capturing or RecognizeSessionState.ProcessingFile;

    public bool CanSwitchInput => !IsRunning;

    public bool HasResult => MatchedTracks.Count > 0;

    public bool ShowNoMatch => State == RecognizeSessionState.NoMatch && MatchedTracks.Count == 0;

    public bool ShowError => State == RecognizeSessionState.Error;

    public bool HasHistory => HistoryCount > 0;

    public bool HasDetailHint => !string.IsNullOrWhiteSpace(DetailHintText);

    public string HistorySummaryText => HistoryCount == 0
        ? "暂无识别记录"
        : $"共 {HistoryCount} 首 · 最近的在最前";

    public string PrimaryActionLabel => IsRunning ? "停止识别" : "开始识曲";

    public string ModeHintText => SelectedInput switch
    {
        RecognizeInputKind.SystemAudio => "直接识别电脑正在播放的视频、网页或游戏声音，戴着耳机也能用。",
        RecognizeInputKind.Microphone => IsHummingEnabled
            ? "哼唱模式已开启：对着麦克风尽量清晰地哼出或唱出主旋律。"
            : "通过默认麦克风采集周围环境播放的音乐，安静环境下识别更准确。",
        RecognizeInputKind.AudioFile => "选择或拖入本地音频 / 视频文件（支持 MP3 / FLAC / WAV / M4A / AAC / WMA / MP4）。",
        _ => "",
    };

    public void SelectInput(RecognizeInputKind kind)
    {
        if (IsRunning || SelectedInput == kind)
        {
            return;
        }

        SelectedInput = kind;
        ErrorMessage = "";
        ShowMicrophoneSettingsAction = false;
        DetailHintText = "";

        if (State is RecognizeSessionState.NoMatch or RecognizeSessionState.Error)
        {
            State = RecognizeSessionState.Idle;
        }

        StatusText = kind switch
        {
            RecognizeInputKind.SystemAudio => "点击开始识别电脑正在播放的音乐",
            RecognizeInputKind.Microphone => "点击开始通过麦克风识曲",
            RecognizeInputKind.AudioFile => "选择或拖入音频文件即可开始识别",
            _ => "",
        };
    }

    public async Task LoadHistoryAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var entries = await _historyStore.GetRecentAsync(HistoryLimit, cancellationToken).ConfigureAwait(true);
            HistoryTracks.Clear();
            foreach (var entry in entries)
            {
                HistoryTracks.Add(entry.ToTrack());
            }

            HistoryCount = HistoryTracks.Count;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取识曲历史失败");
        }
    }

    // 允许在识别进行中再次执行，否则 AsyncRelayCommand 会在整个识别期间禁用命令，
    // 导致界面上的“停止识别”按钮无法点击。实际的启停互斥由 IsRunning 判断保证。
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleLiveRecognizeAsync()
    {
        if (IsRunning)
        {
            CancelCurrent();
            return;
        }

        if (!IsLiveMode)
        {
            return;
        }

        await StartLiveRecognizeAsync().ConfigureAwait(true);
    }

    /// <summary>取消进行中的实时采集或文件识别并回到空闲态。</summary>
    public void CancelCurrent()
    {
        var cts = Interlocked.Exchange(ref _runCts, null);
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }

        StopCapture();
        AudioLevel = 0;
        ElapsedSeconds = 0;
        DetailHintText = "";

        if (IsRunning)
        {
            State = MatchedTracks.Count > 0 ? RecognizeSessionState.Matched : RecognizeSessionState.Idle;
            StatusText = SelectedInput switch
            {
                RecognizeInputKind.SystemAudio => "已停止识别",
                RecognizeInputKind.Microphone => "已停止识别",
                _ => "已取消识别",
            };
        }
    }

    private async Task StartLiveRecognizeAsync()
    {
        CancelCurrent();

        MatchedTracks.Clear();
        OnPropertyChanged(nameof(HasResult));
        ErrorMessage = "";
        ShowMicrophoneSettingsAction = false;
        DetailHintText = "";
        ElapsedSeconds = 0;
        AudioLevel = 0;

        // 与手机端一致：开始听歌识曲前暂停本应用的音乐播放，避免把波纹自己放的歌录进去。
        if (_player.IsPlaying)
        {
            _player.TogglePlayPauseCommand.Execute(null);
        }

        var source = SelectedInput == RecognizeInputKind.SystemAudio
            ? LiveCaptureSource.SystemLoopback
            : LiveCaptureSource.Microphone;
        var mode = SelectedInput == RecognizeInputKind.Microphone && IsHummingEnabled
            ? MusicRecognizeMode.Humming
            : MusicRecognizeMode.Standard;

        var capture = new WasapiRecognizeCapture(_loggerFactory.CreateLogger<WasapiRecognizeCapture>());
        try
        {
            capture.Start(source);
        }
        catch (Exception ex)
        {
            capture.Dispose();
            HandleCaptureStartFailure(source, ex);
            return;
        }

        var cts = new CancellationTokenSource();
        _runCts = cts;
        _capture = capture;
        State = RecognizeSessionState.Capturing;
        StatusText = "正在聆听…";

        var ct = cts.Token;
        var stopwatch = Stopwatch.StartNew();
        var nextAttempt = 1;
        var inFlight = false;
        Task<IReadOnlyList<Track>>? pendingRequest = null;

        try
        {
            using var ticker = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while (await ticker.WaitForNextTickAsync(ct).ConfigureAwait(true))
            {
                if (capture.FatalError is { } captureError)
                {
                    throw captureError;
                }

                AudioLevel = capture.CurrentLevel;
                var elapsedSec = (int)Math.Floor(stopwatch.Elapsed.TotalSeconds);
                if (elapsedSec != ElapsedSeconds)
                {
                    ElapsedSeconds = Math.Min(elapsedSec, PcmAudioConverter.MaxCaptureSeconds);
                    StatusText = $"正在识别 {ElapsedSeconds}s / {PcmAudioConverter.MaxCaptureSeconds}s";
                }

                if (elapsedSec >= 3 && !capture.HasNonSilentAudio)
                {
                    DetailHintText = source == LiveCaptureSource.SystemLoopback
                        ? "暂未检测到系统声音，请确认目标视频或网页正在出声"
                        : "暂未检测到声音，请靠近音源或检查麦克风是否静音";
                }
                else if (capture.HasNonSilentAudio && DetailHintText.Length > 0)
                {
                    DetailHintText = "";
                }

                // 收割上一轮已完成的结果。
                if (pendingRequest is { IsCompleted: true })
                {
                    var completed = pendingRequest;
                    pendingRequest = null;
                    inFlight = false;

                    var matched = await completed.ConfigureAwait(true);
                    if (matched.Count > 0)
                    {
                        await ApplyMatchAsync(matched, ct).ConfigureAwait(true);
                        return;
                    }

                    if (nextAttempt > MaxLiveAttempts)
                    {
                        EnterNoMatch(source == LiveCaptureSource.SystemLoopback
                            ? "未匹配到歌曲，请确认正在播放完整清晰的音乐片段后重试。"
                            : "未匹配到歌曲，请靠近音源或在更安静的环境下重试。");
                        return;
                    }
                }

                // 每满 3 秒发起一轮上报（最多 5 次：3s / 6s / 9s / 12s / 15s）。
                if (!inFlight && nextAttempt <= MaxLiveAttempts && stopwatch.Elapsed.TotalSeconds >= nextAttempt * PollIntervalSeconds)
                {
                    var pcm = capture.SnapshotPcm();
                    nextAttempt++;

                    if (pcm.Length >= PcmAudioConverter.BytesPerSecond && !PcmAudioConverter.IsSilentPcm16(pcm))
                    {
                        inFlight = true;
                        pendingRequest = _api.RecognizeMusicAsync(pcm, mode, ct);
                    }
                    else if (nextAttempt > MaxLiveAttempts)
                    {
                        EnterNoMatch(source == LiveCaptureSource.SystemLoopback
                            ? "未采集到有效的系统音频，请确认音频正在播放后重试。"
                            : "未采集到有效声音，请检查麦克风输入后重试。");
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 用户主动停止或切离页面。
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "实时听歌识曲失败");
            EnterError("识曲请求失败：" + ex.Message, showMicSettings: false);
        }
        finally
        {
            StopCapture();
            AudioLevel = 0;
            if (ReferenceEquals(_runCts, cts))
            {
                _runCts = null;
                cts.Dispose();
            }
        }
    }

    /// <summary>识别指定的本地音频或视频文件。</summary>
    public async Task RecognizeFileAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        CancelCurrent();

        SelectedInput = RecognizeInputKind.AudioFile;
        SelectedFileName = Path.GetFileName(filePath);
        MatchedTracks.Clear();
        OnPropertyChanged(nameof(HasResult));
        ErrorMessage = "";
        ShowMicrophoneSettingsAction = false;
        DetailHintText = "";
        ElapsedSeconds = 0;
        AudioLevel = 0;

        var cts = new CancellationTokenSource();
        _runCts = cts;
        var ct = cts.Token;

        State = RecognizeSessionState.ProcessingFile;
        StatusText = $"正在解码「{SelectedFileName}」…";

        try
        {
            IReadOnlyList<byte[]> clips;
            try
            {
                clips = await _fileDecoder.ExtractSampleClipsAsync(filePath, ct).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "解码本地音频失败：{File}", filePath);
                EnterError(
                    "无法解码该文件。当前支持 MP3 / FLAC / WAV / M4A / AAC / WMA / MP4 等系统原生格式。",
                    showMicSettings: false);
                return;
            }

            if (clips.Count == 0)
            {
                EnterNoMatch("文件中未检测到有效的音频内容（可能过短或为纯静音）。");
                return;
            }

            for (var i = 0; i < clips.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                StatusText = $"正在识别第 {i + 1} / {clips.Count} 段音频…";

                var matched = await _api.RecognizeMusicAsync(clips[i], MusicRecognizeMode.Standard, ct)
                    .ConfigureAwait(true);
                if (matched.Count > 0)
                {
                    await ApplyMatchAsync(matched, ct).ConfigureAwait(true);
                    return;
                }
            }

            EnterNoMatch($"未在曲库中匹配到「{SelectedFileName}」，可以换一段更清晰的原声文件试试。");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "本地文件识曲失败：{File}", filePath);
            EnterError("识曲请求失败：" + ex.Message, showMicSettings: false);
        }
        finally
        {
            if (ReferenceEquals(_runCts, cts))
            {
                _runCts = null;
                cts.Dispose();
            }
        }
    }

    private async Task ApplyMatchAsync(IReadOnlyList<Track> matched, CancellationToken ct)
    {
        StopCapture();
        AudioLevel = 0;
        DetailHintText = "";
        ErrorMessage = "";
        ShowMicrophoneSettingsAction = false;

        MatchedTracks.Clear();
        foreach (var track in matched)
        {
            MatchedTracks.Add(track);
        }

        OnPropertyChanged(nameof(HasResult));
        State = RecognizeSessionState.Matched;
        StatusText = matched.Count == 1
            ? "已识别到以下歌曲"
            : $"识别到 {matched.Count} 首候选歌曲";

        try
        {
            await _historyStore.RecordAsync(matched, ct).ConfigureAwait(true);
            await LoadHistoryAsync(ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "保存识曲历史失败");
        }
    }

    private void EnterNoMatch(string message)
    {
        StopCapture();
        AudioLevel = 0;
        DetailHintText = "";
        State = RecognizeSessionState.NoMatch;
        StatusText = message;
    }

    private void EnterError(string message, bool showMicSettings)
    {
        StopCapture();
        AudioLevel = 0;
        DetailHintText = "";
        ErrorMessage = message;
        ShowMicrophoneSettingsAction = showMicSettings;
        State = RecognizeSessionState.Error;
        StatusText = "识曲未能完成";
    }

    private void HandleCaptureStartFailure(LiveCaptureSource source, Exception ex)
    {
        _logger.LogWarning(ex, "启动识曲采集失败：source={Source}", source);

        if (source == LiveCaptureSource.Microphone)
        {
            var isAccessDenied = ex is UnauthorizedAccessException
                || (ex is COMException com && (uint)com.HResult is 0x80070005 or 0x88890004);
            var msg = isAccessDenied
                ? "无法访问麦克风，请检查 Windows 隐私设置是否已允许桌面应用使用麦克风。"
                : "未检测到可用的麦克风设备，或设备正被其他程序独占。";
            EnterError(msg, showMicSettings: true);
        }
        else
        {
            EnterError("无法捕获系统音频输出，请检查默认播放设备是否正常。", showMicSettings: false);
        }
    }

    private void StopCapture()
    {
        var capture = Interlocked.Exchange(ref _capture, null);
        capture?.Dispose();
    }

    [RelayCommand]
    private async Task PlayTrackAsync(Track? track)
    {
        if (track is null)
        {
            return;
        }

        await _coordinator.EnqueueAndPlayAsync(track).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RemoveHistoryTrackAsync(Track? track)
    {
        if (track is null)
        {
            return;
        }

        await _historyStore.RemoveAsync(track.Id).ConfigureAwait(true);
        await LoadHistoryAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        await _historyStore.ClearAsync().ConfigureAwait(true);
        HistoryTracks.Clear();
        HistoryCount = 0;
    }

    public void Dispose() => CancelCurrent();
}
