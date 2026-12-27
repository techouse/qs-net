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
///     Decoding behaviors introduced by Node qs 6.16.1 through 6.17.1. The expected values of <c>Qs.Decode</c> calls
///     are what qs 6.17.2 returns (some changed after 6.17.1), except where a test names a documented cross-port
///     decision (D4, D6, D9, D10).
/// </summary>
public class Qs6171CompatibilityTests
{
    private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

    #region decode: merging

    [Theory]
    [InlineData("a[]=x&a=", "{\"a\":[\"x\",\"\"]}")] // qs 6.17.2 keeps the empty value
    [InlineData("a=x&a[b]=", "{\"a\":[\"x\",{\"b\":\"\"}]}")]
    [InlineData("a[0]=x&a[b]=y&a=z", "{\"a\":[{\"0\":\"x\",\"b\":\"y\"},\"z\"]}")]
    [InlineData("a[25]=x&a[b]=y&a=z", "{\"a\":{\"25\":\"x\",\"26\":\"z\",\"b\":\"y\"}}")]
    [InlineData("a=z&a[25]=x&a[b]=q", "{\"a\":{\"0\":\"z\",\"25\":\"x\",\"b\":\"q\"}}")] // qs 6.17.2 keeps the index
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
        // qs 6.17.2 keeps a null that comes after the object, too.
        CompatJson.ToJson(Qs.Decode("a[b]=x&a", options)).Should().Be("{\"a\":[{\"b\":\"x\"},null]}");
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
    public void ShouldReadSourceOverflowAfterAnAliasedNestedMerge()
    {
        // qs checks isOverflow(source) after every key. Here the source is also target["x"], so merging the
        // overflow map at source["x"] into it marks the source as overflow part-way through the walk.
        var overflow = Utils.MarkOverflow(new Dictionary<object, object?> { ["0"] = "p", ["1"] = "q" }, 1);
        var source = new Dictionary<object, object?> { ["x"] = overflow, ["y"] = "s" };
        var target = new Dictionary<object, object?> { ["x"] = source };

        var merged = Utils.Merge(target, source);

        Utils.IsOverflow(merged).Should().BeTrue();
        var appended = Utils.Merge(merged, "z");
        appended.Should().BeAssignableTo<IDictionary>().Which["2"].Should().Be("z");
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
    public void ShouldRecognizeLatin1WithCustomFallbacks()
    {
        var latin1 = Encoding.GetEncoding(28591, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

        Qs.Decode("a=%26%2365%3B", new DecodeOptions { Charset = latin1, InterpretNumericEntities = true })
            .Should().Equal(new Dictionary<string, object?> { ["a"] = "A" });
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
}
