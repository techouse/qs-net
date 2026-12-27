using System.Globalization;
using QsNet.Enums;

namespace QsNet.Internal;

// S2333 sees one file at a time; Encoder is split across the Encoder*.cs files.
#pragma warning disable S2333
internal static partial class Encoder
#pragma warning restore S2333
{
    private static KeyPathNode BuildSequenceChildPath(
        KeyPathNode adjustedPath,
        string encodedKey,
        ListFormatGenerator generator
    )
    {
        if (ReferenceEquals(generator, BracketsGenerator))
            return adjustedPath.Append("[]");

        if (ReferenceEquals(generator, RepeatGenerator) || ReferenceEquals(generator, CommaGenerator))
            return adjustedPath;

        // Unknown generators may produce arbitrary shape; preserve behavior via one materialized fallback.
        return KeyPathNode.FromMaterialized(
            generator(adjustedPath.Materialize(), encodedKey)
        );
    }

    /// <summary>
    ///     Converts an object key into a non-null string representation.
    /// </summary>
    /// <param name="key">The key to stringify.</param>
    /// <returns>The key text, or an empty string when the key is null.</returns>
    private static string StringifyKey(object? key) => key is null ? string.Empty : Utils.ToKeyString(key);

    /// <summary>
    ///     Parses integer-like keys used for list/array element lookup.
    /// </summary>
    /// <param name="key">Candidate key value.</param>
    /// <param name="index">Parsed index when the method returns <see langword="true" />.</param>
    /// <returns>
    ///     <see langword="true" /> when the key is an accepted integer representation; otherwise
    ///     <see langword="false" />.
    /// </returns>
    private static bool TryGetIndex(object? key, out int index)
    {
        switch (key)
        {
            case int i:
                index = i;
                return true;
            case long l and >= int.MinValue and <= int.MaxValue:
                index = (int)l;
                return true;
            case short s:
                index = s;
                return true;
            case sbyte sb:
                index = sb;
                return true;
            case byte b:
                index = b;
                return true;
            case ushort us:
                index = us;
                return true;
            case uint ui and <= int.MaxValue:
                index = (int)ui;
                return true;
            case ulong ul and <= int.MaxValue:
                index = (int)ul;
                return true;
            case string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed):
                index = parsed;
                return true;
        }

        index = -1;
        return false;
    }

    /// <summary>
    ///     Attempts to parse an index key and returns <c>-1</c> when parsing fails.
    /// </summary>
    /// <param name="key">Candidate key value.</param>
    /// <returns>The parsed index, or <c>-1</c> when unavailable.</returns>
    private static int CoerceIndexOrMinusOne(object? key) => TryGetIndex(key, out var idx) ? idx : -1;
}
