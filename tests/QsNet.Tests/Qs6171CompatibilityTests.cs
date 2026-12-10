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
    public void ShouldCoerceCommaValuesLikeJavaScript()
    {
        var comma = new EncodeOptions { ListFormat = ListFormat.Comma };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { true, false } }, comma)
            .Should().Be("a=true%2Cfalse");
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
            .Should().Be("a=%5Bobject%20Object%5D%2Cb%2Cc");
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
        // [, "b"] has one element and a hole, so appending stays within a limit of 2 even when strict.
        ToJson(Qs.Decode("a[1]=b&a=x", new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true }))
            .Should().Be("{\"a\":[\"b\",\"x\"]}");
    }

    [Fact]
    public void ShouldMergeArrayIndexKeysFirstLikeJavaScriptObjects()
    {
        ToJson(Qs.Decode("[0]=a&0=b")).Should().Be("{\"0\":[\"b\",\"a\"]}");
        ToJson(Qs.Decode("b[0]=x&1=c&[1]=d")).Should().Be("{\"1\":[\"c\",\"d\"],\"b\":[\"x\"]}");
    }

    [Fact]
    public void ShouldReadAliasedSourceValuesAfterEarlierMerges()
    {
        var shared = new Dictionary<string, object?>
        {
            ["x"] = new Dictionary<string, object?> { ["y"] = "new" },
            ["y"] = "old"
        };

        var decoded = Qs.Decode(
            new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["x"] = shared },
                ["[a]"] = shared
            }
        );

        ToJson(decoded).Should().Be(
            "{\"a\":{\"x\":{\"x\":{\"y\":\"new\"},\"y\":[\"old\",\"new\"]},\"y\":[\"old\",\"new\"]}}"
        );
        shared["y"].Should().Be("old");
    }

    [Fact]
    public void ShouldTerminateWhenCustomDecoderReturnsCyclicMaps()
    {
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, _, kind) =>
            {
                if (kind == DecodeKind.Key)
                    return value;

                var self = new Dictionary<string, object?>();
                self["self"] = self;
                return self;
            }
        };

        var decoded = Qs.Decode("a=x&a[self]=x", options);

        decoded["a"].Should().BeAssignableTo<IDictionary<string, object?>>()
            .Which.Should().ContainKey("self");
    }

    [Fact]
    public void ShouldInterpretNumericEntitiesInCustomDecodedLists()
    {
        var options = new DecodeOptions
        {
            Charset = Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, _, kind) =>
                kind == DecodeKind.Key
                    ? value
                    : new List<object?> { "&#66;", new List<object?> { "&#67;", "&#68;" } }
        };

        // Like qs, each element is interpreted through its JavaScript string form.
        ToJson(Qs.Decode("b=two", options)).Should().Be("{\"b\":[\"B\",\"C,D\"]}");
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

    [Fact]
    public void ShouldSkipOccupiedKeysWhenGrowingPastTwoToThe53MinusOne()
    {
        // Decision D9: qs computes these indices in doubles, so they collide with (and overwrite) the existing
        // plain "9007199254740992" key. QsNet moves on to the next free index instead.
        var appended = Qs.Decode("a[9007199254740991]=x&a[9007199254740992]=w&a=y");
        ToJson(appended).Should().Be(
            "{\"a\":{\"9007199254740991\":\"x\",\"9007199254740992\":\"w\",\"9007199254740993\":\"y\"}}"
        );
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
    public void ShouldCountOnlyAListOrStringAtTheIndexedStructuredValue()
    {
        var options = new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true };

        // Decision D10: a string counts its length; an index past the end or any other value counts as 0.
        FluentActions.Invoking(() => Qs.Decode(
                new Dictionary<string, object?> { ["0[]"] = new List<object?> { "abc" } },
                options
            ))
            .Should().Throw<InvalidOperationException>();
        ToJson(Qs.Decode(new Dictionary<string, object?> { ["5[]"] = new List<object?> { "abc" } }, options))
            .Should().Be("{\"5\":[\"abc\"]}");
        ToJson(Qs.Decode(new Dictionary<string, object?> { ["0[]"] = new List<object?> { 5 } }, options))
            .Should().Be("{\"0\":[5]}");
    }

    [Fact]
    public void ShouldInterpretEntitiesInASharedCustomDecodedListOncePerToken()
    {
        var shared = new List<object?> { "&#38;#65;" };
        var options = new DecodeOptions
        {
            Charset = Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? shared : Utils.Decode(value, charset)
        };

        ToJson(Qs.Decode("a=x&b=x", options)).Should().Be("{\"a\":[\"&#65;\"],\"b\":[\"&#65;\"]}");
        shared.Should().Equal("&#38;#65;");
    }

    [Fact]
    public void ShouldMergeNestedStructuredKeysInJavaScriptKeyOrder()
    {
        // "1" is inserted first, but Object.keys visits "0" first, before the walk of "1" rewrites S["0"].
        var s = new Dictionary<string, object?>
        {
            ["1"] = new Dictionary<string, object?> { ["0"] = "new" },
            ["0"] = "old"
        };
        var t = new Dictionary<string, object?> { ["1"] = s };

        var decoded = Qs.Decode(new Dictionary<string, object?> { ["a"] = t, ["[a]"] = s });

        ToJson(decoded).Should().Be(
            "{\"a\":{\"0\":\"old\",\"1\":{\"0\":[\"old\",\"new\"],\"1\":{\"0\":\"new\"}}}}"
        );
    }

    [Fact]
    public void ShouldVisitStructuredKeysPastTheLargestArrayIndexInInsertionOrder()
    {
        var decoded = Qs.Decode(new Dictionary<string, object?>
        {
            ["b"] = "y",
            ["4294967295"] = "x",
            ["4294967294"] = "z"
        });

        ToJson(decoded).Should().Be("{\"4294967294\":\"z\",\"b\":\"y\",\"4294967295\":\"x\"}");
    }

    [Fact]
    public void ShouldKeepAnEmptyBracketAsIndexZeroWhenListsAreOff()
    {
        ToJson(Qs.Decode("a[]=b", new DecodeOptions { ParseLists = false }))
            .Should().Be("{\"a\":{\"0\":\"b\"}}");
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

    [Theory]
    [InlineData(
        "x[a][b]=c&x[a]=d&x[a][e]=f&x.a=g",
        "{\"x\":{\"a\":{\"0\":{\"b\":\"c\"},\"1\":\"d\",\"2\":\"g\",\"e\":\"f\"}}}"
    )]
    [InlineData(
        "x[a][b]=c&x[a]=d&x[a][e]=f&x[a][30]=y&x.a=g",
        "{\"x\":{\"a\":{\"0\":{\"b\":\"c\"},\"1\":\"d\",\"30\":\"y\",\"31\":\"g\",\"e\":\"f\"}}}"
    )]
    [InlineData(
        "x[a][b]=c&x[a]=d&x[a][e]=f&x[a][2]=y&x.a=g",
        "{\"x\":{\"a\":{\"0\":{\"b\":\"c\"},\"1\":\"d\",\"2\":\"y\",\"3\":\"g\",\"e\":\"f\"}}}"
    )]
    public void ShouldAppendStrictMergeConflictsAfterTheLastIndexOfAConflictMap(string query, string expectedJson)
    {
        var options = new DecodeOptions { StrictMerge = true, AllowDots = true };

        ToJson(Qs.Decode(query, options)).Should().Be(expectedJson);
    }

    [Fact]
    public void ShouldThrowWhenAStrictMergeConflictMapReachesTheListLimit()
    {
        const string query = "x[a][b]=c&x[a]=d&x[a][e]=f&x.a=g";
        DecodeOptions Options(int limit) => new()
        {
            StrictMerge = true,
            AllowDots = true,
            ListLimit = limit,
            ThrowOnLimitExceeded = true
        };

        FluentActions.Invoking(() => Qs.Decode(query, Options(2)))
            .Should().Throw<InvalidOperationException>();
        ToJson(Qs.Decode(query, Options(3)))
            .Should().Be("{\"x\":{\"a\":{\"0\":{\"b\":\"c\"},\"1\":\"d\",\"2\":\"g\",\"e\":\"f\"}}}");
    }

    [Fact]
    public void ShouldCountOnlyACombinedCommaListTowardsTheListLimit()
    {
        DecodeOptions Options(Duplicates duplicates) => new()
        {
            Comma = true,
            Duplicates = duplicates,
            ListLimit = 2,
            ThrowOnLimitExceeded = true
        };

        ToJson(Qs.Decode("a=1,2&a=3,4", Options(Duplicates.Last))).Should().Be("{\"a\":[\"3\",\"4\"]}");
        FluentActions.Invoking(() => Qs.Decode("a=1,2&a=3,4", Options(Duplicates.Combine)))
            .Should().Throw<InvalidOperationException>();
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
