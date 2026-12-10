using System;
using System.Collections.Generic;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Behaviors introduced by Node qs 6.16.1 through 6.17.1. Expected values come from the qs 6.17.1 reference
///     implementation, except where a test names a documented cross-port decision (D4, D6, D9, D10).
/// </summary>
public class Qs6171CompatibilityTests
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

    #endregion

    #region decode: merging

    [Theory]
    [InlineData("a[]=x&a=", "{\"a\":[\"x\"]}")]
    [InlineData("a=x&a[b]=", "{\"a\":[\"x\",{\"b\":\"\"}]}")]
    [InlineData("a[0]=x&a[b]=y&a=z", "{\"a\":[{\"0\":\"x\",\"b\":\"y\"},\"z\"]}")]
    [InlineData("a[25]=x&a[b]=y&a=z", "{\"a\":{\"25\":\"x\",\"26\":\"z\",\"b\":\"y\"}}")]
    [InlineData("a=z&a[25]=x&a[b]=q", "{\"a\":{\"0\":\"z\",\"26\":\"x\",\"b\":\"q\"}}")]
    [InlineData("a[b]=c&a=d&a=e", "{\"a\":{\"0\":\"d\",\"1\":\"e\",\"b\":\"c\"}}")]
    [InlineData("a[-1]=x", "{\"a\":{\"-1\":\"x\"}}")]
    [InlineData("a[01]=x", "{\"a\":{\"01\":\"x\"}}")]
    public void ShouldMergeLikeQs6171(string query, string expectedJson)
    {
        ToJson(Qs.Decode(query)).Should().Be(expectedJson);
    }

    [Fact]
    public void ShouldKeepNullTargetWithStrictNullHandling()
    {
        var options = new DecodeOptions { StrictNullHandling = true };

        ToJson(Qs.Decode("a&a[b]=x", options)).Should().Be("{\"a\":[null,{\"b\":\"x\"}]}");
        ToJson(Qs.Decode("a[b]=x&a", options)).Should().Be("{\"a\":{\"b\":\"x\"}}");
    }

    [Fact]
    public void ShouldCountElementsNotHolesWhenAppendingToSparseList()
    {
        ToJson(Qs.Decode("a[1]=b&a[19]=c&a[]=d", new DecodeOptions { ListLimit = 2 }))
            .Should().Be("{\"a\":{\"0\":\"d\",\"1\":\"b\",\"19\":\"c\"}}");
    }

    [Theory]
    [InlineData("a=b&a[]=c", 0)]
    [InlineData("a=b&a=c", 0)]
    [InlineData("a[]=b&a[]=c", 1)]
    public void ShouldThrowWhenCollidingValuesExceedTheLimit(string query, int listLimit)
    {
        var act = () => Qs.Decode(query, new DecodeOptions { ListLimit = listLimit, ThrowOnLimitExceeded = true });

        act.Should().Throw<InvalidOperationException>().WithMessage("List limit exceeded*");
    }

    #endregion

    #region decode: comma and numeric entities

    [Fact]
    public void ShouldOverflowOversizedCommaListAfterSplitting()
    {
        var options = new DecodeOptions { Comma = true, ListLimit = 2 };

        ToJson(Qs.Decode("a=1,2,3", options)).Should().Be("{\"a\":{\"0\":\"1\",\"1\":\"2\",\"2\":\"3\"}}");
        // A bracketed comma list is one element of the outer list.
        ToJson(Qs.Decode("a[]=1,2,3", options)).Should().Be("{\"a\":[[\"1\",\"2\",\"3\"]]}");
    }

    [Fact]
    public void ShouldInterpretNumericEntitiesPerCommaElement()
    {
        var options = new DecodeOptions { Comma = true, Charset = Latin1, InterpretNumericEntities = true };

        ToJson(Qs.Decode("a=%26%2397%3B,%26%2398%3B", options)).Should().Be("{\"a\":[\"a\",\"b\"]}");
    }

    [Fact]
    public void ShouldInterpretDecimalEntitiesOnly()
    {
        var options = new DecodeOptions { Charset = Latin1, InterpretNumericEntities = true };

        Qs.Decode("a=%26%2355357%3B%26%2356489%3B&b=%26%23x41%3B&c=", options)
            .Should().BeEquivalentTo(
                new Dictionary<string, object?> { ["a"] = "💩", ["b"] = "&#x41;", ["c"] = "" }
            );
    }

    #endregion

    #region decode: keys

    [Theory]
    [InlineData("a.[b]=x", 5, "{\"a.\":{\"b\":\"x\"}}")]
    [InlineData("a..[b]=x", 5, "{\"a..\":{\"b\":\"x\"}}")]
    [InlineData("a.b=x", 0, "{\"a[b]\":\"x\"}")]
    [InlineData("a.b.c=x", 1, "{\"a\":{\"b\":{\"[c]\":\"x\"}}}")]
    public void ShouldConvertDotsLikeQs6171(string query, int depth, string expectedJson)
    {
        ToJson(Qs.Decode(query, new DecodeOptions { AllowDots = true, Depth = depth }))
            .Should().Be(expectedJson);
    }

    [Theory]
    [InlineData("[[]=x", "{\"[[]\":\"x\"}")]
    [InlineData("[a][b=x", "{\"a\":{\"[b\":\"x\"}}")]
    [InlineData("a[b[c=x", "{\"a\":{\"[b[c\":\"x\"}}")]
    public void ShouldKeepUnterminatedBracketGroupsAsOneSegment(string query, string expectedJson)
    {
        ToJson(Qs.Decode(query)).Should().Be(expectedJson);
    }

    [Fact]
    public void ShouldTreatIndicesUpToTwoToThe53MinusOneAsCanonical()
    {
        // Decision D9: 2^53 - 1 is the largest canonical index; larger numeric keys are ordinary keys.
        var overflow = Qs.Decode("a[9007199254740991]=x&a=y");
        ToJson(overflow).Should().Be("{\"a\":{\"9007199254740991\":\"x\",\"9007199254740992\":\"y\"}}");

        // qs would append at 2^53 + 1, which rounds back onto 2^53 and overwrites "x".
        var plain = Qs.Decode("a[9007199254740992]=x&a=y");
        ToJson(plain).Should().Be("{\"a\":[{\"9007199254740992\":\"x\"},\"y\"]}");
    }

    #endregion

    #region decode: structured input

    [Fact]
    public void ShouldNotMutateStructuredInput()
    {
        var list = new List<object?> { "y" };
        var input = new Dictionary<string, object?> { ["a"] = list, ["a[1]"] = "z" };

        var decoded = Qs.Decode(input);

        decoded["a"].Should().BeEquivalentTo(new List<object?> { "y", "z" });
        decoded["a"].Should().NotBeSameAs(list);
        list.Should().Equal("y");
    }

    [Fact]
    public void ShouldCheckStructuredBracketListLength()
    {
        var options = new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true };

        var act = () => Qs.Decode(
            new Dictionary<string, object?> { ["a[]"] = "x", ["a"] = new List<object?> { "y", "z" } },
            options
        );
        act.Should().Throw<InvalidOperationException>();

        // Decision D10: a numeric parent key indexes the structured list value.
        var indexed = () => Qs.Decode(
            new Dictionary<string, object?> { ["0[]"] = new List<object?> { new List<object?> { "y", "z" } } },
            options
        );
        indexed.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ShouldMergeCyclicStructuredValuesWithoutRecursingForever()
    {
        // Decision D6: a (target, source) pair already being merged is not merged again.
        var x = new Dictionary<string, object?>();
        x["self"] = x;
        var y = new Dictionary<string, object?>();
        y["self"] = y;

        var decoded = Qs.Decode(new Dictionary<string, object?> { ["a"] = x, ["a[self]"] = y });

        var a = decoded["a"].Should().BeOfType<Dictionary<string, object?>>().Subject;
        a.Should().ContainKey("self");
        x["self"].Should().BeSameAs(x);
        y["self"].Should().BeSameAs(y);
    }

    #endregion

    private static string ToJson(object? value)
    {
        var sb = new StringBuilder();
        Write(value);
        return sb.ToString();

        void Write(object? v)
        {
            switch (v)
            {
                case null:
                    sb.Append("null");
                    break;
                case string s:
                    sb.Append('"').Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
                    break;
                case IDictionary<string, object?> map:
                    sb.Append('{');
                    var first = true;
                    foreach (var key in SortedKeys(map.Keys))
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Write(key);
                        sb.Append(':');
                        Write(map[key]);
                    }

                    sb.Append('}');
                    break;
                case IEnumerable<object?> list:
                    sb.Append('[');
                    var firstItem = true;
                    foreach (var item in list)
                    {
                        if (!firstItem) sb.Append(',');
                        firstItem = false;
                        Write(item);
                    }

                    sb.Append(']');
                    break;
                default:
                    sb.Append(v);
                    break;
            }
        }
    }

    // JavaScript key order: canonical integer keys ascending, then the other keys in insertion order.
    private static List<string> SortedKeys(IEnumerable<string> keys)
    {
        var numeric = new List<(ulong Index, string Key)>();
        var other = new List<string>();
        foreach (var key in keys)
            if (key.Length > 0 && (key == "0" || key[0] != '0') && ulong.TryParse(key, out var index) &&
                index <= 4294967294UL && index.ToString() == key)
                numeric.Add((index, key));
            else
                other.Add(key);

        numeric.Sort((a, b) => a.Index.CompareTo(b.Index));
        var result = new List<string>(numeric.Count + other.Count);
        foreach (var (_, key) in numeric)
            result.Add(key);
        result.AddRange(other);
        return result;
    }
}
