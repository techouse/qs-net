using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

public partial class UtilsTests
{
    [Fact]
    public void Combine_BothLists()
    {
        var a = new List<int> { 1 };
        var b = new List<int> { 2 };
        var combined = Utils.Combine<int>(a, b);

        a.Should().BeEquivalentTo(new List<int> { 1 });
        b.Should().BeEquivalentTo(new List<int> { 2 });
        combined.Should().NotBeSameAs(a);
        combined.Should().NotBeSameAs(b);
        combined.Should().BeEquivalentTo(new List<int> { 1, 2 });
    }

    [Fact]
    public void Combine_OneListOneNonList()
    {
        const int aN = 1;
        var a = new List<int> { aN };
        const int bN = 2;
        var b = new List<int> { bN };

        var combinedAnB = Utils.Combine<int>(aN, b);
        b.Should().BeEquivalentTo(new List<int> { bN });
        combinedAnB.Should().BeEquivalentTo(new List<int> { 1, 2 });

        var combinedABn = Utils.Combine<int>(a, bN);
        a.Should().BeEquivalentTo(new List<int> { aN });
        combinedABn.Should().BeEquivalentTo(new List<int> { 1, 2 });
    }

    [Fact]
    public void Combine_NeitherIsList()
    {
        const int a = 1;
        const int b = 2;
        var combined = Utils.Combine<int>(a, b);

        combined.Should().BeEquivalentTo(new List<int> { 1, 2 });
    }

    [Fact]
    public void Combine_ListAndScalarPreservesOrder()
    {
        Utils
            .Combine<string>(new List<string> { "a" }, "b")
            .Should()
            .BeEquivalentTo(new List<string> { "a", "b" });
        Utils
            .Combine<int>(1, new List<int> { 2, 3 })
            .Should()
            .BeEquivalentTo(new List<int> { 1, 2, 3 });
    }

