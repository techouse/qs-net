using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;


namespace QsNet.Tests;

public partial class DecodeTest
{
    [Fact]
    public void Decode_ParameterLimit_ThrowsErrorWhenParameterLimitExceeded()
    {
        var options = new DecodeOptions { ParameterLimit = 3, ThrowOnLimitExceeded = true };

        Action act = () => Qs.Decode("a=1&b=2&c=3&d=4&e=5&f=6", options);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Decode_ParameterLimit_SilentlyTruncatesWhenThrowOnLimitExceededIsNotGiven()
    {
        var options = new DecodeOptions { ParameterLimit = 3 };

        Qs.Decode("a=1&b=2&c=3&d=4&e=5", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = "1",
                    ["b"] = "2",
                    ["c"] = "3"
                }
            );
    }

    [Fact]
    public void Decode_ParameterLimit_SilentlyTruncatesWhenParameterLimitExceededWithoutError()
    {
        var options = new DecodeOptions { ParameterLimit = 3, ThrowOnLimitExceeded = false };

        Qs.Decode("a=1&b=2&c=3&d=4&e=5", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = "1",
                    ["b"] = "2",
                    ["c"] = "3"
                }
            );
    }

    [Fact]
    public void Decode_ParameterLimit_AllowsUnlimitedParametersWhenParameterLimitSetToMaxValue()
    {
        var options = new DecodeOptions { ParameterLimit = int.MaxValue };

        Qs.Decode("a=1&b=2&c=3&d=4&e=5&f=6", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = "1",
                    ["b"] = "2",
                    ["c"] = "3",
                    ["d"] = "4",
                    ["e"] = "5",
                    ["f"] = "6"
                }
            );
    }

    [Fact]
    public void Decode_ListLimit_DoesNotThrowErrorWhenListIsWithinLimit()
    {
        var options = new DecodeOptions { ListLimit = 5, ThrowOnLimitExceeded = true };

        Qs.Decode("a[]=1&a[]=2&a[]=3", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "1", "2", "3" }
                }
            );
    }

    [Fact]
    public void Decode_ListLimit_ThrowsErrorWhenListLimitExceeded()
    {
        var options = new DecodeOptions { ListLimit = 3, ThrowOnLimitExceeded = true };

        Action act = () => Qs.Decode("a[]=1&a[]=2&a[]=3&a[]=4", options);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ShouldThrowForExplicitIndexAtListLimitWhenThrowOnLimitExceeded()
    {
        var options = new DecodeOptions { ListLimit = 0, ThrowOnLimitExceeded = true };

        Action explicitIndex = () => Qs.Decode("a[0]=b", options);
        explicitIndex.Should().Throw<InvalidOperationException>();

        Action bracketPush = () => Qs.Decode("a[]=b", options);
        bracketPush.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Decode_ListLimit_ConvertsListToMapIfLengthIsGreaterThanLimit()
    {
        var options = new DecodeOptions { ListLimit = 5 };

        Qs.Decode("a[1]=1&a[2]=2&a[3]=3&a[4]=4&a[5]=5&a[6]=6", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["1"] = "1",
                        ["2"] = "2",
                        ["3"] = "3",
                        ["4"] = "4",
                        ["5"] = "5",
                        ["6"] = "6"
                    }
                }
            );
    }

    [Fact]
    public void Decode_ListLimit_HandlesListLimitOfZeroCorrectly()
    {
        var options = new DecodeOptions { ListLimit = 0 };

        Qs.Decode("a[]=1&a[]=2", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "1", ["1"] = "2" }
                }
            );
    }

    [Fact]
    public void Decode_ListLimit_RespectsImplicitArrayLimit()
    {
        var values = Enumerable.Repeat("x", 105).ToArray();
        var attack = "a[]=" + string.Join("&a[]=", values);
        var result = Qs.Decode(attack, new DecodeOptions { ListLimit = 100 });

        result.Should().ContainKey("a");
        result["a"].Should().BeAssignableTo<IDictionary>()
            .Which.Count.Should().Be(105);
    }

    [Fact]
    public void Decode_ListLimit_BoundaryConditions()
    {
        Qs.Decode("a[]=1&a[]=2&a[]=3", new DecodeOptions { ListLimit = 3 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "1", "2", "3" }
                }
            );

        Qs.Decode("a[]=1&a[]=2&a[]=3&a[]=4", new DecodeOptions { ListLimit = 3 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["0"] = "1",
                        ["1"] = "2",
                        ["2"] = "3",
                        ["3"] = "4"
                    }
                }
            );

        Qs.Decode("a[]=1&a[]=2", new DecodeOptions { ListLimit = 1 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "1", ["1"] = "2" }
                }
            );
    }

    [Fact]
    public void Decode_ListLimit_ConvertsDuplicateValuesWhenLimitExceeded()
    {
        Qs.Decode("a=b&a=c&a=d", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c", "d" }
                }
            );

        Qs.Decode("a=b&a=c&a=d", new DecodeOptions { ListLimit = 2 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["0"] = "b",
                        ["1"] = "c",
                        ["2"] = "d"
                    }
                }
            );
    }

    [Fact]
    public void Decode_ListLimit_HandlesNegativeListLimitCorrectly()
    {
        var options = new DecodeOptions { ListLimit = -1, ThrowOnLimitExceeded = true };

        Action act = () => Qs.Decode("a[]=1&a[]=2", options);
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only -1 elements allowed in a list.");
    }

    [Fact]
    public void Decode_NegativeListLimit_ConvertsDuplicateGrowthToOverflowMap()
    {
        Qs.Decode("a=x&a=y", new DecodeOptions { ListLimit = -1 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "x", ["1"] = "y" }
                }
            );

        Action act = () => Qs.Decode(
            "a=x&a=y",
            new DecodeOptions { ListLimit = -1, ThrowOnLimitExceeded = true }
        );
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only -1 elements allowed in a list.");
    }

    [Fact]
    public void Decode_ListLimit_AppliesListLimitToNestedLists()
    {
        var options = new DecodeOptions { ListLimit = 3, ThrowOnLimitExceeded = true };

        Action act = () => Qs.Decode("a[0][]=1&a[0][]=2&a[0][]=3&a[0][]=4", options);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ShouldParseASimpleString()
    {
        var options = new DecodeOptions();
        var optionsStrictNullHandling = new DecodeOptions { StrictNullHandling = true };

        Qs.Decode("0=foo", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["0"] = "foo" });

        Qs.Decode("foo=c++", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "c  " });

        Qs.Decode("a[>=]=23", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { [">="] = "23" }
                }
            );

        Qs.Decode("a[<=>]==23", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["<=>"] = "=23" }
                }
            );

        Qs.Decode("a[==]=23", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["=="] = "23" }
                }
            );

        Qs.Decode("foo", optionsStrictNullHandling)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = null });

        Qs.Decode("foo", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "" });

        Qs.Decode("foo=", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "" });

        Qs.Decode("foo=bar", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar" });

        Qs.Decode(" foo = bar = baz ", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { [" foo "] = " bar = baz " });

        Qs.Decode("foo=bar=baz", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar=baz" });

        Qs.Decode("foo=bar&bar=baz", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar", ["bar"] = "baz" });

        Qs.Decode("foo2=bar2&baz2=", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo2"] = "bar2", ["baz2"] = "" });

        Qs.Decode("foo=bar&baz", optionsStrictNullHandling)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar", ["baz"] = null });

        Qs.Decode("foo=bar&baz", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar", ["baz"] = "" });

        Qs.Decode("cht=p3&chd=t:60,40&chs=250x100&chl=Hello|World", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["cht"] = "p3",
                    ["chd"] = "t:60,40",
                    ["chs"] = "250x100",
                    ["chl"] = "Hello|World"
                }
            );
    }

    [Fact]
    public void ShouldFlattenCommaListWhenExistingValueIsOverflowMap()
    {
        var opts = new DecodeOptions { Comma = true, ListLimit = 2 };

        var result = Qs.Decode("a=1,2,3&a=4,5", opts);

        result["a"].Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["0"] = "1",
            ["1"] = "2",
            ["2"] = "3",
            ["3"] = "4",
            ["4"] = "5"
        });
    }

    [Fact]
    public void ShouldAppendRepeatedCommaGroupsInOrderAfterOverflow()
    {
        var result = Qs.Decode(
            "a=1,2,3,4,5,6&a=7,8&a=9,10",
            new DecodeOptions { Comma = true, ListLimit = 5 }
        );

        result["a"].Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["0"] = "1",
            ["1"] = "2",
            ["2"] = "3",
            ["3"] = "4",
            ["4"] = "5",
            ["5"] = "6",
            ["6"] = "7",
            ["7"] = "8",
            ["8"] = "9",
            ["9"] = "10"
        });
    }

    [Fact]
    public void ShouldCombineBeforeOverflowWhenCommaValueIsWithinLimit()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 3,
            ThrowOnLimitExceeded = false,
            ParseLists = true,
            Duplicates = Duplicates.Combine
        };

        var result = Qs.Decode("a=1&a=2,3,4", opts);

        var dict = Assert.IsType<Dictionary<string, object?>>(result);
        var map = Assert.IsAssignableFrom<IDictionary<string, object?>>(dict["a"]);
        map.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["0"] = "1",
            ["1"] = "2",
            ["2"] = "3",
            ["3"] = "4"
        });
    }

    [Fact]
    public void ShouldConvertCommaSplitToOverflowMapWhenCombinedLengthExceedsLimit()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 3,
            ThrowOnLimitExceeded = false,
            ParseLists = true,
            Duplicates = Duplicates.Combine
        };

        var result = Qs.Decode("a=1,2&a=3,4,5", opts);

        var dict = Assert.IsType<Dictionary<string, object?>>(result);
        var map = Assert.IsAssignableFrom<IDictionary<string, object?>>(dict["a"]);
        map.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["0"] = "1",
            ["1"] = "2",
            ["2"] = "3",
            ["3"] = "4",
            ["4"] = "5"
        });
    }

    [Fact]
    public void ShouldAppendCommaValuesToOverflowMapWhenAlreadyAtLimit()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 3,
            ThrowOnLimitExceeded = false,
            ParseLists = true,
            Duplicates = Duplicates.Combine
        };

        var result = Qs.Decode("a=1,2,3&a=4,5", opts);

        var dict = Assert.IsType<Dictionary<string, object?>>(result);
        var map = Assert.IsAssignableFrom<IDictionary<string, object?>>(dict["a"]);
        map.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["0"] = "1",
            ["1"] = "2",
            ["2"] = "3",
            ["3"] = "4",
            ["4"] = "5"
        });
    }

    [Fact]
    public void ShouldTreatCommaValueAsOneOuterElementWhenBracketedKey()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 2,
            ThrowOnLimitExceeded = false,
            ParseLists = true,
            Duplicates = Duplicates.Combine
        };

        var result = Qs.Decode("a[]=1&a[]=2&a[]=3&a[]=4,5", opts);

        result["a"].Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["0"] = "1",
            ["1"] = "2",
            ["2"] = "3",
            ["3"] = new List<object?> { "4", "5" }
        });
    }

    [Fact]
    public void Decode_BracketSingle_CommaSplit_YieldsNestedList()
    {
        var opts = new DecodeOptions { Comma = true };

        // Control: unbracketed key
        var res = Qs.Decode("a=1,2,3", opts);
        var dict1 = Assert.IsType<Dictionary<string, object?>>(res);
        var list1 = Assert.IsType<List<object?>>(dict1["a"]);
        list1.Select(x => x?.ToString()).Should().Equal("1", "2", "3");

        // Bracketed single occurrence yields a nested list: [["1","2","3"]]
        var res2 = Qs.Decode("a[]=1,2,3", opts);
        var dict2 = Assert.IsType<Dictionary<string, object?>>(res2);
        var outer = Assert.IsType<List<object?>>(dict2["a"]);
        outer.Should().HaveCount(1);
        var inner = Assert.IsType<List<object?>>(outer[0]);
        inner.Select(x => x?.ToString()).Should().Equal("1", "2", "3");
    }

    [Theory]
    [InlineData("a[]=1,2,3,4", Duplicates.Combine)]
    [InlineData("a[b][]=1,2,3,4", Duplicates.Combine)]
    [InlineData("a[]=5&a[]=1,2,3,4", Duplicates.First)]
    [InlineData("a[]=5&a[]=1,2,3,4", Duplicates.Last)]
    public void ShouldRejectOversizedBracketCommaGroupBeforeCombining(string query, Duplicates duplicates)
    {
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = 3,
            ThrowOnLimitExceeded = true,
            Duplicates = duplicates
        };

        Action act = () => Qs.Decode(query, options);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 3 elements allowed in a list.");
    }

    [Fact]
    public void ShouldPreserveBracketCommaGroupAtAndBeyondLenientLimit()
    {
        var strict = new DecodeOptions { Comma = true, ListLimit = 3, ThrowOnLimitExceeded = true };
        var lenient = strict.CopyWith(throwOnLimitExceeded: false);
        Qs.Decode("a[]=1,2,3", strict).Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { new List<object?> { "1", "2", "3" } }
        });
        Qs.Decode("a[]=1,2,3,4", lenient).Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { new List<object?> { "1", "2", "3", "4" } }
        });
    }

    [Fact]
    public void ShouldEnforceCommaLimitForObjectInput()
    {
        var options = new DecodeOptions { Comma = true, ListLimit = 3, ThrowOnLimitExceeded = true };
        var input = new Dictionary<string, object?> { ["a"] = "1,2,3,4" };

        Action act = () => Qs.Decode(input, options);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 3 elements allowed in a list.");
    }

    #region Decode comma limit

    [Fact]
    public void ShouldAllowCommaSplitWhenCombinedLengthEqualsLimit()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 5,
            ThrowOnLimitExceeded = true,
            ParseLists = true,
            Duplicates = Duplicates.Combine
        };

        // Existing N=2 from first part, incoming M=3; N+M = 5 == limit → allowed
        var result = Assert.IsType<Dictionary<string, object?>>(Qs.Decode("a=1,2&a=3,4,5", opts));
        result.Should().ContainKey("a");

        var list = Assert.IsType<List<object?>>(result["a"]);
        list.Should().HaveCount(5);
        list.Select(x => x?.ToString()).Should().Equal("1", "2", "3", "4", "5");
    }

    [Fact]
    public void ShouldThrowWhenCommaSplitCombinedLengthExceedsLimitAndThrowOn()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 5,
            ThrowOnLimitExceeded = true,
            ParseLists = true,
            Duplicates = Duplicates.Combine
        };

        // Existing N=2, incoming M=4; N+M = 6 > limit and ThrowOnLimitExceeded = true → throws
        Action act = () => Qs.Decode("a=1,2&a=3,4,5,6", opts);
        act.Should().Throw<InvalidOperationException>();
    }

    #region GHSA-w7fw-mjwx-w883 regression

    [Fact]
    public void Decode_GHSA_w7fw_mjwx_w883_CommaWithinLimit_StaysList()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 5,
            ThrowOnLimitExceeded = false
        };

        var decoded = Assert.IsType<Dictionary<string, object?>>(Qs.Decode("a=1,2,3", opts));
        var list = Assert.IsType<List<object?>>(decoded["a"]);

        list.Select(x => x?.ToString()).Should().Equal("1", "2", "3");
    }

    [Fact]
    public void Decode_GHSA_w7fw_mjwx_w883_CommaAtLimit_StaysList()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 3,
            ThrowOnLimitExceeded = false
        };

        var decoded = Assert.IsType<Dictionary<string, object?>>(Qs.Decode("a=1,2,3", opts));
        var list = Assert.IsType<List<object?>>(decoded["a"]);

        list.Select(x => x?.ToString()).Should().Equal("1", "2", "3");
    }

    [Fact]
    public void Decode_GHSA_w7fw_mjwx_w883_CommaExceedsLimit_ThrowOn_Throws()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 3,
            ThrowOnLimitExceeded = true
        };

        Action act = () => Qs.Decode("a=1,2,3,4", opts);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 3 elements allowed in a list.");
    }

    [Fact]
    public void Decode_GHSA_w7fw_mjwx_w883_CommaExceedsLimit_ThrowOff_ConvertsToOverflowMap()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 3,
            ThrowOnLimitExceeded = false
        };

        var decoded = Assert.IsType<Dictionary<string, object?>>(Qs.Decode("a=1,2,3,4", opts));
        var map = Assert.IsAssignableFrom<IDictionary<string, object?>>(decoded["a"]);

        map.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["0"] = "1",
            ["1"] = "2",
            ["2"] = "3",
            ["3"] = "4"
        });
    }

    [Fact]
    public void Decode_GHSA_w7fw_mjwx_w883_CommaOverflowPreservesAllValues()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 5,
            ThrowOnLimitExceeded = false
        };

        var payload = "a=1,2,3,4,5,6";

        var decoded = Assert.IsType<Dictionary<string, object?>>(Qs.Decode(payload, opts));
        var map = Assert.IsAssignableFrom<IDictionary<string, object?>>(decoded["a"]);

        map.Should().HaveCount(6);
        map["5"].Should().Be("6");
    }

    #endregion

    [Fact]
    public void Decode_DuplicateScalars_ThrowWhenAtListLimit_AndThrowOn()
    {
        var opts = new DecodeOptions
        {
            ListLimit = 1,
            ThrowOnLimitExceeded = true,
            Duplicates = Duplicates.Combine
        };

        Action act = () => Qs.Decode("a=1&a=2", opts);
        act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData("a=x&a[0]=y")]
    [InlineData("a[0]=x&a=y")]
    [InlineData("a[0]=x&a[]=y")]
    public void Decode_Qs6153_MixedListGrowthThrowsPastLimit(string query)
    {
        var options = new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true };

        Action act = () => Qs.Decode(query, options);

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 1 element allowed in a list.");
    }

    [Theory]
    [InlineData("a=x&a[0]=y")]
    [InlineData("a[0]=x&a=y")]
    [InlineData("a[0]=x&a[]=y")]
    public void Decode_Qs6153_MixedListGrowthBecomesOverflowMap(string query)
    {
        var decoded = Qs.Decode(query, new DecodeOptions { ListLimit = 1 });

        decoded.Should().BeEquivalentTo(
            new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["0"] = "x", ["1"] = "y" }
            }
        );
    }

    [Fact]
    public void Decode_Qs6153_CumulativeCommaGrowthThrowsAfterDecodingAllValues()
    {
        var decodedValues = 0;
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = 5,
            ThrowOnLimitExceeded = true,
            DecoderWithKind = (value, _, kind) =>
            {
                if (kind == DecodeKind.Value)
                    decodedValues++;

                return value;
            }
        };

        Action act = () => Qs.Decode("a=1,2,3&a=4,5,6", options);

        act.Should().Throw<InvalidOperationException>();
        decodedValues.Should().Be(6);
    }

    [Fact]
    public void Decode_Qs6153_OverflowValuesMergeWithBracketAssignments()
    {
        // Expected values come from qs 6.17.2: an array merging into an overflow map appends after the highest index.
        var cases = new (string Query, int ListLimit, Dictionary<string, object?> Expected)[]
        {
            (
                "a=1,2&a[]=x",
                1,
                new Dictionary<string, object?> { ["0"] = "1", ["1"] = "2", ["2"] = "x" }
            ),
            (
                "a[]=x&a=1,2",
                1,
                new Dictionary<string, object?> { ["0"] = "x", ["1"] = "1", ["2"] = "2" }
            ),
            (
                "a=x&a=x&a[]=x",
                1,
                new Dictionary<string, object?> { ["0"] = "x", ["1"] = "x", ["2"] = "x" }
            ),
            (
                "a=1,2&a[2]=z&a[]=x",
                2,
                new Dictionary<string, object?> { ["0"] = "1", ["1"] = "2", ["2"] = "z", ["3"] = "x" }
            )
        };

        foreach (var (query, listLimit, expected) in cases)
        {
            var decoded = Qs.Decode(
                query,
                new DecodeOptions { Comma = true, ListLimit = listLimit }
            );

            decoded["a"].Should().BeEquivalentTo(expected, because: query);
        }
    }

    [Fact]
    public void Decode_Qs6153_OversizedFlatCommaValueThrowsBeforeDecoding()
    {
        var decodedValues = 0;
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = 1,
            ThrowOnLimitExceeded = true,
            DecoderWithKind = (value, _, kind) =>
            {
                if (kind == DecodeKind.Value)
                    decodedValues++;

                return value;
            }
        };

        Action act = () => Qs.Decode("a=1,2", options);

        act.Should().Throw<InvalidOperationException>();
        decodedValues.Should().Be(0);
    }

    [Fact]
    public void Decode_Qs6153_BracketCommaGroupsCountAsOuterElements()
    {
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = 5,
            ThrowOnLimitExceeded = true
        };

        Qs.Decode("a[]=1,2,3&a[]=4,5,6", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        new List<object?> { "1", "2", "3" },
                        new List<object?> { "4", "5", "6" }
                    }
                }
            );

        Action act = () => Qs.Decode(
            "a[]=1,2,3",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 0,
                ThrowOnLimitExceeded = true
            }
        );
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Decode_Qs6153_TopLevelParameterCountDoesNotDisableLists()
    {
        Qs.Decode("a[0]=x&b=y", new DecodeOptions { ListLimit = 1 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "x" },
                    ["b"] = "y"
                }
            );
    }

    [Fact]
    public void Decode_Qs6153_PreservesMultiStepCycleIdentityForDictionaryInput()
    {
        var a = new Dictionary<string, object?>();
        var b = new Dictionary<string, object?>();
        var c = new Dictionary<string, object?>();
        a["b"] = b;
        b["c"] = c;
        c["d"] = a;

        var decoded = Qs.Decode(new Dictionary<string, object?> { ["foo"] = a });
        // The input is copied, so none of the caller's maps is returned, but the cycle is kept in the copy.
        decoded["foo"].Should().NotBeSameAs(a);
        var decodedA = (IDictionary)decoded["foo"]!;
        decodedA["b"].Should().NotBeSameAs(b);
        var decodedB = (IDictionary)decodedA["b"]!;
        decodedB["c"].Should().NotBeSameAs(c);
        var decodedC = (IDictionary)decodedB["c"]!;

        decodedC["d"].Should().BeSameAs(decodedA);
        a.Should().ContainSingle().Which.Value.Should().BeSameAs(b);
        b.Should().ContainSingle().Which.Value.Should().BeSameAs(c);
        c.Should().ContainSingle().Which.Value.Should().BeSameAs(a);
    }

    [Fact]
    public void Decode_ParameterLimit_IgnoresEmptySegmentsAndEmptyKeysBeforeCounting()
    {
        var opts = new DecodeOptions
        {
            ParameterLimit = 1,
            ThrowOnLimitExceeded = true
        };

        var decoded = Qs.Decode("&&=ignored&&a=1&&", opts);

        decoded.Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = "1" }
        );
    }

    [Fact]
    public void Decode_ParameterLimit_DoesNotCountCharsetSentinel()
    {
        var opts = new DecodeOptions
        {
            CharsetSentinel = true,
            Charset = Encoding.Latin1,
            ParameterLimit = 1,
            ThrowOnLimitExceeded = true
        };

        var decoded = Qs.Decode("utf8=%E2%9C%93&a=1", opts);

        decoded.Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "1" });
    }

    [Fact]
    public void Decode_ParameterLimit_ThrowOn_WithCharsetSentinel_ThrowsWhenRealParamsExceedLimit()
    {
        var opts = new DecodeOptions
        {
            CharsetSentinel = true,
            Charset = Encoding.Latin1,
            ParameterLimit = 1,
            ThrowOnLimitExceeded = true
        };

        Action act = () => Qs.Decode("utf8=%E2%9C%93&a=1&b=2", opts);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Parameter limit exceeded. Only 1 parameter allowed.");
    }

    [Fact]
    public void Decode_CustomKeyDecoderReturningEmptyKey_SkipsBareAndAssignedKeys()
    {
        var opts = new DecodeOptions
        {
            DecoderWithKind = (value, _, kind) => kind == DecodeKind.Key ? "" : value
        };

        var decoded = Qs.Decode("a&b=1", opts);

        decoded.Should().BeEmpty();
    }

    [Fact]
    public void ShouldNotCountDecodedEmptyKeysAgainstParameterLimit()
    {
        var opts = new DecodeOptions
        {
            ParameterLimit = 1,
            ThrowOnLimitExceeded = true,
            DecoderWithKind = (value, _, kind) =>
                kind == DecodeKind.Key && value == "a" ? "" : value
        };

        var decoded = Qs.Decode("a=1&b=2", opts);

        decoded.Should().BeEquivalentTo(new Dictionary<string, object?> { ["b"] = "2" });
    }

    [Fact]
    public void Decode_ParameterLimit_ThrowOn_ScansPastMultipleSkippedDecodedKeys()
    {
        var opts = new DecodeOptions
        {
            ParameterLimit = 1,
            ThrowOnLimitExceeded = true,
            DecoderWithKind = (value, _, kind) =>
                kind == DecodeKind.Key && value is "a" or "b" ? "" : value
        };

        var decoded = Qs.Decode("a=1&b=2&c=3", opts);

        decoded.Should().BeEquivalentTo(new Dictionary<string, object?> { ["c"] = "3" });
    }

    [Fact]
    public void Decode_ParameterLimit_ThrowOff_ScansPastSkippedKey_ButStopsAtAcceptedLimit()
    {
        var keyDecodeCalls = 0;
        var opts = new DecodeOptions
        {
            ParameterLimit = 1,
            ThrowOnLimitExceeded = false,
            DecoderWithKind = (value, _, kind) =>
            {
                if (kind == DecodeKind.Key)
                    keyDecodeCalls++;

                if (kind == DecodeKind.Key && value == "a")
                    return "";

                return value;
            }
        };

        var decoded = Qs.Decode("a=1&b=2&c=3", opts);

        decoded.Should().BeEquivalentTo(new Dictionary<string, object?> { ["b"] = "2" });
        keyDecodeCalls.Should().Be(2);
    }

    [Fact]
    public void Decode_ParameterLimit_DoesNotDecodeKeysBeyondWindow_WhenThrowOff()
    {
        var keyDecodeCalls = 0;
        var opts = new DecodeOptions
        {
            ParameterLimit = 1,
            ThrowOnLimitExceeded = false,
            DecoderWithKind = (value, _, kind) =>
            {
                if (kind == DecodeKind.Key)
                    keyDecodeCalls++;

                return value;
            }
        };

        var decoded = Qs.Decode("a=1&b=2&c=3", opts);

        decoded.Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "1" });
        keyDecodeCalls.Should().Be(1);
    }

    [Fact]
    public void Decode_IDictionaryInput_SkipsEntriesWithEmptyStringKeys()
    {
        IDictionary map = new Hashtable
        {
            [""] = "drop",
            ["a"] = "1"
        };

        var decoded = Qs.Decode(map);

        decoded.Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "1" });
    }

    [Fact]
    public void Decode_InterpretNumericEntities_CommaList_InterpretsEachValue()
    {
        var opts = new DecodeOptions
        {
            Charset = Encoding.Latin1,
            InterpretNumericEntities = true,
            Comma = true
        };

        var decoded = Qs.Decode("a=%26%2397%3B,%26%2398%3B", opts);

        decoded.Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = new List<object?> { "a", "b" } }
        );
    }

    #endregion
}
