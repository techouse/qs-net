#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Text;
using QsNet.Models;

namespace QsNet.Internal;

// S2333 sees one file at a time; Decoder is split across the Decoder*.cs files.
#pragma warning disable S2333
internal static partial class Decoder
#pragma warning restore S2333
{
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
