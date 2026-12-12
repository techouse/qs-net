#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using QsNet.Constants;
using QsNet.Enums;
using QsNet.Models;

namespace QsNet.Internal;

/// <summary>
///     A collection of utility methods used by the library.
/// </summary>
internal static partial class Utils
{
    /// <summary>
    ///     The maximum length of a segment to encode in a single pass.
    /// </summary>
    private const int SegmentLimit = 1024;

    private static readonly Encoding StrictUtf8Encoding = new UTF8Encoding(false, true);

    // Regex for "%XX" percent-encoded bytes.
#if NETSTANDARD2_0
    private static readonly Regex MyRegexInstance = new("%[0-9a-f]{2}", RegexOptions.IgnoreCase);

    /// <summary>
    ///     Returns the compiled percent-escape matcher.
    /// </summary>
    /// <returns>A regex matching <c>%XX</c> escape sequences.</returns>
    private static Regex MyRegex() => MyRegexInstance;
#else
    /// <summary>
    ///     Returns the generated percent-escape matcher.
    /// </summary>
    /// <returns>A regex matching <c>%XX</c> escape sequences.</returns>
    [GeneratedRegex("%[0-9a-f]{2}", RegexOptions.IgnoreCase, "en-GB")]
    private static partial Regex MyRegex();
#endif

