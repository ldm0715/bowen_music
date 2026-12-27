using System.Collections.Specialized;
using System.ComponentModel;
using Bowen.WinUI.ViewModels;
using Xunit;

namespace Bowen.Core.Tests;

public sealed class ResettableCollectionTests
{
    [Fact]
    public async Task FirstPage_PublishesTenThousandItemsInOneNotification()
    {
        var rows = new ResettableCollection<int>();
        var events = new List<NotifyCollectionChangedAction>();
        var properties = new List<string?>();
        rows.CollectionChanged += (_, args) =>
        {
            events.Add(args.Action);
            Assert.Equal(10_000, rows.Count);
            Assert.Equal(10_000, rows[^1]);
        };
        ((INotifyPropertyChanged)rows).PropertyChanged += (_, args) => properties.Add(args.PropertyName);

        await rows.AppendPageAsync(Enumerable.Range(1, 10_000).ToArray());

        Assert.Equal([NotifyCollectionChangedAction.Reset], events);
        Assert.Equal(["Count", "Item[]"], properties);
    }

    [Fact]
    public async Task SubsequentPagesAndDrag_PreserveExistingRowsAndIndices()
    {
        var original = new object();
        var rows = new ResettableCollection<object> { original };
        var changes = new List<NotifyCollectionChangedEventArgs>();
        rows.CollectionChanged += (_, args) => changes.Add(args);

        await rows.AppendPageAsync([]);
        await rows.AppendPageAsync([new object(), new object()]);
        rows.Move(0, 2);

        Assert.Equal([NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Add,
            NotifyCollectionChangedAction.Move], changes.Select(change => change.Action));
        Assert.Equal([1, 2, 2], changes.Select(change => change.NewStartingIndex));
        Assert.Same(original, rows[2]);
    }

    [Fact]
    public async Task LargePage_PreservesOrderAndYieldsBetweenBatches()
    {
        var rows = new ResettableCollection<int> { 0 };
        var context = new QueuedContext();
        var append = context.Start(() => rows.AppendPageAsync(Enumerable.Range(1, 100).ToArray()));
        Assert.InRange(rows.Count, 2, 17);
        Assert.False(append.IsCompleted);
        context.Drain();
        await append;
        Assert.Equal(Enumerable.Range(0, 101), rows);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RefreshWhileAppending_DropsStaleItems(bool replace)
    {
        var rows = new ResettableCollection<int> { 0 };
        var context = new QueuedContext();
        var append = context.Start(() => rows.AppendPageAsync(Enumerable.Range(1, 100).ToArray()));
        Assert.False(append.IsCompleted);
        if (replace) rows.ReplaceAll([101]);
        else
        {
            rows.Clear();
            rows.Add(101);
        }
        context.Drain();
        await append;
        Assert.Equal([101], rows);
    }

    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly Queue<Action> _queue = new();

        public override void Post(SendOrPostCallback callback, object? state) => _queue.Enqueue(() => callback(state));

        public Task Start(Func<Task> action)
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try { return action(); }
            finally { SetSynchronizationContext(previous); }
        }

        public void Drain()
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                while (_queue.TryDequeue(out var next)) next();
            }
            finally { SetSynchronizationContext(previous); }
        }
    }

    [Fact]
    public void ReplaceAll_CanReorderItsOwnItemsWithoutLosingDuplicates()
    {
        var rows = new ResettableCollection<int> { 3, 3, 1 };
        var changes = new List<NotifyCollectionChangedAction>();
        rows.CollectionChanged += (_, args) => changes.Add(args.Action);

        rows.ReplaceAll(rows.Order());

        Assert.Equal([1, 3, 3], rows);
        Assert.Equal([NotifyCollectionChangedAction.Reset], changes);
        rows.ReplaceAll([]);
        Assert.Empty(rows);
        Assert.Equal(2, changes.Count);
    }
}
