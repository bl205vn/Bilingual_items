namespace BilingualItems.Core.Fonts;

/// <summary>
/// Thread-safe bounded LRU cache with O(1) lookup/insertion and deterministic tail eviction,
/// avoiding frame spikes caused by whole-dictionary <c>Clear()</c> churn.
/// </summary>
public sealed class BoundedLruCache<TKey, TValue> where TKey : notnull
{
    private readonly int _capacity;
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> _map;
    private readonly LinkedList<(TKey Key, TValue Value)> _order = new();
    private readonly object _sync = new();

    public BoundedLruCache(int capacity, IEqualityComparer<TKey>? comparer = null)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be at least 1.");

        _capacity = capacity;
        _map = new Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>>(capacity, comparer);
    }

    public int Capacity => _capacity;

    public int Count
    {
        get
        {
            lock (_sync)
                return _map.Count;
        }
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        lock (_sync)
        {
            if (_map.TryGetValue(key, out LinkedListNode<(TKey Key, TValue Value)>? node))
            {
                if (!ReferenceEquals(node, _order.First))
                {
                    _order.Remove(node);
                    _order.AddFirst(node);
                }
                value = node.Value.Value;
                return true;
            }
        }

        value = default!;
        return false;
    }

    public void Set(TKey key, TValue value)
    {
        lock (_sync)
        {
            if (_map.TryGetValue(key, out LinkedListNode<(TKey Key, TValue Value)>? existing))
            {
                existing.Value = (key, value);
                if (!ReferenceEquals(existing, _order.First))
                {
                    _order.Remove(existing);
                    _order.AddFirst(existing);
                }
                return;
            }

            var newNode = new LinkedListNode<(TKey Key, TValue Value)>((key, value));
            _order.AddFirst(newNode);
            _map[key] = newNode;

            while (_map.Count > _capacity && _order.Last != null)
            {
                LinkedListNode<(TKey Key, TValue Value)> lru = _order.Last;
                _order.RemoveLast();
                _map.Remove(lru.Value.Key);
            }
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _map.Clear();
            _order.Clear();
        }
    }
}
