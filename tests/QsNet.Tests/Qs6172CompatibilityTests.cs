using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Behaviors introduced by Node qs 6.17.2. Expected values come from the qs 6.17.2 reference implementation,
///     except where a test names a documented cross-port decision (A, B, D9, D10).
/// </summary>
public class Qs6172CompatibilityTests
{
    private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

    #region decode: key and value split

    [Theory]
    [InlineData("q=%5B1%5D=2", "{\"q\":\"[1]=2\"}")]
    [InlineData("role=guest%5Bx%5Dy%5D=z", "{\"role\":\"guest[x]y]=z\"}")]
    [InlineData("role=guest%5D=admin", "{\"role\":\"guest]=admin\"}")]
    [InlineData("q=x%5B%5D=1", "{\"q\":\"x[]=1\"}")]
    [InlineData("next=/search?filter%5Bname%5D=x", "{\"next\":\"/search?filter[name]=x\"}")]
    [InlineData("a=%5Bx%5D=1&b=%5By%5D=2", "{\"a\":\"[x]=1\",\"b\":\"[y]=2\"}")]
    [InlineData("a[>=]=23", "{\"a\":{\">=\":\"23\"}}")]
    [InlineData("a%5B>=%5D=23", "{\"a\":{\">=\":\"23\"}}")]
    [InlineData("=a%5D=b", "{}")]
    public void ShouldSplitOnTheFirstEqualsWhenEncodedBracketsComeAfterIt(string query, string expectedJson)
    {
        CompatJson.ToJson(Qs.Decode(query)).Should().Be(expectedJson);
    }

    [Theory]
    [InlineData("a[]&a[]", "first", "{\"a\":[null,null]}")]
    [InlineData("a[]=1&a[]", "last", "{\"a\":[\"1\",null]}")]
    [InlineData("a[]&a[]=1", "first", "{\"a\":[null,\"1\"]}")]
    public void ShouldAlwaysCombineBracketKeysWithoutEqualsRegardlessOfDuplicates(
        string query,
        string duplicates,
        string expectedJson
    )
    {
        var options = new DecodeOptions
        {
            StrictNullHandling = true,
            Duplicates = Enum.Parse<Duplicates>(duplicates, true)
        };

        CompatJson.ToJson(Qs.Decode(query, options)).Should().Be(expectedJson);
    }

    [Fact]
    public void ShouldCombineBracketKeysWithoutEqualsWhenNullsAreEmptyStrings()
    {
        CompatJson.ToJson(Qs.Decode("a[]=1&a[]", new DecodeOptions { Duplicates = Duplicates.Last }))
            .Should().Be("{\"a\":[\"1\",\"\"]}");
        CompatJson.ToJson(Qs.Decode("a[]&a[]=1", new DecodeOptions { Duplicates = Duplicates.First }))
            .Should().Be("{\"a\":[\"\",\"1\"]}");
    }

    #endregion

    #region decode: numeric entities (Decision A)

    private static DecodeOptions EntityOptions(bool comma = false) =>
        new() { Charset = Latin1, InterpretNumericEntities = true, Comma = comma };

