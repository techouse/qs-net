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
internal sealed class InputCopier(bool decoderResults = false, MergeBudget? budget = null)
{
    private readonly Dictionary<object, object> _copies = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _created = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<(object Source, object Target)> _pending = new();
    private readonly List<(HashSet<object?> Target, List<object?> Members)> _setFills = [];
    private object? _root;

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
        _root = map;
        budget?.Entries += map.Count;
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
            // A container in two places starts the merge limit.
            budget?.MetTwice(!decoderResults);
            return existing;
        }

        // A set or lazy sequence of primitive values (HashSet<int>, an IEnumerable<long>) cannot hold containers
        // and merging never updates it, so it is kept as it is. A list of them (int[], List<int>) is copied like
        // any list, because merging into it updates every place that shares it, as with a JavaScript array.
        // Anything else, including non-generic sequences, may hold the caller's maps, so it is copied.
        if (decoderResults && value is not IList && HoldsOnlyPrimitives(value))
        {
            // Merging can still spread it.
            if (value is ICollection kept)
                budget?.SizeRead(value, kept.Count);
            // Known from now on, so that meeting it again starts the merge limit.
            _copies[value] = value;
            return value;
        }

        object copy = value switch
        {
            IDictionary map => new Dictionary<object, object?>(map.Count),
            HashSet<object?> set when decoderResults => new HashSet<object?>(set.Comparer),
            ISet<object?> when decoderResults => new HashSet<object?>(),
            _ => new List<object?>(value is ICollection collection ? collection.Count : 0)
        };
        Utils.CopyMetadata(value, copy);
        if (budget?.IsCombined(value) == true)
            budget.Combined(copy);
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
            // The merge limit looks through decoder results of the standard types itself. What another type holds is
            // known only from this read of it.
            var other = decoderResults && budget is not null && !MergeBudget.IsStandardCollection(source);
            var entries = 0;
            switch (target)
            {
                case Dictionary<object, object?> targetMap when source is IDictionary map:
                    foreach (DictionaryEntry entry in map)
                        targetMap[KeyOf(entry.Key)] = CopyItem(entry.Value, other);
                    entries = targetMap.Count;
                    break;
                case HashSet<object?> targetSet when source is IEnumerable items:
                    {
                        var members = new List<object?>();
                        foreach (var item in items)
                            members.Add(CopyItem(item, other));
                        _setFills.Add((targetSet, members));
                        entries = members.Count;
                        break;
                    }
                case List<object?> targetList when source is IEnumerable items:
                    foreach (var item in items)
                        targetList.Add(CopyItem(item, other));
                    entries = targetList.Count;
                    break;
            }

            // Measured from the copy, so a source that does not say its length counts too.
            if (other)
                budget!.SizeRead(source, entries);
            else if (!decoderResults && !ReferenceEquals(source, _root))
                budget?.Entries += entries;
        }

        SetFiller.Fill(_setFills, _created.Contains, budget);
        // Copies from this drain are complete and hold no set a later drain fills, so later fills skip them.
        _created.Clear();
    }

    private object? CopyItem(object? item, bool note)
    {
        if (note && (item is IDictionary || Utils.IsListLike(item)))
            budget!.Returned(item!);
        return CopyShallow(item);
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
