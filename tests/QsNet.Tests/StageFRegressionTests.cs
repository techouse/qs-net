using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using FluentAssertions;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

public class StageFRegressionTests
{
    #region a hole in structured input

    [Theory]
    [InlineData("a[0]")]
    [InlineData("a[1]")]
    public void ShouldDecodeAStructuredIndexedHoleAsAnEmptyList(string key)
    {
        var result = Qs.Decode(new Dictionary<string, object?> { [key] = Undefined.Instance });

        result["a"].Should().BeOfType<List<object?>>().Which.Should().BeEmpty();
    }

    [Fact]
    public void ShouldKeepTheLengthOfAStructuredIndexedHoleInASparseList()
    {
        var result = Qs.Decode(
            new Dictionary<string, object?> { ["a[1]"] = Undefined.Instance },
            new DecodeOptions { AllowSparseLists = true }
        );

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal(new object?[] { null, null });
    }

    [Fact]
    public void ShouldFillAroundAStructuredIndexedHole()
    {
        var input = new Dictionary<string, object?>
        {
            ["a[1]"] = Undefined.Instance,
            ["a[2]"] = "x",
            ["b[1][1]"] = Undefined.Instance
        };

        var result = Qs.Decode(input);

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal("x");
        result["b"].Should().BeOfType<List<object?>>().Which.Should().ContainSingle()
            .Which.Should().BeOfType<List<object?>>().Which.Should().BeEmpty();
    }

    #endregion

    #region charset sentinel and the parameter limit

    // `=x]=%e9` has the key `=x]`: the literal `]=` ends it, not the leading `=`, so it uses up the limit.
    [Theory]
    [InlineData("=x]=%e9", "=x]")]
    [InlineData("=]=%e9", "=]")]
    public void ShouldCountAKeyThatStartsWithEqualsAgainstTheSentinelLimit(string part, string key)
    {
        foreach (var strict in new[] { false, true })
        {
            var options = new DecodeOptions
            {
                CharsetSentinel = true,
                ParameterLimit = 1,
                ThrowOnLimitExceeded = strict
            };

            var result = Qs.Decode(part + "&utf8=%26%2310003%3b", options);

            result.Should().ContainSingle().Which.Key.Should().Be(key);
            result[key].Should().Be("%e9");
        }
    }

    [Fact]
    public void ShouldUseTheSentinelWhenTheLimitReachesPastAKeyThatStartsWithEquals()
    {
        var options = new DecodeOptions { CharsetSentinel = true, ParameterLimit = 2 };

        var result = Qs.Decode("=x]=%e9&utf8=%26%2310003%3b", options);

        result["=x]"].Should().Be("é");
    }

    // Here the key is empty, so the part is skipped and leaves the limit to the sentinel.
    [Theory]
    [InlineData("=x")]
    [InlineData("=x%5D=y")]
    [InlineData("=")]
    public void ShouldNotCountAnEmptyKeyAgainstTheSentinelLimit(string part)
    {
        var options = new DecodeOptions { CharsetSentinel = true, ParameterLimit = 1 };

        var result = Qs.Decode(part + "&utf8=%26%2310003%3b&a=%e9", options);

        result.Should().ContainSingle();
        result["a"].Should().Be("é");
    }

    #endregion

    #region discarded sparse-list promotion

    // The list is promoted by the far index and then replaced by a map, so nothing holds it any more.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldNotBuildAPromotedListThatTheResultNoLongerHolds(bool allowSparseLists)
    {
        var input = new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { "x" },
            ["a[2147483646]"] = "y",
            ["a[k]"] = "z"
        };

        var result = Qs.Decode(
            input,
            new DecodeOptions { ListLimit = int.MaxValue, AllowSparseLists = allowSparseLists }
        );

