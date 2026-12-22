using System.Collections.Generic;

namespace Objects.Collections;

// 19 · Cache that decides what to drop.
public sealed class Cache<TKey, TValue>(int capacity) where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> _entries = [];
    private readonly Queue<TKey> _order = new();

    public int Count => _entries.Count;

    public void Put(TKey key, TValue value)
    {
        if (Eviction.Needed(_entries.ContainsKey(key), _entries.Count, capacity))
            _entries.Remove(_order.Dequeue());
        if (_entries.TryAdd(key, value))
            _order.Enqueue(key);
        else
            _entries[key] = value;
    }
}
