using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Floating-point values are written like JavaScript <c>String(x)</c>, whatever the current culture. Expected
///     values for <c>double</c> come from Node (<c>String(x)</c> and qs 6.17.2 <c>stringify</c>). <c>float</c> and
///     <c>decimal</c> have no JavaScript counterpart.
/// </summary>
public class JsNumberFormattingTests
{
    [Theory]
    [InlineData(1e7, "10000000")]
    [InlineData(1e16, "10000000000000000")]
    [InlineData(1e20, "100000000000000000000")]
    [InlineData(1e21, "1e+21")]
    [InlineData(-1e21, "-1e+21")]
    [InlineData(1e100, "1e+100")]
    [InlineData(1.5e300, "1.5e+300")]
    [InlineData(1.7976931348623157e308, "1.7976931348623157e+308")]
    [InlineData(12345678901234567890d, "12345678901234567000")]
    [InlineData(18446744073709551616d, "18446744073709552000")]
    [InlineData(9007199254740993d, "9007199254740992")]
    [InlineData(1e-6, "0.000001")]
    [InlineData(0.000001234, "0.000001234")]
    [InlineData(1e-7, "1e-7")]
    [InlineData(1.2345e-7, "1.2345e-7")]
    [InlineData(-1.5e-7, "-1.5e-7")]
    [InlineData(5e-324, "5e-324")]
    // 2^-44: at a power of two the nearest 16-digit decimal does not round-trip, but its upper neighbour does.
    [InlineData(5.684341886080802e-14, "5.684341886080802e-14")]
    [InlineData(2.0, "2")]
    [InlineData(100.0, "100")]
    [InlineData(0.1, "0.1")]
    [InlineData(0.5, "0.5")]
    [InlineData(0.30000000000000004, "0.30000000000000004")]
    [InlineData(1.0 / 3, "0.3333333333333333")]
    [InlineData(4.35, "4.35")]
    [InlineData(123.456, "123.456")]
    [InlineData(0.0, "0")]
    [InlineData(double.NaN, "NaN")]
    [InlineData(double.PositiveInfinity, "Infinity")]
    [InlineData(double.NegativeInfinity, "-Infinity")]
    public void FormatsDoublesLikeJavaScript(double value, string expected)
    {
        JsNumber.Format(value).Should().Be(expected);
    }

    [Theory]
    // Exactly halfway between two shortest candidates: JavaScript takes the even one.
    [InlineData(600000000000000.25, "600000000000000.2")]
    [InlineData(5.684341886080802e-14, "5.684341886080802e-14")]
    [InlineData(5e-324, "5e-324")]
    [InlineData(2.2250738585072014E-308, "2.2250738585072014e-308")]
    [InlineData(1.7976931348623157e308, "1.7976931348623157e+308")]
    [InlineData(1e23, "1e+23")]
    // Just below a power of ten, where the logarithm estimate of the decimal exponent comes out one too high.
    [InlineData(999.9999999999999, "999.9999999999999")]
    [InlineData(0.09999999999999999, "0.09999999999999999")]
    [InlineData(99999999999999980000.0, "99999999999999980000")]
    public void ExactSearchFormatsLikeJavaScript(double value, string expected)
    {
        // netstandard2.0 uses the exact search; check it on every target.
        JsNumber.Layout(JsNumber.ExactShortest(value)).Should().Be(expected);
        JsNumber.Format(value).Should().Be(expected);
    }

    [Fact]
    public void ExactSearchMatchesTheRuntimeShortestForm()
    {
        // .NET Core's "R" is the shortest, closest round-trip form; the exact search used on netstandard2.0 must
        // agree with it on every power of two and on random bit patterns.
        var doubles = new List<double>();
        for (var e = -1074; e <= 1023; e++)
            doubles.Add(Math.Pow(2, e));
        var floats = new List<float> { float.MaxValue, float.Epsilon, 1.00390625f };
        for (var e = -149; e <= 127; e++)
            floats.Add((float)Math.Pow(2, e));

        var random = new Random(20261211);
        var bytes = new byte[8];
        for (var i = 0; i < 20000; i++)
        {
            random.NextBytes(bytes);
            var d = Math.Abs(BitConverter.ToDouble(bytes, 0));
            if (!double.IsNaN(d) && !double.IsInfinity(d) && d != 0)
                doubles.Add(d);
            var f = Math.Abs(BitConverter.ToSingle(bytes, 0));
            if (!float.IsNaN(f) && !float.IsInfinity(f) && f != 0)
                floats.Add(f);
        }

        foreach (var d in doubles)
            JsNumber.Layout(JsNumber.ExactShortest(d)).Should().Be(JsNumber.Format(d), "for {0:R}", d);
        foreach (var f in floats)
            JsNumber.Layout(JsNumber.ExactShortest(f)).Should().Be(JsNumber.Format(f), "for {0:R}", f);
    }

    [Fact]
    public void FormatsNegativeZeroAsZero()
    {
        // xUnit treats InlineData(0.0) and InlineData(-0.0) as duplicates, so negative zero gets its own test.
        JsNumber.Format(-0.0).Should().Be("0");
        JsNumber.Format(-0f).Should().Be("0");
        Qs.Encode(new Dictionary<string, object?> { ["a"] = -0.0 }).Should().Be("a=0");
    }

