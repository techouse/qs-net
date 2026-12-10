#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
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
internal static partial class Utils
{
    /// <summary>
    ///     The largest canonical array, overflow, or conflict index: <c>2^53 - 1</c>, the largest integer a
    ///     JavaScript number holds exactly.
    /// </summary>
    internal const long MaxSafeArrayIndex = 9_007_199_254_740_991L;

    private static readonly ConditionalWeakTable<object, OverflowState> OverflowTable = new();
    private static readonly ConditionalWeakTable<object, ConflictState> ConflictTable = new();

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
    internal static Dictionary<object, object?> MarkListOverflow(List<object?> list) =>
        (Dictionary<object, object?>)MarkOverflow(ArrayToObject(list), list.Count - 1);

    private static void RecordGeneratedIndex(object obj, long index)
    {
        if (index <= MaxSafeArrayIndex)
            return;

        var state = OverflowTable.GetOrCreateValue(obj);
        (state.Generated ??= []).Add(index);
    }

    private static bool IsGeneratedIndex(object obj, long index) =>
        OverflowTable.TryGetValue(obj, out var state) && state.Generated?.Contains(index) == true;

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

    private static void CopyMetadata(object from, object to)
    {
        if (OverflowTable.TryGetValue(from, out var overflow))
        {
            var state = OverflowTable.GetOrCreateValue(to);
            state.MaxIndex = overflow.MaxIndex;
            state.Generated = overflow.Generated is null ? null : [.. overflow.Generated];
        }

        if (ConflictTable.TryGetValue(from, out var conflict))
            MarkConflict(to, conflict.MaxIndex);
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

    private static bool TryParseDecimalIndex(string s, int maxDigits, out long index)
    {
        index = -1;
        if (s.Length == 0 || s.Length > maxDigits)
            return false;
        if (s.Length == 1 && s[0] == '0')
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
        var next = checked(maxIndex + 1);
        key = IndexKey(next);
        while (map.Contains(key))
        {
            next = checked(next + 1);
            key = IndexKey(next);
        }

        return next;
    }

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
            double d => d == 0 || double.IsNaN(d),
            float f => f == 0 || float.IsNaN(f),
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
    ///     Stringifies a scalar the way a JavaScript property key would read it.
    /// </summary>
    internal static string ToKeyString(object value) =>
        value switch
        {
            string s => s,
            bool b => b ? "true" : "false",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };

    /// <summary>
    ///     Converts a value to a string the way JavaScript <c>String()</c> and <c>Array.prototype.join</c> would
    ///     for the values a decoder or encoder sees: <see langword="null" /> and <see cref="Undefined" /> become an
    ///     empty string (as join elements), booleans are lower-case, maps become <c>[object Object]</c>, and
    ///     sequences are joined with commas (a sequence that contains itself contributes an empty string).
    /// </summary>
    internal static string ToJsString(object? value) => ToJsString(value, null);

    private static string ToJsString(object? value, HashSet<object>? joining)
    {
        switch (value)
        {
            case null or Undefined:
                return string.Empty;
            case string s:
                return s;
            case bool b:
                return b ? "true" : "false";
            case IDictionary:
                return "[object Object]";
            case IEnumerable sequence and not byte[]:
                {
                    joining ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
                    if (!joining.Add(sequence))
                        return string.Empty;

                    var sb = new System.Text.StringBuilder();
                    var first = true;
                    foreach (var item in sequence)
                    {
                        if (!first)
                            sb.Append(',');
                        first = false;
                        sb.Append(ToJsString(item, joining));
                    }

                    joining.Remove(sequence);
                    return sb.ToString();
                }
            case IFormattable formattable:
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            default:
                return value.ToString() ?? string.Empty;
        }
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
        var count = 0;
        for (var i = 0; i < list.Count; i++)
            if (list[i] is not Undefined)
                count++;
        return count;
    }

    /// <summary>
    ///     Converts a list into a map keyed by index strings, skipping holes.
    /// </summary>
    private static Dictionary<object, object?> ArrayToObject(List<object?> list)
    {
        var map = new Dictionary<object, object?>(list.Count);
        for (var i = 0; i < list.Count; i++)
            if (list[i] is not Undefined)
                map[IndexKey(i)] = list[i];
        return map;
    }

    private static IList<object?> AsReadOnlyList(object value) =>
        value as IList<object?> ?? MaterializeList((IEnumerable)value);

    private static List<object?> AsMutableList(object value)
    {
        if (value is List<object?> list)
            return list;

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

    private static void SetAt(List<object?> list, int index, object? value)
    {
        while (list.Count < index)
            list.Add(Undefined.Instance);

        if (index == list.Count)
            list.Add(value);
        else
            list[index] = value;
    }

    /// <summary>
    ///     Keeps an in-limit list, throws in strict mode, or converts the list to an overflow map.
    /// </summary>
    private static object EnforceListLimit(List<object?> values, DecodeOptions options)
    {
        if (values.Count <= options.ListLimit)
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
        var entries = new List<KeyValuePair<object, object?>>(source.Count);
        foreach (DictionaryEntry entry in source)
            entries.Add(new KeyValuePair<object, object?>(entry.Key, entry.Value));

        var shiftable = new List<(long OldIndex, int Position)>(entries.Count);
        var fixedKeys = new HashSet<object>();
        for (var i = 0; i < entries.Count; i++)
        {
            var key = entries[i].Key;
            if (TryParseCanonicalIndex(key, out var idx)
                || key is string s && TryParseDecimalIndex(s, 19, out idx) && IsGeneratedIndex(source, idx))
                shiftable.Add((idx, i));
            else
                fixedKeys.Add(key);
        }

        shiftable.Sort((a, b) => a.OldIndex != b.OldIndex
            ? a.OldIndex.CompareTo(b.OldIndex)
            : a.Position.CompareTo(b.Position));

        var destinations = new string?[entries.Count];
        var resultMax = checked(GetOverflowMaxIndex(source) + 1);
        List<long>? generated = null;
        long? last = null;
        foreach (var (oldIndex, position) in shiftable)
        {
            var dest = checked(oldIndex + 1);
            if (last is { } previous && dest <= previous)
                dest = checked(previous + 1);

            var destKey = IndexKey(dest);
            while (fixedKeys.Contains(destKey))
            {
                dest = checked(dest + 1);
                destKey = IndexKey(dest);
            }

            destinations[position] = destKey;
            last = dest;
            if (dest > resultMax)
                resultMax = dest;
            if (dest > MaxSafeArrayIndex)
                (generated ??= []).Add(dest);
        }

        var result = new Dictionary<object, object?>(entries.Count + 1) { ["0"] = target };
        for (var i = 0; i < entries.Count; i++)
            result[destinations[i] ?? entries[i].Key] = entries[i].Value;

        MarkOverflow(result, resultMax);
        if (generated is not null)
            foreach (var index in generated)
                RecordGeneratedIndex(result, index);

        return result;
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
        if (!IsOverflow(a) || a is not IDictionary overflow)
            return EnforceListLimit(Combine<object?>(a, b), options);

        if (options.ThrowOnLimitExceeded)
            throw CreateListLimitExceededException(options.ListLimit);

        var target = AsMutableMap(overflow);
        // Match Combine<object?>: spread one level, retaining nested list elements.
        if (b is IEnumerable<object?> values)
            foreach (var value in values)
                AppendOverflow(target, value);
        else
            AppendOverflow(target, b);

        return target;
    }

    #endregion

    #region merge

    /// <summary>
    ///     Merges <paramref name="source" /> into <paramref name="target" /> like qs <c>utils.merge</c>,
    ///     updating containers in place. Implemented iteratively to avoid stack overflows on deep structures.
    /// </summary>
    /// <param name="target">The target object to merge into.</param>
    /// <param name="source">The source object to merge from.</param>
    /// <param name="options">Optional decode options for merging behavior.</param>
    /// <returns>The merged object.</returns>
    internal static object? Merge(object? target, object? source, DecodeOptions? options = null) =>
        Merge(target, source, options ?? new DecodeOptions(), null);

    /// <summary>
    ///     Merges <paramref name="source" /> into <paramref name="target" />, skipping container pairs that are
    ///     already in <paramref name="activePairs" /> (Decision D6) when it is provided.
    /// </summary>
    internal static object? Merge(
        object? target,
        object? source,
        DecodeOptions options,
        HashSet<ContainerPair>? activePairs
    )
    {
        var stack = new Stack<MergeFrame>();
        object? result = null;

        if (!Step(target, source, null, null, out var immediate))
            return immediate;

        while (stack.Count > 0)
        {
            var frame = stack.Peek();
            var pushed = false;

            if (frame.TargetList is { } targetList)
            {
                var sourceList = frame.SourceList!;
                while (frame.Index < frame.SourceCount)
                {
                    var i = frame.Index++;
                    var item = sourceList[i];
                    if (item is Undefined)
                        continue;

                    if (i < targetList.Count && targetList[i] is not Undefined)
                    {
                        var targetItem = targetList[i];
                        if (IsContainer(targetItem) && IsContainer(item))
                        {
                            if (Step(targetItem, item, frame, i, out var merged))
                            {
                                pushed = true;
                                break;
                            }

                            targetList[i] = merged;
                        }
                        else
                            targetList.Add(item);
                    }
                    else
                        SetAt(targetList, i, item);
                }

                if (pushed)
                    continue;

                Finish(frame);
                object listResult = targetList;
                if (frame.ResultIsSet)
                    listResult = ToSet(targetList);
                else if (CountElements(targetList) > options.ListLimit)
                {
                    if (options.ThrowOnLimitExceeded)
                        throw CreateListLimitExceededException(options.ListLimit);

                    listResult = MarkOverflow(ArrayToObject(targetList), targetList.Count - 1);
                }

                Deliver(frame.Parent, frame.Slot, listResult);
                continue;
            }

            var accumulator = frame.Accumulator!;
            var keys = frame.SourceKeys!;
            while (frame.Index < keys.Count)
            {
                var position = frame.Index++;
                var key = keys[position];
                // Read the value now, not when the walk started: an earlier nested merge may have updated it
                // when the source is aliased elsewhere in the tree (qs reads source[key] in its reduce).
                var sourceValue = frame.SourceValueAt(position);
                if (accumulator.TryGetValue(key, out var existing))
                {
                    if (Step(existing, sourceValue, frame, key, out var merged))
                    {
                        pushed = true;
                        break;
                    }

                    accumulator[key] = merged;
                }
                else
                    accumulator[key] = sourceValue;

                TrackKey(frame, key);
            }

            if (pushed)
                continue;

            Finish(frame);
            Deliver(frame.Parent, frame.Slot, accumulator);
        }

        return result;

        void Finish(MergeFrame frame)
        {
            stack.Pop();
            if (frame.Tracked)
                activePairs!.Remove(new ContainerPair(frame.OriginalTarget, frame.OriginalSource));
        }

        void Deliver(MergeFrame? parent, object? slot, object? value)
        {
            if (parent is null)
            {
                result = value;
                return;
            }

            if (parent.TargetList is { } list)
            {
                list[(int)slot!] = value;
                return;
            }

            parent.Accumulator![slot!] = value;
            TrackKey(parent, slot!);
        }

        // Runs after a key of the source has been written into the accumulator.
        void TrackKey(MergeFrame frame, object key)
        {
            var acc = frame.Accumulator!;
            if (frame.SourceIsOverflow && !IsOverflow(acc))
                MarkOverflow(acc, MaxNumericIndex(acc, frame.SourceMaxIndex));

            if (IsOverflow(acc))
            {
                if (TryParseCanonicalIndex(key, out var overflowIndex))
                {
                    if (overflowIndex > GetOverflowMaxIndex(acc))
                        MarkOverflow(acc, overflowIndex);
                }
                else if (frame.SourceIsOverflow && key is string generatedKey &&
                         TryParseDecimalIndex(generatedKey, 19, out var generatedIndex) &&
                         IsGeneratedIndex(frame.OriginalSource, generatedIndex))
                {
                    // An index generated past 2^53 - 1 keeps its provenance in the target, so later shifts move it.
                    RecordGeneratedIndex(acc, generatedIndex);
                    if (generatedIndex > GetOverflowMaxIndex(acc))
                        MarkOverflow(acc, generatedIndex);
                }
            }

            if (IsConflict(acc) && TryParseCanonicalIndex(key, out var conflictIndex) &&
                conflictIndex > GetConflictIndex(acc))
                MarkConflict(acc, conflictIndex);
        }

        // Merges what needs no walk and returns false with the result, or pushes a frame and returns true.
        bool Step(object? currentTarget, object? currentSource, MergeFrame? parent, object? slot, out object? value)
        {
            if (IsFalsy(currentSource))
            {
                value = currentTarget;
                return false;
            }

            if (!IsContainer(currentSource))
            {
                value = MergeScalar(currentTarget, currentSource!, options);
                return false;
            }

            if (!IsContainer(currentTarget))
            {
                value = MergeIntoScalar(currentTarget, currentSource!, options);
                return false;
            }

            var tracked = false;
            if (activePairs is not null)
            {
                if (!activePairs.Add(new ContainerPair(currentTarget!, currentSource!)))
                {
                    // This pair is already being merged further up: a cycle brought it back.
                    value = currentTarget;
                    return false;
                }

                tracked = true;
            }

            MergeFrame frame;
            var resultIsSet = false;
            if (currentTarget is ISet<object?> targetSet && IsListLike(currentSource))
            {
                // Legacy QsNet set semantics: sets of maps merge position by position, anything else is a union.
                var sourceItems = AsReadOnlyList(currentSource!);
                if (!AllMapsOrUndefined(targetSet) || !AllMapsOrUndefined(sourceItems))
                {
                    if (tracked)
                        activePairs!.Remove(new ContainerPair(currentTarget, currentSource!));
                    var union = ToSet(MaterializeList(targetSet));
                    foreach (var item in sourceItems)
                        if (item is not Undefined)
                            union.Add(item);
                    value = union;
                    return false;
                }

                resultIsSet = true;
                frame = MergeFrame.ForLists(
                    currentTarget,
                    currentSource!,
                    MaterializeList(targetSet),
                    sourceItems,
                    parent,
                    slot
                );
            }
            else if (IsListLike(currentTarget))
            {
                var targetList = AsMutableList(currentTarget!);
                if (IsListLike(currentSource))
                    frame = MergeFrame.ForLists(
                        currentTarget!,
                        currentSource!,
                        targetList,
                        AsReadOnlyList(currentSource!),
                        parent,
                        slot
                    );
                else
                {
                    var mergeTarget = ArrayToObject(targetList);
                    // The list may have grown past its last conflict, so continue after its last index.
                    if (IsConflict(currentTarget))
                        MarkConflict(mergeTarget, targetList.Count - 1);
                    frame = MapFrame(currentTarget!, (IDictionary)currentSource!, mergeTarget, parent, slot);
                }
            }
            else
            {
                var accumulator = AsMutableMap((IDictionary)currentTarget!);
                if (currentSource is IDictionary sourceMap)
                    frame = MapFrame(currentTarget!, sourceMap, accumulator, parent, slot);
                else
                {
                    // Object.keys() of a JavaScript array: the indices of its elements, skipping holes.
                    var sourceList = AsReadOnlyList(currentSource!);
                    var keys = new List<object>(sourceList.Count);
                    var indices = new List<int>(sourceList.Count);
                    for (var i = 0; i < sourceList.Count; i++)
                        if (sourceList[i] is not Undefined)
                        {
                            keys.Add(IndexKey(i));
                            indices.Add(i);
                        }

                    frame = MergeFrame.ForListIntoMap(
                        currentTarget!,
                        currentSource!,
                        sourceList,
                        accumulator,
                        keys,
                        indices,
                        parent,
                        slot
                    );
                }
            }

            frame.Tracked = tracked;
            frame.ResultIsSet = resultIsSet;
            stack.Push(frame);
            value = null;
            return true;
        }
    }

    private static HashSet<object?> ToSet(List<object?> list)
    {
        var set = new HashSet<object?>();
        foreach (var item in list)
            if (item is not Undefined)
                set.Add(item);
        return set;
    }

    private static MergeFrame MapFrame(
        object originalTarget,
        IDictionary source,
        Dictionary<object, object?> accumulator,
        MergeFrame? parent,
        object? slot
    )
    {
        var keys = new List<object>(source.Count);
        foreach (var key in source.Keys)
            keys.Add(key);

        var sourceIsOverflow = IsOverflow(source);
        return MergeFrame.ForMap(
            originalTarget,
            source,
            accumulator,
            keys,
            sourceIsOverflow,
            sourceIsOverflow ? GetOverflowMaxIndex(source) : -1,
            parent,
            slot
        );
    }

    private static bool AllMapsOrUndefined(IEnumerable items)
    {
        foreach (var item in items)
            if (item is not IDictionary and not Undefined)
                return false;
        return true;
    }

    /// <summary>
    ///     Merges a truthy scalar source into any target.
    /// </summary>
    private static object? MergeScalar(object? target, object source, DecodeOptions options)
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
                        return targetMap;
                    }

                    if (options.StrictMerge)
                    {
                        var conflict = LimitedPair(targetMap, source, options);
                        return conflict is List<object?> ? MarkConflict(conflict, 1) : conflict;
                    }

                    targetMap[ToKeyString(source)] = true;
                    return targetMap;
                }

