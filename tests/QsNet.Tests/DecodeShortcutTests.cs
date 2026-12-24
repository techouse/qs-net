using System;
using System.Collections.Generic;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     The boundaries of the steps the decoder skips for ordinary input.
/// </summary>
public class DecodeShortcutTests
{
    #region a key sent both as `a` and as `a[]`

    [Theory]
    [InlineData("a[]=1&a=2&a[]=3")]
    [InlineData("a%5B%5D=1&a=2&a%5B%5D=3")]
    [InlineData("a%5b%5d=1&a=2&a%5b%5d=3")]
    public void ShouldKeepTheInputOrderWhenTheInputHoldsBrackets(string query)
    {
        var result = Qs.Decode(query);

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal("1", "2", "3");
    }

    [Fact]
    public void ShouldKeepTheInputOrderWhenTheDecoderMakesTheBrackets()
    {
        var options = new DecodeOptions
        {
            Decoder = (value, _) => value switch
            {
                "x" or "z" => "a[]",
                "y" => "a",
                _ => value
            }
        };

        var result = Qs.Decode("x=1&y=2&z=3", options);

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal("1", "2", "3");
    }

    [Fact]
    public void ShouldKeepTheInputOrderWhenTheKindAwareDecoderMakesTheBrackets()
    {
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, _, kind) => kind != DecodeKind.Key
                ? value
                : value == "y"
                    ? "a"
                    : "a[]"
        };

        var result = Qs.Decode("x=1&y=2&z=3", options);

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal("1", "2", "3");
    }

    [Fact]
    public void ShouldKeepTheInputOrderWhenACustomDelimiterMakesTheBrackets()
    {
        // The parts need not be substrings of the input.
        var options = new DecodeOptions { Delimiter = new FixedParts("a[]=1", "a=2", "a[]=3") };

        var result = Qs.Decode("anything", options);

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal("1", "2", "3");
    }

    #endregion

    #region a key repeated past the list limit

    [Fact]
    public void ShouldKeepAListThatReachesTheListLimit()
    {
        var result = Qs.Decode("a=0&a=1&a=2", new DecodeOptions { ListLimit = 3, ThrowOnLimitExceeded = true });

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal("0", "1", "2");
    }

    [Fact]
    public void ShouldRefuseTheStringThatPassesTheListLimit()
    {
        var options = new DecodeOptions { ListLimit = 3, ThrowOnLimitExceeded = true };

        var act = () => Qs.Decode("a=0&a=1&a=2&a=3", options);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ShouldKeepEveryValueOfAKeyThatGrowsFromAListIntoAMap()
    {
        var result = Qs.Decode("a=0&a=1&a=2&a=3&a=4&a=5", new DecodeOptions { ListLimit = 3 });

        var map = result["a"].Should().BeOfType<Dictionary<string, object?>>().Which;
        map.Keys.Should().Equal("0", "1", "2", "3", "4", "5");
        map.Values.Should().Equal("0", "1", "2", "3", "4", "5");
    }

    #endregion

    #region a repeated key whose values are not all strings

    [Fact]
    public void ShouldSpreadASequenceRepeatedBetweenStrings()
    {
        var reads = 0;
        var options = new DecodeOptions
        {
            Decoder = (value, _) => value == "seq" ? Once() : value
        };

        var result = Qs.Decode("a=x&a=seq&a=y", options);

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal("x", "1", "2", "y");
        reads.Should().Be(1);
        return;

        IEnumerable<object?> Once()
        {
            reads++;
            yield return "1";
            yield return "2";
        }
    }

    #endregion

    private sealed class FixedParts(params string[] parts) : IDelimiter
    {
        public IEnumerable<string> Split(string input) => parts;
    }
}
