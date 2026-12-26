#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using QsNet.Enums;
using QsNet.Models;

namespace QsNet.Internal;

/// <summary>
///     A helper class for decoding query strings into structured data.
/// </summary>
internal static class Decoder
{
    private static readonly Encoding Latin1Encoding =
#if NETSTANDARD2_0
        Encoding.GetEncoding(28591);
#else
        Encoding.Latin1;
#endif

    /// <summary>
    ///     Checks whether an encoding instance represents ISO-8859-1 (Latin-1).
    /// </summary>
    /// <param name="e">The encoding to inspect.</param>
    /// <returns><see langword="true" /> when the encoding is Latin-1; otherwise <see langword="false" />.</returns>
    private static bool IsLatin1(Encoding e) => e.CodePage == 28591;

    private static string StripQueryPrefix(string str) =>
        str.Length > 0 && str[0] == '?'
#if NETSTANDARD2_0
            ? str.Substring(1)
#else
            ? str[1..]
#endif
            : str;


    /// <summary>
    ///     Splits a comma-separated value when <see cref="DecodeOptions.Comma" /> is on, and otherwise applies the
    ///     strict list-limit check for a value about to be appended to an existing list.
    /// </summary>
    /// <param name="value">The raw value, which can be a string or, for structured input, any other value.</param>
    /// <param name="options">The decoding options that affect how the value is parsed.</param>
    /// <param name="currentListLength">The length of the list the value will be appended to, or 0.</param>
    /// <returns>The split list, or the original value.</returns>
    /// <remarks>
    ///     Like qs 6.17.1 <c>parseArrayValue</c>, the split list is never converted to an overflow map here; callers
    ///     apply the list limit after decoding the elements.
    /// </remarks>
    private static object? ParseListValue(object? value, DecodeOptions options, int currentListLength)
    {
        if (value is string { Length: > 0 } str && options.Comma)
        {
            var idx = str.IndexOf(',');
            if (idx >= 0)
            {
                if (options.ThrowOnLimitExceeded)
                {
                    var commaCount = 0;
                    var commaIndex = idx;
                    while (commaIndex >= 0)
                    {
                        commaCount++;
                        if (commaCount >= options.ListLimit)
                            throw Utils.CreateListLimitExceededException(options.ListLimit);

                        commaIndex = str.IndexOf(',', commaIndex + 1);
                    }
                }

                var list = new List<object?>();
                var start = 0;

                while (true)
                {
                    var end = idx >= 0 ? idx : str.Length;
                    list.Add(str.Substring(start, end - start));

                    if (idx < 0)
                        break;

                    start = idx + 1;
                    idx = str.IndexOf(',', start);
                }

                return list;
            }
        }

        // Only a value that joins a non-empty list can exceed the limit.
        if (options.ThrowOnLimitExceeded && currentListLength > 0 && currentListLength >= options.ListLimit)
            throw Utils.CreateListLimitExceededException(options.ListLimit);

        return value;
    }

