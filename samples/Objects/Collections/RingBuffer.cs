using System.Collections.Generic;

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