    [Theory]
    [InlineData("foo=%26%2355357%3B%26%2356832%3B", "\uD83D\uDE00")] // a surrogate pair of entities
    [InlineData("foo=%26%2355357%3B", "\uFFFD")]
    [InlineData("x=%26%2355296%3B", "\uFFFD")] // the lowest high surrogate
    [InlineData("x=%26%2356319%3B", "\uFFFD")] // the highest high surrogate
    [InlineData("x=%26%2356320%3B", "\uFFFD")] // the lowest low surrogate
    [InlineData("x=%26%2357343%3B", "\uFFFD")] // the highest low surrogate
    [InlineData("x=a%26%2355357%3Bz", "a\uFFFDz")]
    [InlineData("x=%26%2356832%3B%26%2355357%3B", "\uFFFD\uFFFD")] // a low half before a high one
    [InlineData("x=%26%2356320%3B%26%2356320%3B", "\uFFFD\uFFFD")]
    [InlineData("x=%26%2356319%3B%26%2356320%3B", "\uDBFF\uDC00")] // the extreme halves still pair
    [InlineData("x=%26%2355357%3B%26%2355357%3B%26%2356832%3B", "\uFFFD\uD83D\uDE00")]
    [InlineData("x=%26%2355357%3B%26%2356832%3B%26%2356832%3B", "\uD83D\uDE00\uFFFD")]
    [InlineData("x=%26%2355357%3B%26%2365%3B", "\uFFFDA")]
    [InlineData("x=%26%2355357%3B%26%2356832%3B%26%2365%3B", "\uD83D\uDE00A")]
    [InlineData("foo=%26%2355357%3B%26%2356832%3B%26%2355357%3B%26%2356832%3B", "\uD83D\uDE00\uD83D\uDE00")]
    [InlineData("foo=%26%2355357%3B%26%2356832%3Bx", "\uD83D\uDE00x")]
    [InlineData("foo=x%26%2355357%3B%26%2356832%3B", "x\uD83D\uDE00")]
    [InlineData("foo=a%26%2355357%3B%26%2356832%3Bb%26%2355296%3B%26%2357343%3Bc", "a\uD83D\uDE00b\uD800\uDFFFc")]
    public void ShouldDecodeSurrogateHalfEntitiesAsPairsOrReplacementCharacters(string query, string expected)
    {
        Qs.Decode(query, EntityOptions()).Should().ContainKey(query.Split('=')[0])
            .WhoseValue.Should().Be(expected);
    }

    [Theory]
    [InlineData("x=%26%231114111%3B", "\uDBFF\uDFFF")]
    [InlineData("x=%26%231114112%3B", "\uFFFD")]
    [InlineData("x=%26%2399999999999%3B", "\uFFFD")]
    public void ShouldDecodeEntitiesAboveTheLastCodePointAsReplacementCharacter(string query, string expected)
    {
        Qs.Decode(query, EntityOptions()).Should().ContainKey("x").WhoseValue.Should().Be(expected);
    }

    [Fact]
    public void ShouldDecodeAVeryLongEntityWithoutOverflowing()
    {
        var query = "x=%26%23" + new string('9', 5000) + "%3B";

        Qs.Decode(query, EntityOptions()).Should().ContainKey("x").WhoseValue.Should().Be("\uFFFD");
    }

    [Fact]
    public void ShouldNotPairSurrogateHalvesFromSeparateCommaValues()
    {
        var decoded = Qs.Decode("x=%26%2355357%3B,%26%2356832%3B", EntityOptions(true));

        decoded["x"].Should().BeEquivalentTo(new List<object?> { "\uFFFD", "\uFFFD" });
    }

    [Fact]
    public void ShouldInterpretEntitiesWhenTheSentinelSelectsLatin1()
    {
        Qs.Decode(
                "utf8=%26%2310003%3B&x=%26%2355296%3B",
                new DecodeOptions { CharsetSentinel = true, InterpretNumericEntities = true }
            )
            .Should().ContainKey("x").WhoseValue.Should().Be("\uFFFD");
    }

    [Fact]
    public void ShouldLeaveHexAndUnterminatedEntitiesLiteral()
    {
        Qs.Decode("x=%26%2365%3B%26%23x41%3B%26%2365", EntityOptions()).Should().ContainKey("x")
            .WhoseValue.Should().Be("A&#x41;&#65");
    }

    #endregion

    #region encode: ISO-8859-1

    private static EncodeOptions Latin1Options(Format format = Format.Rfc3986) =>
        new() { Charset = Latin1, Format = format };

