using Bowen.Core.Api.Paging;
using Bowen.WinUI.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bowen.Core.Tests;

/// <summary>
/// 「播放全部」用的 <see cref="PagedList{T}.LoadAllAsync"/>：
/// 专辑首屏只回来一页，不把剩下的拉完的话队列是不全的。
/// </summary>
public sealed class PagedListLoadAllTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>按顺序吐给定几页，吐完一页不给就回空页（服务端「到底了」的形状）。</summary>
    private sealed class PagedSource
    {
        private readonly Queue<int[]> _pages;
        public int Calls { get; private set; }

        public PagedSource(params int[][] pages) => _pages = new Queue<int[]>(pages);

        public Task<PagedResult<int>> FetchAsync(PagedCursor cursor, CancellationToken cancellationToken)
        {
            Calls++;
            var items = _pages.Count > 0 ? _pages.Dequeue() : [];
            return Task.FromResult(new PagedResult<int>(items, cursor.Offset, cursor.PageSize, null));
        }
    }

    private static PagedList<int> ListOver(PagedSource source) =>
        new(source.FetchAsync, NullLogger.Instance, "测试列表", "暂无内容", PagingConvention.OneBased);

    /// <summary>
    /// 一页一页拉到服务端给空页为止。
    /// </summary>
    /// <remarks>
    /// 请求次数是 <b>页数 + 1</b>：判「到底了」靠的是收到一个空页
    /// （游标只在收到 0 条时才 <c>Exhausted</c>），不是靠页数或总数。
    /// </remarks>
    [Fact]
    public async Task LoadAll_LaysEveryPageUntilTheEmptyOne()
    {
        var source = new PagedSource([1, 2], [3, 4], [5]);
        var list = ListOver(source);

        var complete = await list.LoadAllAsync(cancellationToken: Ct);

        Assert.True(complete);
        Assert.Equal([1, 2, 3, 4, 5], list.Items);

        // 1 次首屏 + 3 次续加载（最后一页是空页，翻到底）。
        Assert.Equal(4, source.Calls);
        Assert.False(list.HasMore);
    }

    /// <summary>只有一页时是两次请求：首屏那次，加一次确认到底的空页。</summary>
    [Fact]
    public async Task LoadAll_SinglePage_CostsTwoRequests()
    {
        var source = new PagedSource([1, 2, 3]);
        var list = ListOver(source);

        Assert.True(await list.LoadAllAsync(cancellationToken: Ct));

        Assert.Equal(2, source.Calls);
        Assert.Equal([1, 2, 3], list.Items);
    }

    /// <summary>
    /// 撞上页数上限就停，并如实返回 <c>false</c>。
    /// </summary>
    /// <remarks>
    /// 上限是防「列表实际上无穷」的保险丝。返回 <c>false</c> 让调用方知道队列没拉全，
    /// 而不是假装拉完了。
    /// </remarks>
    [Fact]
    public async Task LoadAll_StopsAtThePageCap()
    {
        var source = new PagedSource([1, 2], [3, 4], [5, 6], [7, 8], [9, 10]);
        var list = ListOver(source);

        var complete = await list.LoadAllAsync(2, Ct);

        Assert.False(complete);
        Assert.Equal([1, 2, 3, 4, 5, 6], list.Items);

        // 1 次首屏 + 2 次续加载。
        Assert.Equal(3, source.Calls);
        Assert.True(list.HasMore);
    }

    /// <summary>
    /// 中途失败就停，<b>已经拉到的部分保留</b>，不把整次操作判成失败。
    /// </summary>
    /// <remarks>
    /// 队列短一点比什么都不播好 —— 调用方拿到 <c>false</c> 时应当照常播现有内容。
    /// </remarks>
    [Fact]
    public async Task LoadAll_Failure_KeepsWhatWasLoaded()
    {
        var source = new PagedSource([1, 2]);
        var calls = 0;

        var list = new PagedList<int>(
            (cursor, _) =>
            {
                if (calls++ == 1)
                {
                    throw new InvalidOperationException("服务端炸了");
                }

                return source.FetchAsync(cursor, _);
            },
            NullLogger.Instance,
            "测试列表",
            "暂无内容",
            PagingConvention.OneBased);

        var complete = await list.LoadAllAsync(cancellationToken: Ct);

        Assert.False(complete);
        Assert.Equal([1, 2], list.Items);
        Assert.True(list.LoadFailed);
    }

    /// <summary>首屏就失败：不抛，列表空着，照常返回 <c>false</c>。</summary>
    [Fact]
    public async Task LoadAll_FirstPageFailure_ReturnsFalse()
    {
        var list = new PagedList<int>(
            (_, _) => throw new InvalidOperationException("服务端炸了"),
            NullLogger.Instance,
            "测试列表",
            "暂无内容",
            PagingConvention.OneBased);

        Assert.False(await list.LoadAllAsync(cancellationToken: Ct));
        Assert.Empty(list.Items);
        Assert.True(list.LoadFailed);
    }

    /// <summary>空列表：一次请求就到底，返回 <c>true</c>（确实没有更多了）。</summary>
    [Fact]
    public async Task LoadAll_EmptyList_IsComplete()
    {
        var source = new PagedSource([]);
        var list = ListOver(source);

        Assert.True(await list.LoadAllAsync(cancellationToken: Ct));
        Assert.Empty(list.Items);
    }

    /// <summary>上限必须是正数，否则循环条件会直接失效。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task LoadAll_NonPositiveCap_Throws(int maxPages)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => ListOver(new PagedSource([1])).LoadAllAsync(maxPages, Ct));
    }

    /// <summary>提供主键提取器时，同页与跨页的重复正整数主键会被跳过，计数按去重后条目更新。</summary>
    [Fact]
    public async Task KeySelector_SkipsDuplicateItemsWithinAndAcrossPages()
    {
        var source = new PagedSource([1, 2, 2, 3], [3, 4, 1], [5]);
        var list = new PagedList<int>(
            source.FetchAsync,
            NullLogger.Instance,
            "测试列表",
            "暂无内容",
            PagingConvention.OneBased,
            countUnit: "张",
            keySelector: static item => item);

        var complete = await list.LoadAllAsync(cancellationToken: Ct);

        Assert.True(complete);
        Assert.Equal([1, 2, 3, 4, 5], list.Items);
        Assert.Equal("共 5 张", list.StatusText);
    }

    /// <summary>当整页返回都是已存在的重复项时，停止继续翻页。</summary>
    [Fact]
    public async Task KeySelector_AllDuplicatePage_StopsPagination()
    {
        var source = new PagedSource([1, 2], [1, 2], [3, 4]);
        var list = new PagedList<int>(
            source.FetchAsync,
            NullLogger.Instance,
            "测试列表",
            "暂无内容",
            PagingConvention.OneBased,
            keySelector: static item => item);

        await list.ReloadAsync(Ct);
        Assert.True(list.HasMore);

        await list.LoadMoreAsync(Ct);
        Assert.False(list.HasMore);
        Assert.Equal([1, 2], list.Items);
        Assert.Equal(2, source.Calls);
    }

    /// <summary>Reload 清空去重表；Remove 释放已移除项的主键，允许后续再次加入。</summary>
    [Fact]
    public async Task KeySelector_ReloadAndRemove_KeepSeenKeysInSync()
    {
        var round = 0;
        var list = new PagedList<int>(
            (cursor, _) =>
            {
                round++;
                int[] items = round switch
                {
                    1 => [10, 20],
                    2 => [20, 30],
                    _ => [10, 20],
                };
                return Task.FromResult(new PagedResult<int>(items, cursor.Offset, cursor.PageSize, null));
            },
            NullLogger.Instance,
            "测试列表",
            "暂无内容",
            PagingConvention.OneBased,
            keySelector: static item => item);

        await list.ReloadAsync(Ct);
        Assert.Equal([10, 20], list.Items);

        Assert.True(list.Remove(item => item == 20));
        await list.LoadMoreAsync(Ct);
        Assert.Equal([10, 20, 30], list.Items);

        await list.ReloadAsync(Ct);
        Assert.Equal([10, 20], list.Items);
    }

    /// <summary>非正主键（如缺失 ID 时的 0）不参与去重，避免误丢条目。</summary>
    [Fact]
    public async Task KeySelector_NonPositiveKeys_AreNotDeduplicated()
    {
        var source = new PagedSource([0, 0, -1, -1]);
        var list = new PagedList<int>(
            source.FetchAsync,
            NullLogger.Instance,
            "测试列表",
            "暂无内容",
            PagingConvention.OneBased,
            keySelector: static item => item);

        await list.ReloadAsync(Ct);
        Assert.Equal([0, 0, -1, -1], list.Items);
    }
}
