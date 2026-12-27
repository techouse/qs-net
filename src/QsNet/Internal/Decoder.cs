#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Runtime.CompilerServices;
using System.Text;
using QsNet.Enums;
using QsNet.Models;

namespace QsNet.Internal;

/// <summary>
///     A helper class for decoding query strings into structured data.
/// </summary>
// S2333 sees one file at a time; Decoder is split across the Decoder*.cs files.
#pragma warning disable S2333
internal static partial class Decoder
#pragma warning restore S2333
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
}
