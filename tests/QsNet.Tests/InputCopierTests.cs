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

    [Fact]
    public void ShouldTurnANullKeyIntoTheEmptyKey()
    {
        var source = new NullKeyDictionary(new DictionaryEntry(null!, "v"));

        new InputCopier().CopyRoot(source).Should().Equal(new Dictionary<string, object?> { [""] = "v" });
        new InputCopier().Copy(new List<object?> { source }).Should().BeEquivalentTo(
            new List<object?> { new Dictionary<object, object?> { [""] = "v" } }
        );
    }

    [Fact]
    public void ShouldCopySetsAsSetsOnlyWhenKeepingSets()
    {
        var set = new HashSet<object?> { "a", "b" };

        new InputCopier(keepSets: true).Copy(set)
            .Should().BeOfType<HashSet<object?>>().Which.Should().BeEquivalentTo(new[] { "a", "b" });
        new InputCopier().Copy(set)
            .Should().BeOfType<List<object?>>().Which.Should().BeEquivalentTo(new[] { "a", "b" });
    }

    [Fact]
    public void ShouldRefreshCopiesFromTheCurrentSourceContents()
    {
        var inner = new List<object?> { "x" };
        var outer = new Dictionary<string, object?> { ["list"] = inner };
        var set = new HashSet<object?> { "s" };
        var copier = new InputCopier(keepSets: true);
        var outerCopy = (Dictionary<object, object?>)copier.Copy(outer)!;
        var innerCopy = outerCopy["list"];
        var setCopy = (HashSet<object?>)copier.Copy(set)!;

        inner[0] = "y";
        outer["extra"] = new List<object?> { "z" };
        set.Add("t");
        copier.Refresh();

        outerCopy["list"].Should().BeSameAs(innerCopy).And.BeEquivalentTo(new[] { "y" });
        outerCopy["extra"].Should().BeEquivalentTo(new[] { "z" });
        setCopy.Should().BeEquivalentTo(new[] { "s", "t" });
    }

    [Fact]
    public void ShouldRefillAKnownSourceAndRefreshOnlyItsOwnCopies()
    {
        var source = new List<object?> { "a" };
        var copier = new InputCopier();
        var copy = (List<object?>)copier.Copy(source)!;

        source.Add("b");
        copier.Copy(source).Should().BeSameAs(copy);
        copy.Should().Equal("a", "b");

        source.Add("c");
        copier.RefreshCopy(copy);
        copy.Should().Equal("a", "b", "c");

        var unrelated = new List<object?> { "x" };
        copier.RefreshCopy(unrelated);
        copier.RefreshCopy(null);
        unrelated.Should().Equal("x");
    }

    // A custom map that, unlike Hashtable and Dictionary, can yield a null key.
    private sealed class NullKeyDictionary(params DictionaryEntry[] entries) : IDictionary
    {
        public object? this[object key]
        {
            get => null;
            set => throw new System.NotSupportedException();
        }

        public ICollection Keys => System.Array.ConvertAll(entries, e => e.Key);
        public ICollection Values => System.Array.ConvertAll(entries, e => e.Value);
        public bool IsReadOnly => true;
        public bool IsFixedSize => true;
        public int Count => entries.Length;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public void Add(object key, object? value) => throw new System.NotSupportedException();
        public void Clear() => throw new System.NotSupportedException();
        public bool Contains(object key) => false;
        public void Remove(object key) => throw new System.NotSupportedException();
        public void CopyTo(System.Array array, int index) => throw new System.NotSupportedException();
        public IDictionaryEnumerator GetEnumerator() => new Enumerator(entries);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Enumerator(DictionaryEntry[] entries) : IDictionaryEnumerator
        {
            private int _index = -1;
            public bool MoveNext() => ++_index < entries.Length;
            public void Reset() => _index = -1;
            public object Current => Entry;
            public DictionaryEntry Entry => entries[_index];
            public object Key => Entry.Key;
            public object? Value => Entry.Value;
        }
    }
}
