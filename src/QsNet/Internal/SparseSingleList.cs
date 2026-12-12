#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using QsNet.Models;

namespace QsNet.Internal;

/// <summary>
///     A read-only list of <c>Index + 1</c> elements in which every element is a hole
///     (<see cref="Undefined" />) except the one at <see cref="Index" />: what the key <c>a[5000]</c> parses to.
/// </summary>
/// <remarks>
///     Parsing a key must not allocate and fill <c>Index</c> slots per pair, or a query with <c>n</c> indexed keys
///     costs <c>O(n²)</c> (Node's sparse arrays are free here). Merging walks only <see cref="Index" />, and
///     <see cref="Utils.Compact" /> turns whatever is left in the result into an ordinary list, so this type never
///     leaves the decoder.
/// </remarks>
internal sealed class SparseSingleList(int index, object? value) : IList<object?>, IList
{
    /// <summary>The position of the only element that is not a hole.</summary>
    public int Index { get; } = index;

    /// <summary>The element at <see cref="Index" />.</summary>
    public object? Value { get; } = value;

    public int Count => Index + 1;

    public object? this[int i]
    {
        get
        {
            if ((uint)i >= (uint)Count)
                throw new ArgumentOutOfRangeException(nameof(i));
            return i == Index ? Value : Undefined.Instance;
        }
        set => throw new NotSupportedException();
    }

    /// <summary>Builds the ordinary list this stands for.</summary>
    public List<object?> ToList()
    {
        var list = new List<object?>(Count);
        for (var i = 0; i < Index; i++)
            list.Add(Undefined.Instance);
        list.Add(Value);
        return list;
    }

    public IEnumerator<object?> GetEnumerator()
    {
        for (var i = 0; i < Index; i++)
            yield return Undefined.Instance;
        yield return Value;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;

    public bool Contains(object? item) => IndexOf(item) >= 0;

    public int IndexOf(object? item)
    {
        if (item is Undefined)
            return Index > 0 ? 0 : Equals(Value, item) ? 0 : -1;
        return Equals(Value, item) ? Index : -1;
    }

    public void CopyTo(object?[] array, int arrayIndex)
    {
        for (var i = 0; i < Index; i++)
            array[arrayIndex + i] = Undefined.Instance;
        array[arrayIndex + Index] = Value;
    }

    public void CopyTo(Array array, int arrayIndex)
    {
        for (var i = 0; i < Index; i++)
            array.SetValue(Undefined.Instance, arrayIndex + i);
        array.SetValue(Value, arrayIndex + Index);
    }

    public void Add(object? item) => throw new NotSupportedException();
    int IList.Add(object? item) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public void Insert(int i, object? item) => throw new NotSupportedException();
    public bool Remove(object? item) => throw new NotSupportedException();
    void IList.Remove(object? item) => throw new NotSupportedException();
    public void RemoveAt(int i) => throw new NotSupportedException();
}
