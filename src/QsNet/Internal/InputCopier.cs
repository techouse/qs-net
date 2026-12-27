#if NETSTANDARD2_0
using System.Collections.Generic;
using System.Linq;
#endif
using System;
using System.Collections;
using System.Runtime.CompilerServices;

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
internal sealed class InputCopier(
    bool decoderResults = false,
    ConditionalWeakTable<object, List<object?>>? lazySnapshots = null,
    MergeBudget? budget = null
)
{
    private readonly Dictionary<object, object> _copies = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _created = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _owned = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<(object Source, object Target)> _pending = new();
    private readonly List<(HashSet<object?> Target, List<object?> Members)> _setFills = [];
    private object? _root;

    /// <summary>
    ///     Reports whether <paramref name="value" /> is a container created or adopted by this copier.
    /// </summary>
    public bool IsOwned(object? value) => value is not null && _owned.Contains(value);

    /// <summary>
    ///     Marks a freshly created decode container as already copied so later passes keep its identity intact.
    /// </summary>
    public void TrackOwned(object? value)
    {
        if (value is not null)
            _owned.Add(value);
    }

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
        Size(map, map.Count);
        _root = map;
        foreach (DictionaryEntry entry in map)
            root[KeyOf(entry.Key)] = CopyShallow(entry.Value);
        Drain();
        return root;
    }

    private object? CopyShallow(object? value)
    {
        if (value is string or byte[] or not IEnumerable)
            return value;

        if (_owned.Contains(value))
            return value;

        if (_copies.TryGetValue(value, out var existing))
        {
            budget?.Shared = true;
            return existing;
        }

        // A trusted BCL set or lazy sequence of primitive values (such as HashSet<int> or Enumerable.Range)
        // cannot hold containers and merging never updates it, so it is kept as it is. Lists, dictionaries,
        // supported object sets, and caller-defined types (which may implement both IDictionary/ISet<object?>
        // and IEnumerable<int>, or expose a different non-generic IEnumerable view) are always copied.
        if (decoderResults && IsTrustedPrimitiveSequence(value))
        {
            // A standard one is measured when returned containers are looked through, and a lazy one where a merge
            // reads it, as it has no count before that. Remember it in _copies so meeting it again inside a
            // container that was already looked through still starts the merge limit.
            if (budget is not null && value is ICollection counted && !Decoder.IsStandardCollection(value))
                Size(value, counted.Count);

            _copies[value] = value;
            return value;
        }

        if (lazySnapshots is not null && lazySnapshots.TryGetValue(value, out var snapshot))
        {
            var snapCopy = new List<object?>(snapshot.Count);
            Utils.CopyMetadata(value, snapCopy);
            _copies[value] = snapCopy;
            _created.Add(snapCopy);
            _owned.Add(snapCopy);
            _pending.Enqueue((snapshot, snapCopy));
            return snapCopy;
        }

        object copy = value switch
        {
            IDictionary map => new Dictionary<object, object?>(map.Count),
            HashSet<object?> set when decoderResults => new HashSet<object?>(set.Comparer),
            ISet<object?> when decoderResults => new HashSet<object?>(),
            _ => new List<object?>(value is ICollection { Count: > 0 } collection ? collection.Count : 0)
        };
        Utils.CopyMetadata(value, copy);
        _copies[value] = copy;
        _created.Add(copy);
        _owned.Add(copy);
        // The copy replaces a list that combining built, which only one key holds.
        if (budget?.IsCombined(value) == true)
            budget.Combined(copy);
        _pending.Enqueue((value, copy));
        return copy;
    }

    private void Drain()
    {
        while (_pending.Count > 0)
        {
            var (source, target) = _pending.Dequeue();
            var setMembers = 0;
            // For decoder results, only a custom or lazy container is measured here, and what it holds is noted
            // down once: the standard ones are looked through with what the decoder returned.
            var ownRead = decoderResults && budget is not null && !Decoder.IsStandardCollection(source);
            var note = ownRead && !budget!.IsSized(source);
            switch (target)
            {
                case Dictionary<object, object?> targetMap when source is IDictionary map:
                    foreach (DictionaryEntry entry in map)
                    {
                        if (note)
                            budget!.Held(entry.Value);
                        targetMap[KeyOf(entry.Key)] = CopyShallow(entry.Value);
                    }

                    break;
                case HashSet<object?> targetSet when source is IEnumerable items:
                    {
                        var members = new List<object?>();
                        foreach (var item in items)
                        {
                            if (note)
                                budget!.Held(item);
                            members.Add(CopyShallow(item));
                        }

                        _setFills.Add((targetSet, members));
                        // The set itself is filled after the walk, so count its members here.
                        setMembers = members.Count;
                        break;
                    }
                case List<object?> targetList when source is IEnumerable items:
                    foreach (var item in items)
                    {
                        if (note)
                            budget!.Held(item);
                        targetList.Add(CopyShallow(item));
                    }

                    break;
            }

            // Counted from the copy, so a source that does not know its length counts too.
            if (budget is not null && (!decoderResults || ownRead))
                Size(source, setMembers + MergeBudget.SizeOf(target));
        }

        SetFiller.Fill(_setFills, _created.Contains, budget);
        // Copies from this drain are complete and hold no set a later drain fills, so later fills skip them.
        _created.Clear();
    }

    // Adds a container of the input to the size.
    private void Size(object source, long entries)
    {
        if (budget is null || ReferenceEquals(source, _root))
            return;

        if (decoderResults)
            budget.Size(source, entries);
        else
            budget.Entries += entries;
    }

    private static bool IsTrustedPrimitiveSequence(object value)
    {
        if (value is IList or IDictionary or ISet<object?> or IEnumerable<object?>)
            return false;

        if (!HoldsOnlyPrimitives(value))
            return false;

        var type = value.GetType();
        if (type.IsGenericType)
        {
            var def = type.GetGenericTypeDefinition();
            if (def == typeof(HashSet<>)
                || def == typeof(SortedSet<>)
                || def == typeof(Queue<>)
                || def == typeof(Stack<>)
                || def == typeof(LinkedList<>))
                return true;
        }

        // Standard library iterators (e.g. Enumerable.Range) delegate non-generic IEnumerable directly to IEnumerable<T>.
        return type.Assembly == typeof(Enumerable).Assembly
               || type.Assembly == typeof(HashSet<>).Assembly
               || type.Assembly == typeof(int).Assembly;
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
