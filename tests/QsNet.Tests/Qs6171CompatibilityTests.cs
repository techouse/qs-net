using System;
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
///     Decoding behaviors introduced by Node qs 6.16.1 through 6.17.1. Expected values come from the qs 6.17.1 reference
///     implementation, except where a test names a documented cross-port decision (D4, D6, D9, D10).
/// </summary>
public class Qs6171CompatibilityTests
{
    private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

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
        CompatJson.ToJson(Qs.Decode(query)).Should().Be(expectedJson);
    }

    [Fact]
    public void ShouldKeepNullTargetWithStrictNullHandling()
    {
        var options = new DecodeOptions { StrictNullHandling = true };

        CompatJson.ToJson(Qs.Decode("a&a[b]=x", options)).Should().Be("{\"a\":[null,{\"b\":\"x\"}]}");
        CompatJson.ToJson(Qs.Decode("a[b]=x&a", options)).Should().Be("{\"a\":{\"b\":\"x\"}}");
    }

    [Fact]
    public void ShouldCountElementsNotHolesWhenAppendingToSparseList()
    {
        // [, "b"] has one element and a hole, so appending stays within a limit of 2 even when strict.
        CompatJson.ToJson(Qs.Decode("a[1]=b&a=x", new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true }))
            .Should().Be("{\"a\":[\"b\",\"x\"]}");
    }

    [Fact]
    public void ShouldMergeArrayIndexKeysFirstLikeJavaScriptObjects()
    {
        CompatJson.ToJson(Qs.Decode("[0]=a&0=b")).Should().Be("{\"0\":[\"b\",\"a\"]}");
        CompatJson.ToJson(Qs.Decode("b[0]=x&1=c&[1]=d")).Should().Be("{\"1\":[\"c\",\"d\"],\"b\":[\"x\"]}");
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

        CompatJson.ToJson(decoded).Should().Be(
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
        CompatJson.ToJson(Qs.Decode("b=two", options)).Should().Be("{\"b\":[\"B\",\"C,D\"]}");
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

        CompatJson.ToJson(Qs.Decode("a=1,2,3", options)).Should().Be("{\"a\":{\"0\":\"1\",\"1\":\"2\",\"2\":\"3\"}}");
        // A bracketed comma list is one element of the outer list.
        CompatJson.ToJson(Qs.Decode("a[]=1,2,3", options)).Should().Be("{\"a\":[[\"1\",\"2\",\"3\"]]}");
    }

    [Fact]
    public void ShouldInterpretNumericEntitiesPerCommaElement()
    {
        var options = new DecodeOptions { Comma = true, Charset = Latin1, InterpretNumericEntities = true };

        CompatJson.ToJson(Qs.Decode("a=%26%2397%3B,%26%2398%3B", options)).Should().Be("{\"a\":[\"a\",\"b\"]}");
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
        CompatJson.ToJson(Qs.Decode(query, new DecodeOptions { AllowDots = true, Depth = depth }))
            .Should().Be(expectedJson);
    }

    [Theory]
    [InlineData("[[]=x", "{\"[[]\":\"x\"}")]
    [InlineData("[a][b=x", "{\"a\":{\"[b\":\"x\"}}")]
    [InlineData("a[b[c=x", "{\"a\":{\"[b[c\":\"x\"}}")]
    public void ShouldKeepUnterminatedBracketGroupsAsOneSegment(string query, string expectedJson)
    {
        CompatJson.ToJson(Qs.Decode(query)).Should().Be(expectedJson);
    }

    [Fact]
    public void ShouldTreatIndicesUpToTwoToThe53MinusOneAsCanonical()
    {
        // Decision D9: 2^53 - 1 is the largest canonical index; larger numeric keys are ordinary keys.
        var overflow = Qs.Decode("a[9007199254740991]=x&a=y");
        CompatJson.ToJson(overflow).Should().Be("{\"a\":{\"9007199254740991\":\"x\",\"9007199254740992\":\"y\"}}");

        // qs would append at 2^53 + 1, which rounds back onto 2^53 and overwrites "x".
        var plain = Qs.Decode("a[9007199254740992]=x&a=y");
        CompatJson.ToJson(plain).Should().Be("{\"a\":[{\"9007199254740992\":\"x\"},\"y\"]}");
    }

    [Theory]
    [InlineData(
        "99",
        "98",
        "{\"v\":{\"0\":\"before\",\"1\":{\"k\":\"initial\"},\"2\":\"s1\",\"99\":\"i\",\"100\":\"original\",\"101\":\"s2\"}}"
    )]
    [InlineData(
        "9007199254740991",
        "9007199254740990",
        "{\"v\":{\"0\":\"before\",\"1\":{\"k\":\"initial\"},\"2\":\"s1\",\"9007199254740992\":\"original\",\"9007199254740993\":\"s2\",\"9007199254740991\":\"i\"}}"
    )]
    public void ShouldShiftIndicesAConflictMapGenerated(string top, string below, string expectedZ)
    {
        // The in-range case is qs 6.17.1's output; Decision D9 keeps the same shift past 2^53 - 1 (where keys are
        // not array indices, so they keep insertion order).
        var shared = new Dictionary<string, object?> { ["v"] = new Dictionary<string, object?> { ["k"] = "initial" } };

        var decoded = Qs.Decode(new Dictionary<string, object?>
        {
            ["a"] = shared,
            ["a[v]"] = "s1",
            ["a[v]tail"] = new Dictionary<string, object?> { [top] = "original" },
            ["a[v]tail2"] = "s2",
            [$"a[v][{below}]"] = "i",
            ["z"] = new Dictionary<string, object?> { ["v"] = "before" },
            ["[z]"] = shared
        });

        CompatJson.ToJson(decoded["z"]).Should().Be(expectedZ);
    }

    [Fact]
    public void ShouldSkipOccupiedKeysWhenGrowingPastTwoToThe53MinusOne()
    {
        // Decision D9: qs computes these indices in doubles, so they collide with (and overwrite) the existing
        // plain "9007199254740992" key. QsNet moves on to the next free index instead.
        var appended = Qs.Decode("a[9007199254740991]=x&a[9007199254740992]=w&a=y");
        CompatJson.ToJson(appended).Should().Be(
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
        CompatJson.ToJson(Qs.Decode(new Dictionary<string, object?> { ["5[]"] = new List<object?> { "abc" } }, options))
            .Should().Be("{\"5\":[\"abc\"]}");
        CompatJson.ToJson(Qs.Decode(new Dictionary<string, object?> { ["0[]"] = new List<object?> { 5 } }, options))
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

        CompatJson.ToJson(Qs.Decode("a=x&b=x", options)).Should().Be("{\"a\":[\"&#65;\"],\"b\":[\"&#65;\"]}");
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

        CompatJson.ToJson(decoded).Should().Be(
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

        decoded.Keys.Should().Equal("4294967294", "b", "4294967295");
        CompatJson.ToJson(decoded).Should().Be("{\"4294967294\":\"z\",\"b\":\"y\",\"4294967295\":\"x\"}");
    }

    [Fact]
    public void ShouldOrderFlatQueryKeysLikeJavaScript()
    {
        Qs.Decode("b=y&4294967295=x&4294967294=z").Keys.Should().Equal("4294967294", "b", "4294967295");
    }

    [Fact]
    public void ShouldShowTheFinalContentsOfAListTheDecoderChangesLater()
    {
        // qs calls the decoder for every value first and keeps live references, so both keys see "two".
        var shared = new List<object?> { "one" };
        var calls = 0;
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
            {
                if (kind != DecodeKind.Value)
                    return Utils.Decode(value, charset);
                shared[0] = ++calls == 1 ? "one" : "two";
                return shared;
            }
        };

        var decoded = Qs.Decode("a=x&b=y", options);

        CompatJson.ToJson(decoded).Should().Be("{\"a\":[\"two\"],\"b\":[\"two\"]}");
        decoded["a"].Should().NotBeSameAs(shared);
        // One copier per query keeps a container the decoder returned for several values shared. (qs ends with
        // equal but distinct arrays, because compaction rebuilds them; the contents are what match.)
        decoded["a"].Should().BeSameAs(decoded["b"]);
    }

    [Fact]
    public void ShouldCombineDuplicatesWithTheCurrentContentsOfAReusedDecoderList()
    {
        // The decoder grows one list on every call. qs reads it through a live reference, so combining "a"
        // with itself sees ["x", "y"] twice, and a limit of 3 is exceeded.
        DecodeOptions Options(int limit, bool throwOnLimit)
        {
            var shared = new List<object?>();
            return new DecodeOptions
            {
                ListLimit = limit,
                ThrowOnLimitExceeded = throwOnLimit,
                DecoderWithKind = (value, charset, kind) =>
                {
                    if (kind != DecodeKind.Value)
                        return Utils.Decode(value, charset);
                    shared.Add(value);
                    return shared;
                }
            };
        }

        CompatJson.ToJson(Qs.Decode("a=x&a=y", Options(20, false)))
            .Should().Be("{\"a\":[\"x\",\"y\",\"x\",\"y\"]}");
        CompatJson.ToJson(Qs.Decode("a=x&a=y", Options(3, false)))
            .Should().Be("{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"x\",\"3\":\"y\"}}");
        FluentActions.Invoking(() => Qs.Decode("a=x&a=y", Options(3, true)))
            .Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ShouldInterpretEntitiesInADecoderListAfterTheWholeCommaGroupIsDecoded()
    {
        // qs decodes every comma value before it interprets entities, so it sees the list the decoder changed.
        var inner = new List<object?> { "&#65;" };
        var options = new DecodeOptions
        {
            Comma = true,
            Charset = Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, charset, kind) =>
            {
                if (kind != DecodeKind.Value)
                    return Utils.Decode(value, charset);
                if (value == "x")
                    return inner;
                inner[0] = "&#66;";
                return "&#67;";
            }
        };

        CompatJson.ToJson(Qs.Decode("a=x,y", options)).Should().Be("{\"a\":[\"B\",\"C\"]}");
    }

    [Fact]
    public void ShouldReadADecodedSequenceOnce()
    {
        var sequence = new CountingSequence(3);
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? sequence : Utils.Decode(value, charset)
        };

        var query = string.Join("&", Enumerable.Range(0, 200).Select(i => $"k{i}=x"));
        var decoded = Qs.Decode(query, options);

        decoded.Should().HaveCount(200);
        CompatJson.ToJson(decoded["k0"]).Should().Be("[\"v\",\"v\",\"v\"]");
        sequence.Enumerations.Should().Be(1);
    }

    [Fact]
    public void ShouldKeepADecodedSetWithItsComparerAndAsOneBracketElement()
    {
        DecodeOptions Returning(object result) => new()
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? result : Utils.Decode(value, charset)
        };
        var byReference = new HashSet<object?>(System.Collections.Generic.ReferenceEqualityComparer.Instance)
        {
            new string('x', 1),
            new string('x', 1)
        };
        var ints = new HashSet<int> { 1, 2 };

        Qs.Decode("a=x", Returning(byReference))["a"]
            .Should().BeOfType<HashSet<object?>>().Which.Should().HaveCount(2);
        Qs.Decode("a=x", Returning(ints))["a"].Should().BeSameAs(ints);
        var pushed = Qs.Decode("a[]=x", Returning(new HashSet<object?> { "x", "y" }))["a"]
            .Should().BeOfType<List<object?>>().Subject;
        pushed.Should().ContainSingle().Which.Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void ShouldTreatADecodedArrayLikeAListForCommaLimitsAndEntities()
    {
        object? Returning(string? value, Encoding? charset, DecodeKind kind, object result) =>
            kind == DecodeKind.Value ? result : Utils.Decode(value, charset);
        var three = new[] { "a", "b", "c" };

        FluentActions.Invoking(() => Qs.Decode("a=x", new DecodeOptions
        {
            Comma = true,
            ListLimit = 2,
            ThrowOnLimitExceeded = true,
            DecoderWithKind = (v, c, k) => Returning(v, c, k, three)
        }))
            .Should().Throw<InvalidOperationException>();
        CompatJson.ToJson(Qs.Decode("a=x", new DecodeOptions
        {
            Comma = true,
            ListLimit = 2,
            DecoderWithKind = (v, c, k) => Returning(v, c, k, three)
        }))
            .Should().Be("{\"a\":{\"0\":\"a\",\"1\":\"b\",\"2\":\"c\"}}");
        CompatJson.ToJson(Qs.Decode("a=x", new DecodeOptions
        {
            Charset = Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (v, c, k) => Returning(v, c, k, new[] { "&#65;", "&#66;" })
        }))
            .Should().Be("{\"a\":[\"A\",\"B\"]}");
    }

    [Fact]
    public void ShouldNotUpdateAMapInsideANonGenericCollectionTheDecoderReturned()
    {
        var inner = new Dictionary<object, object?> { ["x"] = "old" };
        var queue = new System.Collections.Queue();
        queue.Enqueue(inner);
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value && value == "s" ? queue : Utils.Decode(value, charset)
        };

        var decoded = Qs.Decode("a=s&a[0][y]=new", options);

        inner.Should().Equal(new Dictionary<object, object?> { ["x"] = "old" });
        CompatJson.ToJson(decoded).Should().Be("{\"a\":[{\"x\":\"old\",\"y\":\"new\"}]}");
    }

    [Fact]
    public void ShouldKeepAMapSharedBetweenAValueAndADecodedSet()
    {
        var map = new Dictionary<string, object?> { ["k"] = "v" };
        var set = new HashSet<object?> { map };
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind != DecodeKind.Value ? Utils.Decode(value, charset) : value == "x" ? map : set
        };

        var decoded = Qs.Decode("a=x&b=y", options);

        var member = decoded["b"].Should().BeOfType<HashSet<object?>>().Which.Should().ContainSingle().Subject;
        member.Should().BeSameAs(decoded["a"]);
        member.Should().BeOfType<Dictionary<string, object?>>();
        ((object)map).Should().NotBeSameAs(decoded["a"]);
    }

    [Fact]
    public void ShouldPushADecodedListAsOneBracketElement()
    {
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? (value == "x" ? new[] { "x", "y" } : value) : Utils.Decode(value, charset)
        };

        CompatJson.ToJson(Qs.Decode("a[]=x&a[]=z", options)).Should().Be("{\"a\":[[\"x\",\"y\"],\"z\"]}");
    }

    [Fact]
    public void ShouldRecognizeLatin1WithCustomFallbacks()
    {
        var latin1 = Encoding.GetEncoding(28591, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

        Qs.Decode("a=%26%2365%3B", new DecodeOptions { Charset = latin1, InterpretNumericEntities = true })
            .Should().Equal(new Dictionary<string, object?> { ["a"] = "A" });
    }

    [Fact]
    public void ShouldKeepSetSemanticsForADecodedSet()
    {
        var options = new DecodeOptions
        {
            ListLimit = 1,
            ThrowOnLimitExceeded = true,
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value && value == "s"
                    ? new HashSet<object?> { "x" }
                    : Utils.Decode(value, charset)
        };

        var decoded = Qs.Decode("a=s&a[0]=x", options);

        decoded["a"].Should().BeAssignableTo<ISet<object?>>().Which.Should().BeEquivalentTo(new[] { "x" });
    }

    [Fact]
    public void ShouldKeepAnEmptyBracketAsIndexZeroWhenListsAreOff()
    {
        CompatJson.ToJson(Qs.Decode("a[]=b", new DecodeOptions { ParseLists = false }))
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

        CompatJson.ToJson(Qs.Decode(query, options)).Should().Be(expectedJson);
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
        CompatJson.ToJson(Qs.Decode(query, Options(3)))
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

        CompatJson.ToJson(Qs.Decode("a=1,2&a=3,4", Options(Duplicates.Last))).Should().Be("{\"a\":[\"3\",\"4\"]}");
        FluentActions.Invoking(() => Qs.Decode("a=1,2&a=3,4", Options(Duplicates.Combine)))
            .Should().Throw<InvalidOperationException>();
    }

    #endregion

    private sealed class CountingSequence(int count) : IEnumerable<object?>
    {
        public int Enumerations { get; private set; }

        public IEnumerator<object?> GetEnumerator()
        {
            Enumerations++;
            for (var i = 0; i < count; i++)
                yield return "v";
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
