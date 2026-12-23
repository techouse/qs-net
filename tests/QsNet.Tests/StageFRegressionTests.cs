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
}