    /// <summary>
    ///     Parses a query string into a map of key-value pairs, handling various options for decoding.
    /// </summary>
    /// <param name="str">The query string to parse.</param>
    /// <param name="options">The decoding options that affect how the string is parsed.</param>
    /// <param name="budget">The merge limit of this decode, when a custom decoder can return containers.</param>
    /// <returns>A mutable dictionary containing the parsed key-value pairs.</returns>
    /// <exception cref="ArgumentException">If the parameter limit is not a positive integer.</exception>
    /// <exception cref="InvalidOperationException">If the parameter limit is exceeded and ThrowOnLimitExceeded is true.</exception>
    internal static Dictionary<string, object?> ParseQueryStringValues(
        string str,
        DecodeOptions? options = null,
        MergeBudget? budget = null
    )
    {
        options ??= new DecodeOptions();
        options.Validate();

        var tmp = options.IgnoreQueryPrefix ? StripQueryPrefix(str) : str;
        var rawStr = tmp;
#if NETSTANDARD2_0
        // Only scan/replace when there's any percent-encoding in the string
        if (tmp.IndexOf('%') >= 0)
        {
            tmp = ReplaceOrdinalIgnoreCase(tmp, "%5B", "[");
            tmp = ReplaceOrdinalIgnoreCase(tmp, "%5D", "]");
        }
#else
        // Only scan/replace when there's any percent-encoding in the string
        if (tmp.Contains('%'))
            tmp = tmp.Replace("%5B", "[", StringComparison.OrdinalIgnoreCase)
                .Replace("%5D", "]", StringComparison.OrdinalIgnoreCase);
#endif
        var cleanStr = tmp;

        var limit = options.ParameterLimit == int.MaxValue ? (int?)null : options.ParameterLimit;
        var parts = CollectNonEmptyParts(cleanStr, options.Delimiter);

        budget?.Reading(parts, limit is { } max && max < parts.Count ? max : parts.Count);

        // Only a literal `]=` still ends the key after the first `=`; splitting the raw string is deferred to the
        // rare part that needs it, like qs `hasLiteralBracketEquals`.
        List<string>? rawParts = null;
        var rawIsCleaned = ReferenceEquals(rawStr, cleanStr);

        bool HasLiteralBracketEquals(int index)
        {
            if (rawIsCleaned)
                return true;

            rawParts ??= CollectNonEmptyParts(rawStr, options.Delimiter);
            return rawParts.Count != parts.Count
                   || ContainsOrdinal(rawParts[index], "]=");
        }

        // Where a part splits into key and value: -1 without `=`, and 0 for an empty key.
        int SplitPosition(int index)
        {
            var part = parts[index];
            // `]=` lets a bracket group contain `=` (`a[>=]=23`), but only a group that opens before the first `=`.
            var equalsPos = part.IndexOf('=');
            var bracketEqualsPos = part.IndexOf("]=", StringComparison.Ordinal);
            return bracketEqualsPos == -1
                   || bracketEqualsPos + 1 == equalsPos
                   || (part.LastIndexOf('[', equalsPos) == -1 && !HasLiteralBracketEquals(index))
                ? equalsPos
                : bracketEqualsPos + 1;
        }

        var obj = new Dictionary<string, object?>(parts.Count);
        var skipIndex = -1; // Keep track of where the utf8 sentinel was found
        var charset = options.Charset;

        if (options.CharsetSentinel)
            // `preceding` counts what uses up the parameter limit before the sentinel: empty keys do not.
            for (int i = 0, preceding = 0; i < parts.Count; i++)
                if (parts[i].StartsWith("utf8=", StringComparison.Ordinal))
                {
                    // Like qs, a sentinel past the parameter limit does not choose the charset.
                    if (!(preceding >= limit))
                        // Percent escapes are case-insensitive, so the sentinel matches in either hex case.
                        charset = parts[i] switch
                        {
                            var p when string.Equals(p, Sentinel.Charset.GetEncoded(),
                                StringComparison.OrdinalIgnoreCase) => Encoding.UTF8,
                            var p when string.Equals(p, Sentinel.Iso.GetEncoded(), StringComparison.OrdinalIgnoreCase)
                                => Latin1Encoding,
                            _ => charset
                        };
                    skipIndex = i;
                    break;
                }
                // A leading `=` is not always an empty key: a literal `]=` later on can end it (`=x]=y`).
                else if (parts[i][0] != '=' || SplitPosition(i) != 0)
                    preceding++;

        if (skipIndex >= 0)
            budget?.Skipped();

        var isLatin1 = IsLatin1(charset);
        var accepted = 0;
        var decodedContainer = false;
        Dictionary<string, object>? ownedContainers = null;
        // The log is only read to fold `a` with `a[]`, so it is kept only when a key can end in `[]`: the input
        // holds one, or the caller's own decoder or delimiter can make one.
        var trackLog = options.Duplicates == Duplicates.Combine && options.ParseLists
                       && (options.HasCustomDecoder
                           || options.Delimiter is not (StringDelimiter or RegexDelimiter)
                           || ContainsOrdinal(cleanStr, "[]"));
        List<string>? logKeys = trackLog ? [] : null;
        List<object?>? logValues = trackLog ? [] : null;
        ConditionalWeakTable<object, List<object?>>? lazySnapshots = null;
        var hasBracketKey = false;
        var hasPair = false;
        // What each combine counted against the merge limit, for folding to take back.
        List<(string Key, long At, long Entries)>? combineCounts = null;

        for (var i = 0; i < parts.Count; i++)
        {
            if (i == skipIndex)
                continue;

            if (limit != null && !options.ThrowOnLimitExceeded && accepted >= limit.Value)
                break;

            var part = parts[i];
            var pos = SplitPosition(i);

            // An empty key is skipped before the decoder runs.
            if (pos == 0)
            {
                budget?.Skipped();
                continue;
            }

            string key;
            object? value;

            // `[]` belongs to the key, so look for it at the split point, not anywhere in the part.
            var keyEnd = pos == -1 ? part.Length : pos;
            var isBracketArrayKey = keyEnd > 1 && part[keyEnd - 2] == '[' && part[keyEnd - 1] == ']';

            if (pos == -1)
                key = options.DecodeKey(part, charset) ?? string.Empty;
            else
            {
#if NETSTANDARD2_0
                key = options.DecodeKey(part.Substring(0, pos), charset) ?? string.Empty;
#else
                key = options.DecodeKey(part[..pos], charset) ?? string.Empty;
#endif
            }

            if (key.Length == 0)
            {
                budget?.Skipped();
                continue;
            }

            // The decoder cannot tell `%2e` from `%2E`, and ParseObject decodes both, so give each one spelling
            // for `Duplicates` (qs does the same for decodeDotInKeys).
            if (options.DecodeDotInKeys)
                key = NormalizeEncodedDotCase(key);

            accepted++;
            if (accepted > limit)
            {
                if (options.ThrowOnLimitExceeded)
                    throw new InvalidOperationException(
                        $"Parameter limit exceeded. Only {limit} parameter{(limit == 1 ? "" : "s")} allowed."
                    );
                break;
            }

            var hadExisting = obj.TryGetValue(key, out var existingVal);
            if (pos == -1)
            {
                value = options.StrictNullHandling ? null : "";
                budget?.QueryValues += 1;
            }
            else
            {
                // Only a list being combined into counts; Last/First do not grow it.
                // Like qs `isArray(obj[key]) ? obj[key].length : 0`, for a list of any element type,
                // without trusting an arbitrary custom `IList.Count` that disagrees with enumeration.
                var currentLength =
                    existingVal is IList existingList and not byte[]
                    && (options.Duplicates == Duplicates.Combine || isBracketArrayKey)
                        ? lazySnapshots is not null && lazySnapshots.TryGetValue(existingList, out var snap)
                            ? snap.Count
                            : IsTrustedCountCollection(existingList)
                                ? existingList.Count
                                : 0
                        : 0;

#if NETSTANDARD2_0
                var parsedValue = ParseListValue(part.Substring(pos + 1), options, currentLength);
#else
                var parsedValue = ParseListValue(part[(pos + 1)..], options, currentLength);
#endif
                if (parsedValue is List<object?> parsedList)
                {
                    for (var listIndex = 0; listIndex < parsedList.Count; listIndex++)
                        parsedList[listIndex] = DecodeValue(
                            parsedList[listIndex] as string, charset, options, budget, ref decodedContainer);
                    value = parsedList;
                }
                else
                    value = DecodeValue(parsedValue as string, charset, options, budget, ref decodedContainer);
            }

            // qs `maybeMap` maps over any array, including one of another list type a custom decoder returned.
            // A byte[] is one scalar value, as in Utils.IsListLike.
            if (options.InterpretNumericEntities && isLatin1 && !Utils.IsFalsy(value))
                value = value is IList values and not byte[]? InterpretNumericEntitiesInList(values, budget)
                    : InterpretNumericEntitiesIn(value);

            // Like qs `isArray(val) ? [val] : val`: a list (including one a custom decoder returned, of any list
            // type, or a set) stays one element of the `[]` list instead of being spread into it.
            if (isBracketArrayKey && Utils.IsListLike(value))
                value = new List<object?> { value };

            // Logged before soft comma-overflow promotion below, since later duplicates grow an overflow map in place.
            if (logKeys is not null && logValues is not null)
            {
                logKeys.Add(key);
                logValues.Add(value);
            }

            // A comma list longer than the limit, or any list a custom decoder returned in comma mode, becomes an
            // overflow map (or throws), like qs `combine([], val)`, which copies the elements.
            // - Known-consistent BCL lists, arrays, and ReadOnlyCollection/Collection wrappers around them check
            //   `Count` in O(1) at token time without prematurely freezing live references.
            // - Untrusted custom IList types (and wrappers around them) snapshot once into `lazySnapshots` at
            //   token time so they enforce strict/soft limits on real element count and are never double-enumerated.
            var countedBefore = budget?.Spent ?? 0;
            // A value that joins an existing one, or is dropped for it, needs no map of its own: combining converts.
            var needsNoMap = hadExisting
                             && !options.ThrowOnLimitExceeded
                             && (isBracketArrayKey || options.Duplicates != Duplicates.Last);
            var droppedDuplicate = hadExisting
                                   && !options.ThrowOnLimitExceeded
                                   && !isBracketArrayKey
                                   && options.Duplicates == Duplicates.First;
            if (options.Comma && value is IList longList and not byte[])
            {
                if (IsTrustedCountCollection(longList))
                {
                    if (!needsNoMap && longList.Count > options.ListLimit)
                        value = OverflowCommaList(ToObjectList(longList), options, budget);
                }
                else if (!droppedDuplicate)
                {
                    if (lazySnapshots is null || !lazySnapshots.TryGetValue(longList, out var items))
                    {
                        items = [];
                        foreach (var item in longList)
                            items.Add(item);
                        (lazySnapshots ??= new ConditionalWeakTable<object, List<object?>>()).Add(longList, items);
                        budget?.Read(longList, items);
                    }

                    if (!needsNoMap && items.Count > options.ListLimit)
                        value = OverflowCommaList(items, options, budget);
                }
            }

            if (logKeys is not null && !hadExisting && !hasPair)
            {
                if (key.EndsWith("[]", StringComparison.Ordinal))
                {
                    hasBracketKey = true;
                    hasPair = obj.ContainsKey(key.Substring(0, key.Length - 2));
                }
                else if (hasBracketKey)
                    hasPair = obj.ContainsKey(key + "[]");
            }

            if (hadExisting)
                switch (options.Duplicates)
                {
                    case Duplicates.Combine:
                    case Duplicates.First when isBracketArrayKey:
                    case Duplicates.Last when isBracketArrayKey:
                        var current = SnapshotLazyEnumerable(existingVal, ref lazySnapshots, budget);
                        var incoming = SnapshotLazyEnumerable(value, ref lazySnapshots, budget);

                        obj[key] = CombineDuplicate(
                            key,
                            current,
                            incoming,
                            options,
                            ref ownedContainers,
                            ref lazySnapshots,
                            budget
                        );
                        break;
                    case Duplicates.Last:
                        obj[key] = value;
                        ownedContainers?.Remove(key);
                        budget?.Dropped();
                        break;
                    case Duplicates.First:
                    default:
                        // keep the first value
                        budget?.Dropped();
                        break;
                }
            else
                obj[key] = value;

            if (logKeys is not null && budget is not null && budget.Spent != countedBefore)
                (combineCounts ??= []).Add((key, countedBefore, budget.Spent - countedBefore));
        }

        var copier = decodedContainer ? new InputCopier(decoderResults: true, lazySnapshots, budget) : null;

        if (hasPair && logKeys is not null && logValues is not null)
            FoldBracketSpellings(obj, logKeys, logValues, options, copier, budget, combineCounts, ref lazySnapshots);

        // Parsing reads decoder results through live references, as qs does; merging is what updates
        // containers, so copy them once, before merging, with what the decoder left in them.
        if (copier is not null)
            CopyDecoderResults(obj, copier);

        return obj;
    }

