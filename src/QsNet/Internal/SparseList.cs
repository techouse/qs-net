#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using QsNet.Models;

namespace QsNet.Internal;

/// <summary>
///     A list with holes that costs only what it holds: the decoder's counterpart of a sparse JavaScript array.
/// </summary>
/// <remarks>
///     <para>
///         Keys such as <c>a[5000]</c> and merges into them create holes. In a <see cref="List{T}" /> every hole is
///         a slot that must be allocated, filled with <see cref="Undefined" /> and walked, so decoding sparse
///         input would cost the size of its indices instead of the size of the input. Here <see cref="Count" /> is
///         the length, reading a hole gives <see cref="Undefined" />, and <see cref="PresentIndices" /> visits
///         only the elements.
///     </para>
///     <para>
///         It never leaves the decoder: <see cref="Utils.Compact(Dictionary{object, object?}, bool)" /> turns every one into a <see cref="List{T}" />,
///         and one that joins a set is converted first.
///     </para>
/// </remarks>
internal sealed class SparseList : IList<object?>
{
    /// <summary>Maximum dense backing-array length supported by the CLR for reference arrays.</summary>
    internal static int MaxDenseListLength =>
#if NET6_0_OR_GREATER
        Array.MaxLength;
#else
        0x7FFFFFC7;
#endif

    // Elements at indices 0.._head.Count-1, with no holes among them: the usual appends.
    private readonly List<object?> _head = [];

    // The other elements. A single one, the common case, needs no dictionary.
    private long _loneIndex = -1;
    private object? _loneValue;
    private Dictionary<long, object?>? _tail;
    private List<long>? _tailOrder;
    private bool _tailUnsorted;

    public SparseList(List<object?>? origin = null) => Origin = origin;

    /// <summary>A list whose only element is <paramref name="value" />, at <paramref name="index" />.</summary>
    public SparseList(long index, object? value)
    {
        // Structured input can hold Undefined, which is a hole: it only sets the length, and no slot is written.
        if (value is Undefined)
            LogicalLength = checked(index + 1);
        else
            this[index] = value;
    }

    /// <summary>
    ///     The dense list this sparse list replaced, updated in place during compaction so aliased
    ///     references keep a single list identity across sparse promotion.
    /// </summary>
    public List<object?>? Origin { get; private set; }

    /// <summary>Returns <see cref="Origin" />, creating one when this sparse list had none yet.</summary>
    public List<object?> EnsureOrigin() => Origin ??= [];

    /// <summary>The number of elements, not counting holes.</summary>
    public int ElementCount => _head.Count + (_tail?.Count ?? (_loneIndex >= 0 ? 1 : 0));

    /// <summary>The exact 64-bit logical length: one past the last position, holes included.</summary>
    public long LogicalLength { get; private set; }

    /// <summary>The clamped 32-bit length required by <see cref="ICollection{T}.Count" />.</summary>
    public int Count => LogicalLength > int.MaxValue ? int.MaxValue : (int)LogicalLength;

    public bool IsReadOnly => false;

    public object? this[long index]
    {
        get
        {
            if ((ulong)index >= (ulong)LogicalLength)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (index < _head.Count)
                return _head[(int)index];
            if (_tail is not null)
                return _tail.TryGetValue(index, out var value) ? value : Undefined.Instance;
            return index == _loneIndex ? _loneValue : Undefined.Instance;
        }
        set
        {
            // A hole is never written over an element: merging only ever fills holes.
            if (value is Undefined)
                throw new NotSupportedException("An element cannot be turned back into a hole.");
#if NETSTANDARD2_0
            if (index < 0)
                throw new ArgumentOutOfRangeException(nameof(index));
#else
            ArgumentOutOfRangeException.ThrowIfNegative(index);
#endif

            if (index >= LogicalLength)
                LogicalLength = checked(index + 1);

            if (index < _head.Count)
                _head[(int)index] = value;
            else if (index == _head.Count && _tail is null && _loneIndex < 0)
                _head.Add(value);
            else
                SetPastHead(index, value);
        }
    }

    public object? this[int index]
    {
        get => this[(long)index];
        set => this[(long)index] = value;
    }

