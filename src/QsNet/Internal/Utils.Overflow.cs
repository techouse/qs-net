#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Runtime.CompilerServices;
using QsNet.Models;

namespace QsNet.Internal;

// S2333 sees one file at a time; Utils is split across the Utils*.cs files.
#pragma warning disable S2333
internal static partial class Utils
#pragma warning restore S2333
{
    private static readonly ConditionalWeakTable<object, OverflowState> OverflowTable = new();
    private static readonly ConditionalWeakTable<object, ConflictState> ConflictTable = new();

    // Indices generated past 2^53 - 1 by overflow or conflict appends, so later shifts still move them (D9).
    private static readonly ConditionalWeakTable<object, HashSet<long>> GeneratedTable = new();

    /// <summary>
    ///     Creates the standard exception used when list growth exceeds the configured limit.
    /// </summary>
    /// <param name="listLimit">Configured maximum list size.</param>
    /// <returns>The exception to throw.</returns>
    internal static InvalidOperationException CreateListLimitExceededException(int listLimit) =>
        new(
            $"List limit exceeded. Only {listLimit} element{(listLimit == 1 ? "" : "s")} allowed in a list."
        );

    #region overflow and conflict metadata

    /// <summary>
    ///     Indicates whether an object has been marked as a list-overflow dictionary.
    /// </summary>
    /// <param name="obj">Candidate object.</param>
    /// <returns><see langword="true" /> when overflow metadata is associated with <paramref name="obj" />.</returns>
    internal static bool IsOverflow(object? obj) => obj is not null && OverflowTable.TryGetValue(obj, out _);

    /// <summary>
    ///     Gets the tracked maximum numeric index for an overflow-marked dictionary.
    /// </summary>
    /// <param name="obj">Overflow-marked object.</param>
    /// <returns>The tracked max index, or <c>-1</c> when not tracked.</returns>
    internal static long GetOverflowMaxIndex(object obj) =>
        OverflowTable.TryGetValue(obj, out var state) ? state.MaxIndex : -1;

    /// <summary>
    ///     Marks an object as overflowed and stores its current maximum numeric index.
    /// </summary>
    /// <param name="obj">Object to mark.</param>
    /// <param name="maxIndex">Current maximum index.</param>
    /// <returns>The same object instance for fluent call sites.</returns>
    internal static object MarkOverflow(object obj, long maxIndex)
    {
        OverflowTable.GetOrCreateValue(obj).MaxIndex = maxIndex;
        return obj;
    }

    /// <summary>
    ///     Converts a positional list into an overflow-marked dictionary keyed by numeric-string indices.
    /// </summary>
    /// <param name="list">List to convert.</param>
    /// <returns>An overflow dictionary keeping every element at its index, with the last index tracked.</returns>
    internal static Dictionary<object, object?> MarkListOverflow(IList<object?> list) =>
        (Dictionary<object, object?>)MarkOverflow(ArrayToObject(list), LogicalLengthOf(list) - 1);

    /// <summary>
    ///     Resolves a dense list that was promoted to an origin-backed <see cref="SparseList" /> during the
    ///     current decode, or returns <paramref name="value" /> unchanged.
    /// </summary>
    internal static object? ResolvePromoted(
        object? value,
        Dictionary<List<object?>, SparseList>? promotedLists
    ) =>
        promotedLists is not null && value is List<object?> list && promotedLists.TryGetValue(list, out var sparse)
            ? sparse
            : value;

    private static void RecordGeneratedIndex(object obj, long index)
    {
        if (index <= MaxSafeArrayIndex)
            return;

        GeneratedTable.GetOrCreateValue(obj).Add(index);
    }

    private static bool IsGeneratedIndex(object obj, long index) =>
        GeneratedTable.TryGetValue(obj, out var generated) && generated.Contains(index);

    // An explicit key written over a generated index is no longer one, so later shifts leave it alone.
    private static void ForgetGeneratedIndex(object obj, object key)
    {
        if (key is string s && GeneratedTable.TryGetValue(obj, out var generated)
                            && TryParseDecimalIndex(s, 19, out var index))
            generated.Remove(index);
    }

    /// <summary>
    ///     Indicates whether a container was produced by a <see cref="DecodeOptions.StrictMerge" /> conflict.
    /// </summary>
    internal static bool IsConflict(object? obj) => obj is not null && ConflictTable.TryGetValue(obj, out _);

    private static long GetConflictIndex(object obj) =>
        ConflictTable.TryGetValue(obj, out var state) ? state.MaxIndex : -1;

    private static object MarkConflict(object obj, long maxIndex)
    {
        ConflictTable.GetOrCreateValue(obj).MaxIndex = maxIndex;
        return obj;
    }

    /// <summary>
    ///     Marks an overflow map that began as an object, or holds a named key: it is an object past the limit, not
    ///     a stand-in for an array, so a list merges into it key by key instead of being appended.
    /// </summary>
    private static void MarkNamedOverflow(object obj) => OverflowTable.GetOrCreateValue(obj).Named = true;

    private static bool IsNamedOverflow(object obj) => OverflowTable.TryGetValue(obj, out var state) && state.Named;

    internal static void CopyMetadata(object from, object to)
    {
        if (OverflowTable.TryGetValue(from, out var overflow))
        {
            MarkOverflow(to, overflow.MaxIndex);
            if (overflow.Named)
                MarkNamedOverflow(to);
        }

        if (ConflictTable.TryGetValue(from, out var conflict))
            MarkConflict(to, conflict.MaxIndex);

        if (GeneratedTable.TryGetValue(from, out var generated))
            GeneratedTable.GetOrCreateValue(to).UnionWith(generated);
    }

    #endregion

    #region overflow growth

    /// <summary>
    ///     Keeps an in-limit list, throws in strict mode, or converts the list to an overflow map.
    /// </summary>
    private static object EnforceListLimit(IList<object?> values, DecodeOptions options)
    {
        if (LogicalLengthOf(values) <= options.ListLimit)
            return values;

        return options.ThrowOnLimitExceeded
            ? throw CreateListLimitExceededException(options.ListLimit)
            : MarkListOverflow(values);
    }

    /// <summary>
    ///     Builds the two-element list for colliding values, applying the list limit to it.
    /// </summary>
    private static object LimitedPair(object? first, object? second, DecodeOptions options)
    {
        var pair = new List<object?>(2) { first, second };
        if (pair.Count <= options.ListLimit)
            return pair;

        if (options.ThrowOnLimitExceeded)
            throw CreateListLimitExceededException(options.ListLimit);

        return MarkListOverflow(pair);
    }

    /// <summary>
    ///     Appends a value at the next free index of an overflow map.
    /// </summary>
    private static void AppendOverflow(Dictionary<object, object?> map, object? value)
    {
        var next = NextFreeIndex(map, GetOverflowMaxIndex(map), out var key);
        map[key] = value;
        MarkOverflow(map, next);
        RecordGeneratedIndex(map, next);
    }

    /// <summary>
    ///     Puts a scalar target at index 0 of a copy of an overflow source, shifting the source's indices by one.
    /// </summary>
    /// <remarks>
    ///     Canonical indices and indices generated past <c>2^53 - 1</c> move up by one, in order and never onto
    ///     an occupied key; any other key is kept as it is.
    /// </remarks>
    private static Dictionary<object, object?> ShiftOverflow(object? target, IDictionary source)
    {
        // The target goes at 0. A source that already holds 0 is an appended list and shifts up by one; one
        // without 0 (like `a[20]` past the limit) keeps the indices it was given.
        // TryParseCanonicalIndex reads int and long keys too, so index 0 has three spellings.
        if (!source.Contains("0") && !source.Contains(0) && !source.Contains(0L))
            return PrependWithoutShift(target, source);

        var entries = new List<KeyValuePair<object, object?>>(source.Count);
        foreach (DictionaryEntry entry in source)
            entries.Add(new KeyValuePair<object, object?>(entry.Key, entry.Value));

        var shiftable = CollectShiftableIndices(source, entries, out var fixedKeys);
        var destinations = new string?[entries.Count];
        var resultMax = Increment(GetOverflowMaxIndex(source));
        var generated = new List<long>();
        var last = -1L;
        foreach (var (oldIndex, position) in shiftable)
        {
            // Move up by one, stay above the previous destination, and skip keys that are kept as they are.
            var dest = Increment(Math.Max(oldIndex, last));
            var destKey = IndexKey(dest);
            while (fixedKeys.Contains(destKey))
            {
                dest = Increment(dest);
                destKey = IndexKey(dest);
            }

            destinations[position] = destKey;
            last = dest;
            resultMax = Math.Max(resultMax, dest);
            if (dest > MaxSafeArrayIndex)
                generated.Add(dest);
        }

        var result = new Dictionary<object, object?>(entries.Count + 1) { ["0"] = target };
        for (var i = 0; i < entries.Count; i++)
            result[destinations[i] ?? entries[i].Key] = entries[i].Value;

        MarkOverflow(result, resultMax);
        foreach (var index in generated)
            RecordGeneratedIndex(result, index);

        return result;
    }

    private static Dictionary<object, object?> PrependWithoutShift(object? target, IDictionary source)
    {
        var result = new Dictionary<object, object?>(source.Count + 1) { ["0"] = target };
        foreach (DictionaryEntry entry in source)
            result[entry.Key] = entry.Value;

        MarkOverflow(result, Math.Max(0, GetOverflowMaxIndex(source)));
        if (GeneratedTable.TryGetValue(source, out var generated))
            GeneratedTable.GetOrCreateValue(result).UnionWith(generated);

        return result;
    }

    /// <summary>
    ///     Finds the entries whose keys shift (canonical indices and indices generated past <c>2^53 - 1</c>),
    ///     ordered by index and then by position, and the keys that stay as they are.
    /// </summary>
    private static List<(long OldIndex, int Position)> CollectShiftableIndices(
        IDictionary source,
        List<KeyValuePair<object, object?>> entries,
        out HashSet<object> fixedKeys
    )
    {
        var shiftable = new List<(long OldIndex, int Position)>(entries.Count);
        fixedKeys = [];
        for (var i = 0; i < entries.Count; i++)
        {
            var key = entries[i].Key;
            if (TryParseCanonicalIndex(key, out var idx)
                || key is string s && TryParseDecimalIndex(s, 19, out idx) && IsGeneratedIndex(source, idx))
                shiftable.Add((idx, i));
            else
                fixedKeys.Add(key);
        }

        // A map with mixed key types can hold both 8 and "8", so the position keeps the sort stable.
        shiftable.Sort((a, b) => a.OldIndex != b.OldIndex
            ? a.OldIndex.CompareTo(b.OldIndex)
            : a.Position.CompareTo(b.Position));
        return shiftable;
    }

    #endregion

    #region combine

    /// <summary>
    ///     Combines two objects into a list.
    /// </summary>
    /// <param name="a">The first object to combine.</param>
    /// <param name="b">The second object to combine.</param>
    /// <returns>A list containing the combined elements.</returns>
    public static List<T> Combine<T>(object? a, object? b)
    {
        var result = new List<T>();

        AddOne(a);
        AddOne(b);
        return result;

        void AddOne(object? x)
        {
            switch (x)
            {
                case IEnumerable<T> en:
                    result.AddRange(en);
                    break;

                case T item:
                    result.Add(item);
                    break;

                case null:
                    // If T is a reference type or Nullable<T>, default(T) is null.
                    // Only then can we safely include a null element.
                    if (default(T) is null)
                        result.Add(default!); // safe: T is a reference or Nullable<T> here
                    break;
            }
        }
    }

    /// <summary>
    ///     Combines two values while enforcing <see cref="DecodeOptions.ListLimit" /> semantics, like qs
    ///     <c>utils.combine</c>.
    /// </summary>
    /// <param name="a">Existing value.</param>
    /// <param name="b">Incoming value.</param>
    /// <param name="options">Decode options controlling list-limit behavior.</param>
    /// <returns>A combined list or overflow map, depending on limit and options.</returns>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when combining exceeds the configured limit and <see cref="DecodeOptions.ThrowOnLimitExceeded" />
    ///     is enabled.
    /// </exception>
    internal static object CombineWithLimit(object? a, object? b, DecodeOptions options)
    {
        // qs `[].concat(a, b)` spreads any array, so a typed list (int[], List<int>) spreads too.
        a = AsSpreadable(a);
        b = AsSpreadable(b);
        if (IsOverflow(a) && a is IDictionary overflow)
        {
            if (options.ThrowOnLimitExceeded)
                throw CreateListLimitExceededException(options.ListLimit);

            var target = AsMutableMap(overflow);
            if (IsOverflow(b) && b is IDictionary appendedOverflow)
                // An overflow map stands for a list past the limit, so its values append like a spread list.
                AppendOverflowMap(target, Increment(GetOverflowMaxIndex(target)), appendedOverflow);
            else if (b is SparseList sparseValues)
            {
                var baseOffset = Increment(GetOverflowMaxIndex(target));
                var max = GetOverflowMaxIndex(target);
                foreach (var i in sparseValues.PresentLongIndices())
                {
                    var dest = checked(baseOffset + i);
                    while (target.ContainsKey(IndexKey(dest)))
                        dest = Increment(dest);
                    target[IndexKey(dest)] = sparseValues[i];
                    RecordGeneratedIndex(target, dest);
                    if (dest > max)
                        max = dest;
                }

                if (sparseValues.LogicalLength > 0)
                    MarkOverflow(
                        target,
                        Math.Max(max, checked(baseOffset + sparseValues.LogicalLength - 1))
                    );
            }
            // Match Combine<object?>: spread one level, retaining nested list elements.
            else if (b is IEnumerable<object?> values)
                foreach (var value in values)
                    AppendOverflow(target, value);
            else
                AppendOverflow(target, b);

            return target;
        }

        if (IsOverflow(b) && b is IDictionary overflowTail)
        {
            IList<object?> head = a is SparseList sp ? sp : Combine<object?>(a, new List<object?>());
            var map = ArrayToObject(head);
            var headLength = LogicalLengthOf(head);
            MarkOverflow(map, headLength - 1);
            AppendOverflowMap(map, headLength, overflowTail);
            return map;
        }

        // Like qs `[].concat(a, b)`, concatenating a sparse list keeps its holes without paying for them.
        if (a is SparseList || b is SparseList)
        {
            var joined = new SparseList();
            AppendSpread(joined, a);
            AppendSpread(joined, b);
            return EnforceListLimit(joined, options);
        }

        return EnforceListLimit(Combine<object?>(a, b), options);
    }

    /// <summary>
    ///     Appends the values of an overflow map to <paramref name="target" />, moving each index up by
    ///     <paramref name="offset" />, like qs <c>appendOverflow</c>.
    /// </summary>
    /// <remarks>
    ///     An explicit key of <paramref name="source" /> keeps its spelling. Past <c>2^53 - 1</c> it can be the key
    ///     of a generated index of <paramref name="target" />, whose value then moves to the next free index from
    ///     <paramref name="offset" />. Appended indices skip the keys that are taken. Every destination is planned
    ///     before <paramref name="target" /> changes, so an index that cannot grow leaves it as it was.
    /// </remarks>
    private static void AppendOverflowMap(Dictionary<object, object?> target, long offset, IDictionary source)
    {
        var entries = new List<KeyValuePair<object, object?>>(source.Count);
        foreach (var key in InJavaScriptKeyOrder(source.Keys))
            entries.Add(new KeyValuePair<object, object?>(key, source[key]));

        var shiftable = CollectShiftableIndices(source, entries, out var explicitKeys);

        List<(long Index, string Key)>? displaced = null;
        foreach (var key in explicitKeys)
            if (key is string s && TryParseDecimalIndex(s, 19, out var index)
                                && IsGeneratedIndex(target, index) && target.ContainsKey(s))
                (displaced ??= []).Add((index, s));
        displaced?.Sort((a, b) => a.Index.CompareTo(b.Index));

        var last = offset - 1;
        List<(string From, long To)>? moves = null;
        if (displaced is not null)
            foreach (var (_, key) in displaced)
            {
                last = NextAppendIndex(target, explicitKeys, Increment(last));
                (moves ??= []).Add((key, last));
            }

        var destinations = new long?[entries.Count];
        foreach (var (index, position) in shiftable)
        {
            last = NextAppendIndex(target, explicitKeys, Math.Max(checked(offset + index), Increment(last)));
            destinations[position] = last;
        }

        var max = Math.Max(Math.Max(GetOverflowMaxIndex(target), last), checked(offset + GetOverflowMaxIndex(source)));

        if (moves is not null)
            foreach (var (from, to) in moves)
            {
                var value = target[from];
                target.Remove(from);
                target[IndexKey(to)] = value;
                RecordGeneratedIndex(target, to);
            }

        for (var i = 0; i < entries.Count; i++)
            if (destinations[i] is { } destination)
            {
                target[IndexKey(destination)] = entries[i].Value;
                RecordGeneratedIndex(target, destination);
            }
            else
            {
                target[entries[i].Key] = entries[i].Value;
                ForgetGeneratedIndex(target, entries[i].Key);
            }

        MarkOverflow(target, max);
    }

    /// <summary>
    ///     The first index from <paramref name="start" /> whose key is neither in <paramref name="target" /> nor
    ///     about to be written as an explicit key.
    /// </summary>
    private static long NextAppendIndex(
        Dictionary<object, object?> target,
        HashSet<object> explicitKeys,
        long start
    )
    {
        var next = start;
        var key = IndexKey(next);
        while (target.ContainsKey(key) || explicitKeys.Contains(key))
        {
            next = Increment(next);
            key = IndexKey(next);
        }

        return next;
    }

    // One operand of `Combine<object?>`, appended to a sparse result.
    private static void AppendSpread(SparseList target, object? value)
    {
        switch (value)
        {
            case SparseList sparse:
                sparse.AppendTo(target);
                break;
            case IEnumerable<object?> items:
                foreach (var item in items)
                    target.Add(item);
                break;
            default:
                target.Add(value);
                break;
        }
    }

    private static object? AsSpreadable(object? value) =>
        value is IList list and not (byte[] or IEnumerable<object?>) ? MaterializeList(list) : value;

    #endregion

    private sealed class OverflowState
    {
        public long MaxIndex;
        public bool Named;
    }

    private sealed class ConflictState
    {
        public long MaxIndex;
    }
}