    private sealed class KeyTreeNode
    {
        public int Ends;
        public int Passes;
        public readonly Dictionary<string, KeyTreeNode> Next = new(StringComparer.Ordinal);
    }

    private static bool IsBracketedAsciiDigits(string segment)
    {
        if (segment.Length < 3 || segment[0] != '[' || segment[segment.Length - 1] != ']')
            return false;

        for (var i = 1; i < segment.Length - 1; i++)
        {
            var ch = segment[i];
            if (ch < '0' || ch > '9')
                return false;
        }

        return true;
    }

    private static object? CopyUnownedOverflow(object? value)
    {
        if (!Utils.IsOverflow(value) || value is not IDictionary overflow)
            return value;

        var copy = new Dictionary<object, object?>(overflow.Count);
        foreach (DictionaryEntry entry in overflow)
            copy[entry.Key] = entry.Value;
        Utils.CopyMetadata(overflow, copy);
        return copy;
    }

    private static bool IsLazyEnumerable(object? value) =>
        value is IEnumerable<object?> and not (ICollection or ICollection<object?> or IReadOnlyCollection<object?>);

    private readonly record struct TrustedListInfo(
        bool InheritsBclContract,
        PropertyInfo? ItemsProperty,
        FieldInfo? InnerListField,
        bool WrappedOnly = false
    );

    private static readonly ConcurrentDictionary<Type, TrustedListInfo> TrustedListTypeCache = new();

    private static TrustedListInfo InspectListType(Type type)
    {
        if (type == typeof(ArrayList) || type == typeof(StringCollection))
            return new TrustedListInfo(true, null, null);

        if (type.IsSealed
            && type.Namespace == "System.Collections.Immutable"
            && type.Assembly.GetName().Name == "System.Collections.Immutable")
            return new TrustedListInfo(true, null, null);

        if (type == typeof(SortedList))
            return new TrustedListInfo(true, null, null, WrappedOnly: true);

        const BindingFlags nonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        // Standard BCL ArrayList and SortedList wrappers/views live as nested types of their owner.
        if (type.DeclaringType == typeof(ArrayList) || type.DeclaringType == typeof(SortedList))
        {
            var field = type.GetField("_list", nonPublicInstance)
                        ?? type.GetField("_baseList", nonPublicInstance)
                        ?? type.GetField("sortedList", nonPublicInstance)
                        ?? type.GetField("_sortedList", nonPublicInstance);
            if (field is not null)
                return new TrustedListInfo(true, null, field);
        }

        if (type.DeclaringType == typeof(OrderedDictionary))
        {
            var field = type.GetField("_objects", nonPublicInstance);
            if (field is not null)
                return new TrustedListInfo(true, null, field);
        }

        if (type.DeclaringType is { IsGenericType: true } declaring)
        {
            var declaringDef = declaring.GetGenericTypeDefinition();
            if (declaringDef == typeof(SortedList<,>))
            {
                var field = type.GetField("_dict", nonPublicInstance);
                if (field is not null)
                    return new TrustedListInfo(true, null, field);
            }

            if (declaring.Assembly == typeof(SortedList<,>).Assembly
                && declaringDef.FullName == "System.Collections.Generic.OrderedDictionary`2")
            {
                var field = type.GetField("_dictionary", nonPublicInstance);
                if (field is not null)
                    return new TrustedListInfo(true, null, field);
            }
        }

        if (type.IsGenericType)
        {
            var topDef = type.GetGenericTypeDefinition();
            if (topDef == typeof(ArraySegment<>))
                return new TrustedListInfo(true, null, null);

            if (topDef == typeof(SortedList<,>)
                || (type.Assembly == typeof(SortedList<,>).Assembly
                    && topDef.FullName == "System.Collections.Generic.OrderedDictionary`2"))
                return new TrustedListInfo(true, null, null, WrappedOnly: true);
        }

        for (var cur = type; cur is not null && cur != typeof(object); cur = cur.BaseType)
        {
            if (!cur.IsGenericType)
                continue;

            var def = cur.GetGenericTypeDefinition();
            var isList = def == typeof(List<>);
            var isWrapper = def == typeof(ReadOnlyCollection<>) || def == typeof(Collection<>);
            if (!isList && !isWrapper)
                continue;

            if (cur != type && !InheritsCountAndEnumerationFrom(type, cur))
                return default;

            var itemsProp = isWrapper
                ? cur.GetProperty("Items", nonPublicInstance)
                : null;
            return new TrustedListInfo(true, itemsProp, null);
        }

        return default;
    }

    private static bool InheritsCountAndEnumerationFrom(Type derivedType, Type bclBaseType)
    {
        foreach (var iface in derivedType.GetInterfaces())
        {
            var isRelevant =
                iface == typeof(ICollection)
                || iface == typeof(IEnumerable)
                || (iface.IsGenericType
                    && (iface.GetGenericTypeDefinition() == typeof(ICollection<>)
                        || iface.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                        || iface.GetGenericTypeDefinition() == typeof(IReadOnlyCollection<>)));
            if (!isRelevant)
                continue;

            var map = derivedType.GetInterfaceMap(iface);
            for (var i = 0; i < map.InterfaceMethods.Length; i++)
            {
                var name = map.InterfaceMethods[i].Name;
                if ((name == "get_Count" || name == "GetEnumerator")
                    && map.TargetMethods[i].DeclaringType != bclBaseType)
                    return false;
            }
        }

        return true;
    }

    private static bool IsTrustedCountCollection(object value)
    {
        var current = value;
        var isWrapped = false;
        while (true)
        {
            if (current is Array)
                return isWrapped || current is not byte[];

            var type = current.GetType();
            if (type == typeof(List<object?>))
                return true;

            var info = TrustedListTypeCache.GetOrAdd(type, InspectListType);
            if (!info.InheritsBclContract || (info.WrappedOnly && !isWrapped))
                return false;

            object? inner;
            if (info.ItemsProperty is not null)
                inner = info.ItemsProperty.GetValue(current);
            else if (info.InnerListField is not null)
                inner = info.InnerListField.GetValue(current);
            else
                return true;

            if (inner is null)
                return false;

            current = inner;
            isWrapped = true;
        }
    }

