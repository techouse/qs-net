using System;
using System.Collections;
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
    public void ShouldTurnTheListIntoAMapWithTheFirstStringPastTheListLimit()
    {
        var result = Qs.Decode("a=0&a=1&a=2&a=3", new DecodeOptions { ListLimit = 3 });

        result["a"].Should().BeOfType<Dictionary<string, object?>>().Which.Keys.Should().Equal("0", "1", "2", "3");
    }

    [Fact]
    public void ShouldOwnEachContainerARepeatedKeyGrowsInto()
    {
        var options = new DecodeOptions { ListLimit = 2 };
        Dictionary<string, object>? owned = null;
        object? value = "0";

        for (var i = 1; i < 6; i++)
        {
            value = Internal.Decoder.CombineDuplicate("a", value, "x", options, ref owned);

            owned!["a"].Should().BeSameAs(value);
        }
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

    [Theory]
    [InlineData("a=x&a=coll", "x", "1")]
    [InlineData("a=coll&a=x", "1", "x")]
    public void ShouldCombineACollectionByEnumeratingIt(string query, string first, string second)
    {
        var options = new DecodeOptions
        {
            Decoder = (value, _) => value == "coll" ? new EnumerationOnly() : value
        };

        var result = Qs.Decode(query, options);

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal(first, second);
    }

    [Fact]
    public void ShouldReadASequenceReturnedTwiceOnce()
    {
        var reads = 0;
        var sequence = Once();
        var options = new DecodeOptions
        {
            Decoder = (value, _) => value == "seq" ? sequence : value
        };

        var result = Qs.Decode("a=x&a=seq&a=seq", options);

        result["a"].Should().BeOfType<List<object?>>().Which.Should().Equal("x", "1", "2", "1", "2");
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

    // Holds "1"; only enumerating it works.
    private sealed class EnumerationOnly : ICollection<object?>
    {
        public int Count => throw new NotSupportedException();
        public bool IsReadOnly => true;

        public IEnumerator<object?> GetEnumerator()
        {
            yield return "1";
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void Add(object? item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(object? item) => throw new NotSupportedException();
        public void CopyTo(object?[] array, int arrayIndex) => throw new NotSupportedException();
        public bool Remove(object? item) => throw new NotSupportedException();
    }

    private sealed class FixedParts(params string[] parts) : IDelimiter
    {
        public IEnumerable<string> Split(string input) => parts;
    }
}
