#if NETSTANDARD2_0
using System;
#endif
using System.Globalization;
using System.Text;

namespace QsNet.Internal;

/// <summary>
///     Formats binary floating-point numbers like JavaScript <c>Number.prototype.toString()</c> (ECMAScript
///     <c>Number::toString</c>): the shortest digits that round-trip, plain notation for 1e-6 &lt;= |x| &lt; 1e21,
///     otherwise an exponent with a lower-case <c>e</c> and an explicit sign (<c>1e+21</c>, <c>1e-7</c>), no
///     trailing <c>.0</c>, <c>0</c> for negative zero, and <c>NaN</c>, <c>Infinity</c>, <c>-Infinity</c>.
///     The output never depends on the current culture.
/// </summary>
internal static class JsNumber
{
#if NETSTANDARD2_0
    private const double MinNormalDouble = 2.2250738585072014E-308;
    private const float MinNormalFloat = 1.17549435E-38f;

#endif
    /// <summary>Formats a <see cref="double" /> like JavaScript <c>String(x)</c>.</summary>
    public static string Format(double value)
    {
        if (double.IsNaN(value))
            return "NaN";
        if (double.IsInfinity(value))
            return value > 0 ? "Infinity" : "-Infinity";
        if (value == 0)
            return "0";

        var digits = ShortestRoundTrip(Math.Abs(value));
        return value < 0 ? "-" + Layout(digits) : Layout(digits);
    }

    /// <summary>
    ///     Formats a <see cref="float" /> with the shortest digits that round-trip as a <see cref="float" />
    ///     (so <c>0.1f</c> is <c>0.1</c>), laid out like JavaScript <c>String(x)</c>.
    /// </summary>
    public static string Format(float value)
    {
        if (float.IsNaN(value))
            return "NaN";
        if (float.IsInfinity(value))
            return value > 0 ? "Infinity" : "-Infinity";
        if (value == 0)
            return "0";

        var digits = ShortestRoundTrip(Math.Abs(value));
        return value < 0 ? "-" + Layout(digits) : Layout(digits);
    }

    private static string ShortestRoundTrip(double value)
    {
#if NETSTANDARD2_0
        // .NET Framework's "R" is not always the shortest round-trip form. Search for the fewest digits that parse
        // back to the same value instead. A normal double needs at least 15 digits; a subnormal one has fewer
        // significant bits, so its search starts at one digit.
        for (var precision = value < MinNormalDouble ? 1 : 15; precision < 17; precision++)
        {
            var nearest = value.ToString("E" + (precision - 1), CultureInfo.InvariantCulture);
            if (!double.TryParse(nearest, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                continue;
            if (parsed.Equals(value))
                return nearest;

            // At a power of two the values that round to this double reach further on one side than the other, so
            // the nearest decimal can miss while its neighbour on the far side still round-trips.
            var neighbour = Neighbour(nearest, parsed < value);
            if (double.TryParse(neighbour, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) &&
                parsed.Equals(value))
                return neighbour;
        }

        return value.ToString("E16", CultureInfo.InvariantCulture);
#else
        return value.ToString("R", CultureInfo.InvariantCulture);
#endif
    }

    private static string ShortestRoundTrip(float value)
    {
#if NETSTANDARD2_0
        for (var precision = value < MinNormalFloat ? 1 : 6; precision < 9; precision++)
        {
            var nearest = value.ToString("E" + (precision - 1), CultureInfo.InvariantCulture);
            if (!float.TryParse(nearest, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                continue;
            if (parsed.Equals(value))
                return nearest;

            var neighbour = Neighbour(nearest, parsed < value);
            if (float.TryParse(neighbour, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) &&
                parsed.Equals(value))
                return neighbour;
        }

        return value.ToString("E8", CultureInfo.InvariantCulture);
#else
        return value.ToString("R", CultureInfo.InvariantCulture);
#endif
    }

#if NETSTANDARD2_0
    /// <summary>
    ///     The decimal one unit in the last digit above (<paramref name="up" />) or below an invariant-culture
    ///     <c>E</c>-format number such as <c>5.684341886080801E-014</c>, written as digits and an exponent
    ///     (<c>5684341886080802E-29</c>).
    /// </summary>
    private static string Neighbour(string scientific, bool up)
    {
        var e = scientific.IndexOf('E');
        var dot = scientific.IndexOf('.');
        var fractionDigits = dot < 0 ? 0 : e - dot - 1;
        var mantissa = long.Parse(scientific.Substring(0, e).Replace(".", ""), CultureInfo.InvariantCulture);
        var exponent = int.Parse(scientific.Substring(e + 1), NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture) - fractionDigits;
        return (up ? mantissa + 1 : mantissa - 1).ToString(CultureInfo.InvariantCulture) + "E" +
               exponent.ToString(CultureInfo.InvariantCulture);
    }

#endif
    /// <summary>
    ///     Lays out a positive, finite, invariant-culture number (<c>123.45</c>, <c>1E+20</c>, <c>1.5E-007</c>,
    ///     <c>15E-8</c>) by the
    ///     ECMAScript <c>Number::toString</c> rules.
    /// </summary>
    private static string Layout(string invariant)
    {
        var end = invariant.IndexOfAny(['E', 'e']);
        var exponent = 0;
        if (end < 0)
            end = invariant.Length;
        else
            for (var i = end + 1; i < invariant.Length; i++)
                if (invariant[i] is >= '0' and <= '9')
                    exponent = exponent * 10 + (invariant[i] - '0');
        if (end < invariant.Length && invariant.IndexOf('-', end) >= 0)
            exponent = -exponent;

        // Collect the significant digits; x = 0.<digits> * 10^n (ECMAScript's s, k and n).
        var digits = new StringBuilder(end);
        var integerDigits = 0;
        var seenDot = false;
        for (var i = 0; i < end; i++)
        {
            var c = invariant[i];
            if (c == '.')
            {
                seenDot = true;
                continue;
            }

            if (!seenDot)
                integerDigits++;
            if (c == '0' && digits.Length == 0)
            {
                // A leading zero only moves the decimal point.
                integerDigits--;
                continue;
            }

            digits.Append(c);
        }

        var k = digits.Length;
        while (k > 0 && digits[k - 1] == '0')
            k--;
        digits.Length = k;
        var n = integerDigits + exponent;

        if (k <= n && n <= 21)
            return digits.Append('0', n - k).ToString();
        switch (n)
        {
            case > 0 and <= 21:
                return digits.Insert(n, '.').ToString();
            case > -6 and <= 0:
                return digits.Insert(0, "0." + new string('0', -n)).ToString();
        }

        if (k > 1)
            digits.Insert(1, '.');
        var power = n - 1;
        return digits.Append('e').Append(power < 0 ? '-' : '+')
            .Append(Math.Abs(power).ToString(CultureInfo.InvariantCulture)).ToString();
    }
}