    private static object? SnapshotLazyEnumerable(
        object? value,
        ref ConditionalWeakTable<object, List<object?>>? lazySnapshots,
        MergeBudget? budget
    )
    {
        // A string is never lazy.
        if (value is string)
            return value;

        if (value is not null && lazySnapshots is not null && lazySnapshots.TryGetValue(value, out var cached))
            return cached;

        if (!IsLazyEnumerable(value))
            return value;

        var items = new List<object?>();
        foreach (var item in (IEnumerable<object?>)value!)
            items.Add(item);
        (lazySnapshots ??= new ConditionalWeakTable<object, List<object?>>()).Add(value!, items);
        budget?.Read(value!, items);
        return items;
    }

    private static object? MaterializeUntrustedCollection(object? value, MergeBudget? budget)
    {
        // A string is kept as it is; it is the usual value, so it skips the checks below.
        if (value is null or string || Utils.IsOverflow(value) || IsTrustedCountCollection(value))
            return value;

        if (value is IEnumerable<object?> items)
        {
            var materialized = new List<object?>();
            foreach (var item in items)
                materialized.Add(item);
            budget?.Read(value, materialized);
            return materialized;
        }

        if (value is IList typed and not byte[])
        {
            var materialized = new List<object?>();
            foreach (var item in typed)
                materialized.Add(item);
            budget?.Read(value, materialized);
            return materialized;
        }

        return value;
    }

    private static object CombineDuplicateValue(
        object? existing,
        object? value,
        bool own,
        DecodeOptions options,
        ref ConditionalWeakTable<object, List<object?>>? lazySnapshots,
        MergeBudget? budget
    )
    {
        var left = own
            ? existing
            : MaterializeUntrustedCollection(SnapshotLazyEnumerable(existing, ref lazySnapshots, budget), budget);
        var right = MaterializeUntrustedCollection(SnapshotLazyEnumerable(value, ref lazySnapshots, budget), budget);
        if (own && left is List<object?> list)
        {
            var before = list.Count;
            if (TryAppend(list, right, options.ListLimit))
            {
                // Appending in place counts the entries of the value, not those of the list it joins.
                budget?.Spend(list.Count - before);
                return list;
            }
        }

        // `CombineWithLimit` mutates a mutable overflow target in place, so copy one that was not created here.
        var target = own ? left : CopyUnownedOverflow(left);
        var combined = Utils.CombineWithLimit(target, right, options);
        budget?.Combined(combined);
        // A map that grows in place reads the value; anything else is built from both.
        budget?.Spend(ReferenceEquals(combined, left) ? JoinedEntries(right) : MergeBudget.SizeOf(combined));
        return combined;
    }

    // The entries a value adds to the list or map it joins: a list is spread, and anything else, such as a map or a
    // byte[], is one entry however much it holds.
    private static long JoinedEntries(object? value) =>
        value is IEnumerable<object?> or IList and not byte[] || Utils.IsOverflow(value) ? MergeBudget.SizeOf(value) : 1;

