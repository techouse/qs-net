using System;
using System.Collections.Generic;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Encoding behaviors introduced by Node qs 6.16.1 through 6.17.1. Expected values come from the qs 6.17.1 reference
///     implementation, except for the comma format, which follows qs 6.17.2 (each element is encoded on its own), and
///     where a test names a documented cross-port decision (D4, D6, D9, D10). Node qs has no counterpart to
///     <c>Format.Whatwg</c>.
/// </summary>
public class Qs6171EncodeCompatibilityTests
{
    private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

    #region encode

    [Fact]
    public void ShouldEncodeWithWhatwgFormat()
    {
        var options = new EncodeOptions { Format = Format.Whatwg };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = "b c*~()!'-._" }, options)
            .Should().Be("a=b+c*%7E%28%29%21%27-._");
        Qs.Encode(new Dictionary<string, object?> { ["k~*"] = "v" }, options)
            .Should().Be("k%7E*=v");
    }

    [Fact]
    public void ShouldEncodePlusInLatin1()
    {
        Qs.Encode(
                new Dictionary<string, object?> { ["a"] = "x+y" },
                new EncodeOptions { Charset = Latin1 }
            )
            .Should().Be("a=x%2By");
    }

    [Fact]
    public void ShouldEncodeLoneSurrogateAsReplacementCharacter()
    {
        Qs.Encode(new Dictionary<string, object?> { ["a"] = "\uD83D" }).Should().Be("a=%EF%BF%BD");
    }

    [Fact]
    public void ShouldEncodeEmptyListKeyUnlessEncodingValuesOnly()
    {
        var data = new Dictionary<string, object?> { ["a b"] = new List<object?>() };

        Qs.Encode(data, new EncodeOptions { AllowEmptyLists = true }).Should().Be("a%20b[]");
        Qs.Encode(data, new EncodeOptions { AllowEmptyLists = true, EncodeValuesOnly = true })
            .Should().Be("a b[]");
    }

    [Fact]
    public void ShouldKeepEncodingMapValuesWithCommaAndEncodeValuesOnly()
    {
        var options = new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true };

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b c"] = "x y" }
                },
                options
            )
            .Should().Be("a[b c]=x%20y");
        Qs.Encode(
                new Dictionary<string, object?> { ["a"] = new List<object?> { "x y", "z" } },
                options
            )
            .Should().Be("a=x%20y,z");
    }

    [Fact]
    public void ShouldCoerceCommaValuesLikeJavaScript()
    {
        var comma = new EncodeOptions { ListFormat = ListFormat.Comma };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { true, false } }, comma)
            .Should().Be("a=true,false");
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["x"] = 1 },
                        new List<object?> { "b", "c" }
                    }
                },
                comma
            )
            .Should().Be("a=%5Bobject%20Object%5D,b%2Cc");
    }

    [Theory]
    [InlineData(false, "a=hello,world")]
    [InlineData(true, "a=hello,world")]
    public void ShouldJoinByteArraysInACommaListAsText(bool encodeValuesOnly, string expected)
    {
        // qs joins a Buffer as its text; QsNet reads a byte[] with the charset, as for a single value.
        var options = new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = encodeValuesOnly };

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "hello"u8.ToArray(), "world" }
                },
                options
            )
            .Should().Be(expected);
    }

    [Fact]
    public void ShouldPassOriginalCommaElementsToCustomEncoder()
    {
        var options = new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            EncodeValuesOnly = true,
            Encoder = (value, _, _) => value switch
            {
                bool => "bool",
                int => "int",
                _ => "str"
            }
        };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { true, 12 } }, options)
            .Should().Be("a=bool,int");
    }

    [Fact]
    public void ShouldFormatStrictNullKeysInEveryMode()
    {
        Qs.Encode(
                new Dictionary<string, object?> { ["a%20b"] = null },
                new EncodeOptions { Format = Format.Whatwg, StrictNullHandling = true, EncodeValuesOnly = true }
            )
            .Should().Be("a+b");
        Qs.Encode(
                new Dictionary<string, object?> { ["a b"] = null },
                new EncodeOptions { Format = Format.Rfc1738, StrictNullHandling = true }
            )
            .Should().Be("a+b");
    }

    [Fact]
    public void ShouldKeepTiedKeysInFilterOrderWhenSorting()
    {
        var root = new Dictionary<string, object?>();
        var filter = new List<object?> { "root" };
        var expected = new List<string>();
        for (var i = 0; i < 18; i++)
        {
            var key = $"k{i:00}";
            root[key] = key;
            filter.Add(key);
            expected.Add($"root[{key}]={key}");
        }

        Qs.Encode(
                new Dictionary<string, object?> { ["root"] = root },
                new EncodeOptions { Filter = new IterableFilter(filter), Encode = false, Sort = (_, _) => 0 }
            )
            .Should().Be(string.Join("&", expected));
    }

    [Fact]
    public void ShouldApplySortToIterableFilterAtNestedLevels()
    {
        var data = new Dictionary<string, object?>
        {
            ["z"] = new Dictionary<string, object?> { ["b"] = 1, ["a"] = 2 },
            ["a"] = new Dictionary<string, object?> { ["d"] = 1, ["c"] = 2 }
        };

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Filter = new IterableFilter(new List<object?> { "z", "a", "b", "c", "d" }),
                    Sort = (x, y) => string.CompareOrdinal(x?.ToString(), y?.ToString())
                }
            )
            .Should().Be("a%5Bc%5D=2&a%5Bd%5D=1&z%5Ba%5D=2&z%5Bb%5D=1");
    }

    [Fact]
    public void ShouldCoerceContainerElementsOfACommaListWithEncodeValuesOnly()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = new List<object?>
            {
                new Dictionary<string, object?> { ["x"] = 1 },
                new List<object?> { "b", "c" }
            }
        };

        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true })
            .Should().Be("a=%5Bobject%20Object%5D,b%2Cc");
        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma })
            .Should().Be("a=%5Bobject%20Object%5D,b%2Cc");
    }

    [Fact]
    public void ShouldJoinDeeplyNestedCommaListsWithoutRecursing()
    {
        object? deep = new List<object?> { "x" };
        for (var i = 0; i < 5; i++)
            deep = new List<object?> { deep, "y" };
        var options = new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = deep }, options).Should().Be("a=x,y,y,y,y,y");

        // Deep enough to overflow the call stack if the join recursed.
        object? veryDeep = new List<object?> { "x" };
        for (var i = 0; i < 200_000; i++)
            veryDeep = new List<object?> { veryDeep };
        Utils.ToJsString(veryDeep).Should().Be("x");
    }

    #endregion
}
