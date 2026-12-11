#if NETSTANDARD2_0
using System.Collections.Generic;
#endif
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
///         treats sets with legacy set semantics), and a generic collection of value types, such as a
///         <c>HashSet&lt;int&gt;</c>, is kept as it is: it cannot hold containers and merging never updates it.
///     </para>
/// </remarks>
internal sealed class InputCopier(bool decoderResults = false)
{
    private readonly Dictionary<object, object> _copies = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<(object Source, object Target)> _pending = new();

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
        if (value is null or string or byte[] || value is not IEnumerable)
            return value;

        if (_copies.TryGetValue(value, out var existing))
            return existing;

        // A generic collection of value types (HashSet<int>, a lazy IEnumerable<int>) cannot hold containers and
        // merging never updates it. Non-generic collections (Queue, ArrayList, ...) can, so they are copied.
        if (decoderResults && value is not (IDictionary or ICollection or IEnumerable<object?>))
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
                    foreach (var item in items)
                        targetSet.Add(CopyShallow(item));
                    break;
                case List<object?> targetList when source is IEnumerable items:
                    foreach (var item in items)
                        targetList.Add(CopyShallow(item));
                    break;
            }
        }
    }

    // A custom IDictionary can yield a null key; it becomes the empty key instead of failing.
    private static string KeyOf(object? key) => key is null ? string.Empty : Utils.ToKeyString(key);
}
