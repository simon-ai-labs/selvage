using System;
using System.Collections.Generic;
using Sizzle;

namespace Objects.Collections;

// 17 · Generic ring buffer: the index never leaves the array.
public sealed class RingBuffer<T>(int capacity)
{
    private readonly T[] _items = new T[capacity];
    private int _position;

    public void Add(T item)
    {
        _items[_position] = item;
        _position = Ring.Advance(_position, _items.Length - 1);
    }

    public IReadOnlyList<T> Items => _items;
}

public static class Ring
{
    [Verify]
    public static int Advance(int index, int last)
    {
        Spec.Requires(index >= 0 && index <= last);
        Spec.Ensures((int r) => r >= 0 && r <= last);
        Spec.Ensures((int r) => index == last ? r == 0 : r == checked(index + 1));

        return index == last ? 0 : checked(index + 1);
    }
}

// 18 · Dictionary of stock levels.
public sealed class Inventory
{
    private readonly Dictionary<string, int> _stock = [];

    public void Store(string article, int amount) => _stock[article] = amount;

    public int Reserve(string article, int wanted)
    {
        var available = _stock.GetValueOrDefault(article);
        var left = Left(available, wanted);
        _stock[article] = left;
        return available - left;
    }

    [Verify]
    public static int Left(int available, int wanted)
    {
        Spec.Requires(available >= 0 && wanted >= 0);
        Spec.Ensures((int r) => r >= 0 && r <= available);
        Spec.Ensures((int r) => wanted >= available || r == checked(available - wanted));

        return wanted >= available ? 0 : checked(available - wanted);
    }
}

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

public static class Eviction
{
    [Verify]
    public static bool Needed(bool known, int count, int capacity)
    {
        Spec.Requires(count >= 0 && capacity > 0);
        Spec.Ensures((bool r) => r == (!known && count >= capacity));

        return !known && count >= capacity;
    }
}

// 20 · Linked, immutable objects with recursion in the shell.
public sealed record Node(int Value, Node? Next)
{
    public int Depth => Next is null ? 1 : Deeper(Next.Depth);

    /// <summary>Counts one level and stops at 1000.</summary>
    [Verify]
    public static int Deeper(int depth)
    {
        Spec.Requires(depth >= 1);
        Spec.Ensures((int r) => r >= 1 && r <= 1000);
        Spec.Ensures((int r) => depth >= 1000 || r == checked(depth + 1));

        return depth >= 1000 ? 1000 : checked(depth + 1);
    }
}

// 21 · Spans: a safe start position for a slice.
public static class Text
{
    public static ReadOnlySpan<char> Skip(ReadOnlySpan<char> text, int count) => text[Start(count, text.Length)..];

    [Verify]
    public static int Start(int count, int length)
    {
        Spec.Requires(length >= 0);
        Spec.Ensures((int r) => r >= 0 && r <= length);
        Spec.Ensures((int r) => count < 0 || count > length || r == count);

        if (count < 0)
            return 0;
        return count > length ? length : count;
    }
}
