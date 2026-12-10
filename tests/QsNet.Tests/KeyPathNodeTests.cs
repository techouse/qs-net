using FluentAssertions;
using QsNet.Internal;
using Xunit;

namespace QsNet.Tests;

public class KeyPathNodeTests
{
    [Fact]
    public void ShouldReturnSameNodeWhenAppendingEmptySegment()
    {
        var root = KeyPathNode.FromMaterialized("a");

        var appended = root.Append(string.Empty);

        appended.Should().BeSameAs(root);
    }

    [Fact]
    public void ShouldReplaceEveryDotWithPercent2E()
    {
        KeyPathNode.ReplaceDots("a.b.c").Should().Be("a%2Eb%2Ec");
        KeyPathNode.ReplaceDots("abc").Should().Be("abc");
    }
}
