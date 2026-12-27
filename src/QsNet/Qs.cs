#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Globalization;
using System.Text;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Decoder = QsNet.Internal.Decoder;
using Encoder = QsNet.Internal.Encoder;

namespace QsNet;

/// <summary>
///     Provides static methods for encoding and decoding query strings and dictionaries.
///     Supports conversion between query strings and Dictionary&lt;string, object?&gt; objects
///     with configurable parsing and encoding options.
/// </summary>
public static class Qs
{
    /// <summary>
    ///     Decode a query string, dictionary, or key-value sequence into a Dictionary&lt;string, object?&gt;.
    /// </summary>
    /// <param name="input">The query string, dictionary, or key-value sequence to decode</param>
    /// <param name="options">Optional decoder settings</param>
    /// <returns>The decoded Dictionary&lt;string, object?&gt;.</returns>
    /// <exception cref="ArgumentException">If the input is not a string, dictionary, or key-value sequence</exception>
    /// <exception cref="InvalidOperationException">
    ///     If limits are exceeded and ThrowOnLimitExceeded is true, or, whatever ThrowOnLimitExceeded says, if the
    ///     input holds one container in several places and merging visits too many entries.
    /// </exception>
    /// <remarks>
    ///     A custom decoder can return one list, map or set for several values, and object input can hold one in
    ///     several places. For such input, decode counts the entries it reads, copies or scans while it combines
    ///     repeated keys and merges values, and those that the own comparer of a set may read, and stops past 100,000,
    ///     or ten times the size of the input if that is more.
    ///     The size is the length of the top-level keys, plus the entries of each container the caller or the decoder
    ///     gave, counted once, plus each value of a query string, or the items that comma values of object or pair
    ///     input split into. A container counts with the entries it has when it is first measured, a sequence that is
    ///     no collection once a merge reads it, and until a query string is parsed each key is taken to be no longer than
    ///     it is there and later values are not counted, so a custom decoder that returns another large container late,
    ///     adds to one it has returned, or returns longer keys, can be stopped below ten times the size.
    /// </remarks>
    public static Dictionary<string, object?> Decode(object? input, DecodeOptions? options = null)
    {
        var opts = options ?? new DecodeOptions();
        opts.Validate();

        if (
            input is not string
            and not IDictionary
            and not IEnumerable<KeyValuePair<string?, object?>>
            and not null
        )
            throw new ArgumentException(
                "The input must be a string, IDictionary, or IEnumerable<KeyValuePair<string?, object?>>."
            );

        if (input is null or string { Length: 0 } or IDictionary { Count: 0 })
            return [];

        // Only a custom decoder or object input can put one container in several places.
        var budget = input is string && !opts.HasCustomDecoder ? null : new MergeBudget();
        // parse the raw pairs (string-keyed)
        var tempObj = input switch
        {
            string qs => Decoder.ParseQueryStringValues(qs, opts, budget),
            IEnumerable<KeyValuePair<string?, object?>> gen => ConvertEnumerableKeyValueInput(gen, opts, budget!),
            // Merging updates containers in place, so work on a copy of the caller's containers.
            IDictionary dict => new InputCopier(budget: budget).CopyRoot(dict),
            _ => []
        };

        var decodeFromString = input is string;

        if (tempObj.Count == 0)
            return [];

        if (budget is not null)
            CompleteInputSize(budget, tempObj, opts, decodeFromString);

        var structuredScan = StructuredKeyScan.Empty;
        if (decodeFromString)
        {
            structuredScan = ScanStructuredKeys(tempObj, opts);
            if (!structuredScan.HasAnyStructuredSyntax)
            {
                var flatObj = new Dictionary<object, object?>(tempObj.Count);
                foreach (var kv in InJavaScriptKeyOrder(tempObj))
                    flatObj[kv.Key] = kv.Value;

                var compactedFlat = Utils.Compact(flatObj, opts.AllowSparseLists);
                return Utils.ToStringKeyDeepNonRecursive(compactedFlat, budget);
            }
        }

        // keep internal work in object-keyed maps
        var obj = new Dictionary<object, object?>(tempObj.Count);
        // Structured input, or containers from a custom decoder, can hold cycles; skip a merge pair that is
        // already in progress (Decision D6).
        var activePairs = decodeFromString && !opts.HasCustomDecoder ? null : new HashSet<ContainerPair>();
        Dictionary<List<object?>, SparseList>? promotedLists = null;
        foreach (var kv in InJavaScriptKeyOrder(tempObj))
        {
            var key = kv.Key;
            var value = kv.Value;

            if (
                decodeFromString
                && !structuredScan.ContainsStructuredKey(key)
                && !structuredScan.ContainsStructuredRoot(key)
            )
            {
                obj[key] = obj.TryGetValue(key, out var existing)
                    ? Utils.Merge(existing, value, opts, activePairs, ref promotedLists, budget)
                    : value;

                continue;
            }

            // Index keys give sparse lists, which cost what they hold until Compact makes ordinary lists of them.
            var parsed = Decoder.ParseKeys(key, value, opts, decodeFromString, true, promotedLists, budget);

            if (parsed is null)
                continue;

            obj = NormalizeObjectMap(Utils.Merge(obj, parsed, opts, activePairs, ref promotedLists, budget));
        }

        // compact (still object-keyed), then convert the whole tree to string-keyed
        return Utils.ToStringKeyDeepNonRecursive(
            Utils.Compact(obj, opts.AllowSparseLists, promotedLists),
            budget
        );
    }

