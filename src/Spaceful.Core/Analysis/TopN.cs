namespace Spaceful.Core.Analysis;

/// <summary>Keeps the N largest items seen, in O(log N) per item, without storing everything.</summary>
internal sealed class TopN<T>
{
    private readonly PriorityQueue<T, long> _heap;
    private readonly int _capacity;

    public TopN(int capacity)
    {
        _capacity = Math.Max(1, capacity);
        _heap = new PriorityQueue<T, long>(_capacity);
    }

    public int Count => _heap.Count;

    /// <summary>The smallest weight currently retained, or -1 when not yet full.</summary>
    public long Threshold => _heap.Count < _capacity ? -1 : _heap.TryPeek(out _, out var w) ? w : -1;

    public void Add(T item, long weight)
    {
        if (_heap.Count < _capacity)
        {
            _heap.Enqueue(item, weight);
        }
        else if (_heap.TryPeek(out _, out var smallest) && weight > smallest)
        {
            _heap.DequeueEnqueue(item, weight);
        }
    }

    /// <summary>Returns retained items, largest first.</summary>
    public List<T> ToSortedDescending()
    {
        var items = _heap.UnorderedItems.OrderByDescending(x => x.Priority).Select(x => x.Element).ToList();
        return items;
    }
}
