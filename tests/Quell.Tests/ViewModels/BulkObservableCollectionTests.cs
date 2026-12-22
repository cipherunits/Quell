using System.Collections.Specialized;
using System.ComponentModel;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

public class BulkObservableCollectionTests
{
    [Fact]
    public void Constructors_InitializeExpectedItems()
    {
        var empty = new BulkObservableCollection<int>();
        Assert.Empty(empty);

        var fromEnum = new BulkObservableCollection<int>(Enumerable.Range(1, 3));
        Assert.Equal([1, 2, 3], fromEnum);

        var fromList = new BulkObservableCollection<int>(new List<int> { 4, 5 });
        Assert.Equal([4, 5], fromList);
    }

    [Fact]
    public void ReplaceAll_RaisesSingleResetAndPropertyNotifications()
    {
        var col = new BulkObservableCollection<string>(["a", "b"]);
        var collectionEvents = new List<NotifyCollectionChangedAction>();
        var propertyEvents = new List<string?>();

        col.CollectionChanged += (_, e) => collectionEvents.Add(e.Action);
        ((INotifyPropertyChanged)col).PropertyChanged += (_, e) => propertyEvents.Add(e.PropertyName);

        col.ReplaceAll(["x", "y", "z"]);

        Assert.Equal(["x", "y", "z"], col);
        Assert.Equal([NotifyCollectionChangedAction.Reset], collectionEvents);
        Assert.Contains("Count", propertyEvents);
        Assert.Contains("Item[]", propertyEvents);
    }

    [Fact]
    public void AddRange_AppendsItemsWithSingleReset()
    {
        var col = new BulkObservableCollection<int>([1, 2]);
        var resets = 0;
        col.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
                resets++;
        };

        col.AddRange([3, 4, 5]);

        Assert.Equal([1, 2, 3, 4, 5], col);
        Assert.Equal(1, resets);
    }

    [Fact]
    public void RemoveRange_RemovesMatchingItemsWithSingleReset()
    {
        var col = new BulkObservableCollection<int>([1, 2, 3, 4, 5]);
        var resets = 0;
        col.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
                resets++;
        };

        col.RemoveRange([2, 4, 99]);

        Assert.Equal([1, 3, 5], col);
        Assert.Equal(1, resets);
    }

    [Fact]
    public void EmptyBulkOperations_LeaveCollectionValidAndStillNotify()
    {
        var col = new BulkObservableCollection<int>([1, 2]);
        var resets = 0;
        col.CollectionChanged += (_, _) => resets++;

        col.AddRange([]);
        col.RemoveRange([]);
        col.ReplaceAll([]);

        Assert.Empty(col);
        Assert.Equal(3, resets);
    }
}