    /// <summary>
    ///     Enumerates the pairs in the order JavaScript visits an object's keys: array-index keys
    ///     (canonical decimals up to <c>2^32 - 2</c>) in ascending order, then the others in insertion order.
    ///     qs merges its parsed pairs in that order, which decides the order of colliding values
    ///     (<c>[0]=a&amp;0=b</c> decodes to <c>{ "0": ["b", "a"] }</c>).
    /// </summary>
    private static IEnumerable<KeyValuePair<string, object?>> InJavaScriptKeyOrder(Dictionary<string, object?> pairs)
    {
        List<(uint Index, KeyValuePair<string, object?> Pair)>? indexed = null;
        foreach (var pair in pairs)
            if (Utils.TryParseArrayIndex(pair.Key, out var index))
            {
                indexed ??= [];
                indexed.Add((index, pair));
            }

        if (indexed is null)
            return pairs;

        indexed.Sort((a, b) => a.Index.CompareTo(b.Index));
        var ordered = new List<KeyValuePair<string, object?>>(pairs.Count);
        foreach (var (_, pair) in indexed)
            ordered.Add(pair);
        foreach (var pair in pairs)
            if (!Utils.TryParseArrayIndex(pair.Key, out _))
                ordered.Add(pair);
        return ordered;
    }

    private static Dictionary<object, object?> NormalizeObjectMap(object? merged) =>
        merged switch
        {
            Dictionary<object, object?> d => d,
            IDictionary id => Utils.ToObjectKeyedDictionary(id),
            _ => throw new InvalidOperationException(
                $"NormalizeObjectMap expected a dictionary but received {merged?.GetType().FullName ?? "null"}."
            )
        };

    private static StructuredKeyScan ScanStructuredKeys(
        Dictionary<string, object?> tempObj,
        DecodeOptions options
    )
    {
        if (tempObj.Count == 0)
            return StructuredKeyScan.Empty;

        HashSet<string>? structuredRoots = null;
        HashSet<string>? structuredKeys = null;
        var allowDots = options.AllowDots;

        foreach (var key in tempObj.Keys)
        {
            var splitAt = FirstStructuredSplitIndex(key, allowDots);
            if (splitAt < 0)
                continue;

            structuredRoots ??= new HashSet<string>(StringComparer.Ordinal);
            structuredKeys ??= new HashSet<string>(StringComparer.Ordinal);
            structuredKeys.Add(key);

            structuredRoots.Add(splitAt == 0 ? LeadingStructuredRoot(key, options) : key.Substring(0, splitAt));
        }

        return structuredKeys is null
            ? StructuredKeyScan.Empty
            : new StructuredKeyScan(true, structuredRoots, structuredKeys);
    }

