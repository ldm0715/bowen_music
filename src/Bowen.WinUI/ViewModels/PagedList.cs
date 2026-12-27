using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Bowen.Core.Api.Paging;
using Bowen.Core.Diagnostics;
using Bowen.Core.Services.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Bowen.WinUI.ViewModels;

/// <summary>
/// 一页一页加载的列表，含自己的游标与状态文案。
/// </summary>
/// <remarks>
/// <para>
/// 「已购单曲」「已购专辑」「收藏的专辑」三个列表的翻页逻辑完全一样，所以收在这里。
/// 歌单曲目那一族没有用它 —— 那边还多一层「先确定是哪个歌单」，见
/// <see cref="PlaylistTracksViewModel"/>。
/// </para>
/// <para>
/// <b>「还有没有下一页」只看游标，不信服务端给的总数。</b> 不可用条目会被省略，
/// 实测歌单标称 121 首时第一页只回 99 首 —— 按总数算页数会漏。
/// </para>
/// <para>
/// 用 <see cref="ObservableObject.SetProperty{T}"/> 而不是源生成的
/// <c>[ObservableProperty]</c>：这是个泛型类，手写属性省得跟源生成器纠缠。
/// </para>
/// </remarks>
public sealed class PagedList<T> : ObservableObject
{
    private readonly Func<PagedCursor, CancellationToken, Task<PagedResult<T>>> _fetch;
    private readonly ILogger _logger;
    private readonly string _what;
    private readonly PagingConvention _convention;
    private readonly string? _countUnit;
    private readonly ICurrentAccount? _account;
    private readonly Func<T, long>? _keySelector;
    private readonly HashSet<long>? _seenKeys;

    private PagedCursor? _cursor;
    private CancellationTokenSource? _reloadCts;
    private int _reloadVersion;
    private bool _started;

    /// <summary>这份列表是为哪个账号加载的。见 <see cref="EnsureLoadedAsync"/>。</summary>
    private string? _loadedScope;
    private bool _hasMore;
    private bool _isBusy;
    private bool _loadFailed;
    private LoadErrorInfo? _error;
    private string _statusText = "";

    /// <param name="fetch">取一页。调用方在这里拼请求。</param>
    /// <param name="what">日志与错误文案里用的名字，例如「已购单曲」。</param>
    /// <param name="emptyText">一条都没有时的说明。</param>
    /// <param name="countUnit">
    /// <see cref="StatusText"/> 里数量的单位，例如「首」。<b>不传则保持「N 项」</b> ——
    /// 这个类是泛型，也服务专辑、歌单这些非曲目列表，改默认值会连带换掉它们的文案。
    /// </param>
    /// <param name="account">
    /// 当前账号。列表内容多数是服务端按账号给的，加载过一次的判据里要带上它。
    /// 为 <c>null</c> 时退化成「加载过就不再拉」（离线测试与无账号概念的宿主）。
    /// </param>
    /// <param name="keySelector">
    /// 可选主键提取器。提供后在追加分页条目时按正整数主键去重，避免同页或跨页重复。
    /// </param>
    public PagedList(
        Func<PagedCursor, CancellationToken, Task<PagedResult<T>>> fetch,
        ILogger logger,
        string what,
        string emptyText,
        PagingConvention? pagingConvention = null,
        string? countUnit = null,
        ICurrentAccount? account = null,
        Func<T, long>? keySelector = null)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(logger);

        _fetch = fetch;
        _logger = logger;
        _what = what;
        _convention = pagingConvention ?? PagingConvention.OneBased;
        _countUnit = countUnit;
        _account = account;
        _keySelector = keySelector;
        _seenKeys = keySelector is not null ? [] : null;
        EmptyText = emptyText;