    /// <summary>
    ///     Rebuilds paired plain and <c>[]</c> spellings in arrival order under whichever spelling appeared first
    ///     (upstream Node <c>qs</c> commit <c>0ca5fa89</c>, without JS-only <c>__proto__</c> substring exclusion
    ///     because QsNet treats all string keys uniformly as data).
    /// </summary>
    private static void FoldBracketSpellings(
        Dictionary<string, object?> obj,
        List<string> logKeys,
        List<object?> logValues,
        DecodeOptions options,
        InputCopier? copier,
        MergeBudget? budget,
        List<(string Key, long At, long Entries)>? combineCounts,
        ref ConditionalWeakTable<object, List<object?>>? lazySnapshots
    )
    {
        var keys = new List<string>(obj.Keys);
        var bases = new List<string>();
        foreach (var key in keys)
        {
            if (key.Length <= 2 || !key.EndsWith("[]", StringComparison.Ordinal))
                continue;

            var baseKey = key.Substring(0, key.Length - 2);
            if (!baseKey.EndsWith("[]", StringComparison.Ordinal) && obj.ContainsKey(baseKey))
                bases.Add(baseKey);
        }

        if (bases.Count == 0)
            return;

        var segmentsOf = new Dictionary<string, List<string>>(keys.Count, StringComparer.Ordinal);
        var root = new KeyTreeNode();
        try
        {
            foreach (var key in keys)
            {
                var segments = SplitKeyIntoSegments(key, options.AllowDots, options.Depth, options.StrictDepth);
                segmentsOf[key] = segments;
                var node = root;
                foreach (var seg in segments)
                {
                    if (!node.Next.TryGetValue(seg, out var child))
                    {
                        child = new KeyTreeNode();
                        node.Next[seg] = child;
                    }

                    node = child;
                    node.Passes++;
                }

                node.Ends++;
            }
        }
        catch (InvalidOperationException)
        {
            // `StrictDepth` throws here; leave keys intact so `ParseKeys` throws in original order.
            return;
        }

        var valsByGroup = new Dictionary<string, List<object?>>(StringComparer.Ordinal);
        foreach (var baseKey in bases)
        {
            var baseSegments = segmentsOf[baseKey];
            var bracketKey = baseKey + "[]";
            var bracketSegments = segmentsOf[bracketKey];
            var foldable = bracketSegments.Count == baseSegments.Count + 1
                           && bracketSegments[baseSegments.Count] == "[]"
                           && !IsBracketedAsciiDigits(baseSegments[baseSegments.Count - 1]);
            var node = root;
            if (foldable)
            {
                for (var s = 0; s < baseSegments.Count; s++)
                {
                    var seg = baseSegments[s];
                    if (seg == "[]" || (s > 0 && node.Ends != 0))
                    {
                        foldable = false;
                        break;
                    }

                    node = node.Next[seg];
                }
            }

            var bracketVal = obj[bracketKey];
            if (foldable && node.Passes == 2 && !ShouldCreateEmptyList(options, bracketVal))
                valsByGroup[baseKey] = [];
        }

        if (valsByGroup.Count == 0)
            return;

        var firstByGroup = new Dictionary<string, string>(valsByGroup.Count, StringComparer.Ordinal);
        var groupOrder = new List<string>(valsByGroup.Count);
        for (var idx = 0; idx < logKeys.Count; idx++)
        {
            var entryKey = logKeys[idx];
            var group = entryKey.EndsWith("[]", StringComparison.Ordinal)
                ? entryKey.Substring(0, entryKey.Length - 2)
                : entryKey;
            if (!valsByGroup.TryGetValue(group, out var groupVals))
                continue;

            if (!firstByGroup.ContainsKey(group))
            {
                firstByGroup[group] = entryKey;
                groupOrder.Add(group);
            }

            groupVals.Add(logValues[idx]);
        }

        // Pass 1: copy all group values through the shared InputCopier before any group grows a shared
        // container in place, and shallow-detach top-level list/overflow operands of isolated groups so an
        // earlier group's shared growth never leaks into a plain-combined group (DEC-12 Option A).
        var plainOriginalByGroup = new bool[groupOrder.Count];
        var allowListGrowthByGroup = new bool[groupOrder.Count];
        for (var g = 0; g < groupOrder.Count; g++)
        {
            var group = groupOrder[g];
            var survivor = firstByGroup[group];
            var vals = valsByGroup[group];
            // Only grow a copier-owned shared container in place when `obj[group]` still holds the exact
            // original first token (neither combined with an earlier plain duplicate nor comma-promoted).
            var plainStillOriginal = survivor == group && ReferenceEquals(obj[group], vals[0]);
            plainOriginalByGroup[g] = plainStillOriginal;
            allowListGrowthByGroup[g] = plainStillOriginal
                                        && options.ListLimit >= 1
                                        && !Utils.IsOverflow(obj[group + "[]"]);
            if (copier is not null)
                for (var v = 0; v < vals.Count; v++)
                    vals[v] = copier.Copy(vals[v]);
        }

        // Folding builds these keys again from their values, so what combining them counted is taken back.
        if (budget is not null && combineCounts is not null)
            foreach (var (key, at, entries) in combineCounts)
                if (valsByGroup.ContainsKey(key.EndsWith("[]", StringComparison.Ordinal)
                        ? key.Substring(0, key.Length - 2)
                        : key))
                    budget.Refund(at, entries);

        // A group that still holds its first plain value can grow that list in place, so the other groups take a
        // copy of it as it was.
        HashSet<object>? growing = null;
        for (var g = 0; g < groupOrder.Count; g++)
            if (plainOriginalByGroup[g] && valsByGroup[groupOrder[g]][0] is List<object?> first)
                (growing ??= new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(first);

        if (growing is not null)
            for (var g = 0; g < groupOrder.Count; g++)
            {
                if (plainOriginalByGroup[g])
                    continue;

                var vals = valsByGroup[groupOrder[g]];
                for (var v = 0; v < vals.Count; v++)
                    if (vals[v] is List<object?> sharedList && growing.Contains(sharedList))
                    {
                        vals[v] = new List<object?>(sharedList);
                        budget?.Spend(sharedList.Count);
                    }
            }

        // Pass 2: fold each group in arrival order.
        for (var g = 0; g < groupOrder.Count; g++)
        {
            var group = groupOrder[g];
            var survivor = firstByGroup[group];
            var otherKey = survivor == group ? group + "[]" : group;
            var plainStillOriginal = plainOriginalByGroup[g];
            var allowListSharedGrowth = allowListGrowthByGroup[g];
            var vals = valsByGroup[group];

            var folded = vals[0];
            var firstOwned = copier is not null
                             && (folded is List<object?> || Utils.IsOverflow(folded))
                             && copier.IsOwned(folded);
            // Whether the first value is grown in place, so its other occurrences need what it held before that.
            var ownFirst = firstOwned && (folded is List<object?> ? allowListSharedGrowth : plainStillOriginal);
            if (ownFirst && folded is List<object?> ownedFirstList)
            {
                List<object?>? selfSnapshot = null;
                for (var v = 1; v < vals.Count; v++)
                    if (ReferenceEquals(vals[v], ownedFirstList))
                    {
                        if (selfSnapshot is null)
                        {
                            selfSnapshot = [.. ownedFirstList];
                            budget?.Spend(selfSnapshot.Count);
                        }

                        vals[v] = selfSnapshot;
                    }
            }
            else if (firstOwned && Utils.IsOverflow(folded) && folded is IDictionary ownedFirstOverflow)
            {
                object? selfSnapshot = null;
                for (var v = 1; v < vals.Count; v++)
                    if (ReferenceEquals(vals[v], ownedFirstOverflow))
                        vals[v] = selfSnapshot ??= CopyUnownedOverflow(ownedFirstOverflow);
            }

            if (allowListSharedGrowth && !options.ThrowOnLimitExceeded && firstOwned && folded is List<object?> ownedList)
            {
                // Grow the shared copier-owned list in place before soft promotion so shared aliases observe
                // the same growth as main's merge-then-promote path (DEC-12 Option A), only when the plain
                // token was uncombined, `a[]` did not overflow independently, and `ListLimit >= 1`.
                for (var v = 1; v < vals.Count; v++)
                {
                    var before = ownedList.Count;
                    if (vals[v] is IEnumerable<object?> items)
                        ownedList.AddRange(items);
                    else
                        ownedList.Add(vals[v]);
                    budget?.Spend(ownedList.Count - before);
                }

                if (ownedList.Count > options.ListLimit)
                {
                    folded = Utils.MarkListOverflow(ownedList);
                    budget?.Spend(ownedList.Count);
                }
            }
            else
            {
                for (var v = 1; v < vals.Count; v++)
                    folded = CombineDuplicateValue(
                        folded,
                        vals[v],
                        own: v > 1 || ownFirst,
                        options,
                        ref lazySnapshots,
                        budget
                    );
            }

            copier?.TrackOwned(folded);
            obj.Remove(otherKey);
            obj[survivor] = folded;
        }
    }

    /// <summary>
    ///     Combines a repeated key's value into the existing one. A list or overflow map this parse created for
    ///     the key by an earlier combine is grown in place while it stays within
    ///     <see cref="DecodeOptions.ListLimit" /> (copying a list for every repeat would make a key repeated
    ///     <c>n</c> times cost <c>O(n²)</c>); everything else, including the step past the limit and any borrowed
    ///     overflow map, takes <see cref="Utils.CombineWithLimit" /> on an owned target.
    /// </summary>
    internal static object? CombineDuplicate(
        string key,
        object? existing,
        object? value,
        DecodeOptions options,
        ref Dictionary<string, object>? ownedContainers,
        MergeBudget? budget = null
    )
    {
        ConditionalWeakTable<object, List<object?>>? lazySnapshots = null;
        return CombineDuplicate(key, existing, value, options, ref ownedContainers, ref lazySnapshots, budget);
    }

    private static object? CombineDuplicate(
        string key,
        object? existing,
        object? value,
        DecodeOptions options,
        ref Dictionary<string, object>? ownedContainers,
        ref ConditionalWeakTable<object, List<object?>>? lazySnapshots,
        MergeBudget? budget
    )
    {
        var own = existing is not null
                  && ownedContainers is not null
                  && ownedContainers.TryGetValue(key, out var owned)
                  && ReferenceEquals(owned, existing);

        var combined = CombineDuplicateValue(existing, value, own, options, ref lazySnapshots, budget);
        // Grown in place, so the key owns it already.
        if (own && ReferenceEquals(combined, existing))
            return combined;
        if (combined is List<object?> || Utils.IsOverflow(combined))
            (ownedContainers ??= new Dictionary<string, object>(StringComparer.Ordinal))[key] = combined;
        else
            ownedContainers?.Remove(key);
        return combined;
    }

    /// <summary>
    ///     Appends <paramref name="value" /> to <paramref name="list" /> as <see cref="Utils.CombineWithLimit" />
    ///     would: a known-consistent BCL list or array is spread one level, anything else that is not a sequence
    ///     or overflow map is appended as one element. Returns <see langword="false" />, leaving the list alone,
    ///     when the result would pass the limit or the value needs the general path.
    /// </summary>
    private static bool TryAppend(List<object?> list, object? value, int limit)
    {
        // The usual value: one element, if the list has room for it.
        if (value is string)
        {
            if (list.Count >= limit)
                return false;
            list.Add(value);
            return true;
        }

        if (value is List<object?> exactList && exactList.GetType() == typeof(List<object?>))
        {
            if (list.Count > limit - exactList.Count)
                return false;
            list.AddRange(exactList);
            return true;
        }

        if (value is Array arr and not byte[])
        {
            if (list.Count > limit - arr.Length)
                return false;
            foreach (var item in arr)
                list.Add(item);
            return true;
        }

        if (value is IList typed and not byte[] && IsTrustedCountCollection(typed))
        {
            if (list.Count > limit - typed.Count)
                return false;
            foreach (var item in typed)
                list.Add(item);
            return true;
        }

        if (value is IEnumerable<object?> sequence)
        {
            // Such as an ArraySegment<T> or an ImmutableHashSet<T>, which are trusted but no IList.
            if (!IsTrustedCountCollection(value) || list.Count > limit - MergeBudget.SizeOf(value))
                return false;
            foreach (var item in sequence)
                list.Add(item);
            return true;
        }

        if (value is IList and not byte[])
            return false;

        if (list.Count >= limit || Utils.IsOverflow(value))
            return false;
        list.Add(value);
        return true;
    }

    private static bool ContainsOrdinal(string value, string part) =>
#if NETSTANDARD2_0
        value.IndexOf(part, StringComparison.Ordinal) >= 0;
#else
        value.Contains(part, StringComparison.Ordinal);
#endif

    /// <summary>
    ///     Writes every <c>%2e</c> escape of a decoded key as <c>%2E</c>.
    /// </summary>
    internal static string NormalizeEncodedDotCase(string key) =>
#if NETSTANDARD2_0
        !ContainsOrdinal(key, "%2e") ? key : key.Replace("%2e", "%2E");
#else
        ContainsOrdinal(key, "%2e") ? key.Replace("%2e", "%2E", StringComparison.Ordinal) : key;
#endif

    /// <summary>
    ///     Splits the query string by delimiter and drops the empty tokens.
    /// </summary>
    private static List<string> CollectNonEmptyParts(string input, IDelimiter delimiter) =>
        delimiter switch
        {
            StringDelimiter stringDelimiter => CollectNonEmptyStringParts(input, stringDelimiter.Value),
            RegexDelimiter regexDelimiter => CollectNonEmptyEnumerableParts(regexDelimiter.Split(input)),
            _ => CollectNonEmptyEnumerableParts(delimiter.Split(input))
        };

    /// <summary>
    ///     Fast path for simple string delimiters using ordinal scanning.
    /// </summary>
    private static List<string> CollectNonEmptyStringParts(string input, string delimiter)
    {
        if (delimiter.Length == 0)
            throw new ArgumentException("Delimiter must not be empty.");

        var start = 0;
        var delimiterLength = delimiter.Length;
        var singleCharDelimiter = delimiterLength == 1;
        var delimiterChar = singleCharDelimiter ? delimiter[0] : '\0';
        var parts = singleCharDelimiter
            ? new List<string>(CountCharOccurrences(input, delimiterChar) + 1)
            : [];

        while (true)
        {
            var next = singleCharDelimiter
                ? input.IndexOf(delimiterChar, start)
                : input.IndexOf(delimiter, start, StringComparison.Ordinal);

            var end = next >= 0 ? next : input.Length;
            if (end > start)
                parts.Add(input.Substring(start, end - start));

            if (next < 0)
                break;

            start = next + delimiterLength;
        }

        return parts;
    }

    private static int CountCharOccurrences(string input, char value)
    {
        var count = 0;
        foreach (var t in input)
            if (t == value)
                count++;

        return count;
    }

    /// <summary>
    ///     Decodes a value token and notes whether a custom decoder returned a container.
    /// </summary>
    private static object? DecodeValue(
        string? token,
        Encoding charset,
        DecodeOptions options,
        MergeBudget? budget,
        ref bool decodedContainer
    )
    {
        // Every value of the query is part of the size of the input, whatever it is decoded to.
        budget?.QueryValues += 1;
        var decoded = options.DecodeValue(token, charset);
        if (decoded is IDictionary || Utils.IsListLike(decoded))
        {
            decodedContainer = true;
            budget?.Returned(decoded!);
        }

        return decoded;
    }

    /// <summary>Whether reading <paramref name="value" /> runs no caller code.</summary>
    internal static bool IsStandardCollection(object value)
    {
        if (value is not IList && value.GetType() is { IsGenericType: true } type)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Dictionary<,>) || definition == typeof(HashSet<>))
                return true;
        }

        // Not every such list is an IList: an ArraySegment<T> and the values of a SortedList<TKey, TValue> are not.
        return IsTrustedCountCollection(value);
    }

    /// <summary>Turns a comma list past <see cref="DecodeOptions.ListLimit" /> into an overflow map, or throws.</summary>
    private static object OverflowCommaList(List<object?> items, DecodeOptions options, MergeBudget? budget)
    {
        var overflow = Utils.CombineWithLimit(new List<object?>(), items, options);
        budget?.Spend(MergeBudget.SizeOf(overflow));
        return overflow;
    }

    /// <summary>
    ///     Copies every parsed value, so merging never updates a container a custom decoder returned. One copier
    ///     serves the whole query, so a container returned for several tokens stays shared, and each one is read
    ///     once, with its final contents.
    /// </summary>
    private static void CopyDecoderResults(Dictionary<string, object?> obj, InputCopier copier)
    {
        foreach (var key in new List<string>(obj.Keys))
            obj[key] = copier.Copy(obj[key]);
    }

    /// <summary>
    ///     Interprets numeric entities in each element into a new list, like qs <c>utils.maybeMap</c>. A list a
    ///     custom decoder returned for several tokens is shared, so it must not be rewritten in place.
    /// </summary>
    private static List<object?> InterpretNumericEntitiesInList(IList values, MergeBudget? budget)
    {
        var interpreted = new List<object?>(values.Count);
        foreach (var value in values)
            interpreted.Add(InterpretNumericEntitiesIn(value));
        // Standard collections (including decode-built comma lists) are skipped inside SizeRead: returned standard
        // ones are measured when looked through, and decode-built lists are never part of the input size.
        budget?.SizeRead(values, interpreted.Count);
        return interpreted;
    }

    private static List<object?> ToObjectList(IList values)
    {
        if (values is List<object?> list)
            return list;

        return [with(values.Count), .. values];
    }

    /// <summary>
    ///     Applies <see cref="Utils.InterpretNumericEntities" /> to the JavaScript string form of a truthy value,
    ///     like qs <c>value ? interpretNumericEntities(String(value)) : value</c>; a nested list is joined with
    ///     commas first.
    /// </summary>
    // qs applies String(): a byte[] joins its numbers like a Uint8Array, as QsNet did before.
    private static object? InterpretNumericEntitiesIn(object? value) =>
        Utils.IsFalsy(value)
            ? value
            : Utils.InterpretNumericEntities(value is byte[] bytes ? string.Join(",", bytes) : Utils.ToJsString(value));

    private static List<string> CollectNonEmptyEnumerableParts(IEnumerable<string> parts)
    {
        var outParts = parts is ICollection<string> collection
            ? new List<string>(collection.Count)
            : [];

        foreach (var part in parts)
        {
            if (part.Length == 0)
                continue;

            outParts.Add(part);
        }

        return outParts;
    }

    /// <summary>
    ///     Parses a chain of keys into an object, handling nested structures and lists.
    /// </summary>
    /// <param name="chain">The list of keys representing the structure to parse.</param>
    /// <param name="value">The value to assign to the last key in the chain.</param>
    /// <param name="options">The decoding options that affect how the object is parsed.</param>
    /// <param name="valuesParsed">Indicates whether the values have already been parsed.</param>
    /// <param name="sparseSingle">Whether a key such as <c>a[5000]</c> parses to a <see cref="SparseList" /> (for
    ///     <c>Qs.Decode</c>, which merges or compacts it) instead of a list filled with holes.</param>
    /// <param name="promotedLists">Optional map of dense lists promoted to origin-backed sparse lists.</param>
    /// <param name="budget">The merge limit that a copy of a list counts against.</param>
    /// <returns>The resulting object after parsing the chain.</returns>
    private static object? ParseObject(
        List<string> chain,
        object? value,
        DecodeOptions options,
        bool valuesParsed,
        bool sparseSingle = false,
        Dictionary<List<object?>, SparseList>? promotedLists = null,
        MergeBudget? budget = null
    )
    {
        value = Utils.ResolvePromoted(value, promotedLists);
        var leaf = valuesParsed
            ? value
            : ParseListValue(value, options, StructuredListLength(chain, value, promotedLists));

        // A comma value split just now converts past the limit like one parsed from a string.
        if (!ReferenceEquals(leaf, value) && leaf is List<object?> splitValues && splitValues.Count > options.ListLimit)
            leaf = OverflowCommaList(splitValues, options, budget);

        for (var i = chain.Count - 1; i >= 0; i--)
        {
            var root = chain[i];
            object? obj;

            if (root == "[]")
            {
                // If list parsing is disabled, do not create lists.
                if (!options.ParseLists)
                {
                    // Degrade to a map: treat the first element as index "0".
                    obj = new Dictionary<object, object?> { ["0"] = leaf };
                }
                else if (Utils.IsOverflow(leaf))
                    obj = leaf;
                // Combining built this list for this key and nothing else holds it, so it needs no second copy.
                else if (leaf is List<object?> built && budget?.IsCombined(built) == true)
                    obj = built;
                else
                {
                    obj = ShouldCreateEmptyList(options, leaf)
                        ? new List<object?>()
                        : Utils.CombineWithLimit(new List<object?>(), leaf, options);
                    // A list is copied here, however long merging has made it.
                    if (Utils.IsListLike(leaf))
                    {
                        budget?.Spend(MergeBudget.SizeOf(obj));
                        // The next `[]` segment can take this copy as it is.
                        if (i > 0 && chain[i - 1] == "[]")
                            budget?.Combined(obj);
                    }
                }
            }
            else
            {
                // Unwrap [ ... ] and (optionally) decode %2E -> .
#if NETSTANDARD2_0
                var cleanRoot = root.StartsWith("[", StringComparison.Ordinal) &&
                                root.EndsWith("]", StringComparison.Ordinal)
                    ? root.Substring(1, root.Length - 2)
                    : root;
#else
                var cleanRoot = root.StartsWith('[') && root.EndsWith(']') ? root[1..^1] : root;
#endif

#if NETSTANDARD2_0
                var decodedRoot = options.DecodeDotInKeys &&
                              cleanRoot.IndexOf("%2E", StringComparison.OrdinalIgnoreCase) >= 0
                    ? ReplaceOrdinalIgnoreCase(cleanRoot, "%2E", ".")
                    : cleanRoot;
#else
                var decodedRoot = options.DecodeDotInKeys &&
                              cleanRoot.Contains("%2E", StringComparison.OrdinalIgnoreCase)
                    ? cleanRoot.Replace("%2E", ".", StringComparison.OrdinalIgnoreCase)
                    : cleanRoot;
#endif

                // A bracketed canonical index like "[1]" addresses a list element.
                var index = -1L;
                var isListIndex =
                    options.ParseLists
                    && root != decodedRoot
                    && Utils.TryParseCanonicalIndex(decodedRoot, out index);

                if (!options.ParseLists && decodedRoot.Length == 0)
                    obj = new Dictionary<object, object?> { ["0"] = leaf };
                else if (isListIndex && index < options.ListLimit)
                {
                    // Build a sparse list up to index; Undefined marks the holes.
                    if (sparseSingle)
                        obj = new SparseList(index, leaf);
                    else
                    {
                        var size = (int)index + 1;
                        var list = new List<object?>(size);
                        for (var j = 0; j < size; j++)
                            list.Add(j == index ? leaf : Undefined.Instance);
                        obj = list;
                    }
                }
                else if (isListIndex && options.ThrowOnLimitExceeded)
                    throw Utils.CreateListLimitExceededException(options.ListLimit);
                else if (isListIndex)
                    obj = Utils.MarkOverflow(new Dictionary<object, object?> { [decodedRoot] = leaf }, index);
                else
                    obj = new Dictionary<object, object?> { [decodedRoot] = leaf };
            }

            leaf = obj;
        }

        return leaf;
    }

    /// <summary>
    ///     The length of the existing list a structured <c>X[]</c> value joins, for the strict list-limit check
    ///     (Decision D10).
    /// </summary>
    /// <remarks>
    ///     qs 6.17.1 reads <c>val[chain.slice(0, -1).join('')].length</c> when the value is an array. Only a
    ///     canonical index into the list is honoured: a list element counts its elements, including holes, and a
    ///     string element counts its UTF-16 code units, the way a JavaScript <c>length</c> would. Anything else
    ///     counts as 0.
    /// </remarks>
    private static int StructuredListLength(
        List<string> chain,
        object? value,
        Dictionary<List<object?>, SparseList>? promotedLists = null
    )
    {
        if (chain.Count < 2 || value is not IList<object?> list ||
#if NETSTANDARD2_0
            chain[chain.Count - 1] != "[]"
#else
            chain[^1] != "[]"
#endif
           )
            return 0;

        var parentKey = chain.Count == 2 ? chain[0] : string.Concat(chain.GetRange(0, chain.Count - 1));
        if (!Utils.TryParseCanonicalIndex(parentKey, out var index) || index >= list.Count)
            return 0;

        return Utils.ResolvePromoted(list[(int)index], promotedLists) switch
        {
            IList<object?> element => element.Count,
            string s => s.Length,
            _ => 0
        };
    }

    /// <summary>
    ///     Parses a key and its associated value into an object, handling nested structures and lists.
    /// </summary>
    /// <param name="givenKey">The key to parse, which may contain nested structures.</param>
    /// <param name="value">The value associated with the key.</param>
    /// <param name="options">The decoding options that affect how the key-value pair is parsed.</param>
    /// <param name="valuesParsed">Indicates whether the values have already been parsed.</param>
    /// <param name="sparseSingle">Whether a key such as <c>a[5000]</c> parses to a <see cref="SparseList" /> (for
    ///     <c>Qs.Decode</c>, which merges or compacts it) instead of a list filled with holes.</param>
    /// <param name="promotedLists">Optional map of dense lists promoted to origin-backed sparse lists.</param>
    /// <param name="budget">The merge limit that a copy of a list counts against.</param>
    /// <returns>The resulting object after parsing the key-value pair.</returns>
    internal static object? ParseKeys(
        string? givenKey,
        object? value,
        DecodeOptions options,
        bool valuesParsed,
        bool sparseSingle = false,
        Dictionary<List<object?>, SparseList>? promotedLists = null,
        MergeBudget? budget = null
    )
    {
        if (string.IsNullOrEmpty(givenKey))
            return null;

        var segments = SplitKeyIntoSegments(
            givenKey!,
            options.AllowDots,
            options.Depth,
            options.StrictDepth
        );

        return ParseObject(segments, value, options, valuesParsed, sparseSingle, promotedLists, budget);
    }

    /// <summary>
    ///     Convert top-level dot segments into bracket groups, preserving dots inside brackets
    ///     and ignoring degenerate segments (leading/trailing/double dots).
    ///     Examples:
    ///     "user.email.name" -> "user[email][name]"
    ///     "a[b].c"          -> "a[b][c]" (dot outside brackets)
    ///     "a[.].c"          -> remains "a[.][c]" (dot inside brackets is preserved)
    ///     - double dots: the first dot is preserved literally ("a..b" → "a.[b]")
    ///     - trailing dot: preserved literally ("a." → "a.")
    ///     - ".[": the dot is preserved literally ("a.[b]" → "a.[b]")
    /// </summary>
    private static string DotToBracketTopLevel(string key)
    {
        if (string.IsNullOrEmpty(key) ||
#if NETSTANDARD2_0
            key.IndexOf('.') < 0
#else
            !key.Contains('.')
#endif
           )
            return key;

        var sb = new StringBuilder(key.Length + 4);
        var depth = 0;

        for (var i = 0; i < key.Length; i++)
        {
            var ch = key[i];
            switch (ch)
            {
                case '[':
                    depth++;
                    sb.Append(ch);
                    break;
                case ']':
                    if (depth > 0) depth--;
                    sb.Append(ch);
                    break;
                case '.' when depth == 0:
                    var hasNext = i + 1 < key.Length;
                    var nextCh = hasNext ? key[i + 1] : '\0';

                    if (!hasNext || nextCh is '.' or '[')
                        // Trailing dot, first of a double dot, or a dot before '[': preserve the literal dot.
                        sb.Append('.');
                    else
                    {
                        // Normal split: convert the token after the dot into a bracket segment.
                        var j = i + 1;
                        while (j < key.Length && key[j] != '.' && key[j] != '[') j++;
                        sb.Append('[').Append(key, i + 1, j - (i + 1)).Append(']');
                        i = j - 1; // continue from the delimiter we stopped at
                    }

                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    ///     Splits a key into segments based on brackets and dots, handling depth and strictness.
    ///     Unterminated bracket groups are treated as a single opaque remainder and do not trigger strictDepth overflows.
    /// </summary>
    /// <param name="originalKey">The original key to split.</param>
    /// <param name="allowDots">Whether to allow dots in the key.</param>
    /// <param name="maxDepth">The maximum depth for splitting.</param>
    /// <param name="strictDepth">Whether to enforce strict depth limits.</param>
    /// <returns>A list of segments derived from the original key.</returns>
    /// <exception cref="InvalidOperationException">If the depth exceeds maxDepth and strictDepth is true.</exception>
    internal static List<string> SplitKeyIntoSegments(
        string originalKey,
        bool allowDots,
        int maxDepth,
        bool strictDepth
    )
    {
        var key = allowDots ? DotToBracketTopLevel(originalKey) : originalKey;

        // Depth 0 keeps the whole (dot-converted) key as one segment and never throws.
        if (maxDepth <= 0)
            return [key];

        var segments = new List<string>();

        var first = key.IndexOf('[');
#if NETSTANDARD2_0
        var parent = first >= 0 ? key.Substring(0, first) : key;
#else
        var parent = first >= 0 ? key[..first] : key;
#endif
        if (parent.Length > 0)
            segments.Add(parent);

        var open = first;
        var depth = 0;
        while (open >= 0 && depth < maxDepth)
        {
            var level = 1;
            var i = open + 1;
            var close = -1;
            while (i < key.Length)
            {
                var ch = key[i];
                if (ch == '[')
                    level++;
                else if (ch == ']')
                {
                    level--;
                    if (level == 0)
                    {
                        close = i;
                        break;
                    }
                }

                i++;
            }

            if (close < 0)
            {
                // Unterminated group: wrap the raw remainder in one bracket pair so it stays a single literal
                // segment ("[[]b" -> "[[[]b]"). This is not a depth overflow, so strictDepth does not apply.
#if NETSTANDARD2_0
                segments.Add("[" + key.Substring(open) + "]");
#else
                segments.Add("[" + key[open..] + "]");
#endif
                return segments;
            }
#if NETSTANDARD2_0
            segments.Add(key.Substring(open, close + 1 - open)); // balanced group, e.g. "[b[c]]"
#else
            segments.Add(key[open..(close + 1)]); // balanced group, e.g. "[b[c]]"
#endif
            depth++;
            open = key.IndexOf('[', close + 1);
        }

        if (open < 0)
            // qs ignores text after the final balanced bracket group (for example, "a[b]extra").
            return segments;

        if (strictDepth)
            throw new InvalidOperationException(
                $"Input depth exceeded depth option of {maxDepth} and strictDepth is true"
            );

        // Keep the remainder past the depth limit as one segment, wrapped once: "[c][d]" -> "[[c][d]]".
#if NETSTANDARD2_0
        segments.Add("[" + key.Substring(open) + "]");
#else
        segments.Add("[" + key[open..] + "]");
#endif
        return segments;
    }

#if NETSTANDARD2_0
    /// <summary>
    ///     Efficient case-insensitive ordinal string replace for NETSTANDARD2_0 (no regex, no allocations beyond matches)
    /// </summary>
    /// <param name="input"></param>
    /// <param name="oldValue"></param>
    /// <param name="newValue"></param>
    /// <returns></returns>
    private static string ReplaceOrdinalIgnoreCase(string input, string oldValue, string newValue)
    {
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(oldValue))
            return input;

        var startIndex = 0;
        StringBuilder? sb = null;
        while (true)
        {
            var idx = input.IndexOf(oldValue, startIndex, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                if (sb == null) return input;
                sb.Append(input, startIndex, input.Length - startIndex);
                return sb.ToString();
            }

            sb ??= new StringBuilder(input.Length);
            sb.Append(input, startIndex, idx - startIndex);
            sb.Append(newValue);
            startIndex = idx + oldValue.Length;
        }
    }
#endif

    /// <summary>
    ///     Determines whether an empty list should be materialized for a trailing <c>[]</c> segment.
    /// </summary>
    /// <param name="options">Active decode options.</param>
    /// <param name="leaf">The computed leaf value for the segment.</param>
    /// <returns><see langword="true" /> if an empty list should be produced; otherwise <see langword="false" />.</returns>
    private static bool ShouldCreateEmptyList(DecodeOptions options, object? leaf)
    {
        if (!options.AllowEmptyLists)
            return false;

        if (leaf?.Equals("") == true)
            return true;

        return options.StrictNullHandling && leaf == null;
    }
}