    [Theory]
    [InlineData(0.1f, "0.1")]
    [InlineData(2f, "2")]
    [InlineData(1e20f, "100000000000000000000")]
    [InlineData(3.4028235e38f, "3.4028235e+38")]
    [InlineData(1e-7f, "1e-7")]
    [InlineData(1.5e-6f, "0.0000015")]
    // 2^87, a power of two whose shortest form is not the nearest 8-digit decimal.
    [InlineData(1.5474251e26f, "1.5474251e+26")]
    [InlineData(1e-45f, "1e-45")]
    // 1.00390625 lies halfway between 1.0039062 and 1.0039063; the even one wins.
    [InlineData(1.00390625f, "1.0039062")]
    [InlineData(float.NaN, "NaN")]
    [InlineData(float.NegativeInfinity, "-Infinity")]
    public void FormatsFloatsWithTheirOwnShortestDigits(float value, string expected)
    {
        JsNumber.Format(value).Should().Be(expected);
    }

    [Theory]
    [InlineData(1e20, "a=100000000000000000000", "a=100000000000000000000")]
    [InlineData(1e21, "a=1e%2B21", "a=1e+21")]
    [InlineData(1.5e300, "a=1.5e%2B300", "a=1.5e+300")]
    [InlineData(1e-6, "a=0.000001", "a=0.000001")]
    [InlineData(1e-7, "a=1e-7", "a=1e-7")]
    [InlineData(-1.5e-7, "a=-1.5e-7", "a=-1.5e-7")]
    [InlineData(2.0, "a=2", "a=2")]
    [InlineData(double.NaN, "a=NaN", "a=NaN")]
    [InlineData(double.NegativeInfinity, "a=-Infinity", "a=-Infinity")]
    public void EncodesDoublesLikeQs(double value, string encoded, string unencoded)
    {
        var data = new Dictionary<string, object?> { ["a"] = value };

        Qs.Encode(data).Should().Be(encoded);
        Qs.Encode(data, new EncodeOptions { Encode = false }).Should().Be(unencoded);
    }

    [Fact]
    public void EncodesNestedAndListValuesLikeQs()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?> { ["b"] = 1e20 },
            ["c"] = new List<object?> { 1e-7, 2.5 }
        };

        Qs.Encode(data, new EncodeOptions { Encode = false })
            .Should().Be("a[b]=100000000000000000000&c[0]=1e-7&c[1]=2.5");
        Qs.Encode(data, new EncodeOptions { EncodeValuesOnly = true })
            .Should().Be("a[b]=100000000000000000000&c[0]=1e-7&c[1]=2.5");
    }

    [Fact]
    public void EncodesCommaListsLikeQs()
    {
        var data = new Dictionary<string, object?> { ["a"] = new List<object?> { 1e20, 1e-7, 2.5 } };

        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false })
            .Should().Be("a=100000000000000000000,1e-7,2.5");
        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma })
            .Should().Be("a=100000000000000000000,1e-7,2.5");
    }

    [Fact]
    public void FormatsFloatingPointMapKeysLikeJavaScriptPropertyKeys()
    {
        // JavaScript turns a numeric property key into String(key): { [1e20]: 'x', [2.5]: 'y' }.
        var data = new Hashtable { [1e20] = "x", [2.5] = "y" };

        Qs.Encode(data, new EncodeOptions { Sort = (a, b) => string.CompareOrdinal(a?.ToString(), b?.ToString()) })
            .Should().Be("100000000000000000000=x&2.5=y");
    }

    [Fact]
    public void FormatsFloatKeysAndCommaListItems()
    {
        var data = new Hashtable { [0.1f] = new List<object?> { 0.1f, 1e20f } };

        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false })
            .Should().Be("0.1=0.1,100000000000000000000");
    }

    [Fact]
    public void IgnoresTheCurrentCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var data = new Dictionary<string, object?>
            {
                ["d"] = 0.1,
                ["f"] = 1.5f,
                ["m"] = 1.5m,
                ["l"] = new List<object?> { 0.5, 1.25m }
            };

            Qs.Encode(data, new EncodeOptions { Encode = false })
                .Should().Be("d=0.1&f=1.5&m=1.5&l[0]=0.5&l[1]=1.25");
            Qs.Encode(data, new EncodeOptions { EncodeValuesOnly = true })
                .Should().Be("d=0.1&f=1.5&m=1.5&l[0]=0.5&l[1]=1.25");
            Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false })
                .Should().Be("d=0.1&f=1.5&m=1.5&l=0.5,1.25");
            Utils.Encode(0.1).Should().Be("0.1");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void KeepsDecimalDigits()
    {
        // decimal has no JavaScript counterpart; it keeps its own invariant digits, including trailing zeros.
        Qs.Encode(new Dictionary<string, object?> { ["a"] = 1.50m, ["b"] = 100000000000000000000m })
            .Should().Be("a=1.50&b=100000000000000000000");
    }
}