    private static int FirstStructuredSplitIndex(string key, bool allowDots)
    {
        var splitAt = key.IndexOf('[');
        if (!allowDots)
            return splitAt;

        var dotIndex = key.IndexOf('.');
        if (dotIndex >= 0 && (splitAt < 0 || dotIndex < splitAt))
            splitAt = dotIndex;

#if NETSTANDARD2_0
        if (key.IndexOf('%') < 0)
#else
        if (!key.Contains('%'))
#endif
            return splitAt;

        var upper = key.IndexOf("%2E", StringComparison.Ordinal);
        var lower = key.IndexOf("%2e", StringComparison.Ordinal);
        var encodedDotIndex = upper >= 0
            ? lower >= 0 ? Math.Min(upper, lower) : upper
            : lower;

        if (encodedDotIndex >= 0 && (splitAt < 0 || encodedDotIndex < splitAt))
            splitAt = encodedDotIndex;

        return splitAt;
    }

    private static string LeadingStructuredRoot(string key, DecodeOptions options)
    {
        var segments = Decoder.SplitKeyIntoSegments(
            key,
            options.AllowDots,
            options.Depth,
            options.StrictDepth
        );

        if (segments.Count == 0)
            return key;

        var first = segments[0];
        if (first.Length == 0 || first[0] != '[')
            return first;

        var last = first.LastIndexOf(']');
        var cleanRoot = last > 0 ? first.Substring(1, last - 1) : first.Substring(1);
        // An empty cleanRoot comes from "[]"; treat it as array index 0 for root lookups.
        return cleanRoot.Length == 0 ? "0" : cleanRoot;
    }

    // The size of the input is now known: its containers have been measured, and here its keys and split values. What
    // was copied while it was read is checked against the limit that gives.
    private static void CompleteInputSize(
        MergeBudget budget,
        Dictionary<string, object?> tempObj,
        DecodeOptions options,
        bool decodeFromString
    )
    {
        var keyLength = 0L;
        foreach (var key in tempObj.Keys)
            keyLength += key.Length;
        budget.KeyLength = keyLength;

        // A string value of object or pair input is split at its commas into items, which are part of its size. The
        // value of an empty key is dropped instead.
        budget.CommaItems = 0;
        if (!decodeFromString && options.Comma && budget.Shared)
        {
            var known = new Dictionary<string, long>(Internal.ReferenceEqualityComparer.Instance);
            foreach (var kv in tempObj)
                if (kv.Key.Length > 0)
                    budget.CommaItems += ItemsOf(kv.Value, known);
        }

        budget.Check();
    }

    private static long ItemsOfAll(List<(string RawKey, string DecodedKey, object? Value)> pairs)
    {
        var known = new Dictionary<string, long>(Internal.ReferenceEqualityComparer.Instance);
        var all = 0L;
        foreach (var (_, _, value) in pairs)
            all += ItemsOf(value, known);
        return all;
    }

    // How many items a string value of object or pair input is split into at its commas, or 0 if it has none. A string
    // that several keys share counts for each of them, but is read once: `known` holds what was read.
    private static long ItemsOf(object? value, Dictionary<string, long> known)
    {
        if (value is not string text)
            return 0;
        if (known.TryGetValue(text, out var items))
            return items;

        for (var at = text.IndexOf(','); at >= 0; at = text.IndexOf(',', at + 1))
            items++;
        if (items > 0)
            items++;
        known[text] = items;
        return items;
    }