            case not null when IsListLike(target):
                {
                    var targetList = AsMutableList(target);
                    if (CountElements(targetList) >= options.ListLimit)
                    {
                        if (options.ThrowOnLimitExceeded)
                            throw CreateListLimitExceededException(options.ListLimit);

                        var appended = new List<object?>(targetList.Count + 1);
                        appended.AddRange(targetList);
                        appended.Add(source);
                        return MarkOverflow(ArrayToObject(appended), targetList.Count);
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

        var combined = new List<object?> { target };
        if (IsListLike(source))
            foreach (var item in (IEnumerable)source)
                combined.Add(item);
        else
            combined.Add(source);

        return EnforceListLimit(combined, options);
    }

    #endregion

    private sealed class OverflowState
    {
        public HashSet<long>? Generated;
        public long MaxIndex;
    }

    private sealed class ConflictState
    {
        public long MaxIndex;
    }
}

/// <summary>
///     A (target, source) pair compared by reference, for the merge cycle guard.
/// </summary>
internal readonly struct ContainerPair(object target, object source) : IEquatable<ContainerPair>
{
    private readonly object _target = target;
    private readonly object _source = source;

    public bool Equals(ContainerPair other) =>
        ReferenceEquals(_target, other._target) && ReferenceEquals(_source, other._source);

    public override bool Equals(object? obj) => obj is ContainerPair other && Equals(other);

    public override int GetHashCode() =>
        unchecked(RuntimeHelpers.GetHashCode(_target) * 31 + RuntimeHelpers.GetHashCode(_source));
}