    [Theory]
    [InlineData("\U0001F600", "a=%26%23128512%3B")] // one entity per code point
    [InlineData("é€+ (x) @*_-./~", "a=%E9%26%238364%3B%2B%20%28x%29%20@*_-./%7E")]
    public void ShouldWriteOneNumericEntityPerCodePointInIso88591(string value, string expected)
    {
        Qs.Encode(new Dictionary<string, object?> { ["a"] = value }, Latin1Options()).Should().Be(expected);
    }

    [Fact]
    public void ShouldWriteALoneSurrogateAsReplacementCharacterInIso88591()
    {
        // xUnit cannot carry a lone surrogate in theory data, so these are built here.
        var cases = new Dictionary<string, string>
        {
            ["x" + '\uD83D' + "y"] = "a=x%26%2365533%3By", // a lone high surrogate
            ["" + '\uDE00'] = "a=%26%2365533%3B", // a lone low surrogate
            ["" + '\uD83D' + '\uD83D' + '\uDE00'] = "a=%26%2365533%3B%26%23128512%3B"
        };

        foreach (var (value, expected) in cases)
            Qs.Encode(new Dictionary<string, object?> { ["a"] = value }, Latin1Options()).Should().Be(expected);
    }

    [Fact]
    public void ShouldEncodeParenthesesAndWriteSpacesAsPlusInIso88591WithRfc1738()
    {
        Qs.Encode(new Dictionary<string, object?> { ["a"] = "é€+ (x) @*_-./" }, Latin1Options(Format.Rfc1738))
            .Should().Be("a=%E9%26%238364%3B%2B+%28x%29+@*_-./");
    }

    [Fact]
    public void ShouldWriteOneNumericEntityPerCodePointInIso88591Keys()
    {
        Qs.Encode(new Dictionary<string, object?> { ["\uD83D\uDE00"] = "b" }, Latin1Options())
            .Should().Be("%26%23128512%3B=b");
    }

    #endregion

    #region decode: charset sentinel and key escapes

    [Theory]
    [InlineData("utf8=%e2%9c%93&a=%C3%B8")]
    [InlineData("utf8=%E2%9c%93&a=%C3%B8")]
    [InlineData("utf8=%E2%9C%93&a=%C3%B8")]
    public void ShouldRecognizeTheUtf8SentinelInEitherHexCase(string query)
    {
        var options = new DecodeOptions { CharsetSentinel = true, Charset = Latin1 };

        CompatJson.ToJson(Qs.Decode(query, options)).Should().Be("{\"a\":\"ø\"}");
    }

    [Theory]
    [InlineData("utf8=%26%2310003%3b&a=%F8")]
    [InlineData("utf8=%26%2310003%3B&a=%F8")]
    public void ShouldRecognizeTheIsoSentinelInEitherHexCase(string query)
    {
        CompatJson.ToJson(Qs.Decode(query, new DecodeOptions { CharsetSentinel = true })).Should().Be("{\"a\":\"ø\"}");
    }

    [Theory]
    [InlineData("a%252eb=x&a%252Eb=y", "Last", "{\"a.b\":\"y\"}")]
    [InlineData("a%252eb=x&a%252Eb=y", "First", "{\"a.b\":\"x\"}")]
    [InlineData("a%252eb&a%252Eb=y", "Last", "{\"a.b\":\"y\"}")]
    [InlineData("a.b%252ec=x&a.b%252Ec=y", "Last", "{\"a\":{\"b.c\":\"y\"}}")]
    public void ShouldTreatKeysDifferingOnlyInTheHexCaseOfADecodedEscapeAsOneKey(
        string query,
        string duplicates,
        string expectedJson
    )
    {
        var options = new DecodeOptions
        {
            AllowDots = true,
            DecodeDotInKeys = true,
            Duplicates = Enum.Parse<Duplicates>(duplicates)
        };

        CompatJson.ToJson(Qs.Decode(query, options)).Should().Be(expectedJson);
    }

    #endregion
}
