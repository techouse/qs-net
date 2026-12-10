using System.Collections;
using System.Collections.Generic;
using FluentAssertions;
using QsNet.Internal;
using Xunit;

namespace QsNet.Tests;

public class InputCopierTests
{
    [Fact]
    public void ShouldCopyNestedContainersWithStringKeys()
    {
        var inner = new Hashtable { [1] = "one", [true] = "yes" };
        var list = new List<object?> { inner };
        var root = new Dictionary<object, object?> { [7] = list };

        var copy = new InputCopier().CopyRoot(root);

        var copiedList = copy["7"].Should().BeOfType<List<object?>>().Subject;
        copiedList.Should().NotBeSameAs(list);
        var copiedInner = copiedList[0].Should().BeOfType<Dictionary<object, object?>>().Subject;
        copiedInner.Should().ContainKey("1").And.ContainKey("true");
    }

    [Fact]
    public void ShouldKeepCyclesAndSharedValuesInTheCopy()
    {
        var a = new Dictionary<string, object?>();
        var b = new Dictionary<string, object?> { ["a"] = a };
        a["b"] = b;
        a["self"] = a;
        var shared = new List<object?> { "x" };

        var copier = new InputCopier();
        var copy = copier.CopyRoot(new Dictionary<string, object?> { ["a"] = a, ["s1"] = shared });
        var copiedShared = copier.Copy(shared);

        var copiedA = copy["a"].Should().BeAssignableTo<IDictionary>().Subject;
        copiedA.Should().NotBeSameAs(a);
        copiedA["self"].Should().BeSameAs(copiedA);
        copiedA["b"].Should().BeAssignableTo<IDictionary>().Which["a"].Should().BeSameAs(copiedA);
        copiedShared.Should().BeSameAs(copy["s1"]);
        a.Should().HaveCount(2);
    }

    [Fact]
    public void ShouldMaterializeSequencesButKeepScalars()
    {
        static IEnumerable<object?> Sequence()
        {
            yield return "a";
            yield return new HashSet<object?> { "b" };
        }

        var bytes = new byte[] { 1, 2 };
        var copier = new InputCopier();

        copier.Copy(Sequence()).Should().BeEquivalentTo(new List<object?> { "a", new List<object?> { "b" } });
        copier.Copy(bytes).Should().BeSameAs(bytes);
        copier.Copy("text").Should().Be("text");
        copier.Copy(null).Should().BeNull();
    }
}
