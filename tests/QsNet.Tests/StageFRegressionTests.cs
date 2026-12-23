using System.Collections.Generic;
using FluentAssertions;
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
}
