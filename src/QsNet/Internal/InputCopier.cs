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
///     string keys (a <see langword="null" /> key becomes the empty key), and every other non-string,
///     non-<see cref="byte" />-array sequence becomes a <see cref="List{T}" />, except that a set stays a
///     <see cref="HashSet{T}" /> when the copier keeps sets. One copier maps each source container to a single copy, so values shared between
///     several places, including cycles, stay shared in the copy. The walk is iterative.
/// </remarks>
internal sealed class InputCopier(bool keepSets = false)
{
    private readonly Dictionary<object, object> _copies = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, object> _sources = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<(object Source, object Target)> _pending = new();

    /// <summary>
    ///     Returns a copy of <paramref name="value" /> when it is a container, or the value itself otherwise. A
    ///     container copied before is refilled from its current contents, and its existing copy is returned.
    /// </summary>
    public object? Copy(object? value)
    {
        if (value is not null && _copies.TryGetValue(value, out var existing))
        {
            Refill(value, existing);
            Drain();
            return existing;
        }

        var copy = CopyShallow(value);
        Drain();
        return copy;
    }

    /// <summary>
    ///     Refills <paramref name="value" /> from its source when it is a copy made by this copier, so code that
    ///     reads it sees what the source holds now, as qs would through its live reference.
    /// </summary>
    public void RefreshCopy(object? value)
    {
        if (value is null || !_sources.TryGetValue(value, out var source))
            return;

        Refill(source, value);
        Drain();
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

        object copy = value switch
        {
            IDictionary map => new Dictionary<object, object?>(map.Count),
            ISet<object?> when keepSets => new HashSet<object?>(),
            _ => new List<object?>(value is ICollection collection ? collection.Count : 0)
        };
        _copies[value] = copy;
        _sources[copy] = value;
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

    /// <summary>
    ///     Refills every copy, in place, from the current contents of its source. A custom decoder may change a
    ///     container it returned while later values are decoded; qs keeps a live reference to it, so the decoded
    ///     result shows its final contents.
    /// </summary>
    public void Refresh()
    {
        if (_copies.Count == 0)
            return;

        var pairs = new List<KeyValuePair<object, object>>(_copies);
        foreach (var pair in pairs)
            Refill(pair.Key, pair.Value);

        Drain();
    }

    private void Refill(object source, object copy)
    {
        switch (copy)
        {
            case Dictionary<object, object?> map:
                map.Clear();
                break;
            case HashSet<object?> set:
                set.Clear();
                break;
            case List<object?> list:
                list.Clear();
                break;
        }

        _pending.Enqueue((source, copy));
    }

    // A custom IDictionary can yield a null key; it becomes the empty key instead of failing.
    private static string KeyOf(object? key) => key is null ? string.Empty : Utils.ToKeyString(key);
}