    /// <summary>
    ///     Converts enumerable key/value input into a temporary decoded map while applying duplicate-key
    ///     handling on decoded key tokens.
    /// </summary>
    /// <param name="input">The source key/value sequence.</param>
    /// <param name="options">Decode options controlling duplicate and key-normalization behavior.</param>
    /// <param name="budget">The merge limit of this decode, given the size of the input.</param>
    /// <returns>A string-keyed map ready for the parse/merge phase.</returns>
    private static Dictionary<string, object?> ConvertEnumerableKeyValueInput(
        IEnumerable<KeyValuePair<string?, object?>> input,
        DecodeOptions options,
        MergeBudget budget
    )
    {
        // Read every pair first, then copy: a sequence may yield the same container more than once and change
        // it in between, and like qs reading an object, every place that holds it sees its final contents.
        var pairs = new List<(string RawKey, string DecodedKey, object? Value)>();
        foreach (var kv in input)
        {
            var rawKey = kv.Key ?? string.Empty;
            if (rawKey.Length == 0)
                continue;

            var decodedKey = options.DecodeKey(rawKey, options.Charset) ?? string.Empty;
            if (decodedKey.Length != 0)
                pairs.Add((rawKey, decodedKey, kv.Value));
        }

        var result = new Dictionary<string, object?>();
        // Decoded key token -> representative raw key stored in `result`.
        // We only bucket duplicates; ParseKeys should still receive raw keys so merge semantics stay intact.
        var decodedKeyBuckets = new Dictionary<string, string>();
        budget.Entries += pairs.Count;
        // One copier for every pair, so values shared between pairs stay shared in the copy. All are copied before
        // any are combined, so the combining knows what the input holds and how large it is.
        var copier = new InputCopier(budget: budget);
        for (var i = 0; i < pairs.Count; i++)
        {
            var (rawKey, decodedKey, rawValue) = pairs[i];
            pairs[i] = (rawKey, decodedKey, copier.Copy(rawValue));
            // Until the keys are known, the merge limit allows for all of them, as for a query.
            budget.KeyLength += rawKey.Length;
        }

        // Until the values that combining leaves are known, the merge limit allows for the items of all of them.
        if (options.Comma)
            budget.MayCommaItems = () => ItemsOfAll(pairs);

        // Containers a repeated key's combine created, so the next repeat appends instead of copying.
        Dictionary<string, object>? ownedContainers = null;
        foreach (var (rawKey, decodedKey, value) in pairs)
        {
            if (!decodedKeyBuckets.TryGetValue(decodedKey, out var bucketKey))
            {
                decodedKeyBuckets[decodedKey] = rawKey;
                result[rawKey] = value;
                continue;
            }

            var existing = result[bucketKey];
            var isBracketArrayKey = decodedKey.EndsWith("[]", StringComparison.Ordinal);
            switch (options.Duplicates)
            {
                case Duplicates.Combine:
                case Duplicates.First when isBracketArrayKey:
                case Duplicates.Last when isBracketArrayKey:
                    result[bucketKey] =
                        Decoder.CombineDuplicate(bucketKey, existing, value, options, ref ownedContainers, budget);
                    break;
                case Duplicates.Last:
                    result[bucketKey] = value;
                    ownedContainers?.Remove(bucketKey);
                    break;
                case Duplicates.First:
                default:
                    break;
            }
        }

        budget.MayCommaItems = null;
        return result;
    }

