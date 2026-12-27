namespace Bowen.Core.Navigation;

/// <summary>
/// 页面栈。**纯逻辑，零 UI 依赖**，泛型到页面类型由宿主决定。
/// </summary>
/// <remarks>
/// <para>
/// 换根、实例复用和返回历史由 Core 管理，侧栏选中状态由外壳根据显示的页面决定。
/// </para>
/// <para>
/// <b>身份（identity）而不是类型决定「是不是同一个页面」。</b>「我喜欢的」和每个自建歌单详情
/// 若按类型判等，点第二个歌单会被当成「已经是这个页面」而不切换。所以判等统一走
/// <c>identity</c> 函数：无参根页给 <c>typeof(TPage)</c>，带参根页给自己的 id。
/// </para>
/// </remarks>
/// <param name="identity">
/// 从页面取出它的身份。**同一身份视为同一个页面**，重复导航时复用已有实例、不新建。
/// </param>
public sealed class NavigationStack<T>(Func<T, object> identity)
    where T : class
{
    /// <summary>当前页之前的页面，按先后顺序。<b>不含当前页。</b></summary>
    private readonly List<T> _history = [];

    private readonly Func<T, object> _identity =
        identity ?? throw new ArgumentNullException(nameof(identity));

    /// <summary>当前页。</summary>
    public T? Current { get; private set; }

    /// <summary>栈底的页面。压入详情页时保留原来的根页。</summary>
    public T? Root => _history.Count > 0 ? _history[0] : Current;

    public bool CanGoBack => _history.Count > 0;

    /// <summary>按实例检查当前页与返回栈，避免复用仍能返回的页面。</summary>
    public bool ContainsInstance(T page)
        => ReferenceEquals(Current, page) || _history.Any(item => ReferenceEquals(item, page));

    /// <summary>按实例判断页面是否位于最近的几层返回历史中。</summary>
    public bool IsRecentHistory(T page, int depth)
    {
        for (var i = 1; i <= depth && i <= _history.Count; i++)
            if (ReferenceEquals(_history[^i], page)) return true;
        return false;
    }

    /// <summary>当前页之前的页面，最靠近当前页的在最后。</summary>
    public IReadOnlyList<T> History => _history;

    /// <summary>
    /// 压栈切页。当前页已经是同一个身份时什么都不做。
    /// </summary>
    /// <returns>调用之后真正应该显示的页面（可能是原当前页，也可能是新页）。</returns>
    public T Push(T page)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (Current is { } current && Same(current, page))
        {
            return current;
        }

        if (Current is { } previous)
        {
            _history.Add(previous);
        }

        Current = page;
        return page;
    }

    /// <summary>
    /// 换根（侧栏点击的语义）。<b>目标是新的根，历史全部丢弃。</b>
    /// </summary>
    /// <remarks>
    /// <para>
    /// 即使目标已在栈中，也要清空它之前的历史，避免点击侧栏后还能回到旧入口。
    /// </para>
    /// <para>
    /// <b>但实例要复用</b>：同一个身份已经在栈里就还它，别新建 —— 搜索结果、滚动位置
    /// 都还在（那正是当初放弃 <c>Frame</c> 的理由）。
    /// </para>
    /// <para>
    /// 代价是换根之后 <see cref="CanGoBack"/> 必为假，即侧栏点击等于「重置到某一段」，
    /// 与标签页的行为一致。
    /// </para>
    /// </remarks>
    /// <returns>调用之后真正应该显示的页面（命中时是已有实例，否则是传入的新页）。</returns>
    public T NavigateRoot(T page)
    {
        ArgumentNullException.ThrowIfNull(page);

        // 连同当前页一起找：当前页也可能就是目标（重复点同一个侧栏项）。
        var full = new List<T>(_history);

        if (Current is { } current)
        {
            full.Add(current);
        }

        var existing = full.Find(candidate => Same(candidate, page)) ?? page;

        _history.Clear();
        Current = existing;
        return existing;
    }

    /// <summary>清栈换页。登录成功、被动登出这类「不该退回去」的跳转用它。</summary>
    public T Reset(T page)
    {
        ArgumentNullException.ThrowIfNull(page);

        _history.Clear();
        Current = page;
        return page;
    }

    /// <summary>回退一页。栈空时什么都不做，返回 <c>null</c>。</summary>
    public T? GoBack()
    {
        if (_history.Count == 0)
        {
            return null;
        }

        var previous = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        Current = previous;
        return previous;
    }

    /// <summary>跳过不匹配的中间页，一次取得最终返回页；历史耗尽时落在根页。</summary>
    public T? GoBackTo(Func<T, bool> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        T? restored = null;
        while (CanGoBack)
        {
            restored = GoBack();
            if (restored is not null && destination(restored)) break;
        }
        return restored;
    }

    private bool Same(T left, T right) => _identity(left).Equals(_identity(right));
}
