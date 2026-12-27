using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;

namespace Bowen.WinUI.ViewModels;

/// <summary>整批替换只发一次重置通知，追加和拖动仍使用普通集合事件。</summary>
internal sealed class ResettableCollection<T> : ObservableCollection<T>
{
    private static readonly TimeSpan AppendBudget = TimeSpan.FromMilliseconds(2);
    private int _generation;

    public async Task AppendPageAsync(IReadOnlyList<T> page)
    {
        if (page.Count == 0) return;
        if (Count == 0)
        {
            ReplaceAll(page);
            return;
        }

        // 续页保留滚动锚点。每批最多追加 16 项，通知耗时较高时提前让出 UI 线程。
        var generation = _generation;
        var started = Stopwatch.GetTimestamp();
        var batchCount = 0;
        for (var i = 0; i < page.Count; i++)
        {
            Add(page[i]);
            if (i + 1 == page.Count) break;
            if (++batchCount < 16 && Stopwatch.GetElapsedTime(started) < AppendBudget) continue;
            await Task.Yield();
            // 切换搜索条件或刷新后，旧分页不能继续填充新列表。
            if (_generation != generation) return;
            batchCount = 0;
            started = Stopwatch.GetTimestamp();
        }
    }

    protected override void ClearItems()
    {
        _generation++;
        base.ClearItems();
    }

    public void ReplaceAll(IEnumerable<T> items)
    {
        CheckReentrancy();
        var replacement = items as T[] ?? items.ToArray();
        _generation++;
        var previousCount = Count;
        if (previousCount == 0 && replacement.Length == 0) return;
        Items.Clear();
        foreach (var item in replacement) Items.Add(item);
        if (previousCount != Count) OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
