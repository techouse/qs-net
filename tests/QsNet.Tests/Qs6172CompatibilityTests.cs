using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Behaviors introduced by Node qs 6.17.2. Where a test passes only values and options that both libraries have,
///     the expected values are what qs 6.17.2 returns, apart from the seven fraction digits of a date, the order of
///     plain and <c>[]</c> values under one key (Node qs <c>main</c>, <c>0ca5fa89</c>, not in 6.17.2),
///     <c>SkipNulls</c> also omitting an empty string, and documented cross-port decisions (A, B, D9, D10). Cases with
///     a custom encoder, decoder or date serializer, or a .NET-only type or option, pin QsNet behaviour.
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

    // A literal `]=` in a query without percent-encoding still ends the key, even after the first `=`
    // (qs `hasLiteralBracketEquals`); qs 6.17.2 gives these results.
    [Theory]
    [InlineData("a=b]=c", "{\"a=b]\":\"c\"}")]
    [InlineData("a=b]=c&d[e]=f]=g", "{\"a=b]\":\"c\",\"d\":{\"e\":\"f]=g\"}}")]
    public void ShouldEndTheKeyAtALiteralBracketEqualsAfterTheFirstEquals(string query, string expectedJson)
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

    #region decode: merging past the list limit

    // Flags: c = comma, t = throw on limit, n = strict null handling, d = allow dots. A listLimit of -1 keeps the default.
    [Theory]
    [InlineData("m=x&m[20]=y", -1, "", "{\"m\":{\"0\":\"x\",\"20\":\"y\"}}")]
    [InlineData("m=x&m[20]=y&m[21]=z", -1, "", "{\"m\":{\"0\":\"x\",\"20\":\"y\",\"21\":\"z\"}}")]
    [InlineData("m=x&m[21]=z&m[20]=y", -1, "", "{\"m\":{\"0\":\"x\",\"20\":\"y\",\"21\":\"z\"}}")]
    [InlineData("m=x&m[1]=y", 0, "", "{\"m\":{\"0\":\"x\",\"1\":\"y\"}}")]
    [InlineData("m[k]=x&m[k][20]=y", -1, "", "{\"m\":{\"k\":{\"0\":\"x\",\"20\":\"y\"}}}")]
    [InlineData("m=x&m[20][b]=y", -1, "", "{\"m\":{\"0\":\"x\",\"20\":{\"b\":\"y\"}}}")]
    [InlineData("a=x&a=y&a[]=z", 1, "", "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\"}}")]
    [InlineData("a=x&a=y&a[]=z&a[]=w", 1, "", "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\",\"3\":\"w\"}}")]
    [InlineData("a[]=z&a=x&a=y", 1, "", "{\"a\":{\"0\":\"z\",\"1\":\"x\",\"2\":\"y\"}}")]
    [InlineData("a[0]=v0&a=v1&a=v2&a[]=v3", 1, "", "{\"a\":{\"0\":\"v0\",\"1\":\"v1\",\"2\":\"v2\",\"3\":\"v3\"}}")]
    [InlineData("a=x&a=y&a=z&a[1]=w", 2, "", "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\",\"3\":\"w\"}}")]
    [InlineData("a=v0&a[5]=v1&a[2]=v2&a[]=v3", 1, "", "{\"a\":{\"0\":\"v0\",\"2\":\"v2\",\"5\":\"v1\",\"6\":\"v3\"}}")]
    [InlineData("a[0][b]=1&a[1]=y&a[]=z&a[0][c]=2", 1, "", "{\"a\":{\"0\":{\"b\":\"1\",\"c\":\"2\"},\"1\":\"y\",\"2\":\"z\"}}")]
    [InlineData("a=v0&a=v1&a[][x]=y", 1, "", "{\"a\":{\"0\":\"v0\",\"1\":\"v1\",\"2\":{\"x\":\"y\"}}}")]
    [InlineData("a=,x&a[0]=y", 1, "c", "{\"a\":{\"0\":\"\",\"1\":\"x\",\"2\":\"y\"}}")]
    [InlineData("[a]=0&a[25]=v3&a[0]=v4", 20, "", "{\"a\":{\"0\":\"0\",\"25\":\"v3\",\"26\":\"v4\"}}")]
    [InlineData("a=v0&a[1]=v1&a[x]=v2&a[]=v3", 1, "", "{\"a\":{\"0\":{\"0\":\"v0\",\"1\":\"v3\"},\"1\":\"v1\",\"x\":\"v2\"}}")]
    [InlineData("a=y&a[19]=x", -1, "", "{\"a\":[\"y\",\"x\"]}")]
    [InlineData("a=y&a[19]=x", -1, "t", "{\"a\":[\"y\",\"x\"]}")]
    [InlineData("a=y&a[1]=x", 2, "", "{\"a\":[\"y\",\"x\"]}")]
    [InlineData("a=y&a[1]=x", 2, "t", "{\"a\":[\"y\",\"x\"]}")]
    [InlineData("m[a]=1&m=", -1, "", "{\"m\":[{\"a\":\"1\"},\"\"]}")]
    [InlineData("a[b][c]=1&a[b]=", -1, "", "{\"a\":{\"b\":[{\"c\":\"1\"},\"\"]}}")]
    [InlineData("a[a]=x&a.a=", -1, "d", "{\"a\":{\"a\":[\"x\",\"\"]}}")]
    [InlineData("m[a]=1&m", -1, "n", "{\"m\":[{\"a\":\"1\"},null]}")]
    [InlineData("a[]=x&a=", -1, "", "{\"a\":[\"x\",\"\"]}")]
    [InlineData("a[]=&a[]=,", 0, "c", "{\"a\":{\"0\":\"\",\"1\":[\"\",\"\"]}}")]
    [InlineData("a[]=x&a[]=y,z", 0, "c", "{\"a\":{\"0\":\"x\",\"1\":[\"y\",\"z\"]}}")]
    [InlineData("a=x&a=y,z,w", 2, "c", "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\",\"3\":\"w\"}}")]
    [InlineData("a=x&a=y,z", 1, "c", "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\"}}")]
    [InlineData("a=x&a=y&a=1,2,3,4", 3, "c", "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"1\",\"3\":\"2\",\"4\":\"3\",\"5\":\"4\"}}")]
    [InlineData("a=x&a=y,z,w&a=v", 2, "c", "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\",\"3\":\"w\",\"4\":\"v\"}}")]
    [InlineData("a=1,2,3&a=4,5,6", 2, "c", "{\"a\":{\"0\":\"1\",\"1\":\"2\",\"2\":\"3\",\"3\":\"4\",\"4\":\"5\",\"5\":\"6\"}}")]
    [InlineData("a=1,2&a=3,4,5,6", 3, "c", "{\"a\":{\"0\":\"1\",\"1\":\"2\",\"2\":\"3\",\"3\":\"4\",\"4\":\"5\",\"5\":\"6\"}}")]
    [InlineData("a=x&a[b]=1&a[c]=2&[a]=y", -1, "", "{\"a\":{\"0\":\"x\",\"1\":{\"b\":\"1\"},\"2\":\"y\",\"c\":\"2\"}}")]
    [InlineData("a=x&a[b]=1&a[2]=keep&a[c]=2&[a]=y", -1, "", "{\"a\":{\"0\":\"x\",\"1\":{\"b\":\"1\"},\"2\":\"keep\",\"3\":\"y\",\"c\":\"2\"}}")]
    [InlineData("a=x&a[b]=1&a[c]=2&[a]=y", 2, "t", "THROWS")]
    [InlineData("a[b]=x&a", -1, "n", "{\"a\":[{\"b\":\"x\"},null]}")]
    public void ShouldMergeLikeQs6172(string query, int listLimit, string flags, string expected)
    {
        var options = new DecodeOptions
        {
            ListLimit = listLimit >= 0 ? listLimit : 20,
            Comma = flags.Contains('c'),
            ThrowOnLimitExceeded = flags.Contains('t'),
            StrictNullHandling = flags.Contains('n'),
            AllowDots = flags.Contains('d')
        };

        if (expected == "THROWS")
        {
            var act = () => Qs.Decode(query, options);
            act.Should().Throw<InvalidOperationException>();
            return;
        }

        CompatJson.ToJson(Qs.Decode(query, options)).Should().Be(expected);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("")]
    public void ShouldKeepAFalsyPrimitiveMergedIntoAListFromObjectInput(string kind)
    {
        object? falsy = kind switch { "0" => 0, "false" => false, _ => "" };
        var input = new Dictionary<string, object?> { ["a[0]"] = "x", ["a"] = falsy };

        var decoded = Qs.Decode(input);

        decoded["a"].Should().BeEquivalentTo(new List<object?> { "x", falsy });
    }

    [Fact]
    public void ShouldKeepAFalsyPrimitiveCollidingWithAnObjectFromObjectInput()
    {
        var decoded = Qs.Decode(new Dictionary<string, object?> { ["m[a]"] = "1", ["m"] = 0 });

        CompatJson.ToJson(decoded).Should().Be("{\"m\":[{\"a\":\"1\"},0]}");
    }

    [Theory]
    [InlineData("a", "y,z", 0, "{\"a\":{\"0\":\"y\",\"1\":\"z\"}}")]
    [InlineData("a", "y,z,w", 2, "{\"a\":{\"0\":\"y\",\"1\":\"z\",\"2\":\"w\"}}")]
    [InlineData("a[b]", "y,z,w", 2, "{\"a\":{\"b\":{\"0\":\"y\",\"1\":\"z\",\"2\":\"w\"}}}")]
    [InlineData("a[0]", "y,z,w", 2, "{\"a\":[{\"0\":\"y\",\"1\":\"z\",\"2\":\"w\"}]}")]
    public void ShouldConvertACommaValueFromObjectInputPastTheLimitLikeStringInput(
        string key,
        string value,
        int listLimit,
        string expected
    )
    {
        var decoded = Qs.Decode(
            new Dictionary<string, object?> { [key] = value },
            new DecodeOptions { Comma = true, ListLimit = listLimit }
        );

        CompatJson.ToJson(decoded).Should().Be(expected);
    }

    // A repeated key is appended to in place while the list stays within the limit. A decoder list (L, an
    // object?[]) or typed list (N, an int[]) that would take it past the limit makes the overflow object instead,
    // with its elements spread, like qs `combine`. Expected values are Node qs 6.17.2 with the same decoder.
    [Theory]
    [InlineData("a=x&a=y&a=L", 3, "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"p\",\"3\":\"q\"}}")]
    [InlineData("a=x&a=y&a=N", 3, "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":1,\"3\":2}}")]
    [InlineData("a=x&a=y&a=L", 4, "{\"a\":[\"x\",\"y\",\"p\",\"q\"]}")]
    [InlineData("a=x&a=y&a=N", 4, "{\"a\":[\"x\",\"y\",1,2]}")]
    [InlineData("a=x&a=y&a=L&a=z", 3, "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"p\",\"3\":\"q\",\"4\":\"z\"}}")]
    [InlineData("a=x&a=y&a=N&a=z", 3, "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":1,\"3\":2,\"4\":\"z\"}}")]
    [InlineData("a=x&a=y&a=N&a=L", 5,
        "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":1,\"3\":2,\"4\":\"p\",\"5\":\"q\"}}")]
    [InlineData("a=x&a=y&a=L&a=N", 4,
        "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"p\",\"3\":\"q\",\"4\":1,\"5\":2}}")]
    public void ShouldOverflowARepeatedKeyWhenADecoderListTakesItPastTheLimit(
        string query,
        int listLimit,
        string expected
    )
    {
        CompatJson.ToJson(Qs.Decode(query, ListDecoderOptions(listLimit))).Should().Be(expected);
    }

    [Theory]
    [InlineData("a=x&a=y&a=L")]
    [InlineData("a=x&a=y&a=N")]
    public void ShouldThrowWhenADecoderListTakesARepeatedKeyPastTheLimit(string query)
    {
        var options = ListDecoderOptions(3, throwOnLimitExceeded: true);

        var act = () => Qs.Decode(query, options);

        act.Should().Throw<InvalidOperationException>();
    }

    private static DecodeOptions ListDecoderOptions(int listLimit, bool throwOnLimitExceeded = false) => new()
    {
        ListLimit = listLimit,
        ThrowOnLimitExceeded = throwOnLimitExceeded,
        Decoder = (s, _) => s switch
        {
            "L" => new object?[] { "p", "q" },
            "N" => new[] { 1, 2 },
            _ => s
        }
    };

    [Fact]
    public void ShouldKeepAnIndexPastTheLimitWhenAPlainValueComesFirstInObjectInput()
    {
        var decoded = Qs.Decode(new Dictionary<string, object?> { ["m"] = "x", ["m[20]"] = "y" });

        CompatJson.ToJson(decoded).Should().Be("{\"m\":{\"0\":\"x\",\"20\":\"y\"}}");
    }

    #endregion

    #region decode: native input and decoder cases

    [Fact]
    public void ShouldNotReuseTheValueOfAnEarlierPairWhenADecoderReturnsNullForAKey()
    {
        var options = new DecodeOptions
        {
            Charset = Latin1,
            Comma = true,
            ListLimit = 1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, encoding, kind) =>
                kind == DecodeKind.Key && value == "z" ? null : Utils.Decode(value, encoding)
        };

        var decoded = Qs.Decode("a=b,c&z=x", options);

        CompatJson.ToJson(decoded).Should().Be("{\"a\":{\"0\":\"b\",\"1\":\"c\"}}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldKeepADateThatSharesAKeyWithABracketKeyAsAValue(bool strictMerge)
    {
        var date = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var options = new DecodeOptions { StrictMerge = strictMerge };

        var dateFirst = Qs.Decode(
            new Dictionary<string, object?> { ["b"] = date, ["b[c]"] = "x" },
            options
        );
        var dateLast = Qs.Decode(
            new Dictionary<string, object?> { ["b[c]"] = "x", ["b"] = date },
            options
        );

        var first = dateFirst["b"].Should().BeAssignableTo<IList<object?>>().Subject;
        first[0].Should().Be(date);
        first[1].Should().BeEquivalentTo(new Dictionary<string, object?> { ["c"] = "x" });

        var last = dateLast["b"].Should().BeAssignableTo<IList<object?>>().Subject;
        last[0].Should().BeEquivalentTo(new Dictionary<string, object?> { ["c"] = "x" });
        last[1].Should().Be(date);
    }

    [Fact]
    public void ShouldAppendADateAfterAnIndexAndBeforeAnAppend()
    {
        var date = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var afterIndex = Qs.Decode(new Dictionary<string, object?> { ["b[0]"] = "x", ["b"] = date });
        afterIndex["b"].Should().BeEquivalentTo(new List<object?> { "x", date });

        var beforeAppend = Qs.Decode(new Dictionary<string, object?> { ["b"] = date, ["b[]"] = "y" });
        beforeAppend["b"].Should().BeEquivalentTo(new List<object?> { date, "y" });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldMergeTwoDatesAtTheSameListIndexIntoAPairLikeTwoObjects(bool strictMerge)
    {
        // qs merges two lists index by index: two objects at one index merge, anything else is appended. A date
        // counts as an object there, and merging one opaque value into another pairs them, so qs 6.17.2 gives
        // a = [[d1, d2]]; a date and a string give a = [d1, "q"].
        var d1 = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var d2 = new DateTime(1970, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var options = new DecodeOptions { StrictMerge = strictMerge };

        var dates = Qs.Decode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { d1 }, ["[a]"] = new List<object?> { d2 } },
            options
        );
        var dateAndString = Qs.Decode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { d1 }, ["[a]"] = new List<object?> { "q" } },
            options
        );

        var pair = dates["a"].Should().BeAssignableTo<IList<object?>>().Which.Should().ContainSingle().Subject;
        pair.Should().BeAssignableTo<IList<object?>>().Which.Should().Equal(d1, d2);
        dateAndString["a"].Should().BeAssignableTo<IList<object?>>().Which.Should().Equal(d1, "q");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldAppendANumberAtATakenListIndexLikeAPrimitive(bool strictMerge)
    {
        // A number is a primitive to qs, so at a taken index it is appended, never paired: qs 6.17.2 gives
        // [1, 2], [1.5, d] and [d, 2], and appends a number after a map at the same index.
        var date = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var options = new DecodeOptions { StrictMerge = strictMerge };

        IList<object?> Merged(object? first, object? second) =>
            Qs.Decode(
                    new Dictionary<string, object?>
                    {
                        ["a"] = new List<object?> { first },
                        ["[a]"] = new List<object?> { second }
                    },
                    options
                )["a"]
                .Should().BeAssignableTo<IList<object?>>().Subject;

        Merged(1, 2).Should().Equal(1, 2);
        Merged(1L, 2.5m).Should().Equal(1L, 2.5m);
        Merged(1.5, date).Should().Equal(1.5, date);
        Merged(date, 2).Should().Equal(date, 2);

        var afterMap = Merged(new Dictionary<string, object?> { ["b"] = 1 }, 2);
        afterMap.Should().HaveCount(2);
        afterMap[0].Should().BeEquivalentTo(new Dictionary<string, object?> { ["b"] = 1 });
        afterMap[1].Should().Be(2);
    }

    [Fact]
    public void ShouldNotTurnAPrimitiveIntoAKeyOnADateWithoutStrictMerge()
    {
        var date = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var decoded = Qs.Decode(
            new Dictionary<string, object?> { ["b"] = date, ["[b]"] = "x" },
            new DecodeOptions { StrictMerge = false }
        );

        decoded["b"].Should().BeEquivalentTo(new List<object?> { date, "x" });
    }

    [Fact]
    public void ShouldWrapADateAfterABracketKeyWithoutStrictMerge()
    {
        var date = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var decoded = Qs.Decode(
            new Dictionary<string, object?> { ["b[c]"] = "x", ["b"] = date },
            new DecodeOptions { StrictMerge = false }
        );

        decoded["b"].Should().BeEquivalentTo(
            new List<object?> { new Dictionary<string, object?> { ["c"] = "x" }, date }
        );
    }

    [Fact]
    public void ShouldMergeCyclicValuesFromObjectInputWithoutRecursingForever()
    {
        var c1 = new Dictionary<string, object?> { ["b"] = "c" };
        c1["self"] = c1;
        var c2 = new Dictionary<string, object?> { ["b"] = "c" };
        c2["self"] = c2;

        var result = Qs.Decode(
            new Dictionary<string, object?> { ["a[0]"] = "x", ["a"] = new List<object?> { c1, c2 } }
        );

        var a = result["a"].Should().BeAssignableTo<IList<object?>>().Subject;
        a[0].Should().Be("x");
        var merged = a[1].Should().BeAssignableTo<IDictionary<string, object?>>().Subject;
        merged["b"].Should().BeEquivalentTo(new List<object?> { "c", "c" });
        merged["self"].Should().BeSameAs(merged);

        var same = new Dictionary<string, object?> { ["b"] = "c" };
        same["self"] = same;
        var twice = Qs.Decode(
            new Dictionary<string, object?> { ["a[0]"] = "x", ["a"] = new List<object?> { same, same } }
        );

        var twiceMerged = twice["a"].Should().BeAssignableTo<IList<object?>>().Subject[1]
            .Should().BeAssignableTo<IDictionary<string, object?>>().Subject;
        twiceMerged["b"].Should().BeEquivalentTo(new List<object?> { "c", "c" });
        twiceMerged["self"].Should().BeSameAs(twiceMerged);
    }

    #endregion

    #region decode: promoted conflicts and shared decoder maps

    [Fact]
    public void ShouldKeepAConflictWhenAnIndexPastTheEndPromotesTheConflictList()
    {
        // qs.parse('a=1&a[b]=2&a[5]=x') -> { a: ['1', { b: '2' }, 'x'] }
        CompatJson.ToJson(Qs.Decode("a=1&a[b]=2&a[5]=x")).Should().Be("{\"a\":[\"1\",{\"b\":\"2\"},\"x\"]}");

        // a[5] pads the conflict list ["1", { b: "2" }] past its end, which makes it a sparse list. It must stay a
        // conflict: the map merged next continues after index 5, so the scalar after it lands at 6 instead of
        // pairing with the map.
        // qs.parse('p[a]=1&p[a][b]=2&p[a][5]=x&p[a][c]=3&p.a=z', { allowDots: true })
        //   -> { p: { a: { 0: '1', 1: { b: '2' }, 5: 'x', 6: 'z', c: '3' } } }
        var decoded = Qs.Decode(
            "p[a]=1&p[a][b]=2&p[a][5]=x&p[a][c]=3&p.a=z",
            new DecodeOptions { AllowDots = true }
        );

        CompatJson.ToJson(decoded)
            .Should().Be("{\"p\":{\"a\":{\"0\":\"1\",\"1\":{\"b\":\"2\"},\"5\":\"x\",\"6\":\"z\",\"c\":\"3\"}}}");
    }

    [Fact]
    public void ShouldMarkAListPastTheLimitNamedWhenASharedDecoderMapWithANamedKeyMergesIntoIt()
    {
        // The decoder returns one map for both "M" values. a[25] makes it an overflow map, so at c it merges into
        // the list ["q"] as an array would; its "x" key makes the result an object past the limit, and c[] then
        // merges into index 0 instead of being appended at 26.
        // const M = { x: '1' };
        // qs.parse('a=M&a[25]=z&c[0]=q&c=M&c[]=w', { decoder: (s, d, c, t) => t === 'value' && s === 'M' ? M : d(s) })
        //   -> { a: { 25: 'z', x: '1' }, c: { 0: ['q', 'w'], 25: 'z', x: '1' } }
        var shared = new Dictionary<string, object?> { ["x"] = "1" };
        var options = new DecodeOptions { Decoder = (value, _) => value == "M" ? shared : value };

        var decoded = Qs.Decode("a=M&a[25]=z&c[0]=q&c=M&c[]=w", options);

        CompatJson.ToJson(decoded)
            .Should().Be("{\"a\":{\"25\":\"z\",\"x\":\"1\"},\"c\":{\"0\":[\"q\",\"w\"],\"25\":\"z\",\"x\":\"1\"}}");
        // Node qs leaves M as { 25: 'z', x: '1' }; QsNet merges a copy of what the decoder returned (README).
        shared.Should().BeEquivalentTo(new Dictionary<string, object?> { ["x"] = "1" });
    }

    [Fact]
    public void ShouldKeepGeneratedIndicesWhenAScalarGoesInFrontOfASharedOverflowMap()
    {
        // The decoder returns one map for both "N" values. At p.m it becomes an overflow map with "w" appended
        // past 2^53 - 1; at p.t the scalar "s" goes in front of it. The map has no index 0, so its keys keep
        // their names.
        // const N = { k: '1' };
        // qs.parse('p[m]=N&p[m][9007199254740991]=v&p.m=w&p[t]=s&p.t=N',
        //   { allowDots: true, decoder: (s, d, c, t) => t === 'value' && s === 'N' ? N : d(s) })
        //   -> p.t: { 0: 's', 9007199254740991: 'v', 9007199254740992: 'w', NaN: '1' }
        // Decision D9: the key "k" keeps its name where Node qs passes it through parseInt and gets NaN.
        var shared = new Dictionary<string, object?> { ["k"] = "1" };
        var options = new DecodeOptions
        {
            AllowDots = true,
            Decoder = (value, _) => value == "N" ? shared : value
        };

        var decoded = Qs.Decode("p[m]=N&p[m][9007199254740991]=v&p.m=w&p[t]=s&p.t=N", options);

        CompatJson.ToJson(decoded).Should().Be(
            "{\"p\":{" +
            "\"m\":{\"k\":\"1\",\"9007199254740991\":\"v\",\"9007199254740992\":\"w\"}," +
            "\"t\":{\"0\":\"s\",\"k\":\"1\",\"9007199254740991\":\"v\",\"9007199254740992\":\"w\"}}}"
        );
        shared.Should().BeEquivalentTo(new Dictionary<string, object?> { ["k"] = "1" });
    }

    [Fact]
    public void ShouldSpreadAReadOnlyCollectionADecoderReturnsForARepeatedKey()
    {
        // A read-only collection that is not an ICollection still has a known length, so it is appended in place
        // while it fits and takes the general path past the limit.
        // qs.parse('a=1&a=2&a=X', { decoder: (s, d, c, t) => t === 'value' && s === 'X' ? ['p', 'q'] : d(s) })
        //   -> { a: ['1', '2', 'p', 'q'] }; with arrayLimit: 3 -> { a: { 0: '1', 1: '2', 2: 'p', 3: 'q' } }
        var options = new DecodeOptions { Decoder = (value, _) => value == "X" ? new ReadOnlyItems("p", "q") : value };

        CompatJson.ToJson(Qs.Decode("a=1&a=2&a=X", options)).Should().Be("{\"a\":[\"1\",\"2\",\"p\",\"q\"]}");
        CompatJson.ToJson(Qs.Decode("a=1&a=2&a=X", options.CopyWith(listLimit: 3)))
            .Should().Be("{\"a\":{\"0\":\"1\",\"1\":\"2\",\"2\":\"p\",\"3\":\"q\"}}");
    }

    private sealed class ReadOnlyItems(params object?[] items) : IReadOnlyList<object?>
    {
        public object? this[int index] => items[index];
        public int Count => items.Length;
        public IEnumerator<object?> GetEnumerator() => ((IEnumerable<object?>)items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
    }

    #endregion

    #region encode: comma format (Decision B)

    // Flags: r = CommaRoundTrip, v = EncodeValuesOnly, e = Encode false, n = StrictNullHandling, 1 = RFC 1738,
    // w = WHATWG, l = ISO-8859-1.
    [Theory]
    [InlineData("{\"a\":[\"b\",\"c\",\"d\"]}", "", "a=b,c,d")]
    [InlineData("{\"a\":[\"b\",\"c\",\"d\"]}", "r", "a=b,c,d")]
    [InlineData("{\"a\":[\"c,d\",\"e\"]}", "", "a=c%2Cd,e")]
    [InlineData("{\"a\":[\"c,d\",\"e\"]}", "r", "a=c%2Cd,e")]
    [InlineData("{\"a\":[\"c,d\",\"e\"]}", "v", "a=c%2Cd,e")]
    [InlineData("{\"a\":[\"c,d\",\"e\"]}", "rv", "a=c%2Cd,e")]
    [InlineData("{\"a\":[\"c,d\",\"e\"]}", "e", "a=c,d,e")]
    [InlineData("{\"a b\":[\"c,d\",\"e\"]}", "", "a%20b=c%2Cd,e")]
    [InlineData("{\"a\":{\"b\":[\"c\",\"d\"]}}", "", "a%5Bb%5D=c,d")]
    [InlineData("{\"a\":[\"b c\",\"d,e\"]}", "1", "a=b+c,d%2Ce")]
    [InlineData("{\"a\":[\"b c\",\"d,e\"]}", "", "a=b%20c,d%2Ce")]
    [InlineData("{\"a\":[\"~ x\",\"*\"]}", "w", "a=%7E+x,*")]
    [InlineData("{\"a\":[\"\"]}", "n", "a=")]
    [InlineData("{\"a\":[\"\"]}", "rn", "a%5B%5D=")]
    [InlineData("{\"a\":[\"\"]}", "vn", "a=")]
    [InlineData("{\"a\":[\"\"]}", "en", "a=")]
    [InlineData("{\"a\":[\"\"]}", "", "a=")]
    [InlineData("{\"a\":[\"\"]}", "r", "a%5B%5D=")]
    [InlineData("{\"a\":[\"\",\"\"]}", "n", "a=,")]
    [InlineData("{\"a\":[null]}", "n", "a")]
    [InlineData("{\"a\":[null]}", "", "a=")]
    [InlineData("{\"a\":[null,\"b\"]}", "", "a=,b")]
    [InlineData("{\"a\":[\"b\",null]}", "n", "a=b,")]
    [InlineData("{\"a\":[\",\",\"\",\"c,d%\"]}", "", "a=%2C,,c%2Cd%25")]
    [InlineData("{\"a\":[\",\",\"\",\"c,d%\"]}", "v", "a=%2C,,c%2Cd%25")]
    [InlineData("{\"a\":[\"é\",\"b c\",\"€\"]}", "l", "a=%E9,b%20c,%26%238364%3B")]
    [InlineData("{\"a\":[\"é\",\"b c\",\"€\"]}", "lv", "a=%E9,b%20c,%26%238364%3B")]
    [InlineData("{\"a\":[\"b\",{\"toString\":\"x\"},\"c\"]}", "", "a=b,%5Bobject%20Object%5D,c")]
    [InlineData("{\"a\":[[1,2],3]}", "", "a=1%2C2,3")]
    [InlineData("{\"a\":[[1,2],3]}", "e", "a=1,2,3")]
    [InlineData("{\"a\":[\"x\"]}", "r", "a%5B%5D=x")]
    [InlineData("{\"a\":[\"x\"]}", "", "a=x")]
    [InlineData("{\"a\":[]}", "r", "")]
    [InlineData("{\"a\":[true,false,1.5]}", "", "a=true,false,1.5")]
    [InlineData("{\"a\":[\"x y\"],\"b\":\"c d\"}", "1", "a=x+y&b=c+d")]
    public void ShouldEncodeEachCommaItemAndSeparateThemWithALiteralComma(string json, string flags, string expected)
    {
        var options = new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            CommaRoundTrip = flags.Contains('r') ? true : null,
            EncodeValuesOnly = flags.Contains('v'),
            Encode = !flags.Contains('e'),
            StrictNullHandling = flags.Contains('n'),
            Format = flags.Contains('1') ? Format.Rfc1738 : flags.Contains('w') ? Format.Whatwg : Format.Rfc3986,
            Charset = flags.Contains('l') ? Latin1 : Encoding.UTF8
        };

        Qs.Encode(FromJson(JsonDocument.Parse(json).RootElement), options).Should().Be(expected);
    }

    [Fact]
    public void ShouldRoundTripCommaItemsContainingCommas()
    {
        var data = new Dictionary<string, object?> { ["a"] = new List<object?> { "x,y", "z" } };
        var query = Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma });

        query.Should().Be("a=x%2Cy,z");
        CompatJson.ToJson(Qs.Decode(query, new DecodeOptions { Comma = true }))
            .Should().Be("{\"a\":[\"x,y\",\"z\"]}");
        Qs.Encode(new Dictionary<string, object?> { ["a"] = "x,y,z" }).Should().Be("a=x%2Cy%2Cz");
    }

    [Fact]
    public void ShouldOmitAnEmptyCommaListOfOnlyAnEmptyStringWhenSkippingNulls()
    {
        // Node qs writes `a=` here (an array of only "" is not null). QsNet's SkipNulls also omits empty-string
        // values (DIV_skipNulls_empty_string), so the joined empty string is omitted like `{ a: "" }`.
        var options = new EncodeOptions { ListFormat = ListFormat.Comma, SkipNulls = true };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { "" } }, options).Should().Be("");
        Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { "", "" } }, options)
            .Should().Be("a=,");
    }

    [Fact]
    public void ShouldPassEachCommaItemToACustomEncoderAndKeepTheSeparatorLiteral()
    {
        var seen = new List<string>();
        var options = new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            Encoder = (value, _, _) =>
            {
                seen.Add(value?.ToString() ?? "null");
                return "<" + value + ">";
            }
        };

        var encoded = Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { "x,y", "z" } }, options);

        encoded.Should().Be("<a>=<x,y>,<z>");
        seen.Should().Equal("x,y", "z", "a");
    }

    [Fact]
    public void ShouldNotEncodeTheKeyWithEncodeValuesOnlyButEncodeEachCommaItem()
    {
        var options = new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true };

        Qs.Encode(new Dictionary<string, object?> { ["a b"] = new List<object?> { "c d", "e,f" } }, options)
            .Should().Be("a b=c%20d,e%2Cf");
    }

    [Fact]
    public void ShouldSerializeADateInANestedCommaListWithSerializeDate()
    {
        var date = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var data = new Dictionary<string, object?> { ["a"] = new List<object?> { new List<object?> { date }, "x" } };

        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false })
            .Should().Be("a=1970-01-01T00:00:00.0000000Z,x");
        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma })
            .Should().Be("a=1970-01-01T00%3A00%3A00.0000000Z,x");

        var nested = new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { new List<object?> { 1, new List<object?> { date } }, "x" }
        };
        Qs.Encode(
                nested,
                new EncodeOptions
                {
                    ListFormat = ListFormat.Comma,
                    Encode = false,
                    DateSerializer = d => ((long)(d - DateTime.UnixEpoch).TotalMilliseconds).ToString()
                }
            )
            .Should().Be("a=1,0,x");
    }

    [Fact]
    public void ShouldJoinACyclicNestedCommaListAsEmpty()
    {
        var date = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var cyclic = new List<object?> { date };
        cyclic.Add(cyclic);

        Qs.Encode(
                new Dictionary<string, object?> { ["a"] = cyclic },
                new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false }
            )
            .Should().Be("a=1970-01-01T00:00:00.0000000Z,1970-01-01T00:00:00.0000000Z,");
        cyclic[0].Should().Be(date); // the input is not changed
    }

    private static object? FromJson(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(property => property.Name, property => FromJson(property.Value)),
            JsonValueKind.Array => element.EnumerateArray().Select(FromJson).ToList(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => element.TryGetInt64(out var integer) ? integer : element.GetDouble(),
            _ => null
        };

    #endregion

    #region encode: filter entries, charset sentinel

    [Fact]
    public void ShouldSkipNullFilterEntriesBelowTheTopLevel()
    {
        var data = new Dictionary<string, object?>
        {
            ["x"] = new Dictionary<string, object?> { ["null"] = "y", ["c"] = "d" }
        };

        Qs.Encode(data, new EncodeOptions { Filter = new IterableFilter(new List<object?> { "x", null }) })
            .Should().Be("");
        Qs.Encode(data, new EncodeOptions { Filter = new IterableFilter(new List<object?> { "x", null, "c" }) })
            .Should().Be("x%5Bc%5D=d");
    }

    [Fact]
    public void ShouldNotSelectAnEmptyNestedKeyForANullFilterEntry()
    {
        var data = new Dictionary<string, object?>
        {
            ["x"] = new Dictionary<string, object?> { [""] = "y", ["c"] = "d" }
        };

        Qs.Encode(data, new EncodeOptions { Filter = new IterableFilter(new List<object?> { "x", null, "c" }) })
            .Should().Be("x%5Bc%5D=d");
    }

    [Theory]
    [InlineData(false, false, "")]
    [InlineData(true, false, "")]
    [InlineData(true, true, "")]
    public void ShouldWriteNothingWhenNoPairIsWrittenEvenWithACharsetSentinel(
        bool charsetSentinel,
        bool addQueryPrefix,
        string expected
    )
    {
        var options = new EncodeOptions
        {
            CharsetSentinel = charsetSentinel,
            AddQueryPrefix = addQueryPrefix,
            SkipNulls = true
        };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = null }, options).Should().Be(expected);
        Qs.Encode(new Dictionary<string, object?>(), options).Should().Be(expected);
    }

    [Fact]
    public void ShouldStillWriteTheCharsetSentinelAheadOfAnyPair()
    {
        Qs.Encode(
                new Dictionary<string, object?> { ["a"] = "b" },
                new EncodeOptions { CharsetSentinel = true, AddQueryPrefix = true }
            )
            .Should().Be("?utf8=%E2%9C%93&a=b");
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

    #region decode: a key sent both plain and with [] (upstream 33059e1)

    // Upstream 33059e1 (after 6.17.2); expected values are Node qs 6.17.2's. Cases that need options added
    // after 6.17.2, Symbol keys or JavaScript prototype keys are not ported.

    public static TheoryData<string, DecodeOptions, string> PlainAndBracketSpellings =>
        new()
        {
            { "a[]=x&a[]=z&a=y", new DecodeOptions(), "{\"a\":[\"x\",\"z\",\"y\"]}" },
            { "a[]=x&a=y", new DecodeOptions { Depth = 0 }, "{\"a[]\":\"x\",\"a\":\"y\"}" },
            { "a[]&a=x", new DecodeOptions { AllowEmptyLists = true }, "{\"a\":[\"x\"]}" },
            { "a[0]=x&a[0][]=y", new DecodeOptions(), "{\"a\":[\"x\",[\"y\"]]}" },
            { "a[]=x&a[][]=y", new DecodeOptions(), "{\"a\":[\"x\",\"y\"]}" },
            { "a[][b]=x&a[][b][]=y", new DecodeOptions(), "{\"a\":[{\"b\":[\"x\",\"y\"]}]}" },
            { "a[]x=v0&a[1]=v1&a[]x[]=v2", new DecodeOptions(), "{\"a\":[\"v0\",\"v1\",\"v2\"]}" },
            { "a[]=x&a=y&a[b]=z", new DecodeOptions(), "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"b\":\"z\"}}" },
            {
                "a[]=x&a=y&a.b=z",
                new DecodeOptions { AllowDots = true },
                "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"b\":\"z\"}}"
            },
            {
                "a=x,y&a=z&a[]=w",
                new DecodeOptions { Comma = true, ListLimit = 1 },
                "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\",\"3\":\"w\"}}"
            },
        };

    [Theory]
    [MemberData(nameof(PlainAndBracketSpellings))]
    public void PlainAndBracketSpellingsOfOneKeyCombineLikeNode(
        string query,
        DecodeOptions options,
        string expectedJson
    )
    {
        CompatJson.ToJson(Qs.Decode(query, options)).Should().Be(expectedJson);
    }

    [Fact]
    public void AKeyTheDecoderRenamesJoinsTheOtherSpellings()
    {
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
            {
                var decoded = Utils.Decode(value, charset);
                return kind == DecodeKind.Key && decoded == "a[]" ? "b" : decoded;
            }
        };

        CompatJson.ToJson(Qs.Decode("a[]=1&b=2&b[]=3", options)).Should().Be("{\"b\":[\"1\",\"2\",\"3\"]}");
    }

    [Fact]
    public void StrictDepthStillThrowsForAnotherKeyAfterBothSpellings()
    {
        var act = () => Qs.Decode("a[]=x&a=y&b[c][d]=1", new DecodeOptions { Depth = 1, StrictDepth = true });

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AListTheDecoderReturnsTwiceIsNotMutated()
    {
        var shared = new List<object?> { "s" };
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, _, kind) => kind == DecodeKind.Value && value == "S" ? shared : value
        };

        // Updated from Node qs 6.17.2 (["s","s","x"]) to upstream 0ca5fa89 (["s","x","s"]).
        CompatJson.ToJson(Qs.Decode("a=S&a[]=x&a=S", options)).Should().Be("{\"a\":[\"s\",\"x\",\"s\"]}");
        shared.Should().Equal("s");
    }

    #endregion

    #region decode: plain and [] values keep input order (upstream 0ca5fa89)

    // Upstream 0ca5fa89 (post-6.17.2): expected values are verified against Node qs at 0ca5fa89.
    // Cases requiring unreleased post-6.17.2 options (strictEmptyHandling/emptyValue) or non-string
    // key decoder return values (DecodeKey explicitly rejects non-strings) are excluded.

    public static TheoryData<string, DecodeOptions, string> PlainAndBracketInputOrderCases =>
        new()
        {
            { "a[]=x&a=y&a[]=z", new DecodeOptions(), "{\"a\":[\"x\",\"y\",\"z\"]}" },
            { "a=x&a[]=y&a=z", new DecodeOptions(), "{\"a\":[\"x\",\"y\",\"z\"]}" },
            { "a[]=x&a=y&a[]=z&a[]=w", new DecodeOptions(), "{\"a\":[\"x\",\"y\",\"z\",\"w\"]}" },
            {
                "a[]=x&a=y&a[]=z",
                new DecodeOptions { ListLimit = 1 },
                "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\"}}"
            },
            {
                "a=x&a[]=y&a=z&a=w",
                new DecodeOptions { ListLimit = 1 },
                "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\",\"3\":\"w\"}}"
            },
            { "a[b]=x&a[b][]=y&a[b]=z", new DecodeOptions(), "{\"a\":{\"b\":[\"x\",\"y\",\"z\"]}}" },
            {
                "a[x]&a[x][]&a[x]=",
                new DecodeOptions { StrictNullHandling = true },
                "{\"a\":{\"x\":[null,null,\"\"]}}"
            },
            {
                "a=v0&a[]=v1,v2&a=v3",
                new DecodeOptions { Comma = true },
                "{\"a\":[\"v0\",[\"v1\",\"v2\"],\"v3\"]}"
            },
            {
                "a=1,2&a[]=x&a=3",
                new DecodeOptions { Comma = true },
                "{\"a\":[\"1\",\"2\",\"x\",\"3\"]}"
            },
            {
                "a[]=1,2&a=x&a[]=3,4",
                new DecodeOptions { Comma = true },
                "{\"a\":[[\"1\",\"2\"],\"x\",[\"3\",\"4\"]]}"
            },
            {
                "a=1,2,3&a[]=x&a=y",
                new DecodeOptions { Comma = true, ListLimit = 2 },
                "{\"a\":{\"0\":\"1\",\"1\":\"2\",\"2\":\"3\",\"3\":\"x\",\"4\":\"y\"}}"
            },
            { "b=x&b[]=y&b=z&=w", new DecodeOptions(), "{\"b\":[\"x\",\"y\",\"z\"]}" },
            {
                "a.b=x&a.b[]=y&a.b=z",
                new DecodeOptions { AllowDots = true },
                "{\"a\":{\"b\":[\"x\",\"y\",\"z\"]}}"
            },
            {
                "a[b%252ec]=x&a[b%252Ec][]=y&a[b%252ec]=z",
                new DecodeOptions { AllowDots = true, DecodeDotInKeys = true },
                "{\"a\":{\"b.c\":[\"x\",\"y\",\"z\"]}}"
            },
            {
                "a[]&a=x&a[]=y",
                new DecodeOptions { AllowEmptyLists = true },
                "{\"a\":[\"\",\"x\",\"y\"]}"
            },
            {
                "a[]&a=x&a[]",
                new DecodeOptions { AllowEmptyLists = true, StrictNullHandling = true },
                "{\"a\":[null,\"x\",null]}"
            },
            {
                "a=x&a[]=y&a=z",
                new DecodeOptions { ListLimit = 0 },
                "{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"z\"}}"
            },
            { "5[]=x&b=1&5=y", new DecodeOptions(), "{\"5\":[\"x\",\"y\"],\"b\":\"1\"}" },
            {
                "a[\u0661]=x&a[\u0661][]=y&a[\u0661]=z",
                new DecodeOptions(),
                "{\"a\":{\"\u0661\":[\"x\",\"y\",\"z\"]}}"
            },
            // QsNet treats prototype-named keys and substrings uniformly as ordinary string keys.
            {
                "__proto__[]=x&__proto__=y&__proto__[]=z",
                new DecodeOptions(),
                "{\"__proto__\":[\"x\",\"y\",\"z\"]}"
            },
            {
                "x__proto__y=1&x__proto__y[]=2&x__proto__y=3",
                new DecodeOptions(),
                "{\"x__proto__y\":[\"1\",\"2\",\"3\"]}"
            },
            // Non-folding controls (identical in 6.17.2 and 0ca5fa89).
            {
                "a[]=x&a=y&a[]=z",
                new DecodeOptions { Duplicates = Duplicates.First },
                "{\"a\":[\"x\",\"z\",\"y\"]}"
            },
            {
                "a=x&a[]=y&a=z",
                new DecodeOptions { Duplicates = Duplicates.Last },
                "{\"a\":[\"z\",\"y\"]}"
            },
            {
                "a=x&a[]=y&a=z",
                new DecodeOptions { ParseLists = false },
                "{\"a\":{\"0\":[\"x\",\"y\"],\"1\":\"z\"}}"
            },
            {
                "a[]&a=x",
                new DecodeOptions { AllowEmptyLists = true, StrictNullHandling = true },
                "{\"a\":[\"x\"]}"
            },
            { "a[0]=x&a[0][]=y&a[0]=z", new DecodeOptions(), "{\"a\":[[\"x\",\"z\",\"y\"]]}" },
            { "a[01]=x&a[01][]=y&a[01]=z", new DecodeOptions(), "{\"a\":{\"01\":[\"x\",\"z\",\"y\"]}}" },
            {
                "a=w&a[b]=x&a[b][]=y&a[b]=z",
                new DecodeOptions(),
                "{\"a\":{\"0\":\"w\",\"1\":{\"b\":[\"x\",\"z\"]},\"b\":[\"y\"]}}"
            },
            {
                "a[b]=x&a[b][]=y&a[b]=z",
                new DecodeOptions { Depth = 1 },
                "{\"a\":{\"b\":{\"0\":\"x\",\"1\":\"z\",\"[]\":\"y\"}}}"
            },
            {
                "a[]=x&a=y&a[]=z&a[b]=w",
                new DecodeOptions(),
                "{\"a\":{\"0\":\"x\",\"1\":\"z\",\"2\":\"y\",\"b\":\"w\"}}"
            },
            {
                "a[][b]=x&a[][b][]=y&a[][b]=z",
                new DecodeOptions(),
                "{\"a\":[{\"b\":[\"x\",\"z\",\"y\"]}]}"
            },
        };

    [Theory]
    [MemberData(nameof(PlainAndBracketInputOrderCases))]
    public void PlainAndBracketValuesKeepInputOrder(
        string query,
        DecodeOptions options,
        string expectedJson
    )
    {
        CompatJson.ToJson(Qs.Decode(query, options)).Should().Be(expectedJson);
    }

    [Fact]
    public void FoldedBracketSpellingsPreserveSurvivorKeyInsertionOrder()
    {
        var r1 = Qs.Decode("a[]=x&b=1&a=y&a[]=z&c=2");
        r1.Keys.Should().Equal("a", "b", "c");
        CompatJson.ToJson(r1).Should().Be("{\"a\":[\"x\",\"y\",\"z\"],\"b\":\"1\",\"c\":\"2\"}");

        var r2 = Qs.Decode("b=1&a=x&c=2&a[]=y&a=z");
        r2.Keys.Should().Equal("b", "a", "c");
        CompatJson.ToJson(r2).Should().Be("{\"b\":\"1\",\"a\":[\"x\",\"y\",\"z\"],\"c\":\"2\"}");

        var multi = Qs.Decode("p[]=1&q=a&p=2&r=ok&q[]=b&p[]=3&q=c");
        multi.Keys.Should().Equal("p", "q", "r");
        CompatJson.ToJson(multi).Should()
            .Be("{\"p\":[\"1\",\"2\",\"3\"],\"q\":[\"a\",\"b\",\"c\"],\"r\":\"ok\"}");
    }

    [Fact]
    public void FoldedBracketSpellingsSupportRenamingDecoderStrictErrorsAndBorrowedContainers()
    {
        var renaming = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
            {
                var decoded = Utils.Decode(value, charset);
                return kind == DecodeKind.Key && decoded == "x" ? "a[]" : decoded;
            }
        };
        CompatJson.ToJson(Qs.Decode("a[]=1&a=2&x=3", renaming)).Should().Be("{\"a\":[\"1\",\"2\",\"3\"]}");

        Action limitExceeded = () =>
            Qs.Decode("a=x&a[]=y&a=z", new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true });
        limitExceeded.Should().Throw<InvalidOperationException>().WithMessage("*List limit exceeded*");

        Action limitBeforeDepth = () => Qs.Decode(
            "a[]=x&a=y&b[c][d]=1",
            new DecodeOptions { Depth = 1, StrictDepth = true, ListLimit = 1, ThrowOnLimitExceeded = true }
        );
        limitBeforeDepth.Should().Throw<InvalidOperationException>().WithMessage("*List limit exceeded*");

        Action depthBeforeLimit = () => Qs.Decode(
            "b[c][d]=1&a[]=x&a=y",
            new DecodeOptions { Depth = 1, StrictDepth = true, ListLimit = 1, ThrowOnLimitExceeded = true }
        );
        depthBeforeLimit.Should().Throw<InvalidOperationException>().WithMessage("*depth*");

        var readOnly = new List<object?> { "E" }.AsReadOnly();
        var readOnlyOpts = new DecodeOptions
        {
            DecoderWithKind = (value, _, kind) => kind == DecodeKind.Value && value == "S" ? readOnly : value
        };
        CompatJson.ToJson(Qs.Decode("a=S&a[]=x&a=S", readOnlyOpts)).Should().Be("{\"a\":[\"E\",\"x\",\"E\"]}");

        // Borrowed overflow map returned by custom decoder must never be mutated on first duplicate or replay.
        var borrowedOverflow = new Dictionary<object, object?> { ["0"] = "1", ["1"] = "2" };
        Utils.MarkOverflow(borrowedOverflow, 1);
        var overflowOpts = new DecodeOptions
        {
            ListLimit = 1,
            DecoderWithKind = (value, _, kind) =>
                kind == DecodeKind.Value && value == "B" ? borrowedOverflow : value
        };
        CompatJson.ToJson(Qs.Decode("a=B&a[]=x&a=y", overflowOpts)).Should()
            .Be("{\"a\":{\"0\":\"1\",\"1\":\"2\",\"2\":\"x\",\"3\":\"y\"}}");
        borrowedOverflow.Count.Should().Be(2);
        borrowedOverflow["0"].Should().Be("1");
        borrowedOverflow["1"].Should().Be("2");
    }

    private sealed class SingleUseEnumerable(params object?[] items) : IEnumerable<object?>
    {
        private bool _consumed;

        public IEnumerator<object?> GetEnumerator()
        {
            if (_consumed)
                throw new InvalidOperationException("Enumerable can only be enumerated once.");
            _consumed = true;
            foreach (var item in items)
                yield return item;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CountingEnumerable(params object?[] items) : IEnumerable<object?>
    {
        public int Enumerations { get; set; }

        public IEnumerator<object?> GetEnumerator()
        {
            Enumerations++;
            foreach (var item in items)
                yield return item;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void FoldedBracketSpellingsSnapshotLazyEnumerablesOnceWithoutLosingElements()
    {
        static IEnumerable<object?> CapturedOnce(IEnumerator<object?> it)
        {
            while (it.MoveNext())
                yield return it.Current;
        }

        // Later-token and first-token captured-enumerator iterators keep their elements.
        var it1 = ((IEnumerable<object?>)["x"]).GetEnumerator();
        CompatJson.ToJson(
            Qs.Decode(
                "a=t&a[]=b&a=S",
                new DecodeOptions
                {
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? CapturedOnce(it1) : v
                }
            )
        ).Should().Be("{\"a\":[\"t\",\"b\",\"x\"]}");

        var it2 = ((IEnumerable<object?>)["x"]).GetEnumerator();
        CompatJson.ToJson(
            Qs.Decode(
                "a=S&a[]=b&a=t",
                new DecodeOptions
                {
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? CapturedOnce(it2) : v
                }
            )
        ).Should().Be("{\"a\":[\"x\",\"b\",\"t\"]}");

        // Single-use IEnumerable throwing on second enumeration succeeds across first, later, and fold-only paths.
        var singleUseOpts = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? new SingleUseEnumerable("x") : v
        };
        CompatJson.ToJson(Qs.Decode("a=t&a[]=b&a=S", singleUseOpts)).Should().Be("{\"a\":[\"t\",\"b\",\"x\"]}");
        CompatJson.ToJson(Qs.Decode("a=S&a[]=b&a=t", singleUseOpts)).Should().Be("{\"a\":[\"x\",\"b\",\"t\"]}");
        CompatJson.ToJson(Qs.Decode("a=S&a=t&a[]=b", singleUseOpts)).Should().Be("{\"a\":[\"x\",\"t\",\"b\"]}");
        CompatJson.ToJson(Qs.Decode("a=S&a[]=b", singleUseOpts)).Should().Be("{\"a\":[\"x\",\"b\"]}");
        CompatJson.ToJson(Qs.Decode("a[]=b&a=S", singleUseOpts)).Should().Be("{\"a\":[\"b\",\"x\"]}");
        CompatJson.ToJson(Qs.Decode("a[]=S&a=t", singleUseOpts)).Should().Be("{\"a\":[[\"x\"],\"t\"]}");
        CompatJson.ToJson(Qs.Decode("a=S&b[]=b&a=t", singleUseOpts)).Should()
            .Be("{\"a\":[\"x\",\"t\"],\"b\":[\"b\"]}");
        CompatJson.ToJson(Qs.Decode("b=S&a=1&a[]=2&a=3", singleUseOpts)).Should()
            .Be("{\"b\":[\"x\"],\"a\":[\"1\",\"2\",\"3\"]}");

        // Repeatable lazy enumerable is enumerated at most once per combined token and once on output copy when uncombined.
        var counted = new CountingEnumerable("x");
        var countedOpts = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? counted : v
        };
        CompatJson.ToJson(Qs.Decode("a=S&a[]=b&a=t", countedOpts)).Should().Be("{\"a\":[\"x\",\"b\",\"t\"]}");
        counted.Enumerations.Should().Be(1);

        counted.Enumerations = 0;
        CompatJson.ToJson(Qs.Decode("a=S&a=t&a[]=b", countedOpts)).Should().Be("{\"a\":[\"x\",\"t\",\"b\"]}");
        counted.Enumerations.Should().Be(1);

        counted.Enumerations = 0;
        CompatJson.ToJson(Qs.Decode("a=t&a[]=b&a=S", countedOpts)).Should().Be("{\"a\":[\"t\",\"b\",\"x\"]}");
        counted.Enumerations.Should().Be(1);

        // The exact same lazy enumerable instance repeated across tokens in one decode is snapshotted once (Grd7-).
        counted.Enumerations = 0;
        CompatJson.ToJson(Qs.Decode("a=S&a[]=b&a=S", countedOpts)).Should().Be("{\"a\":[\"x\",\"b\",\"x\"]}");
        counted.Enumerations.Should().Be(1);

        // Two distinct lazy enumerable instances on the same folded group are each enumerated once.
        var countedA = new CountingEnumerable("x");
        var countedB = new CountingEnumerable("y");
        CompatJson.ToJson(
            Qs.Decode(
                "a=S1&a[]=b&a=S2",
                new DecodeOptions
                {
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value
                        ? v switch { "S1" => countedA, "S2" => countedB, _ => v }
                        : v
                }
            )
        ).Should().Be("{\"a\":[\"x\",\"b\",\"y\"]}");
        countedA.Enumerations.Should().Be(1);
        countedB.Enumerations.Should().Be(1);

        counted.Enumerations = 0;
        var uncombined = Qs.Decode("b=S&a=1&a[]=2&a=3", countedOpts);
        CompatJson.ToJson(uncombined["a"]).Should().Be("[\"1\",\"2\",\"3\"]");
        CompatJson.ToJson(uncombined["b"]).Should().Be("[\"x\"]");
        uncombined["b"].Should().NotBeSameAs(counted);
        counted.Enumerations.Should().Be(1);

        // Non-folding overflow map + `[]` merge with opaque objects stays on the merge path.
        var d1 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var d2 = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var overflowMergeOpts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 2,
            DecoderWithKind = (v, _, k) =>
                k == DecodeKind.Value ? v switch { "D1" => d1, "D2" => d2, _ => v } : v
        };
        var overflowMerged = Qs.Decode("a=D1,x,y&a[3]=z&a[]=D2", overflowMergeOpts);
        var overflowMap = overflowMerged["a"].Should().BeOfType<Dictionary<string, object?>>().Subject;
        overflowMap["0"].Should().BeOfType<List<object?>>().Which.Should().Equal(d1, d2);
        overflowMap["1"].Should().Be("x");
        overflowMap["2"].Should().Be("y");
        overflowMap["3"].Should().Be("z");

        // Non-folding control with parseLists=false and duplicates=Last.
        var noListsOpts = new DecodeOptions
        {
            ParseLists = false,
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? new SingleUseEnumerable("x") : v
        };
        CompatJson.ToJson(Qs.Decode("a=S&a=t", noListsOpts)).Should().Be("{\"a\":[\"x\",\"t\"]}");
        CompatJson.ToJson(Qs.Decode("a=t&a=S", noListsOpts)).Should().Be("{\"a\":[\"t\",\"x\"]}");
        CompatJson.ToJson(
            Qs.Decode(
                "a=S&a=t",
                new DecodeOptions
                {
                    Duplicates = Duplicates.Last,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? new SingleUseEnumerable("x") : v
                }
            )
        ).Should().Be("{\"a\":\"t\"}");
    }

    #endregion
}