    public void Add(object? item)
    {
        if (item is Undefined)
            LogicalLength = checked(LogicalLength + 1);
        else
            this[LogicalLength] = item;
    }

    /// <summary>The 64-bit positions that hold an element, ascending.</summary>
    public IEnumerable<long> PresentLongIndices()
    {
        for (var i = 0; i < _head.Count; i++)
            yield return i;

        if (_tail is null)
        {
            if (_loneIndex >= 0)
                yield return _loneIndex;
            yield break;
        }

        if (_tailUnsorted)
        {
            _tailOrder!.Sort();
            _tailUnsorted = false;
        }

        foreach (var index in _tailOrder!)
            yield return index;
    }

    /// <summary>The positions that hold an element, ascending.</summary>
    public IEnumerable<int> PresentIndices()
    {
        foreach (var index in PresentLongIndices())
            yield return checked((int)index);
    }

    /// <summary>Appends this list, holes included, to the end of <paramref name="target" />.</summary>
    public void AppendTo(SparseList target)
    {
        var offset = target.LogicalLength;
        foreach (var i in PresentLongIndices())
            target[checked(offset + i)] = this[i];
        target.LogicalLength = checked(offset + LogicalLength);
    }

    /// <summary>The elements in order, without the holes.</summary>
    public List<object?> ToCompactList()
    {
        var list = new List<object?>(ElementCount);
        foreach (var i in PresentLongIndices())
            list.Add(this[i]);
        return list;
    }

    /// <summary>The ordinary list this stands for, with <see cref="Undefined" /> in the holes.</summary>
    public List<object?> ToDenseList()
    {
        if (LogicalLength > MaxDenseListLength)
            throw Utils.CreateListLimitExceededException(MaxDenseListLength);

        var count = (int)LogicalLength;
        var list = new List<object?>(count);
        for (var i = 0; i < count; i++)
            list.Add(this[(long)i]);
        return list;
    }

    /// <summary>
    ///     Rewrites <paramref name="target" /> in place with this list's final elements (compacting holes or
    ///     converting them to <see langword="null" /> when <paramref name="allowSparseLists" /> is set).
    /// </summary>
    public void MaterializeInto(List<object?> target, bool allowSparseLists)
    {
        if (allowSparseLists && LogicalLength > MaxDenseListLength)
            throw Utils.CreateListLimitExceededException(MaxDenseListLength);

        target.Clear();
        if (allowSparseLists)
        {
            var count = (int)LogicalLength;
            if (target.Capacity < count)
                target.Capacity = count;
            for (var i = 0; i < count; i++)
            {
                var item = this[(long)i];
                target.Add(item is Undefined ? null : item);
            }

            return;
        }

        if (target.Capacity < ElementCount)
            target.Capacity = ElementCount;
        foreach (var i in PresentLongIndices())
            target.Add(this[i]);
    }

    public IEnumerator<object?> GetEnumerator()
    {
        for (long i = 0; i < LogicalLength; i++)
            yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Contains(object? item) => IndexOf(item) >= 0;

    public int IndexOf(object? item)
    {
        var limit = Count;
        for (var i = 0; i < limit; i++)
            if (Equals(this[(long)i], item))
                return i;
        return -1;
    }

    public void CopyTo(object?[] array, int arrayIndex)
    {
        foreach (var item in this)
            array[arrayIndex++] = item;
    }

    public void Clear() => throw new NotSupportedException();
    public void Insert(int index, object? item) => throw new NotSupportedException();
    public bool Remove(object? item) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();

    private void SetPastHead(long index, object? value)
    {
        if (_tail is null)
        {
            if (_loneIndex < 0 || _loneIndex == index)
            {
                _loneIndex = index;
                _loneValue = value;
                return;
            }

            _tail = new Dictionary<long, object?> { [_loneIndex] = _loneValue };
            _tailOrder = [_loneIndex];
        }

        if (!_tail.ContainsKey(index))
        {
            _tailUnsorted |= index < _tailOrder![_tailOrder.Count - 1];
            _tailOrder.Add(index);
        }

        _tail[index] = value;
    }
}