    /// <summary>
    ///     A C# representation of the deprecated JavaScript escape function.
    /// </summary>
    /// <param name="str">The string to escape</param>
    /// <param name="format">The format to use</param>
    /// <returns>The escaped string</returns>
    [Obsolete("Use Uri.EscapeDataString instead")]
    public static string Escape(string str, Format format = Format.Rfc3986)
    {
        var sb = new StringBuilder(str.Length * 2);
        foreach (var t in str)
        {
            var c = (int)t;

            if (
                c is >= 0x30 and <= 0x39
                || c is >= 0x41 and <= 0x5A
                || c is >= 0x61 and <= 0x7A
                || c == 0x40
                || c == 0x2A
                || c == 0x5F
                || c == 0x2B
                || c == 0x2D
                || c == 0x2E
                || c == 0x2F
                || (format == Format.Rfc1738 && c is 0x28 or 0x29)
            )
                sb.Append(t);
            else if (c < 256)
                sb.Append('%').Append(c.ToString("X2", CultureInfo.InvariantCulture));
            else
                sb.Append("%u").Append(c.ToString("X4", CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }

    /// <summary>
    ///     A C# representation of the deprecated JavaScript unescape function.
    /// </summary>
    /// <param name="str">The string to unescape</param>
    /// <returns>The unescaped string</returns>
    [Obsolete("Use Uri.UnescapeDataString instead")]
    public static string Unescape(string str)
    {
        var sb = new StringBuilder(str.Length);
        var i = 0;
        while (i < str.Length)
        {
            var ch = str[i];
            if (ch == '%')
            {
                if (i + 1 < str.Length && str[i + 1] == 'u')
                {
#if NETSTANDARD2_0
                    if (
                        i + 6 <= str.Length &&
                        int.TryParse(
                            str.Substring(i + 2, 4),
                            NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture,
                            out var code
                        )
                    )
#else
                    if (
                        i + 6 <= str.Length &&
                        int.TryParse(
                            str.AsSpan(i + 2, 4),
                            NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture,
                            out var code
                        )
                    )
#endif
                    {
                        sb.Append((char)code);
                        i += 6;
                        continue;
                    }
                }
                else if (
                    i + 3 <= str.Length
#if NETSTANDARD2_0
                    && int.TryParse(str.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                        out var b)
#else
                    && int.TryParse(str.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b)
#endif
                )
                {
                    sb.Append((char)b);
                    i += 3;
                    continue;
                }
            }

            sb.Append(ch);
            i++;
        }

        return sb.ToString();
    }

    /// <summary>
    ///     Encodes a value into a URL-encoded string.
    /// </summary>
    /// <param name="value">The value to encode.</param>
    /// <param name="encoding">The character encoding to use for encoding. Defaults to UTF-8.</param>
    /// <param name="format">The encoding format to use. Defaults to RFC 3986.</param>
    /// <returns>The encoded string.</returns>
    public static string Encode(object? value, Encoding? encoding = null, Format? format = null)
    {
        encoding ??= Encoding.UTF8;
        format ??= Format.Rfc3986;
        var fmt = format.GetValueOrDefault();

        if (value is Undefined)
            return string.Empty;

        // Like qs utils.encode, which applies String() first: maps become "[object Object]" and sequences are
        // joined with commas.
        var str = value switch
        {
            bool boolean => boolean ? "true" : "false",
            byte[] bytes => encoding.GetString(bytes),
            _ => ToJsString(value)
        };

        if (string.IsNullOrEmpty(str))
            return string.Empty;

        var nonNullStr = str!;

        if (encoding.CodePage == 28591)
            return EncodeLatin1(nonNullStr);

        var buffer = new StringBuilder();
        var j = 0;

        while (j < nonNullStr.Length)
        {
            // Take up to SegmentLimit characters, but never split a surrogate pair across the boundary.
            var remaining = nonNullStr.Length - j;
            var segmentLen = remaining >= SegmentLimit ? SegmentLimit : remaining;

            // If the last char of this segment is a high surrogate and the next char exists and is a low surrogate,
            // shrink the segment by one so the pair is encoded together in the next iteration.
            if (
                segmentLen < remaining &&
                char.IsHighSurrogate(nonNullStr[j + segmentLen - 1]) &&
                char.IsLowSurrogate(nonNullStr[j + segmentLen])
            )
                segmentLen--; // keep the high surrogate with its low surrogate in the next chunk

            var segment = nonNullStr.Substring(j, segmentLen);

            var i = 0;
            while (i < segment.Length)
            {
                var c = (int)segment[i];

                switch (c)
                {
                    case 0x2D or 0x2E or 0x5F:
                    case 0x7E when fmt != Format.Whatwg:
                    case >= 0x30 and <= 0x39:
                    case >= 0x41 and <= 0x5A:
                    case >= 0x61 and <= 0x7A:
                    case 0x28 or 0x29 when fmt == Format.Rfc1738:
                    case 0x2A when fmt == Format.Whatwg:
                        buffer.Append(segment[i]);
                        i++;
                        continue;
                    // ASCII
                    case < 0x80:
                        buffer.Append(HexTable.Table[c]);
                        i++;
                        continue;
                    // 2 bytes
                    case < 0x800:
                        buffer.Append(HexTable.Table[0xC0 | (c >> 6)]);
                        buffer.Append(HexTable.Table[0x80 | (c & 0x3F)]);
                        i++;
                        continue;
                    case < 0xD800:
                    // 3 bytes
                    case >= 0xE000:
                        buffer.Append(HexTable.Table[0xE0 | (c >> 12)]);
                        buffer.Append(HexTable.Table[0x80 | ((c >> 6) & 0x3F)]);
                        buffer.Append(HexTable.Table[0x80 | (c & 0x3F)]);
                        i++;
                        continue;
                }

                // 4 bytes (surrogate pair) – only for a valid pair
                if (i + 1 >= segment.Length || !char.IsSurrogatePair(segment[i], segment[i + 1]))
                {
                    // A lone surrogate has no UTF-8 encoding; like URLSearchParams and TextEncoder, emit U+FFFD.
                    buffer.Append("%EF%BF%BD");
                    i++;
                    continue;
                }

                var nextC = segment[i + 1];
                var codePoint = char.ConvertToUtf32((char)c, nextC);
                buffer.Append(HexTable.Table[0xF0 | (codePoint >> 18)]);
                buffer.Append(HexTable.Table[0x80 | ((codePoint >> 12) & 0x3F)]);
                buffer.Append(HexTable.Table[0x80 | ((codePoint >> 6) & 0x3F)]);
                buffer.Append(HexTable.Table[0x80 | (codePoint & 0x3F)]);
                i += 2; // Skip the next character as it's part of the surrogate pair
            }

            j += segment.Length; // advance by the actual processed count
        }

        return buffer.ToString();
    }

    /// <summary>
    ///     Encodes a string for ISO-8859-1 like qs <c>utils.encode</c>: JavaScript <c>escape</c> for the code units
    ///     below 256 (so parentheses are escaped in every format), one decimal numeric entity per code point above
    ///     them, U+FFFD for a lone surrogate, and <c>+</c> written as <c>%2B</c> because a literal <c>+</c> decodes
    ///     back to a space.
    /// </summary>
    private static string EncodeLatin1(string str)
    {
        var sb = new StringBuilder(str.Length + 16);
        for (var i = 0; i < str.Length; i++)
        {
            var c = (int)str[i];
            switch (c)
            {
                case >= 0x30 and <= 0x39:
                case >= 0x41 and <= 0x5A:
                case >= 0x61 and <= 0x7A:
                case 0x40 or 0x2A or 0x5F or 0x2D or 0x2E or 0x2F:
                    sb.Append((char)c);
                    continue;
                case < 0x100:
                    sb.Append(HexTable.Table[c]);
                    continue;
            }

            int codePoint;
            if (char.IsHighSurrogate((char)c) && i + 1 < str.Length && char.IsLowSurrogate(str[i + 1]))
            {
                codePoint = char.ConvertToUtf32((char)c, str[i + 1]);
                i++;
            }
            else
                // A lone surrogate is not a character; write U+FFFD, as browsers do.
                codePoint = c is >= 0xD800 and <= 0xDFFF ? 0xFFFD : c;

            sb.Append("%26%23").Append(codePoint.ToString(CultureInfo.InvariantCulture)).Append("%3B");
        }

        return sb.ToString();
    }

    /// <summary>
    ///     Decodes a URL-encoded string into its original form.
    /// </summary>
    /// <param name="str">The URL-encoded string to decode.</param>
    /// <param name="encoding">The character encoding to use for decoding. Defaults to UTF-8.</param>
    /// <returns>The decoded string, or null if the input is null.</returns>
    public static string? Decode(string? str, Encoding? encoding = null)
    {
        if (str is null)
            return null;

        encoding ??= Encoding.UTF8;

#if NETSTANDARD2_0
        var hasPlus = str.IndexOf('+') >= 0;
        var hasPercent = str.IndexOf('%') >= 0;
#else
        var hasPlus = str.Contains('+');
        var hasPercent = str.Contains('%');
#endif

        if (!hasPlus && !hasPercent)
            return str;

        var strWithoutPlus = hasPlus ? str.Replace('+', ' ') : str;

        if (encoding.CodePage == 28591)
        {
            if (!hasPercent)
                return strWithoutPlus;

            return MyRegex()
                .Replace(strWithoutPlus,
#pragma warning disable CS0618
                    match => Unescape(match.Value)
#pragma warning restore CS0618
                );
        }

        if (!hasPercent)
            return strWithoutPlus;

        if (encoding.CodePage == Encoding.UTF8.CodePage)
            return DecodeUtf8OrOriginal(strWithoutPlus);

        try
        {
            return HttpUtility.UrlDecode(strWithoutPlus, encoding);
        }
        catch
        {
            return strWithoutPlus;
        }
    }

    /// <summary>
    ///     Decodes contiguous <c>%XX</c> byte runs as UTF-8 and preserves qs-style fallback behavior.
    /// </summary>
    /// <param name="str">The already plus-normalized input component.</param>
    /// <returns>
    ///     The decoded string when all percent-encoded byte runs are valid UTF-8; otherwise the original
    ///     input unchanged.
    /// </returns>
    /// <remarks>
    ///     This avoids <see cref="HttpUtility.UrlDecode(string, Encoding)" /> partially decoding malformed
    ///     sequences. When an invalid escape or invalid UTF-8 run is encountered, qs keeps the original
    ///     component verbatim, so this helper does the same.
    /// </remarks>
    private static string DecodeUtf8OrOriginal(string str)
    {
        var sb = new StringBuilder(str.Length);
        var i = 0;

        while (i < str.Length)
        {
            if (str[i] != '%')
            {
                sb.Append(str[i]);
                i++;
                continue;
            }

            var start = i;
            var byteCount = 0;
            while (i + 2 < str.Length && str[i] == '%' && IsHexDigit(str[i + 1]) && IsHexDigit(str[i + 2]))
            {
                byteCount++;
                i += 3;
            }

            if (byteCount == 0)
                // A lone '%' or non-hex escape means the component is malformed; keep it verbatim.
                return str;

            var bytes = new byte[byteCount];
            var cursor = start;
            for (var byteIndex = 0; byteIndex < byteCount; byteIndex++)
            {
                bytes[byteIndex] = (byte)((HexValue(str[cursor + 1]) << 4) | HexValue(str[cursor + 2]));
                cursor += 3;
            }

            try
            {
                sb.Append(StrictUtf8Encoding.GetString(bytes, 0, bytes.Length));
            }
            catch (DecoderFallbackException)
            {
                // Invalid UTF-8 bytes should round-trip unchanged instead of decoding partially.
                return str;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    ///     Determines whether a character is an ASCII hexadecimal digit.
    /// </summary>
    /// <param name="ch">The character to inspect.</param>
    /// <returns><see langword="true" /> when the character is in <c>0-9</c>, <c>A-F</c>, or <c>a-f</c>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsHexDigit(char ch) =>
        ch is >= '0' and <= '9'
            or >= 'A' and <= 'F'
            or >= 'a' and <= 'f';

    /// <summary>
    ///     Converts a single ASCII hexadecimal digit to its numeric value.
    /// </summary>
    /// <param name="ch">The hexadecimal digit to convert.</param>
    /// <returns>The integer value represented by <paramref name="ch" />.</returns>
    /// <remarks>
    ///     Callers are expected to validate the input with <see cref="IsHexDigit" /> first.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int HexValue(char ch) =>
        ch switch
        {
            >= '0' and <= '9' => ch - '0',
            >= 'A' and <= 'F' => ch - 'A' + 10,
            _ => ch - 'a' + 10
        };

    /// <summary>
    ///     Compact a nested Dictionary or List structure by removing all Undefined values.
    /// </summary>
    /// <param name="root">The root of the Dictionary or List structure to compact.</param>
    /// <param name="allowSparseLists">If true, allows sparse Lists (i.e., Lists with Undefined values).</param>
    /// <returns>The compacted Dictionary or List structure.</returns>
    public static Dictionary<object, object?> Compact(
        Dictionary<object, object?> root,
        bool allowSparseLists = false
    )
    {
        var stack = new Stack<object>();
        stack.Push(root);

        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance) { root };
        var convertedMaps = new Dictionary<object, Dictionary<object, object?>>(ReferenceEqualityComparer.Instance);

        while (stack.Count > 0)
        {
            var node = stack.Pop();

            switch (node)
            {
                case Dictionary<object, object?> dict:
                    {
                        var toRemove = new List<object>();
                        foreach (var kv in dict)
                            switch (kv.Value)
                            {
                                case Undefined:
                                    toRemove.Add(kv.Key);
                                    break;
                                case Dictionary<object, object?> d when visited.Add(d):
                                    stack.Push(d);
                                    break;
                                case Dictionary<string, object?> ds when visited.Add(ds):
                                    stack.Push(ds);
                                    break;
                                case SparseSingleList single:
                                    {
                                        var settled = single.ToList();
                                        dict[kv.Key] = settled;
                                        visited.Add(settled);
                                        stack.Push(settled);
                                        break;
                                    }
                                case List<object?> l when visited.Add(l):
                                    stack.Push(l);
                                    break;
                                case HashSet<object?> hs when visited.Add(hs):
                                    stack.Push(hs);
                                    break;
                                case IDictionary id:
                                    {
                                        if (convertedMaps.TryGetValue(id, out var cached))
                                        {
                                            dict[kv.Key] = cached;
                                            break;
                                        }

                                        if (!visited.Add(id))
                                            break;

                                        // Fallback for non-generic IDictionary (e.g. Hashtable)
                                        var converted = ToObjectKeyedDictionary(id);
                                        convertedMaps[id] = converted;
                                        dict[kv.Key] = converted;
                                        stack.Push(converted);
                                        break;
                                    }
                            }

                        foreach (var k in toRemove)
                            dict.Remove(k);
                        break;
                    }

                case Dictionary<string, object?> dictS:
                    {
                        // allow mixed nested maps
                        var toRemove = new List<string>();
                        foreach (var kv in dictS)
                            switch (kv.Value)
                            {
                                case Undefined:
                                    toRemove.Add(kv.Key);
                                    break;
                                case Dictionary<object, object?> d when visited.Add(d):
                                    stack.Push(d);
                                    break;
                                case Dictionary<string, object?> ds when visited.Add(ds):
                                    stack.Push(ds);
                                    break;
                                case SparseSingleList single:
                                    {
                                        var settled = single.ToList();
                                        dictS[kv.Key] = settled;
                                        visited.Add(settled);
                                        stack.Push(settled);
                                        break;
                                    }
                                case List<object?> l when visited.Add(l):
                                    stack.Push(l);
                                    break;
                                case HashSet<object?> hs when visited.Add(hs):
                                    stack.Push(hs);
                                    break;
                                case IDictionary id:
                                    if (convertedMaps.TryGetValue(id, out var cached))
                                    {
                                        dictS[kv.Key] = cached;
                                        break;
                                    }

                                    if (!visited.Add(id))
                                        break;

                                    var converted = ToObjectKeyedDictionary(id);
                                    convertedMaps[id] = converted;
                                    dictS[kv.Key] = converted;
                                    stack.Push(converted);
                                    break;
                            }

                        foreach (var k in toRemove)
                            dictS.Remove(k);
                        break;
                    }

                case HashSet<object?> set:
                    // Sets hold no holes; walk their members so nested maps and lists are compacted too.
                    foreach (var member in set)
                        if (member is Dictionary<object, object?> or Dictionary<string, object?> or List<object?>
                                or HashSet<object?> && visited.Add(member!))
                            stack.Push(member!);
                    break;

                case List<object?> list:
                    {
                        // One forward pass: removing holes one by one would shift the tail each time.
                        var write = 0;
                        for (var i = 0; i < list.Count; i++)
                        {
                            var item = list[i];
                            switch (item)
                            {
                                case Undefined:
                                    if (!allowSparseLists)
                                        continue;
                                    item = null;
                                    break;
                                case SparseSingleList single:
                                    {
                                        var settled = single.ToList();
                                        visited.Add(settled);
                                        stack.Push(settled);
                                        item = settled;
                                        break;
                                    }
                                case Dictionary<object, object?> d when visited.Add(d):
                                    stack.Push(d);
                                    break;
                                case Dictionary<string, object?> ds when visited.Add(ds):
                                    stack.Push(ds);
                                    break;
                                case List<object?> l when visited.Add(l):
                                    stack.Push(l);
                                    break;
                                case HashSet<object?> hs when visited.Add(hs):
                                    stack.Push(hs);
                                    break;
                                case IDictionary id:
                                    if (convertedMaps.TryGetValue(id, out var cached))
                                    {
                                        item = cached;
                                        break;
                                    }

                                    if (!visited.Add(id))
                                        break;

                                    var converted = ToObjectKeyedDictionary(id);
                                    convertedMaps[id] = converted;
                                    item = converted;
                                    stack.Push(converted);
                                    break;
                            }

                            list[write++] = item;
                        }

                        if (write < list.Count)
                            list.RemoveRange(write, list.Count - write);
                        break;
                    }
            }
        }

        return root;
    }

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
    ///     Applies a function to a value or each element in an IEnumerable.
    /// </summary>
    /// <param name="value">The value or IEnumerable to apply the function to.</param>
    /// <param name="fn">The function to apply.</param>
    /// <returns>The result of applying the function, or null if the input is null.</returns>
    public static object? Apply<T>(object? value, Func<T, T> fn)
    {
        switch (value)
        {
            case IEnumerable<T> enumerable:
                var list = new List<T>();
                foreach (var it in enumerable)
                    list.Add(fn(it));
                return list;
            case T item:
                return fn(item);
            default:
                return value;
        }
    }

    /// <summary>
    ///     Checks if a value is a non-nullish primitive type.
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <param name="skipNulls">If true, empty strings and URIs are not considered non-nullish.</param>
    /// <returns>True if the value is a non-nullish primitive, false otherwise.</returns>
    public static bool IsNonNullishPrimitive(object? value, bool skipNulls = false) =>
        value switch
        {
            string str => !skipNulls || !string.IsNullOrEmpty(str),
            int or long or float or double or decimal or bool or Enum or DateTime => true,
            Uri uri => !skipNulls || !string.IsNullOrEmpty(uri.ToString()),
            IEnumerable or IDictionary or Undefined => false,
            null => false,
            _ => true
        };

    /// <summary>
    ///     Checks if a value is empty.
    /// </summary>
    /// <param name="value">The value to check.</param>
    /// <returns>True if the value is empty, false otherwise.</returns>
    public static bool IsEmpty(object? value) =>
        value switch
        {
            null or Undefined => true,
            string str => string.IsNullOrEmpty(str),
            IDictionary dict => dict.Count == 0,
            IEnumerable enumerable => !HasAny(enumerable),
            _ => false
        };

    /// <summary>
    ///     Checks if an IEnumerable has any elements.
    /// </summary>
    /// <param name="enumerable"></param>
    /// <returns></returns>
    private static bool HasAny(IEnumerable enumerable)
    {
        var e = enumerable.GetEnumerator();
        try
        {
            return e.MoveNext();
        }
        finally
        {
            (e as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    ///     Interprets decimal numeric character references (<c>&amp;#NNN;</c>) in a string, like qs 6.17.2
    ///     <c>interpretNumericEntities</c>.
    /// </summary>
    /// <remarks>
    ///     Only ASCII decimal digits are recognized; hexadecimal references such as <c>&amp;#x41;</c> stay literal,
    ///     as they do in qs. Code points above <c>U+FFFF</c> become a surrogate pair, and a value above
    ///     <c>U+10FFFF</c> becomes U+FFFD, however many digits it has (Decision A). A surrogate-half reference
    ///     followed directly by a matching low-half reference (what older ISO-8859-1 output wrote for an astral
    ///     character) combines into that character; any other surrogate-half reference becomes U+FFFD.
    ///     The digits are accumulated with a bound, so a very long run needs no big-number arithmetic.
    /// </remarks>
    /// <param name="str">The input string potentially containing numeric entities.</param>
    /// <returns>A new string with numeric entities replaced by their corresponding characters.</returns>
    public static string InterpretNumericEntities(string str)
    {
        if (str.Length < 4)
            return str;
#if NETSTANDARD2_0
        if (str.IndexOf("&#", StringComparison.Ordinal) == -1)
            return str;
#else
        if (!str.Contains("&#", StringComparison.Ordinal))
            return str;
#endif

        var sb = new StringBuilder(str.Length);
        var i = 0;
        var n = str.Length;

        while (i < n)
        {
            var ch = str[i];
            if (ch != '&' || !TryReadNumericEntity(str, i, out var code, out var end))
            {
                sb.Append(ch);
                i++;
                continue;
            }

            i = end;
            switch (code)
            {
                case > 0x10FFFF:
                    // Not a code point; U+FFFD, as HTML does.
                    sb.Append('\uFFFD');
                    break;
                case > 0xFFFF:
                    sb.Append((char)(0xD800 | ((code - 0x10000) >> 10)))
                        .Append((char)(0xDC00 | ((code - 0x10000) & 0x3FF)));
                    break;
                case >= 0xD800 and <= 0xDFFF:
                    if (code <= 0xDBFF
                        && TryReadNumericEntity(str, i, out var low, out var lowEnd)
                        && low is >= 0xDC00 and <= 0xDFFF)
                    {
                        // Older ISO-8859-1 output wrote an astral character as two surrogate-half entities.
                        sb.Append((char)code).Append((char)low);
                        i = lowEnd;
                    }
                    else
                        sb.Append('\uFFFD');

                    break;
                default:
                    sb.Append((char)code);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    ///     Reads <c>&amp;#digits;</c> at <paramref name="start" />. The value saturates just above U+10FFFF, so
    ///     any longer run of digits stays "too large" without overflowing.
    /// </summary>
    private static bool TryReadNumericEntity(string str, int start, out int code, out int end)
    {
        code = 0;
        end = start;
        var n = str.Length;
        if (start + 3 >= n || str[start] != '&' || str[start + 1] != '#' || str[start + 2] is < '0' or > '9')
            return false;

        var j = start + 2;
        while (j < n && str[j] is >= '0' and <= '9')
        {
            if (code <= 0x10FFFF)
                code = code * 10 + (str[j] - '0');
            j++;
        }

        if (j >= n || str[j] != ';')
            return false;

        end = j + 1;
        return true;
    }

    /// <summary>
    ///     Transforms an IDictionary into a Dictionary with object keys.
    /// </summary>
    /// <param name="src"></param>
    /// <returns></returns>
    internal static Dictionary<object, object?> ToObjectKeyedDictionary(IDictionary src)
    {
        var dict = new Dictionary<object, object?>(src.Count);
        foreach (DictionaryEntry de in src)
            dict[de.Key] = de.Value;
        return dict;
    }

    /// <summary>
    ///     Helper to convert an IDictionary to Dictionary&lt;string, object?&gt;.
    /// </summary>
    /// <param name="dictionary">The dictionary to convert</param>
    /// <returns>A Dictionary&lt;string, object?&gt; with string keys</returns>
    internal static Dictionary<string, object?> ConvertDictionaryToStringKeyed(
        IDictionary dictionary
    )
    {
        if (dictionary is Dictionary<string, object?> strDict)
            return strDict;

        var result = new Dictionary<string, object?>(dictionary.Count);
        foreach (DictionaryEntry de in dictionary)
            result[StringifyKey(de.Key)] = de.Value;

        return result;
    }

    /// <summary>
    ///     Converts a nested structure with object keys to a Dictionary with string keys.
    ///     This method performs a deep conversion, handling circular references and preserving identity.
    /// </summary>
    /// <param name="root"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    internal static Dictionary<string, object?> ToStringKeyDeepNonRecursive(object root)
    {
        if (root is not IDictionary srcRoot)
            throw new ArgumentException("Root must be an IDictionary", nameof(root));

        var visited = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(object src, object dst)>();
        // Sets are filled once their members are converted, as their comparer may read a member's contents.
        var setFills = new List<(HashSet<object?> Target, List<object?> Members)>();

        var top = new Dictionary<string, object?>(srcRoot.Count);
        visited[srcRoot] = top;
        stack.Push((srcRoot, top));

        while (stack.Count > 0)
        {
            var (src, dst) = stack.Pop();

            switch (src)
            {
                // Dictionary node ➜ Dictionary<string, object?>
                case IDictionary sd when dst is Dictionary<string, object?> dd:
                    foreach (DictionaryEntry de in sd)
                        dd[StringifyKey(de.Key)] = ConvertChild(de.Value, visited, stack);
                    break;

                // Set node ➜ HashSet<object?> with the same comparer (legacy set semantics)
                case HashSet<object?> srcSet when dst is HashSet<object?> dstSet:
                    {
                        var members = new List<object?>(srcSet.Count);
                        foreach (var item in srcSet)
                            members.Add(ConvertChild(item, visited, stack));
                        setFills.Add((dstSet, members));
                        break;
                    }

                // List node ➜ List<object?>
                case IList srcList when dst is List<object?> dstList:
                    foreach (var item in srcList)
                        dstList.Add(ConvertChild(item, visited, stack));
                    break;
            }
        }

        if (setFills.Count > 0)
            SetFiller.Fill(setFills, new HashSet<object>(visited.Values, ReferenceEqualityComparer.Instance).Contains);
        return top;
    }

    /// <summary>
    ///     Returns the converted counterpart of a child value for <see cref="ToStringKeyDeepNonRecursive" />,
    ///     queueing a container it has not converted yet. A shared container converts to one shared result.
    /// </summary>
    private static object? ConvertChild(
        object? value,
        Dictionary<object, object> visited,
        Stack<(object src, object dst)> stack
    )
    {
        switch (value)
        {
            // Preserve identity for already string-keyed child maps
            case Dictionary<string, object?> stringKeyed:
                if (!visited.ContainsKey(stringKeyed))
                    visited[stringKeyed] = stringKeyed;
                return stringKeyed;
            case IDictionary or HashSet<object?> or IList when visited.TryGetValue(value, out var existing):
                return existing;
            case IDictionary map:
                {
                    var converted = new Dictionary<string, object?>(map.Count);
                    visited[map] = converted;
                    stack.Push((map, converted));
                    return converted;
                }
            case HashSet<object?> set:
                {
                    var converted = new HashSet<object?>(set.Comparer);
                    visited[set] = converted;
                    stack.Push((set, converted));
                    return converted;
                }
            case IList list:
                {
                    var converted = new List<object?>(list.Count);
                    visited[list] = converted;
                    stack.Push((list, converted));
                    return converted;
                }
            default:
                return value;
        }
    }

    /// <summary>
    ///     Converts an object key to a non-null string representation.
    /// </summary>
    /// <param name="key">The key to stringify.</param>
    /// <returns>The key as a string, or an empty string when the key is null.</returns>
    private static string StringifyKey(object? key) => key is null ? string.Empty : ToKeyString(key);
}

/// <summary>
///     Reference-equality comparer used to track visited nodes without relying on value equality
/// </summary>
internal sealed class ReferenceEqualityComparer : IEqualityComparer<object>
{
    /// <summary>
    ///     Shared singleton instance.
    /// </summary>
    public static readonly ReferenceEqualityComparer Instance = new();

    /// <summary>
    ///     Prevents external instantiation; use <see cref="Instance" />.
    /// </summary>
    private ReferenceEqualityComparer()
    {
    }

    /// <summary>
    ///     Compares objects by reference identity.
    /// </summary>
    /// <param name="x">First object.</param>
    /// <param name="y">Second object.</param>
    /// <returns><see langword="true" /> when both references point to the same instance.</returns>
    public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

    /// <summary>
    ///     Returns a hash code based on object identity rather than value semantics.
    /// </summary>
    /// <param name="obj">Object to hash.</param>
    /// <returns>Identity-based hash code.</returns>
    public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
}
