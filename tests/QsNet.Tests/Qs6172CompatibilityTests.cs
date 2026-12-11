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
