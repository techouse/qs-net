using System;
using System.Globalization;
using System.Numerics;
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

#if NETSTANDARD2_0
    // .NET Framework's "R" is not always the shortest round-trip form, its "E" formatting rounds exact ties away
    // from zero, and its parser is not always correctly rounded, so netstandard2.0 computes the digits exactly.
    private static string ShortestRoundTrip(double value) => ExactShortest(value);

    private static string ShortestRoundTrip(float value) => ExactShortest(value);
#else
    private static string ShortestRoundTrip(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string ShortestRoundTrip(float value) => value.ToString("R", CultureInfo.InvariantCulture);
#endif

    /// <summary>
    ///     The shortest digits that read back as a positive, finite <paramref name="value" />, the closest to it when
    ///     several have that many digits (ties to even), as <c>digitsEexponent</c> (<c>5684341886080802E-29</c>).
    ///     Computed with exact integer arithmetic, so it does not depend on the runtime's formatting or parsing.
    /// </summary>
    internal static string ExactShortest(double value)
    {
        var bits = BitConverter.DoubleToInt64Bits(value);
        var biasedExponent = (int)((bits >> 52) & 0x7FF);
        var fraction = bits & 0xFFFFFFFFFFFFFL;
        return biasedExponent == 0
            ? ExactShortest(fraction, -1074, false, 1, 17)
            // A normal double needs at least 15 digits to be told apart from its neighbours.
            : ExactShortest(fraction | (1L << 52), biasedExponent - 1075, fraction == 0 && biasedExponent > 1, 15,
                17);
    }

    /// <inheritdoc cref="ExactShortest(double)" />
    internal static string ExactShortest(float value)
    {
        var bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        var biasedExponent = (bits >> 23) & 0xFF;
        var fraction = bits & 0x7FFFFF;
        return biasedExponent == 0
            ? ExactShortest(fraction, -149, false, 1, 9)
            : ExactShortest(fraction | (1L << 23), biasedExponent - 150, fraction == 0 && biasedExponent > 1, 6, 9);
    }

    /// <summary>
    ///     The shortest digits for <c>mantissa * 2^exponent</c>, searching <paramref name="minPrecision" /> to
    ///     <paramref name="maxPrecision" /> significant digits. A decimal reads back as the value when it lies inside
    ///     the value's rounding interval, whose ends count when the mantissa is even (ties to even on parsing). At a
    ///     power of two the interval below is half as wide (<paramref name="narrowBelow" />).
    /// </summary>
    private static string ExactShortest(long mantissa, int exponent, bool narrowBelow, int minPrecision,
        int maxPrecision)
    {
        var m = new BigInteger(mantissa);
        var inclusive = mantissa % 2 == 0;
        var high = 2 * m + 1; // high * 2^(exponent - 1)
        var low = narrowBelow ? 4 * m - 1 : 2 * m - 1; // low * 2^(exponent - 1 or 2)
        var lowExponent = narrowBelow ? exponent - 2 : exponent - 1;

        bool ReadsBack(BigInteger digits, int power10)
        {
            var belowHigh = Compare(digits, power10, high, exponent - 1);
            var aboveLow = Compare(digits, power10, low, lowExponent);
            return (belowHigh < 0 || (belowHigh == 0 && inclusive)) && (aboveLow > 0 || (aboveLow == 0 && inclusive));
        }

        // n: the decimal exponent with 10^(n-1) <= value < 10^n.
        var n = (int)Math.Floor(BigInteger.Log10(m) + exponent * Math.Log10(2)) + 1;
        while (Compare(BigInteger.One, n - 1, m, exponent) > 0)
            n--;
        while (Compare(BigInteger.One, n, m, exponent) <= 0)
            n++;

        BigInteger nearest = 0;
        var power = 0;
        for (var precision = minPrecision; precision <= maxPrecision; precision++)
        {
            power = n - precision;
            nearest = RoundHalfEven(m, exponent, power);
            if (ReadsBack(nearest, power))
                break;

            // At a power of two the nearest decimal can miss the narrow side while its neighbour on the far side
            // still reads back.
            var neighbour = Compare(nearest, power, m, exponent) > 0 ? nearest - 1 : nearest + 1;
            if (ReadsBack(neighbour, power))
            {
                nearest = neighbour;
                break;
            }
        }

        return nearest.ToString(CultureInfo.InvariantCulture) + "E" + power.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary><c>mantissa * 2^exponent / 10^power</c>, rounded to the nearest integer, ties to even.</summary>
    private static BigInteger RoundHalfEven(BigInteger mantissa, int exponent, int power)
    {
        var numerator = exponent >= 0 ? mantissa << exponent : mantissa;
        var denominator = exponent >= 0 ? BigInteger.One : BigInteger.One << -exponent;
        if (power >= 0)
            denominator *= BigInteger.Pow(10, power);
        else
            numerator *= BigInteger.Pow(10, -power);

        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);
        var twice = (remainder * 2).CompareTo(denominator);
        return twice > 0 || (twice == 0 && !quotient.IsEven) ? quotient + 1 : quotient;
    }

    /// <summary>Compares <c>a * 10^power10</c> with <c>b * 2^power2</c>.</summary>
    private static int Compare(BigInteger a, int power10, BigInteger b, int power2)
    {
        if (power10 >= 0)
            a *= BigInteger.Pow(10, power10);
        else
            b *= BigInteger.Pow(10, -power10);
        if (power2 >= 0)
            b <<= power2;
        else
            a <<= -power2;
        return a.CompareTo(b);
    }

    /// <summary>
    ///     Lays out a positive, finite, invariant-culture number (<c>123.45</c>, <c>1E+20</c>, <c>1.5E-007</c>,
    ///     <c>15E-8</c>) by the
    ///     ECMAScript <c>Number::toString</c> rules.
    /// </summary>
    internal static string Layout(string invariant)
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