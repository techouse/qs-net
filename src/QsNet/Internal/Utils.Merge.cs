#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using QsNet.Models;

namespace QsNet.Internal;

/// <summary>
///     The merge, combine, overflow, and conflict helpers used while decoding. They follow qs 6.17.1
///     <c>utils.merge</c> and <c>utils.combine</c>: containers produced by the decoder are updated in place,
///     <see cref="Undefined" /> entries stand for the holes of a sparse JavaScript array, and every limit check
///     counts elements, not holes.
/// </summary>
/// <remarks>
///     <para>
///         Canonical numeric indices (Decision D9) are ASCII decimal strings without leading zeros in
///         <c>0..2^53-1</c>. Larger numeric-looking keys stay ordinary map keys instead of reproducing the
///         precision loss JavaScript numbers suffer at <c>2^53</c>. Overflow appends and scalar-first shifts use
///         checked 64-bit arithmetic, skip keys that are already occupied, and remember the indices above
///         <c>2^53-1</c> they generate so later shifts still move them.
///     </para>
///     <para>
///         For structured input, merges skip a (target, source) pair that is already being merged, so cyclic
///         values that meet terminate (Decision D6, derived from upstream commit <c>6b64e77</c>).
///     </para>
/// </remarks>
// S2333 sees one file at a time; Utils is split across Utils.cs, Utils.Merge.cs and Utils.MergeRun.cs.
#pragma warning disable S2333
internal static partial class Utils
#pragma warning restore S2333
{
    /// <summary>
    ///     The largest canonical array, overflow, or conflict index: <c>2^53 - 1</c>, the largest integer a
    ///     JavaScript number holds exactly.
    /// </summary>
    internal const long MaxSafeArrayIndex = 9_007_199_254_740_991L;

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

    #region index helpers

    /// <summary>
    ///     Parses a canonical array index: <c>"0"</c> or an ASCII decimal without leading zeros, at most
    ///     <see cref="MaxSafeArrayIndex" />.
    /// </summary>
    /// <param name="key">Candidate key.</param>
    /// <param name="index">The parsed index when the method returns <see langword="true" />.</param>
    /// <returns><see langword="true" /> when <paramref name="key" /> is a canonical index.</returns>
    internal static bool TryParseCanonicalIndex(object? key, out long index)
    {
        switch (key)
        {
            case string s:
                return TryParseCanonicalIndex(s, out index);
            case int i and >= 0:
                index = i;
                return true;
            case long l and >= 0 and <= MaxSafeArrayIndex:
                index = l;
                return true;
            default:
                index = -1;
                return false;
        }
    }

    /// <inheritdoc cref="TryParseCanonicalIndex(object?, out long)" />
    internal static bool TryParseCanonicalIndex(string s, out long index) =>
        TryParseDecimalIndex(s, 16, out index) && index <= MaxSafeArrayIndex
            || Fail(out index);

    /// <summary>
    ///     Parses a JavaScript array-index key (a canonical integer up to <c>2^32 - 2</c>). Object.keys lists
    ///     these keys first, in ascending order, before the other keys in insertion order.
    /// </summary>
    internal static bool TryParseArrayIndex(string key, out uint index)
    {
        index = 0;
        if (!TryParseDecimalIndex(key, 10, out var value) || value > 4_294_967_294L)
            return false;

        index = (uint)value;
        return true;
    }

    /// <summary>
    ///     Orders map keys like JavaScript <c>Object.keys</c>: array-index keys ascending, then the other keys in
    ///     insertion order.
    /// </summary>
    internal static List<object> InJavaScriptKeyOrder(ICollection keys)
    {
        var others = new List<object>(keys.Count);
        List<(uint Index, int Position, object Key)>? indexed = null;
        foreach (var key in keys)
            if (TryParseArrayIndex(ToKeyString(key), out var index))
            {
                indexed ??= [];
                indexed.Add((index, indexed.Count, key));
            }
            else
                others.Add(key);

        if (indexed is null)
            return others;

        // Keys such as 1 and "1" share an index, so the position keeps the sort stable.
        indexed.Sort((a, b) => a.Index != b.Index ? a.Index.CompareTo(b.Index) : a.Position.CompareTo(b.Position));
        var ordered = new List<object>(keys.Count);
        foreach (var (_, _, key) in indexed)
            ordered.Add(key);
        ordered.AddRange(others);
        return ordered;
    }

    private static bool TryParseDecimalIndex(string s, int maxDigits, out long index)
    {
        index = -1;
        if (s.Length == 0 || s.Length > maxDigits)
            return false;
        if (s is "0")
        {
            index = 0;
            return true;
        }

        if (s[0] is < '1' or > '9')
            return false;

        long value = 0;
        foreach (var ch in s)
        {
            if (ch is < '0' or > '9')
                return false;
            value = value * 10 + (ch - '0');
        }

        index = value;
        return true;
    }

    private static bool Fail(out long index)
    {
        index = -1;
        return false;
    }

    private static string IndexKey(long index) => index.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    ///     Returns the largest canonical index among the keys of <paramref name="map" />, or <paramref name="min" />.
    /// </summary>
    private static long MaxNumericIndex(IDictionary map, long min)
    {
        var max = min;
        foreach (DictionaryEntry entry in map)
            if (TryParseCanonicalIndex(entry.Key, out var idx) && idx > max)
                max = idx;
        return max;
    }

    /// <summary>
    ///     Finds the first index after <paramref name="maxIndex" /> whose key is not already present.
    /// </summary>
    private static long NextFreeIndex(IDictionary map, long maxIndex, out string key)
    {
        var next = Increment(maxIndex);
        key = IndexKey(next);
        while (map.Contains(key))
        {
            next = Increment(next);
            key = IndexKey(next);
        }

        return next;
    }

    /// <summary>
    ///     Adds one to an index, failing instead of wrapping around past <see cref="long.MaxValue" /> (D9).
    /// </summary>
    private static long Increment(long index) =>
        index < long.MaxValue
            ? index + 1
            : throw new OverflowException("The list index cannot grow past Int64.MaxValue.");

    #endregion

    #region value classification

    /// <summary>
    ///     Mirrors JavaScript falsiness for the values a decoder can produce, so merging one keeps the target.
    /// </summary>
    internal static bool IsFalsy(object? value) =>
        value switch
        {
            null or Undefined => true,
            string s => s.Length == 0,
            bool b => !b,
            int i => i == 0,
            long l => l == 0,
            short s => s == 0,
            sbyte sb => sb == 0,
            byte b => b == 0,
            uint ui => ui == 0,
            ulong ul => ul == 0,
            ushort us => us == 0,
            double d => double.IsNaN(d) || Math.Abs(d) < double.Epsilon,
            float f => float.IsNaN(f) || Math.Abs(f) < float.Epsilon,
            decimal m => m == 0,
            _ => false
        };

    /// <summary>
    ///     Whether a value is list-like for merging: any non-string, non-map, non-byte-array sequence.
    /// </summary>
    internal static bool IsListLike(object? value) =>
        value is IEnumerable and not string and not IDictionary and not byte[];

    private static bool IsContainer(object? value) => value is IDictionary || IsListLike(value);

    /// <summary>
    ///     Whether a value is a JavaScript object for merging: a container, or an opaque value such as a date.
    ///     Strings, booleans, numbers, enums and holes are primitives.
    /// </summary>
    private static bool IsJsObject(object? value) =>
        value switch
        {
            null or Undefined or string or bool or char or Enum => false,
            DateTime => true,
            IConvertible => false, // the numeric types
            _ => true
        };

    /// <summary>
    ///     A date, a byte array, or another built-in object: a value like a primitive, which merge neither merges
    ///     into nor reads the keys of (qs <c>isOpaqueObject</c>).
    /// </summary>
    private static bool IsOpaqueObject(object? value) => IsJsObject(value) && !IsContainer(value);

    /// <summary>
    ///     Stringifies a scalar the way a JavaScript property key would read it.
    /// </summary>
    internal static string ToKeyString(object value) =>
        value switch
        {
            string s => s,
            bool b => b ? "true" : "false",
            double d => JsNumber.Format(d),
            float f => JsNumber.Format(f),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };

    /// <summary>
    ///     Converts a value to a string the way JavaScript <c>String()</c> and <c>Array.prototype.join</c> would
    ///     for the values a decoder or encoder sees: <see langword="null" /> and <see cref="Undefined" /> become an
    ///     empty string (as join elements), booleans are lower-case, maps become <c>[object Object]</c>, and
    ///     sequences are joined with commas (a sequence that contains itself contributes an empty string).
    /// </summary>
    /// <remarks>
    ///     The encoder passes its charset: a byte array then reads as text in it, and a dictionary with only generic
    ///     interfaces as a map. Decoding passes none.
    /// </remarks>
    internal static string ToJsString(object? value, Encoding? charset = null)
    {
        if (!TryGetJoinable(ref value, charset, out var root))
            return ScalarToJsString(value, charset);

        // Join nested sequences with an explicit stack, so deep nesting cannot overflow the call stack. The
        // sequences being joined form the active path: a back-edge to one of them contributes an empty string,
        // while a sequence shared by siblings is joined in full each time.
        var sb = new StringBuilder();
        var active = new HashSet<object>(ReferenceEqualityComparer.Instance) { root };
        var stack = new Stack<JoinFrame>();
        stack.Push(new JoinFrame(root));
        try
        {
            while (stack.Count > 0)
            {
                var frame = stack.Peek();
                if (!frame.Items.MoveNext())
                {
                    stack.Pop();
                    active.Remove(frame.Sequence);
                    (frame.Items as IDisposable)?.Dispose();
                    continue;
                }

                if (frame.Started)
                    sb.Append(',');
                frame.Started = true;

                var item = frame.Items.Current;
                if (!TryGetJoinable(ref item, charset, out var nested))
                    sb.Append(ScalarToJsString(item, charset));
                else if (active.Add(nested))
                    stack.Push(new JoinFrame(nested));
            }
        }
        finally
        {
            // An exception leaves frames on the stack; their enumerators may own resources.
            while (stack.Count > 0)
                (stack.Pop().Items as IDisposable)?.Dispose();
        }

        return sb.ToString();
    }

    // Whether a value joins its items. A dictionary with only generic interfaces, which the encoder reads as a map,
    // is replaced by the text of one.
    private static bool TryGetJoinable(ref object? value, Encoding? charset, out IEnumerable sequence)
    {
        if (value is IEnumerable enumerable and not (string or IDictionary or byte[]))
        {
            if (charset is null || GenericDictionary.Of(value) is null)
            {
                sequence = enumerable;
                return true;
            }

            value = "[object Object]";
        }

        sequence = Array.Empty<object>();
        return false;
    }

    private static string ScalarToJsString(object? value, Encoding? charset) =>
        value switch
        {
            null or Undefined => string.Empty,
            string s => s,
            bool b => b ? "true" : "false",
            double d => JsNumber.Format(d),
            float f => JsNumber.Format(f),
            IDictionary => "[object Object]",
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            byte[] bytes when charset is not null => Encoder.BytesToString(bytes, charset),
            _ => value.ToString() ?? string.Empty
        };

    private sealed class JoinFrame(IEnumerable sequence)
    {
        public IEnumerable Sequence { get; } = sequence;
        public IEnumerator Items { get; } = sequence.GetEnumerator();
        public bool Started { get; set; }
    }

    /// <summary>
    ///     Sorts keys stably, like JavaScript <c>Array.prototype.sort</c>: keys the comparison treats as equal keep
    ///     their order. <see cref="List{T}.Sort(Comparison{T})" /> is not stable.
    /// </summary>
    internal static void StableSort(List<object?> keys, Comparison<object?> comparison)
    {
        if (keys.Count < 2)
            return;

        var decorated = new List<(object? Key, int Position)>(keys.Count);
        for (var i = 0; i < keys.Count; i++)
            decorated.Add((keys[i], i));

        decorated.Sort((a, b) =>
        {
            var order = comparison(a.Key, b.Key);
            return order != 0 ? order : a.Position.CompareTo(b.Position);
        });

        for (var i = 0; i < keys.Count; i++)
            keys[i] = decorated[i].Key;
    }

    #endregion

    #region container helpers

    /// <summary>
    ///     Counts the elements of a list, skipping the <see cref="Undefined" /> holes of a sparse list.
    /// </summary>
    internal static int CountElements(IList<object?> list)
    {
        if (list is SparseList sparse)
            return sparse.ElementCount;

        var count = 0;
        for (var i = 0; i < list.Count; i++)
            if (list[i] is not Undefined)
                count++;
        return count;
    }

    /// <summary>The exact 64-bit logical length of a dense or sparse list.</summary>
    internal static long LogicalLengthOf(IList<object?> list) =>
        list is SparseList sparse ? sparse.LogicalLength : list.Count;

    /// <summary>Reads an element at a 64-bit index from a dense or sparse list.</summary>
    internal static object? GetListItem(IList<object?> list, long index) =>
        list is SparseList sparse ? sparse[index] : list[(int)index];

    /// <summary>
    ///     The positions of a list that hold an element, ascending, like qs <c>arrayIndices</c>.
    /// </summary>
    private static IEnumerable<long> PresentIndices(IList<object?> list) =>
        list is SparseList sparse ? sparse.PresentLongIndices() : DensePresentIndices(list);

    private static IEnumerable<long> DensePresentIndices(IList<object?> list)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] is not Undefined)
                yield return i;
    }

    /// <summary>
    ///     Converts a list into a map keyed by index strings, skipping holes.
    /// </summary>
    private static Dictionary<object, object?> ArrayToObject(IList<object?> list)
    {
        var map = new Dictionary<object, object?>(CountElements(list));
        foreach (var i in PresentIndices(list))
            map[IndexKey(i)] = GetListItem(list, i);
        return map;
    }

    private static IList<object?> AsReadOnlyList(object value) =>
        value as IList<object?> ?? MaterializeList((IEnumerable)value);

    private static IList<object?> AsMutableList(object value)
    {
        if (value is List<object?> or SparseList)
            return (IList<object?>)value;

        var copy = MaterializeList((IEnumerable)value);
        CopyMetadata(value, copy);
        return copy;
    }

    private static List<object?> MaterializeList(IEnumerable source)
    {
        var list = source is ICollection collection ? new List<object?>(collection.Count) : [];
        foreach (var item in source)
            list.Add(item);
        return list;
    }

    private static Dictionary<object, object?> AsMutableMap(IDictionary value)
    {
        if (value is Dictionary<object, object?> map)
            return map;

        var copy = ToObjectKeyedDictionary(value);
        CopyMetadata(value, copy);
        return copy;
    }

    private static void SetAt(IList<object?> list, long index, object? value)
    {
        if (list is SparseList sparse)
        {
            sparse[index] = value;
            return;
        }

        var denseIndex = checked((int)index);
        while (list.Count < denseIndex)
            list.Add(Undefined.Instance);

        if (denseIndex == list.Count)
            list.Add(value);
        else
            list[denseIndex] = value;
    }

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

    #region scalar merges

    private static HashSet<object?> ToSet(
        IList<object?> list,
        ref Dictionary<List<object?>, SparseList>? promotedLists,
        bool trackPromotions
    )
    {
        var set = new HashSet<object?>();
        foreach (var i in PresentIndices(list))
            set.Add(AsSetMember(GetListItem(list, i), ref promotedLists, trackPromotions));
        return set;
    }

    // Compact cannot replace a member inside a HashSet, so a SparseList enters as its origin List<object?>
    // (materialized in place during Compact), keeping alias identity intact across later writes.
    private static object? AsSetMember(
        object? value,
        ref Dictionary<List<object?>, SparseList>? promotedLists,
        bool trackPromotions
    )
    {
        if (value is not SparseList sparse)
            return value;

        if (!trackPromotions)
            return sparse.ToDenseList();

        var origin = sparse.EnsureOrigin();
        (promotedLists ??= new Dictionary<List<object?>, SparseList>(ReferenceEqualityComparer.Instance))[origin] =
            sparse;
        return origin;
    }

    /// <summary>
    ///     Merges a scalar source into any target. A falsy value (<see langword="null" />, <c>""</c>, <c>0</c>,
    ///     <c>false</c>) is a value like any other; only <see cref="Undefined" /> is the absence of one.
    /// </summary>
    private static object? MergeScalar(object? target, object? source, DecodeOptions options)
    {
        switch (target)
        {
            case ISet<object?> set:
                return new HashSet<object?>(set) { source };

            case IDictionary map:
                {
                    var targetMap = AsMutableMap(map);
                    if (IsOverflow(targetMap))
                    {
                        AppendOverflow(targetMap, source);
                        return targetMap;
                    }

                    if (options.StrictMerge && IsConflict(targetMap))
                    {
                        var next = NextFreeIndex(targetMap, GetConflictIndex(targetMap), out var key);
                        if (options.ThrowOnLimitExceeded && next >= options.ListLimit)
                            throw CreateListLimitExceededException(options.ListLimit);

                        targetMap[key] = source;
                        MarkConflict(targetMap, next);
                        RecordGeneratedIndex(targetMap, next);
                        return targetMap;
                    }

                    if (options.StrictMerge)
                    {
                        var conflict = LimitedPair(targetMap, source, options);
                        return conflict is List<object?> ? MarkConflict(conflict, 1) : conflict;
                    }

                    if (IsOpaqueObject(source))
                        return LimitedPair(targetMap, source, options);

                    // A null or empty value names no key.
                    if (source is not (null or ""))
                        targetMap[ToKeyString(source)] = true;
                    return targetMap;
                }

            case not null when IsListLike(target):
                {
                    var targetList = AsMutableList(target);
                    var targetLength = LogicalLengthOf(targetList);
                    if (targetLength >= options.ListLimit && CountElements(targetList) >= options.ListLimit)
                    {
                        if (options.ThrowOnLimitExceeded)
                            throw CreateListLimitExceededException(options.ListLimit);

                        var appended = ArrayToObject(targetList);
                        if (source is not Undefined)
                            appended[IndexKey(targetLength)] = source;
                        return MarkOverflow(appended, targetLength);
                    }

                    targetList.Add(source);
                    return targetList;
                }

            case Undefined:
                return source;

            default:
                return LimitedPair(target, source, options);
        }
    }

    /// <summary>
    ///     Merges a container source into a scalar, <see langword="null" />, or <see cref="Undefined" /> target.
    /// </summary>
    private static object MergeIntoScalar(object? target, object source, DecodeOptions options)
    {
        // An Undefined target is a neutral slot, not a value to keep.
        if (target is Undefined)
            return source;

        if (source is IDictionary sourceMap && IsOverflow(sourceMap))
            return ShiftOverflow(target, sourceMap);

        IList<object?> combined;
        if (source is SparseList sparseSource)
        {
            var sparse = new SparseList { target };
            sparseSource.AppendTo(sparse);
            combined = sparse;
        }
        else
        {
            combined = new List<object?> { target };
            if (IsListLike(source))
                foreach (var item in (IEnumerable)source)
                    combined.Add(item);
            else
                combined.Add(source);
        }

        // Holes in a sparse list do not count towards the limit.
        var combinedLength = LogicalLengthOf(combined);
        if (combinedLength > options.ListLimit && CountElements(combined) > options.ListLimit)
        {
            if (options.ThrowOnLimitExceeded)
                throw CreateListLimitExceededException(options.ListLimit);

            return MarkListOverflow(combined);
        }

        // A map joining the scalar is a conflict, so a later conflict on this path appends to the list.
        if (options.StrictMerge && !IsListLike(source))
            MarkConflict(combined, combinedLength - 1);

        return combined;
    }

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
