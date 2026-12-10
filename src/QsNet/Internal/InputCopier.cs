#if NETSTANDARD2_0
using System.Collections.Generic;
#endif
using System.Collections;

namespace QsNet.Internal;

/// <summary>
///     Copies the containers of structured decode input before they are merged, like qs 6.17.1
///     <c>copyInput</c>: merging and compaction update the containers they are given, and those must never be the
///     caller's.
/// </summary>
/// <remarks>
///     Maps become <see cref="Dictionary{TKey,TValue}" /> of <see cref="object" /> to <see cref="object" /> with
///     string keys, and every other non-string, non-<see cref="byte" />-array sequence becomes a
///     <see cref="List{T}" />. One copier maps each source container to a single copy, so values shared between
///     several places, including cycles, stay shared in the copy. The walk is iterative.
/// </remarks>
internal sealed class InputCopier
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

        object copy = value is IDictionary map
            ? new Dictionary<object, object?>(map.Count)
            : new List<object?>(value is ICollection collection ? collection.Count : 0);
        _copies[value] = copy;
        _pending.Enqueue((value, copy));
        return copy;
    }

    private void Drain()
    {
        while (_pending.Count > 0)
        {
            var (source, target) = _pending.Dequeue();
            if (source is IDictionary map)
            {
                var targetMap = (Dictionary<object, object?>)target;
                foreach (DictionaryEntry entry in map)
                    targetMap[KeyOf(entry.Key)] = CopyShallow(entry.Value);
            }
            else if (source is IEnumerable sequence)
            {
                var targetList = (List<object?>)target;
                foreach (var item in sequence)
                    targetList.Add(CopyShallow(item));
            }
        }
    }

    private static string KeyOf(object? key) => key is null ? string.Empty : Utils.ToKeyString(key);
}
