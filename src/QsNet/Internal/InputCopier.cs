#if NETSTANDARD2_0
using System.Collections.Generic;
#endif
using System;
using System.Collections;

namespace QsNet.Internal;

/// <summary>
///     Copies containers before they are merged, like qs 6.17.1 <c>copyInput</c>: merging and compaction update
///     the containers they are given, and those must never be the caller's.
/// </summary>
/// <remarks>
///     <para>
///         Maps become <see cref="Dictionary{TKey,TValue}" /> of <see cref="object" /> to <see cref="object" />
///         with string keys (a <see langword="null" /> key becomes the empty key), and other non-string,
///         non-<see cref="byte" />-array sequences become a <see cref="List{T}" />. Overflow and conflict metadata
///         is carried over to the copy. One copier maps each source container to a single copy, so values shared
///         between several places, including cycles, stay shared in the copy. The walk is iterative.
///     </para>
///     <para>
///         For custom-decoder results, a set stays a <see cref="HashSet{T}" /> with the same comparer (merging
///         treats sets with legacy set semantics), and a sequence of primitive values, such as a
///         <c>HashSet&lt;int&gt;</c>, is kept as it is: it cannot hold containers and merging never updates it.
///     </para>
/// </remarks>
internal sealed class InputCopier(bool decoderResults = false)
{
    private readonly Dictionary<object, object> _copies = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _created = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<(object Source, object Target)> _pending = new();
    private readonly List<(HashSet<object?> Target, List<object?> Members)> _setFills = [];
    private HashSet<object>? _shared;
    private HashSet<object>? _markedShared;

    /// <summary>
    ///     Returns a copy of <paramref name="value" /> when it is a container, or the value itself otherwise.
    /// </summary>
    public object? Copy(object? value)
    {
        var copy = CopyShallow(value);
        Drain();
        return copy;
    }

    /// <summary>
    ///     Copies a top-level map into a string-keyed map whose nested containers are copies.
    /// </summary>
    public Dictionary<string, object?> CopyRoot(IDictionary map)
    {
        var root = new Dictionary<string, object?>(map.Count);
        foreach (DictionaryEntry entry in map)
            root[KeyOf(entry.Key)] = CopyShallow(entry.Value);
        Drain();
        return root;
    }

    private object? CopyShallow(object? value)
    {
        if (value is string or byte[] or not IEnumerable)
            return value;

        if (_copies.TryGetValue(value, out var existing))
        {
            // Any container seen more than once (directly shared, indirectly shared via a parent
            // map/list/set, or cyclic) may share its descendant lists across merged paths.
            MarkShared(existing);
            return existing;
        }

        // A set or lazy sequence of primitive values (HashSet<int>, an IEnumerable<long>) cannot hold containers
        // and merging never updates it, so it is kept as it is. A list of them (int[], List<int>) is copied like
        // any list, because merging into it updates every place that shares it, as with a JavaScript array.
        // Anything else, including non-generic sequences, may hold the caller's maps, so it is copied.
        if (decoderResults && value is not IList && HoldsOnlyPrimitives(value))
            return value;

        object copy = value switch
        {
            IDictionary map => new Dictionary<object, object?>(map.Count),
            HashSet<object?> set when decoderResults => new HashSet<object?>(set.Comparer),
            ISet<object?> when decoderResults => new HashSet<object?>(),
            _ => new List<object?>(value is ICollection collection ? collection.Count : 0)
        };
        Utils.CopyMetadata(value, copy);
        _copies[value] = copy;
        _created.Add(copy);
        _pending.Enqueue((value, copy));
        return copy;
    }

    private void Drain()
    {
        while (_pending.Count > 0)
        {
            var (source, target) = _pending.Dequeue();
            switch (target)
            {
                case Dictionary<object, object?> targetMap when source is IDictionary map:
                    foreach (DictionaryEntry entry in map)
                        targetMap[KeyOf(entry.Key)] = CopyShallow(entry.Value);
                    break;
                case HashSet<object?> targetSet when source is IEnumerable items:
                    {
                        var members = new List<object?>();
                        foreach (var item in items)
                            members.Add(CopyShallow(item));
                        _setFills.Add((targetSet, members));
                        break;
                    }
                case List<object?> targetList when source is IEnumerable items:
                    foreach (var item in items)
                        targetList.Add(CopyShallow(item));
                    break;
            }
        }

        SetFiller.Fill(_setFills, _created.Contains);
        // Copies from this drain are complete and hold no set a later drain fills, so later fills skip them.
        _created.Clear();
        MarkSharedSubgraphs();
    }

    private void MarkShared(object copy)
    {
        if (_markedShared is not null && _markedShared.Contains(copy))
            return;

        (_shared ??= new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(copy);
    }

    private void MarkSharedSubgraphs()
    {
        if (_shared is null || _shared.Count == 0)
            return;

        _markedShared ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>(_shared.Count);
        foreach (var root in _shared)
            if (_markedShared.Add(root))
                stack.Push(root);
        _shared.Clear();

        while (stack.Count > 0)
        {
            switch (stack.Pop())
            {
                case List<object?> list:
                    Utils.MarkInputList(list);
                    for (var i = 0; i < list.Count; i++)
                        PushChild(list[i]);
                    break;
                case Dictionary<object, object?> dict:
                    foreach (var child in dict.Values)
                        PushChild(child);
                    break;
                case HashSet<object?> set:
                    foreach (var child in set)
                        PushChild(child);
                    break;
            }
        }

        void PushChild(object? child)
        {
            if (child is List<object?> or Dictionary<object, object?> or HashSet<object?> &&
                _markedShared.Add(child))
                stack.Push(child);
        }
    }

    private static bool HoldsOnlyPrimitives(object value) =>
        value is IEnumerable<int> or IEnumerable<long> or IEnumerable<short> or IEnumerable<sbyte>
            or IEnumerable<byte> or IEnumerable<uint> or IEnumerable<ulong> or IEnumerable<ushort>
            or IEnumerable<double> or IEnumerable<float> or IEnumerable<decimal> or IEnumerable<bool>
            or IEnumerable<char> or IEnumerable<DateTime> or IEnumerable<DateTimeOffset> or IEnumerable<TimeSpan>
            or IEnumerable<Guid>;

    // A custom IDictionary can yield a null key; it becomes the empty key instead of failing.
    private static string KeyOf(object? key) => key is null ? string.Empty : Utils.ToKeyString(key);
}