    [Fact]
    public void Combine_WithListLimit_UnderAndOverLimit()
    {
        var under = Utils.CombineWithLimit(
            new List<object?> { "a", "b" },
            "c",
            new DecodeOptions { ListLimit = 10 }
        );
        under.Should().BeOfType<List<object?>>();
        under.Should().BeEquivalentTo(new List<object?> { "a", "b", "c" });

        var atLimit = Utils.CombineWithLimit(
            new List<object?> { "a", "b" },
            "c",
            new DecodeOptions { ListLimit = 3 }
        );
        atLimit.Should().BeOfType<List<object?>>();
        atLimit.Should().BeEquivalentTo(new List<object?> { "a", "b", "c" });

        var over = Utils.CombineWithLimit(
            new List<object?> { "a", "b", "c" },
            "d",
            new DecodeOptions { ListLimit = 3 }
        );
        over.Should().BeOfType<Dictionary<object, object?>>();
        over.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c",
                    ["3"] = "d"
                }
            );
        Utils.IsOverflow(over).Should().BeTrue();
    }

    [Fact]
    public void Combine_WithListLimit_ZeroConvertsToMap()
    {
        var combined = Utils.CombineWithLimit(
            new List<object?>(),
            "a",
            new DecodeOptions { ListLimit = 0 }
        );
        combined.Should().BeOfType<Dictionary<object, object?>>();
        combined.Should().BeEquivalentTo(new Dictionary<object, object?> { ["0"] = "a" });
    }

    [Fact]
    public void Combine_WithNegativeListLimitConvertsToMapOrThrows()
    {
        var combined = Utils.CombineWithLimit(
            new List<object?>(),
            "a",
            new DecodeOptions { ListLimit = -1 }
        );
        combined.Should().BeEquivalentTo(new Dictionary<object, object?> { ["0"] = "a" });
        Utils.IsOverflow(combined).Should().BeTrue();

        Action act = () => Utils.CombineWithLimit(
            new List<object?>(),
            "a",
            new DecodeOptions { ListLimit = -1, ThrowOnLimitExceeded = true }
        );
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only -1 elements allowed in a list.");
    }

    [Fact]
    public void Combine_WithOverflowObject_AppendsAtNextIndex()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var combined = Utils.CombineWithLimit(overflow, "c", new DecodeOptions { ListLimit = 10 });
        combined.Should().BeSameAs(overflow);
        combined.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c"
                }
            );
    }

    [Fact]
    public void Combine_WithOverflowObject_SpreadsOnlyOneLevelAndTracksLastIndex()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);

        var combined = Utils.CombineWithLimit(overflow, new List<object?> { "c", "d" }, options);
        combined.Should().BeSameAs(overflow);
        Utils.CombineWithLimit(overflow, new List<object?>(), options).Should().BeSameAs(overflow);
        Utils.CombineWithLimit(overflow, new List<object?> { new List<object?> { "e", "f" } }, options);
        Utils.CombineWithLimit(overflow, "g", options);

        combined.Should().BeEquivalentTo(new Dictionary<object, object?>
        {
            ["0"] = "a",
            ["1"] = "b",
            ["2"] = "c",
            ["3"] = "d",
            ["4"] = new List<object?> { "e", "f" },
            ["5"] = "g"
        });
    }

    // Decode never hands CombineWithLimit a SparseList or a hand-built overflow map today: its callers pass parsed
    // strings, decoder results and comma lists. These tests pin the internal contract for such operands, which
    // follows qs utils.combine for JavaScript sparse arrays and overflow objects.

    [Fact]
    public void Combine_OverflowWithSparseList_OffsetsElementsAndCountsHolesTowardsTheNextIndex()
    {
        // const o = utils.combine(['a'], 'b', 1); const s = []; s[2] = 'x'; s[4] = 'y';
        // utils.combine(o, s, 1) -> 'x' at 4, 'y' at 6, next append at 7. Node also writes the holes 2, 3 and 5
        // as own keys holding undefined; QsNet leaves holes absent.
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        var sparse = new SparseList { [2] = "x", [4] = "y" };

        Utils.CombineWithLimit(overflow, sparse, options).Should().BeSameAs(overflow);
        overflow.Should().BeEquivalentTo(
            new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b", ["4"] = "x", ["6"] = "y" }
        );
        Utils.GetOverflowMaxIndex(overflow).Should().Be(6);

        // A trailing hole still counts: s = []; s[1] = 'x'; s.length = 3 puts 'x' at 3 and the next append at 5.
        var trailing = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        var withTrailingHole = new SparseList { [1] = "x" };
        withTrailingHole.Add(Undefined.Instance);
        withTrailingHole.LogicalLength.Should().Be(3);

        Utils.CombineWithLimit(trailing, withTrailingHole, options);
        Utils.CombineWithLimit(trailing, "z", options);

        trailing.Should().BeEquivalentTo(
            new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b", ["3"] = "x", ["5"] = "z" }
        );
        Utils.GetOverflowMaxIndex(trailing).Should().Be(5);
    }

    [Fact]
    public void Combine_OverflowWithOverflow_KeepsNamedKeysAndMovesGeneratedIndicesExactly()
    {
        var options = new DecodeOptions { ListLimit = 1 };

        // A named key keeps its name. Node: utils.combine(o, { 0: 'p', 1: 'q', x: 'named' (overflow) }) writes
        // 'named' at NaN (Decision D9).
        var target = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        var named = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "p" }, "q", options);
        named["x"] = "named";

        Utils.CombineWithLimit(target, named, options).Should().BeSameAs(target);
        target.Should().BeEquivalentTo(
            new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b", ["2"] = "p", ["3"] = "q", ["x"] = "named" }
        );
        Utils.GetOverflowMaxIndex(target).Should().Be(3);

        // An index appended past 2^53 - 1 moves with the rest, in exact 64-bit arithmetic. Node:
        // utils.combine(o, qs.parse('a[9007199254740991]=v&a=w').a) puts 'v' at 9007199254740992 (2 + 2^53 - 1
        // rounds to 2^53) and 'w' at 9007199254740994 (Decision D9).
        var past = Utils.MarkOverflow(
            new Dictionary<object, object?> { ["9007199254740991"] = "v" },
            Utils.MaxSafeArrayIndex
        );
        Utils.CombineWithLimit(past, "w", options);
        var front = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);

        Utils.CombineWithLimit(front, past, options);
        Utils.CombineWithLimit(front, "z", options);

        front.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["9007199254740993"] = "v",
                ["9007199254740994"] = "w",
                ["9007199254740995"] = "z"
            }
        );
        Utils.GetOverflowMaxIndex(front).Should().Be(9_007_199_254_740_995L);
    }

    [Fact]
    public void Combine_ListOrScalarWithSparseList_KeepsTheHolesLikeConcat()
    {
        // const s = []; s[2] = 'c';
        // utils.combine(['a'], s) -> ['a', , , 'c']; utils.combine('s', s) -> ['s', , , 'c'];
        // utils.combine(s, 's') -> [, , 'c', 's']; utils.combine('s', s, 3) -> { 0: 's', 3: 'c' } (overflow)
        var options = new DecodeOptions();
        var sparse = new SparseList { [2] = "c" };

        AssertSparse(Utils.CombineWithLimit(new List<object?> { "a" }, sparse, options), 4, (0, "a"), (3, "c"));
        AssertSparse(Utils.CombineWithLimit("s", sparse, options), 4, (0, "s"), (3, "c"));
        AssertSparse(Utils.CombineWithLimit(sparse, "s", options), 4, (2, "c"), (3, "s"));

        // Holes count towards the limit, as the length of a JavaScript array does.
        var overflow = Utils.CombineWithLimit("s", sparse, new DecodeOptions { ListLimit = 3 });
        overflow.Should().BeEquivalentTo(new Dictionary<object, object?> { ["0"] = "s", ["3"] = "c" });
        Utils.GetOverflowMaxIndex(overflow).Should().Be(3);
        sparse.LogicalLength.Should().Be(3);

        static void AssertSparse(object combined, long length, params (long Index, string Value)[] elements)
        {
            var list = combined.Should().BeOfType<SparseList>().Subject;
            list.LogicalLength.Should().Be(length);
            list.PresentLongIndices().Should().Equal(elements.Select(e => e.Index));
            foreach (var (index, value) in elements)
                list[index].Should().Be(value);
        }
    }

    [Fact]
    public void Combine_WithPlainMap_DoesNotUseOverflowBehavior()
    {
        var plain = new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b" };
        Utils.IsOverflow(plain).Should().BeFalse();

        var combined = Utils.CombineWithLimit(plain, "c", new DecodeOptions { ListLimit = 10 });
        combined.Should().BeEquivalentTo(new List<object?> { plain, "c" });
    }

    [Fact]
    public void Merge_WithOverflowObject_AppendsAtNextIndex()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge(overflow, "c");
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c"
                }
            );
        Utils.IsOverflow(merged).Should().BeTrue();
    }

    [Fact]
    public void Merge_OverflowObjectIntoPrimitive_ShiftsIndices()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "b" },
            "c",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge("a", overflow);
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c"
                }
            );
        Utils.IsOverflow(merged).Should().BeTrue();
    }

    [Fact]
    public void Merge_OverflowRespectsExistingNumericKeys()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        Utils.IsOverflow(overflow).Should().BeTrue();

        var target = new Dictionary<object, object?> { ["5"] = "x" };
        var merged = Utils.Merge(target, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "c", options);
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["5"] = "x",
                    ["6"] = "c"
                }
            );
    }

    [Fact]
    public void Merge_OverflowTracksIntegerKeys()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);

        var target = new Dictionary<object, object?> { [5] = "x" };
        var merged = Utils.Merge(target, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "c", options);
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    [5] = "x",
                    ["6"] = "c"
                }
            );
    }

    [Fact]
    public void Merge_OverflowIgnoresNonCanonicalStringIndices()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);

        var target = new Dictionary<object, object?> { ["010"] = "x" };
        var merged = Utils.Merge(target, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "c", options);
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["010"] = "x",
                    ["2"] = "c"
                }
            );
    }

    [Fact]
    public void ShouldNotAdvanceOverflowMaxIndexWhenUndefinedIterableSlotsAreMerged()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge(overflow, new List<object?> { Undefined.Create(), Undefined.Create() });
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "c", options);
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c"
                }
            );
    }

    [Fact]
    public void ShouldPreserveNumericAndStringKeysWhenMergingNullWithMixedKeyOverflowMap()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        ((IDictionary)overflow)["meta"] = "m";

        // qs keeps the null target at index 0 and shifts the indices; other keys stay as they are (D9).
        var merged = Utils.Merge(null, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = null,
                    ["1"] = "a",
                    ["2"] = "b",
                    ["meta"] = "m"
                }
            );

        var appended = Utils.CombineWithLimit(merged, "c", new DecodeOptions { ListLimit = 10 });
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = null,
                    ["1"] = "a",
                    ["2"] = "b",
                    ["meta"] = "m",
                    ["3"] = "c"
                }
            );
    }

    [Fact]
    public void ShouldShiftNumericKeysOnlyWhenMergingScalarWithMixedKeyOverflowMap()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        ((IDictionary)overflow)["meta"] = "m";

        var merged = Utils.Merge("root", overflow);
        Utils.IsOverflow(merged).Should().BeTrue();
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "root",
                    ["1"] = "a",
                    ["2"] = "b",
                    ["meta"] = "m"
                }
            );
    }

    [Fact]
    public void ShouldUpdateOverflowMaxIndexOnlyForSupportedKeyTypes()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a", "b" },
            "c",
            new DecodeOptions { ListLimit = 2 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var marker = new object();
        var merged = Utils.Merge(
            overflow,
            new Dictionary<object, object?>
            {
                [-1] = "neg",
                [5] = "int",
                [7L] = "long",
                [long.MaxValue] = "too-big",
                ["010"] = "leading-zero",
                ["meta"] = "meta",
                [marker] = "marker"
            }
        );

        var dict = merged.Should().BeOfType<Dictionary<object, object?>>().Subject;
        dict["meta"].Should().Be("meta");
        dict[marker].Should().Be("marker");

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 20 });
        appended.Should().BeOfType<Dictionary<object, object?>>()
            .Which.Should().Contain(new KeyValuePair<object, object?>("8", "tail"));
    }

    [Fact]
    public void ShouldPreserveOverflowTrackingWhenMergingNonGenericDictionaryWithScalar()
    {
        IDictionary overflow = new Hashtable
        {
            ["0"] = "a",
            ["1"] = "b"
        };
        MarkAsOverflow(overflow, 1);

        var merged = Utils.Merge(overflow, "c");

        merged.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c"
            }
        );
        Utils.IsOverflow(merged).Should().BeTrue();
    }

    [Fact]
    public void ShouldPreserveOverflowTrackingWhenMergingNonGenericDictionaryWithMap()
    {
        IDictionary overflow = new Hashtable
        {
            ["0"] = "a",
            ["1"] = "b"
        };
        MarkAsOverflow(overflow, 1);

        var merged = Utils.Merge(overflow, new Hashtable { ["meta"] = "m" });
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 10 });
        appended.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["meta"] = "m",
                ["2"] = "tail"
            }
        );
    }

    [Fact]
    public void ShouldPreserveSparseOffsetsWhenMergingOverflowMapWithIterable()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        // An array merging into an overflow map merges as an array does (qs 6.17.2): a taken index appends the
        // value after the highest one.
        var merged = Utils.Merge(overflow, new List<object?> { "c", Undefined.Create(), "d" });

        merged.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c",
                ["3"] = "d"
            }
        );
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 10 });
        appended.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c",
                ["3"] = "d",
                ["4"] = "tail"
            }
        );
    }

    [Fact]
    public void ShouldPreserveLeadingUndefinedOffsetWhenMergingOverflowMapWithIterable()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge(overflow, new List<object?> { Undefined.Create(), "c" });

        merged.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c"
            }
        );
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 10 });
        appended.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c",
                ["3"] = "tail"
            }
        );
    }

    [Fact]
    public void ShouldReturnUnchangedWhenMergingOverflowMapWithUndefinedSource()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );

        var merged = Utils.Merge(overflow, Undefined.Create());

        merged.Should().BeSameAs(overflow);
        merged.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b"
            }
        );
    }

    [Fact]
    public void ShouldTrackOverflowMaxIndexWhenListTargetMergedWithOverflowSource()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge(new List<object?> { "x" }, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 10 });
        appended.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "x",
                ["1"] = "a",
                ["2"] = "b",
                ["3"] = "tail"
            }
        );
    }

    [Fact]
    public void CombineWithLimit_Throws_WhenOverflowAppendExceedsListLimit()
    {
        IDictionary overflow = new Dictionary<object, object?> { ["0"] = "a" };
        MarkAsOverflow(overflow, 0);

        Action act = () => Utils.CombineWithLimit(
            overflow,
            "b",
            new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true }
        );

        act.Should().Throw<InvalidOperationException>().WithMessage("List limit exceeded*");
    }

    [Fact]
    public void CombineWithLimit_OverflowThrowMessage_UsesPluralSuffix_WhenLimitIsNotOne()
    {
        IDictionary overflow = new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b" };
        MarkAsOverflow(overflow, 1);

        Action act = () => Utils.CombineWithLimit(
            overflow,
            "c",
            new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true }
        );

        act.Should().Throw<InvalidOperationException>().WithMessage("*2 elements*");
    }

    [Fact]
    public void CombineWithLimit_OverflowMap_DoesNotThrow_WhenThrowOptionDisabled()
    {
        IDictionary overflow = new Dictionary<object, object?> { ["0"] = "a" };
        MarkAsOverflow(overflow, 0);

        var result = Utils.CombineWithLimit(
            overflow,
            "b",
            new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = false }
        );

        var map = result.Should().BeAssignableTo<IDictionary>().Subject;
        map["1"].Should().Be("b");
    }

    [Fact]
    public void CombineWithLimit_NonOverflowOverLimit_ReturnsOverflowMap_WhenThrowOptionDisabled()
    {
        var result = Utils.CombineWithLimit(
            "a",
            "b",
            new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = false }
        );

        var map = result.Should().BeAssignableTo<IDictionary>().Subject;
        map["0"].Should().Be("a");
        map["1"].Should().Be("b");
    }

    [Fact]
    public void CombineWithLimit_NonOverflowThrowMessage_UsesPluralSuffix_WhenLimitIsNotOne()
    {
        Action act = () => Utils.CombineWithLimit(
            new List<object?> { "a", "b" },
            "c",
            new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true }
        );

        act.Should().Throw<InvalidOperationException>().WithMessage("*2 elements*");
    }

    [Fact]
    public void CombineWithLimit_NonOverflowThrowMessage_UsesSingularSuffix_WhenLimitIsOne()
    {
        Action act = () => Utils.CombineWithLimit(
            "a",
            "b",
            new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true }
        );

        act.Should().Throw<InvalidOperationException>().WithMessage("*1 element*");
    }

    [Fact]
    public void Merge_Qs6153_ConvertsOverLimitListsToOverflowMaps()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var cases = new (object? Target, object? Source)[]
        {
            (new List<object?> { "a" }, "b"),
            ("a", new List<object?> { "b", "c" }),
            (new List<object?> { "a" }, new List<object?> { "b" })
        };

        foreach (var (target, source) in cases)
        {
            var merged = Utils.Merge(target, source, options);

            Utils.IsOverflow(merged).Should().BeTrue();
            merged.Should().BeAssignableTo<IDictionary>();
        }
    }

    [Fact]
    public void Merge_OverflowIntoOverflow_KeepsGeneratedIndexProvenance()
    {
        // Decision D9: indices generated past 2^53 - 1 must still shift, in order, after further merges.
        const long max = Utils.MaxSafeArrayIndex;
        string Key(long index) => index.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var source = new Dictionary<object, object?> { [Key(max)] = "src" };
        Utils.MarkOverflow(source, max);
        var sourceWithGenerated = Utils.Merge(source, "generated");

        var target = new Dictionary<object, object?> { ["0"] = "first" };
        Utils.MarkOverflow(target, 0);
        var merged = Utils.Merge(target, sourceWithGenerated);
        var appended = Utils.Merge(merged, "extra");
        var shifted = Utils.Merge("scalar", appended);

        shifted.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "scalar",
                ["1"] = "first",
                [Key(max + 1)] = "src",
                [Key(max + 2)] = "generated",
                [Key(max + 3)] = "extra"
            }
        );
    }

    [Fact]
    public void Merge_Qs6153_StrictOverflowDoesNotMutateDecodeInputList()
    {
        // Utils.Merge updates its target in place, like qs; Qs.Decode copies structured input first.
        // "a[0]" parses within the limit, so the limit is exceeded only while merging into the list.
        var target = new List<object?> { "a" };
        var input = new Dictionary<string, object?> { ["a"] = target, ["a[0]"] = "b" };

        Action act = () => Qs.Decode(input, new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true });

        act.Should().Throw<InvalidOperationException>();
        target.Should().Equal("a");
    }

    [Fact]
    public void ShouldSkipKeysThatStayInPlaceWhenShiftingOverflowIntoAScalar()
    {
        // Decision D9: "9007199254740992" is a plain key, so the shifted canonical index moves past it.
        // The source holds index 0, so it is an appended list and shifts by one (qs 6.17.2).
        var source = new Dictionary<object, object?>
        {
            ["0"] = "w",
            ["9007199254740991"] = "x",
            ["9007199254740992"] = "y"
        };
        Utils.MarkOverflow(source, Utils.MaxSafeArrayIndex);

        var result = Utils.Merge("z", source);

        var map = result.Should().BeAssignableTo<IDictionary<object, object?>>().Subject;
        map.Should().Equal(new Dictionary<object, object?>
        {
            ["0"] = "z",
            ["1"] = "w",
            ["9007199254740993"] = "x",
            ["9007199254740992"] = "y"
        });
        Utils.IsOverflow(map).Should().BeTrue();
    }

    [Fact]
    public void ShouldKeepEncounterOrderWhenMixedKeysShareAShiftIndex()
    {
        var source = new Dictionary<object, object?> { ["0"] = "w", [8] = "a", ["8"] = "b" };
        Utils.MarkOverflow(source, 8);

        var result = Utils.Merge("z", source);

        result.Should().BeAssignableTo<IDictionary<object, object?>>().Which.Should().Equal(
            new Dictionary<object, object?> { ["0"] = "z", ["1"] = "w", ["9"] = "a", ["10"] = "b" }
        );
    }

    [Fact]
    public void ShouldKeepTheIndicesOfAnOverflowSourceWithoutIndexZeroWhenAScalarComesFirst()
    {
        // qs 6.17.2: a source without 0 (like `a[20]` past the limit) is not an appended list, so nothing shifts.
        var source = new Dictionary<object, object?> { ["8"] = "a" };
        Utils.MarkOverflow(source, 8);

        var result = Utils.Merge("z", source);

        result.Should().BeAssignableTo<IDictionary<object, object?>>().Which.Should().Equal(
            new Dictionary<object, object?> { ["0"] = "z", ["8"] = "a" }
        );
        Utils.GetOverflowMaxIndex(result!).Should().Be(8);
    }

    private static void MarkAsOverflow(IDictionary map, int maxIndex) => Utils.MarkOverflow(map, maxIndex);
}
