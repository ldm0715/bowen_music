using System.Collections.ObjectModel;
using Bowen.Core.Api;
using Bowen.Core.Diagnostics;
using Bowen.Core.Models;
using Bowen.Core.Models.Home;
using Bowen.WinUI.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bowen.WinUI.ViewModels;

/// <summary>
/// 一个 AI 歌单（发现页「个性化歌单」里点进来的那一组）。
/// </summary>
/// <remarks>
/// <para>
/// <b>没有分页</b>：<c>service/home/aiPlaylistDetail?index=N</c> 一次给全（实测 30 首），
/// 所以这里不用 <c>PagedCursor</c>，也不用 <c>PagedList</c>。
/// </para>
/// <para>
/// 标题在进来之前就能给（模块里那一组的标题与详情响应的 <c>title</c> 实测逐字相同），
/// 所以构造函数里先填上，详情回来后用它自己的值覆盖 —— 万一不一致，以服务端为准。
/// </para>
/// </remarks>
public sealed partial class AiPlaylistViewModel : ObservableObject
{
    private readonly IBodianApi _api;
    private readonly PlaybackCoordinator _coordinator;
    private readonly ILogger<AiPlaylistViewModel> _logger;

    private readonly AiPlaylistRef _target;

    public AiPlaylistViewModel(
        IBodianApi api,
        PlaybackCoordinator coordinator,
        AiPlaylistRef target,
        string title,
        ILogger<AiPlaylistViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(target);

        _api = api;
        _coordinator = coordinator;
        _logger = logger ?? NullLogger<AiPlaylistViewModel>.Instance;

        _target = target;
        Title = title;
    }

    public ObservableCollection<Track> Tracks { get; } = [];

    [ObservableProperty]
    public partial string Title { get; set; }

    /// <summary>副标题，形如「为你量身打造的专属歌单」。</summary>
    [ObservableProperty]
    public partial string Subtitle { get; set; } = "";

    /// <summary>大字标题，形如 <c>Daily Songs</c>。装饰用，缺了不显示。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBigTitle))]
    public partial string BigTitle { get; set; } = "";

    /// <summary>
    /// 大字标题有没有内容。给 <c>x:Bind</c> 用，空的时候整行收起来。
    /// </summary>
    /// <remarks>
    /// <b>必须挂在 ViewModel 上、不能挂在页面上。</b> <see cref="BigTitle"/> 是加载完才赋值的
    /// （<see cref="EnsureLoadedAsync"/> 里那个网络请求回来之后），而页面自己不是
    /// <c>INotifyPropertyChanged</c> —— 挂在页面上的只读属性算出来的是加载前的空值，
    /// 那行大字会永远停在 <c>Collapsed</c>。这条同时是 XAML 编译器 <c>WMC1506</c> 警告的成因。
    /// </remarks>
    public bool HasBigTitle => !string.IsNullOrWhiteSpace(BigTitle);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInitialLoading))]
    [NotifyPropertyChangedFor(nameof(ShowInitialError))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInitialError))]
    public partial LoadErrorInfo? Error { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    public bool ShowInitialLoading => IsBusy && Tracks.Count == 0;

    public bool ShowInitialError => !IsBusy && Tracks.Count == 0 && Error is not null;

    /// <summary>首次进入时调。<b>已经加载过就什么都不做。</b></summary>
    public async Task EnsureLoadedAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy || Tracks.Count > 0)
        {
            return;
        }

        await LoadCoreAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// 刷新：丢掉已有的曲目重拉一次。
    /// </summary>
    /// <remarks>
    /// <b>不能直接调 <see cref="EnsureLoadedAsync"/></b>：它见 <c>Tracks.Count &gt; 0</c> 就早退，
    /// 而「刷新」恰恰是在有内容的时候按下去的，那样会什么都不发生。
    /// </remarks>
    [RelayCommand]
    private async Task ReloadAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
        {
            return;
        }

        Tracks.Clear();

        await LoadCoreAsync(cancellationToken).ConfigureAwait(true);
    }

    private async Task LoadCoreAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        Error = null;
        StatusText = "";

        try
        {
            var playlist = await _api.GetAiPlaylistAsync(_target.Index, _target.PassRecName, cancellationToken)
                .ConfigureAwait(true);

            if (playlist is null)
            {
                StatusText = "这个歌单暂时取不到。";
                return;
            }

            // 服务端的标题优先：进来时那个是模块里的，理论上一致，但不一致时以服务端为准。
            if (!string.IsNullOrWhiteSpace(playlist.Title))
            {
                Title = playlist.Title;
            }

            Subtitle = playlist.Subtitle;
            BigTitle = playlist.BigTitle;

            foreach (var track in playlist.Tracks)
            {
                Tracks.Add(track);
            }

            StatusText = Tracks.Count == 0 ? "这个歌单里还没有歌。" : Formats.TrackCount(Tracks.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "加载 AI 歌单 {Target} 失败", _target);
            Error = LoadErrorInfo.FromException(ex);
            StatusText = "";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>点播：加到队尾并立即播放它。要一次排进整个列表，走工具栏的「全部加入播放列表」。</summary>
    public async Task PlayAsync(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);

        await _coordinator.EnqueueAndPlayAsync(track).ConfigureAwait(true);
    }
}