        result["a"].Should().BeOfType<Dictionary<string, object?>>().Which.Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["0"] = "x", ["2147483646"] = "y", ["k"] = "z" });
    }

    // `b` holds the list that was promoted through `a`, and keeps it after `a` became a map.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldBuildAPromotedListThatOnlyAnAliasStillHolds(bool allowSparseLists)
    {
        var shared = new List<object?> { "x" };
        var input = new Dictionary<string, object?>
        {
            ["a"] = shared,
            ["b"] = shared,
            ["a[3]"] = "y",
            ["a[k]"] = "z"
        };

        var result = Qs.Decode(input, new DecodeOptions { AllowSparseLists = allowSparseLists });

        result["a"].Should().BeOfType<Dictionary<string, object?>>();
        result["b"].Should().BeOfType<List<object?>>().Which.Should()
            .Equal(allowSparseLists ? ["x", null, null, "y"] : new object?[] { "x", "y" });
        shared.Should().Equal("x");
    }

    #endregion

    #region promotion inside a deep merge

    // In both merges `count` lists get an index past their end, which promotes them. In the deep one every level
    // above is still being merged at that moment; a promotion that visits each of them makes it quadratic, about 50
    // times slower than the wide one. No count shows that, so the two are compared with each other; neither has a
    // time limit of its own.
    [Fact]
    public void ShouldPromoteListsInADeepMergeWithoutSearchingEveryLevel()
    {
        const int count = 32_000;
        var wide = TimeSpan.MaxValue;
        var deep = TimeSpan.MaxValue;
        for (var run = 0; run < 4; run++)
        {
            wide = Shorter(wide, TimeWideMerge(count));
            deep = Shorter(deep, TimeDeepMerge(count));
        }

        deep.Should().BeLessThan(TimeSpan.FromTicks(wide.Ticks * 10));
    }

    private static TimeSpan TimeWideMerge(int count)
    {
        var target = new List<object?>(count);
        var source = new List<object?>(count);
        for (var i = 0; i < count; i++)
        {
            target.Add(new List<object?> { "x" });
            source.Add(new List<object?> { Undefined.Instance, Undefined.Instance, "z" });
        }

        return TimeMerge(target, source, count, out _, out _);
    }

    private static TimeSpan TimeDeepMerge(int depth)
    {
        object? target = new List<object?> { "x" };
        object? source = new List<object?> { "y" };
        for (var level = 0; level < depth; level++)
        {
            target = new List<object?> { target };
            source = new List<object?> { source, Undefined.Instance, "z" };
        }

        var elapsed = TimeMerge(target, source, depth, out var merged, out var promoted);

        for (var level = 0; level < depth; level++)
        {
            var list = (IList<object?>)Utils.ResolvePromoted(merged, promoted)!;
            list.Count.Should().Be(3);
            list[2].Should().Be("z");
            merged = list[0];
        }

        return elapsed;
    }

    private static TimeSpan TimeMerge(
        object target,
        object source,
        int promotions,
        out object? merged,
        out Dictionary<List<object?>, SparseList>? promoted
    )
    {
        var options = new DecodeOptions { ListLimit = int.MaxValue };
        promoted = null;
        var watch = Stopwatch.StartNew();
        merged = Utils.Merge(target, source, options, null, ref promoted);
        watch.Stop();

        promoted!.Count.Should().Be(promotions);
        return watch.Elapsed;
    }

    // The nested merge promotes the list the outer one is still walking, here because the list holds itself.
    [Fact]
    public void ShouldKeepMergingIntoAListThatANestedMergePromoted()
    {
        var target = new List<object?>();
        target.Add(target);
        var source = new List<object?>
        {
            new List<object?> { "p", Undefined.Instance, Undefined.Instance, "z" },
            "w"
        };

        Dictionary<List<object?>, SparseList>? promoted = null;
        var merged = Utils.Merge(target, source, new DecodeOptions(), new HashSet<ContainerPair>(), ref promoted);

        var list = Utils.ResolvePromoted(merged, promoted).Should().BeOfType<SparseList>().Subject;
        list.LogicalLength.Should().Be(5);
        list.ToCompactList().Skip(1).Should().Equal("p", "z", "w");
        Utils.ResolvePromoted(list[0], promoted).Should().BeSameAs(list);
    }

    // `inner` holds `outer`, so the nested merge promotes `outer` while its own slot 0 is still waiting for the result.
    [Fact]
    public void ShouldDeliverANestedResultIntoAListThatWasPromotedMeanwhile()
    {
        var inner = new List<object?>();
        var outer = new List<object?> { inner };
        inner.AddRange([outer, "1", "2", "3", "4"]);

        var result = Qs.Decode(
            new Dictionary<string, object?> { ["a"] = outer, ["a[0][0][3]"] = "z" },
            new DecodeOptions { ListLimit = 4 }
        );

        var list = result["a"].Should().BeOfType<List<object?>>().Subject;
        list.Should().HaveCount(2);
        list[1].Should().Be("z");
        list[0].Should().BeOfType<Dictionary<string, object?>>().Which["0"].Should().BeSameAs(list);
    }

    // `source` is also a target further down, where it is promoted and then changed at index 1 before that is read.
    [Fact]
    public void ShouldReadASourceThatANestedMergePromoted()
    {
        var far = new List<object?> { new List<object?>() };
        var seven = new List<object?> { "1", "2", "3", "4", "5", "6", "7" };
        var grow = new List<object?> { new List<object?>(), new List<object?> { "8" } };
        var source = new List<object?> { new List<object?> { far, grow }, seven };
        var target = new List<object?> { new List<object?> { source, source } };

        var result = Qs.Decode(
            new Dictionary<string, object?> { ["n"] = far, ["n[6]"] = "z", ["a"] = target, ["[a]"] = source },
            new DecodeOptions { ListLimit = 7 }
        );

        result["a"].Should().BeOfType<List<object?>>().Which[1]
            .Should().BeOfType<Dictionary<string, object?>>().Which.Should().HaveCount(8);
    }

    [Fact]
    public void ShouldPromoteAListWithoutAnOriginWhenPromotionsAreNotTracked()
    {
        var target = new List<object?> { "x" };

        var merged = Utils.Merge(target, new List<object?> { Undefined.Instance, Undefined.Instance, "z" });

        merged.Should().BeOfType<SparseList>().Which.Origin.Should().BeNull();
        target.Should().Equal("x");
    }

    private static TimeSpan Shorter(TimeSpan a, TimeSpan b) => a < b ? a : b;

    #endregion

    #region overflow maps with non-string keys

    [Theory]
    [InlineData(0)]
    [InlineData(0L)]
    [InlineData("0")]
    public void ShouldShiftAnOverflowMapThatHoldsIndexZero(object zero)
    {
        var source = new Dictionary<object, object?> { [zero] = "first" };
        Utils.MarkOverflow(source, 0);

        var result = Utils.Merge("head", source).Should().BeOfType<Dictionary<object, object?>>().Subject;

        result.Should().BeEquivalentTo(new Dictionary<object, object?> { ["0"] = "head", ["1"] = "first" });
    }

    #endregion

    #region explicit keys past the largest canonical index

    // 2^53 - 1 is the largest canonical index. Past it, a generated index moves with later appends and shifts,
    // while an explicit key of the same spelling keeps its place.
    private static string Past(long steps) => (9_007_199_254_740_991L + steps).ToString(CultureInfo.InvariantCulture);

    private static Dictionary<object, object?> Overflow(long maxIndex, params (object Key, object? Value)[] entries)
    {
        var map = new Dictionary<object, object?>();
        foreach (var (key, value) in entries)
            map[key] = value;
        Utils.MarkOverflow(map, maxIndex);
        return map;
    }

    /// <summary>An overflow map holding <c>x</c> at 2^53 - 1 and a generated <c>y</c> one past it.</summary>
    private static object WithGeneratedSlot() =>
        Utils.CombineWithLimit(Overflow(long.Parse(Past(0)), (Past(0), "x")), "y", new DecodeOptions());

    private static object? Append(object? target, object? source) =>
        Utils.CombineWithLimit(target, source, new DecodeOptions());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldMoveAGeneratedSlotThatAnAppendedExplicitKeyNeeds(bool reversed)
    {
        (object, object?)[] entries = [(Past(1), "kept"), (Past(0), "z")];
        if (reversed)
            Array.Reverse(entries);

        var result = Append(WithGeneratedSlot(), Overflow(long.Parse(Past(0)), entries));

        result.Should().BeEquivalentTo(new Dictionary<object, object?>
        {
            [Past(0)] = "x",
            [Past(1)] = "kept",
            [Past(2)] = "y",
            // z keeps its distance from the end of the list it is appended to.
            ["18014398509481984"] = "z"
        });
    }

    [Fact]
    public void ShouldNotMoveASlotOntoAnAppendedExplicitKey()
    {
        var result = Append(WithGeneratedSlot(), Overflow(-1, (Past(1), "z"), (Past(2), "w")));

        result.Should().BeEquivalentTo(new Dictionary<object, object?>
        {
            [Past(0)] = "x",
            [Past(1)] = "z",
            [Past(2)] = "w",
            [Past(3)] = "y"
        });
    }

    [Fact]
    public void ShouldMoveSeveralGeneratedSlotsInIndexOrder()
    {
        const long max = Utils.MaxSafeArrayIndex;
        var options = new DecodeOptions();
        var target = new Dictionary<object, object?> { [$"{max}"] = "x" };
        Utils.MarkOverflow(target, max);
        Utils.CombineWithLimit(target, "y", options);
        Utils.CombineWithLimit(target, "w", options);
        var source = new Dictionary<object, object?> { [$"{max + 2}"] = "k2", [$"{max + 1}"] = "k1" };
        Utils.MarkOverflow(source, -1);

        Utils.CombineWithLimit(target, source, options).Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                [$"{max}"] = "x",
                [$"{max + 1}"] = "k1",
                [$"{max + 2}"] = "k2",
                [$"{max + 3}"] = "y",
                [$"{max + 4}"] = "w"
            }
        );
    }

    [Fact]
    public void ShouldKeepTheLengthOfAnAppendedOverflowMapThatEndsInHoles()
    {
        var target = new Dictionary<object, object?> { ["0"] = "x" };
        Utils.MarkOverflow(target, 0);
        var source = new Dictionary<object, object?> { ["0"] = "y" };
        Utils.MarkOverflow(source, 5);

        var combined = Utils.CombineWithLimit(target, source, new DecodeOptions());

        Utils.GetOverflowMaxIndex(combined).Should().Be(6);
    }

    [Fact]
    public void ShouldAppendAnExplicitKeyThatIsNotAString()
    {
        var result = Append(WithGeneratedSlot(), Overflow(-1, (-1, "below"), ("k", "named")));

        result.Should().BeEquivalentTo(new Dictionary<object, object?>
        {
            [Past(0)] = "x",
            [Past(1)] = "y",
            [-1] = "below",
            ["k"] = "named"
        });
    }

    [Fact]
    public void ShouldKeepShiftedEntriesOffExplicitKeys()
    {
        // `q` would land on `kept`, which arrives with it, and `r` on `named`, which the target already has.
        var target = Append(WithGeneratedSlot(), Overflow(-1, (Past(4), "named")));

        var result = Append(target, Overflow(1, (Past(2), "kept"), ("0", "q"), ("1", "r")));

        result.Should().BeEquivalentTo(new Dictionary<object, object?>
        {
            [Past(0)] = "x",
            [Past(1)] = "y",
            [Past(2)] = "kept",
            [Past(3)] = "q",
            [Past(4)] = "named",
            [Past(5)] = "r"
        });
    }

    [Fact]
    public void ShouldKeepProvenanceAfterMovingAGeneratedSlot()
    {
        var start = Overflow(long.Parse(Past(0)), ("0", "a"), (Past(0), "x"));
        var target = Append(Append(start, "y"), Overflow(-1, (Past(1), "kept")));
        target = Append(target, "next");

        // A scalar in front shifts the indices, the generated ones too, past the explicit key that stays.
        var shifted = Utils.Merge("head", target);

        shifted.Should().BeEquivalentTo(new Dictionary<object, object?>
        {
            ["0"] = "head",
            ["1"] = "a",
            [Past(1)] = "kept",
            [Past(2)] = "x",
            [Past(3)] = "y",
            [Past(4)] = "next"
        });
    }

    [Fact]
    public void ShouldLeaveTheTargetUnchangedWhenAnAppendedIndexCannotGrow()
    {
        var target = Overflow(long.MaxValue - 1, ("0", "x"));

        var act = () => Append(target, Overflow(1, ("0", "y"), ("1", "z")));

        act.Should().Throw<OverflowException>();
        target.Should().BeEquivalentTo(new Dictionary<object, object?> { ["0"] = "x" });
        Utils.GetOverflowMaxIndex(target).Should().Be(long.MaxValue - 1);
    }

    [Fact]
    public void ShouldCombineNonOverflowWithOverflowMapAndCompactCyclicHashtable()
    {
        var options = new DecodeOptions { ListLimit = 1 };

        // Non-overflow scalar combined with an overflow map tail
        var overflowTail = Overflow(1, ("0", "y"), ("1", "z"));
        Utils.CombineWithLimit("x", overflowTail, options).Should().BeEquivalentTo(
            new Dictionary<object, object?> { ["0"] = "x", ["1"] = "y", ["2"] = "z" }
        );

        // Non-overflow SparseList combined with an overflow map tail
        var sparseHead = new SparseList();
        sparseHead[1L] = "s";
        Utils.CombineWithLimit(sparseHead, overflowTail, options).Should().BeEquivalentTo(
            new Dictionary<object, object?> { ["1"] = "s", ["2"] = "y", ["3"] = "z" }
        );

        // SparseList appended into an overflow map where the shifted index collides with an explicit key
        var targetWithExplicit = Overflow(0, ("0", "a"), ("2", "kept"));
        var sparseTail = new SparseList();
        sparseTail[1L] = "b";
        Utils.CombineWithLimit(targetWithExplicit, sparseTail, options).Should().BeEquivalentTo(
            new Dictionary<object, object?> { ["0"] = "a", ["2"] = "kept", ["3"] = "b" }
        );

        // Merging a SparseList element into a HashSet without promotion tracking materializes a dense list
        var set = new HashSet<object?>();
        var mergedSet = Utils.Merge(set, new List<object?> { sparseHead }, options);
        mergedSet.Should().BeOfType<HashSet<object?>>();
        ((HashSet<object?>)mergedSet!).Should().ContainSingle()
            .Which.Should().BeOfType<List<object?>>();

        // Named overflow metadata is preserved across CopyMetadata
        var namedSource = new Dictionary<object, object?> { ["k"] = "1" };
        var namedOverflow = Utils.Merge(namedSource, Overflow(1, ("0", "a"), ("1", "b")), options)!;
        var metadataCopy = new Dictionary<object, object?>();
        Utils.CopyMetadata(namedOverflow, metadataCopy);
        Utils.IsOverflow(metadataCopy).Should().BeTrue();

        // Compact handles cyclic non-generic Hashtable safely without infinite recursion
        var cyclic = new Hashtable { ["a"] = "1" };
        cyclic["self"] = cyclic;
        var compacted = Utils.Compact(new Dictionary<object, object?> { ["root"] = cyclic });
        compacted["root"].Should().BeOfType<Dictionary<object, object?>>();
    }

    #endregion
}