    /// <summary>
    ///     Encode a Dictionary or IEnumerable into a query string.
    /// </summary>
    /// <param name="data">The data to encode</param>
    /// <param name="options">Optional encoder settings</param>
    /// <returns>The encoded query string</returns>
    /// <exception cref="InvalidOperationException">Thrown when options/limits are violated during encoding</exception>
    public static string Encode(object? data, EncodeOptions? options = null)
    {
        var opts = options ?? new EncodeOptions();
        opts.Validate();

        if (data is null)
            return string.Empty;

        // Map/Iterable → Dictionary<string, object?>
        Dictionary<string, object?> obj = data switch
        {
            Dictionary<string, object?> dict => dict,
            IDictionary<string, object?> genericDict => new Dictionary<string, object?>(genericDict),
            IDictionary map => Utils.ConvertDictionaryToStringKeyed(map),
            _ when GenericDictionary.Of(data) is { } generic =>
                Utils.ConvertDictionaryToStringKeyed(generic.Copy(data)),
            IEnumerable en and not string => CreateIndexDictionary(en),
            _ => []
        };

        if (obj.Count == 0)
            return string.Empty;

        // Optional top-level filter: function can replace the object; iterable can supply key order
        List<object?>? objKeys = null;
        switch (opts.Filter)
        {
            case FunctionFilter ff:
                try
                {
                    var filtered = ff.Function(string.Empty, obj);
                    obj = filtered switch
                    {
                        IDictionary<string, object?> genericFiltered => new Dictionary<string, object?>(genericFiltered),
                        IDictionary m => Utils.ConvertDictionaryToStringKeyed(m),
                        _ when GenericDictionary.Of(filtered) is { } generic =>
                            Utils.ConvertDictionaryToStringKeyed(generic.Copy(filtered!)),
                        _ => obj
                    };
                }
                catch
                {
                    // swallow filter exceptions and continue with unfiltered object
                }

                break;

            case IterableFilter wl:
                objKeys = wl.Iterable is ICollection collection
                    ? new List<object?>(collection.Count)
                    : [];

                foreach (var item in wl.Iterable)
                    objKeys.Add(item);

                break;
        }

        // Default keys if filter didn't provide
        objKeys ??= [with(obj.Count), .. obj.Keys];

        // Optional sort
        var filter = opts.Filter;
        if (opts.Sort != null)
        {
            Utils.StableSort(objKeys, opts.Sort);
            // Like qs, nested levels take their key order from the sorted copy of an iterable filter,
            // which never reorders the caller's collection.
            if (filter is IterableFilter)
                filter = new IterableFilter(objKeys);
        }

        var isCommaFormat = opts.ListFormat == ListFormat.Comma;
        var commaRoundTrip = isCommaFormat && opts.CommaRoundTrip == true;
        var commaCompactNulls = isCommaFormat && opts.CommaCompactNulls;
        ValueEncoder? valueEncoder = opts.Encode ? opts.GetEncoder : null;

        // Stream final output into a single builder to avoid intermediate joins/copies.
        var sb = new StringBuilder(objKeys.Count * 8 + 16);
        if (opts.AddQueryPrefix)
            sb.Append('?');

        var wroteSentinel = false;
        if (opts.CharsetSentinel)
        {
            // Charset is validated to UTF-8/Latin1 in EncodeOptions.Validate.
            sb.Append(opts.Charset.CodePage == 28591 ? Sentinel.Iso.GetEncoded() : Sentinel.Charset.GetEncoded());
            wroteSentinel = true;
        }

        var wroteBodyPart = false;
        var hasBody = false;

        for (var i = 0; i < objKeys.Count; i++)
        {
            var keyObj = objKeys[i];

            if (keyObj is not string key)
                continue;

            var hasKey = obj.TryGetValue(key, out var value);

            if (!hasKey && opts.SkipNulls)
                continue;
            if (value is null && opts.SkipNulls)
                continue;

            var encoded = Encoder.Encode(
                value,
                !hasKey,
                // Isolate side-channel state per top-level key; sibling references are not cycles.
                new SideChannelFrame(),
                opts.EncodeDotInKeys ? KeyPathNode.ReplaceDots(key) : key,
                opts.ListFormat.GetValueOrDefault().GetGenerator(),
                commaRoundTrip,
                commaCompactNulls,
                opts.AllowEmptyLists,
                opts.StrictNullHandling,
                opts.SkipNulls,
                opts.EncodeDotInKeys,
                valueEncoder,
                opts.GetDateSerializer,
                opts.Sort,
                filter,
                opts.AllowDots,
                opts.Format,
                opts.Formatter,
                opts.EncodeValuesOnly,
                opts.Charset,
                opts.AddQueryPrefix,
                opts.Depth
            );

            switch (encoded)
            {
                case IEnumerable en and not string:
                    foreach (var p in en)
                        if (p is not null)
                            AppendBodyPart(p.ToString() ?? string.Empty);
                    break;
                case string s:
                    AppendBodyPart(s);
                    break;
            }
        }

        // Like qs, a charset sentinel (or `?`) is only output when the joined pairs are not empty.
        return hasBody ? sb.ToString() : string.Empty;

        void AppendBodyPart(string part)
        {
            if (wroteBodyPart || wroteSentinel)
                sb.Append(opts.Delimiter);

            // Empty pairs (a strict-null empty key) are joined like any other; a lone one leaves no body.
            hasBody |= part.Length > 0 || wroteBodyPart && opts.Delimiter.Length > 0;
            sb.Append(part);
            wroteBodyPart = true;
        }

        static Dictionary<string, object?> CreateIndexDictionary(IEnumerable en)
        {
            var dict = new Dictionary<string, object?>(
                en is ICollection col ? col.Count : 0
            );
            var i = 0;
            foreach (var v in en)
                dict.Add(i++.ToString(CultureInfo.InvariantCulture), v);
            return dict;
        }
    }
}