        // 手写命令而不是 [RelayCommand]：源生成器在泛型类上要额外折腾，这里两个命令不值得。
        LoadMoreCommand = new AsyncRelayCommand(LoadMoreAsync);
        ReloadCommand = new AsyncRelayCommand(ReloadAsync);
    }

    private readonly ResettableCollection<T> _items = new();
    public ObservableCollection<T> Items => _items;

    /// <summary>加载下一页。滚到列表末尾时由 <c>AutoPaging</c> 触发。</summary>
    public IAsyncRelayCommand LoadMoreCommand { get; }

    /// <summary>重新从第一页开始。</summary>
    public IAsyncRelayCommand ReloadCommand { get; }

    /// <summary>一条都没有时的说明。<b>由调用方给</b>：每节的措辞不一样。</summary>
    public string EmptyText { get; }

    public bool HasMore
    {
        get => _hasMore;
        private set => SetDerived(ref _hasMore, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetDerived(ref _isBusy, value);
    }

    /// <summary>上一次加载失败了。页脚据此让出「重试」入口。</summary>
    public bool LoadFailed
    {
        get => _loadFailed;
        private set => SetDerived(ref _loadFailed, value);
    }

    /// <summary>结构化的失败信息。列表为空且加载失败时由统一错误页展示。</summary>
    public LoadErrorInfo? Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(ShowInitialError));
            }
        }
    }

    /// <summary>首屏为空且正在加载。页面据此显示居中加载视图。</summary>
    public bool ShowInitialLoading => IsBusy && Items.Count == 0;

    /// <summary>已有数据、正在加载下一页。列表页脚据此显示「正在加载更多…」。</summary>
    public bool ShowLoadingMore => IsBusy && Items.Count > 0;

    /// <summary>首屏为空且加载失败。页面据此显示居中错误页，而非在计数行里塞报错。</summary>
    public bool ShowInitialError => LoadFailed && !IsBusy && Items.Count == 0 && Error is not null;

    /// <summary>已经取完，且列表非空。页脚据此显示「没有更多了哦~」。</summary>
    public bool ShowEnd => _started && !IsBusy && !HasMore && !LoadFailed && Items.Count > 0;

    /// <summary>翻页失败，且确实还有下一页可拉。页脚据此显示「重试」。</summary>
    public bool ShowRetry => LoadFailed && HasMore && !IsBusy;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>首次进入时调。<b>已经加载过就什么都不做。</b></summary>
    /// <summary>
    /// 首次进入时调。<b>已经为当前账号加载过就不做。</b>
    /// </summary>
    /// <remarks>
    /// <b>判据里必须带上账号。</b> 换账号后，页面实例与它的视图模型都还在（导航栈与闲置页面缓存
    /// 持有它们），只看「加载过没有」会让新账号看到上一个账号的列表 —— 表现是切号后点侧栏
    /// 「收藏的歌单」，看到的还是上一个人的。
    /// </remarks>
    public Task EnsureLoadedAsync(CancellationToken cancellationToken = default) =>
        _started && _account?.Scope == _loadedScope ? Task.CompletedTask : ReloadAsync(cancellationToken);

    /// <summary>重新从第一页开始。若有在途加载，先取消旧请求再按最新条件重拉。</summary>
    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        var version = ++_reloadVersion;
        _reloadCts?.Cancel();
        _reloadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _reloadCts = cts;

        _started = true;
        _loadedScope = _account?.Scope;
        IsBusy = true;
        HasMore = false;
        LoadFailed = false;
        Error = null;
        StatusText = "";
        Items.Clear();
        _seenKeys?.Clear();
        OnPropertyChanged(nameof(ShowInitialLoading));
        OnPropertyChanged(nameof(ShowLoadingMore));
        _cursor = new PagedCursor(_convention);

        try
        {
            await AppendNextPageAsync(version, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (version != _reloadVersion || cts.IsCancellationRequested)
        {
            // 被更新的 Reload 取代或主动取消：保留新请求的状态，不把页面置成失败。
        }
        catch (Exception ex)
        {
            if (version != _reloadVersion)
            {
                return;
            }

            _logger.LogWarning(ex, "加载{What}失败", _what);
            Error = LoadErrorInfo.FromException(ex);
            StatusText = "";
            LoadFailed = true;
        }
        finally
        {
            if (version == _reloadVersion)
            {
                IsBusy = false;
            }
        }
    }

    /// <summary>
    /// 去掉满足条件的一项，返回是否真的移除了。
    /// </summary>
    /// <remarks>
    /// <b>比 <see cref="ReloadAsync"/> 轻得多，这是它存在的理由。</b> 重拉的动作顺序是先清空、
    /// 再等一次请求才填回来；中间那一轮布局里列表是空的，可用高度归零、滚动偏移被夹到 0，
    /// 容器也全被回收 —— 位置回不去，压在列表上的共享封面动画同样找不到返回落点
    /// （见 <c>docs/animations.md</c> 的「返回时的滚动位置」）。页面自己知道哪一项已经不该在了
    /// （例如详情页里取消了关注）时，用这个只动那一项，其余一概不碰。
    /// </remarks>
    public bool Remove(Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);

        for (var index = 0; index < Items.Count; index++)
        {
            var item = Items[index];
            if (!match(item))
            {
                continue;
            }

            Items.RemoveAt(index);
            if (_keySelector is not null && _seenKeys is not null)
            {
                var key = _keySelector(item);
                if (key > 0)
                {
                    _seenKeys.Remove(key);
                }
            }

            UpdateStatusText();
            return true;
        }

        return false;
    }

    public async Task LoadMoreAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy || _cursor is null || !HasMore)
        {
            return;
        }

        var version = _reloadVersion;
        using var linked = _reloadCts is { } reloadCts
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, reloadCts.Token)
            : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        IsBusy = true;
        LoadFailed = false;
        Error = null;

        try
        {
            await AppendNextPageAsync(version, linked.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (version != _reloadVersion || linked.IsCancellationRequested)
        {
            // 被新的 Reload 取消时静默退出。
        }
        catch (Exception ex)
        {
            if (version != _reloadVersion)
            {
                return;
            }

            _logger.LogWarning(ex, "加载{What}的下一页失败", _what);
            Error = LoadErrorInfo.FromException(ex);
            if (Items.Count == 0)
            {
                StatusText = "";
            }
            LoadFailed = true;
        }
        finally
        {
            if (version == _reloadVersion)
            {
                IsBusy = false;
            }
        }
    }

    /// <summary>
    /// 一页一页地把剩下的全部拉完，最多拉 <paramref name="maxPages"/> 页。
    /// </summary>
    /// <returns>
    /// 是否真的拉到了「没有下一页」。<b>撞上限、中途失败、以及首屏就失败，都返回 <c>false</c>。</b>
    /// </returns>
    /// <remarks>
    /// <para>
    /// 「播放全部」要用它：只把当前已加载的那些排进队列的话，11 首的专辑第一次点只会播 5 首，
    /// 后面 6 首永远进不了队列。
    /// </para>
    /// <para>
    /// <b>中途失败就停，并保留已经加载的部分</b> —— 队列短一点也比整次操作失败好。
    /// 调用方拿到 <c>false</c> 时应当照常播现有内容，而不是报错。
    /// </para>
    /// <para>
    /// <b>进来时就有加载在进行则直接返回 <c>false</c></b>：<see cref="LoadMoreAsync"/>
    /// 在忙时会早退，硬循环只会空转到上限。宁可少拉几页，也不要在这里抢同一份状态。
    /// </para>
    /// </remarks>
    public async Task<bool> LoadAllAsync(int maxPages = 20, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPages);

        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(true);

        if (IsBusy)
        {
            return false;
        }

        var pages = 0;

        while (HasMore && !LoadFailed && !IsBusy && pages < maxPages)
        {
            pages++;
            await LoadMoreAsync(cancellationToken).ConfigureAwait(true);
        }

        // ★ 失败也要算「没拉全」：首屏就失败时 HasMore 停在 false（ReloadAsync 开头会把它清掉），
        //   只看 !HasMore 会把「什么都没拉到」当成「拉完了」。
        return !HasMore && !LoadFailed;
    }

    /// <summary>
    /// 设一个会牵动 <see cref="ShowEnd"/> / <see cref="ShowRetry"/> 的字段。
    /// </summary>
    /// <remarks>
    /// 那两个是算出来的、没有自己的存储字段，所以任何会影响它们的状态一变就得一并通知，
    /// 否则页脚的结束文案与「重试」按钮不会跟着刷新。
    /// </remarks>
    private void SetDerived(ref bool field, bool value, [CallerMemberName] string? propertyName = null)
    {
        if (SetProperty(ref field, value, propertyName))
        {
            OnPropertyChanged(nameof(ShowEnd));
            OnPropertyChanged(nameof(ShowRetry));
            OnPropertyChanged(nameof(ShowInitialLoading));
            OnPropertyChanged(nameof(ShowLoadingMore));
            OnPropertyChanged(nameof(ShowInitialError));
        }
    }

    private async Task AppendNextPageAsync(int version, CancellationToken cancellationToken)
    {
        var cursor = _cursor;
        if (cursor is null)
        {
            return;
        }

        var page = await _fetch(cursor, cancellationToken).ConfigureAwait(true);
        if (version != _reloadVersion)
        {
            return;
        }

        var items = page.Items;
        if (_keySelector is not null && _seenKeys is not null)
        {
            var unique = new List<T>(items.Count);
            foreach (var item in items)
            {
                var key = _keySelector(item);
                if (key <= 0 || _seenKeys.Add(key)) unique.Add(item);
            }
            items = unique;
        }
        await _items.AppendPageAsync(items);
        if (version != _reloadVersion) return;

        // 整页条目均已存在时停止继续翻页，防止服务端翻页异常导致无限重复拉取。
        HasMore = !cursor.Exhausted && items.Count > 0;

        // 只说条数。曾经在还有下一页时补一个「（滚动加载）」，那是滚到底自动翻页刚上线时
        // 用来提示行为变化的，现在列表末尾本来就有「没有更多了哦~」，这句纯属噪音。
        UpdateStatusText();
    }

    /// <summary>把当前条数刷到状态文案上。<b>凡是改动 <see cref="Items"/> 的地方都要走这里</b>，否则数字会停在旧值上。</summary>
    private void UpdateStatusText() =>
        StatusText = Items.Count == 0
            ? EmptyText
            : _countUnit is null ? $"{Items.Count} 项" : $"共 {Items.Count} {_countUnit}";
}
