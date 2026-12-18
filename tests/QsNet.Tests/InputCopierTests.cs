using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
    public void ShouldKeepDecodedSetsAndTheirComparer()
    {
        var set = new HashSet<object?>(System.Collections.Generic.ReferenceEqualityComparer.Instance) { new string('x', 1), new string('x', 1) };

        new InputCopier(decoderResults: true).Copy(set)
            .Should().BeOfType<HashSet<object?>>().Which.Comparer.Should().BeSameAs(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        new InputCopier(decoderResults: true).Copy(set).Should().BeAssignableTo<ISet<object?>>()
            .Which.Should().HaveCount(2);
        new InputCopier().Copy(set).Should().BeOfType<List<object?>>().Which.Should().HaveCount(2);
    }

    [Fact]
    public void ShouldKeepDecodedCollectionsThatCannotHoldContainers()
    {
        var ints = new HashSet<int> { 1, 2 };

        new InputCopier(decoderResults: true).Copy(ints).Should().BeSameAs(ints);
        new InputCopier().Copy(ints).Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void ShouldCarryOverflowMetadataToTheCopy()
    {
        var overflow = new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b" };
        Utils.MarkOverflow(overflow, 1);

        var copy = new InputCopier().Copy(overflow);

        copy.Should().NotBeSameAs(overflow);
        Utils.IsOverflow(copy).Should().BeTrue();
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

    [Fact]
    public void ShouldAddSetMembersOnlyOnceTheirCopiesArePopulated()
    {
        var comparer = new ContentComparer();
        var inner = new HashSet<object?>(comparer) { new Dictionary<object, object?> { ["id"] = "1" } };
        var outer = new HashSet<object?>(comparer) { inner, new Dictionary<object, object?> { ["id"] = "2" } };

        var copy = new InputCopier(decoderResults: true).Copy(outer).Should().BeOfType<HashSet<object?>>().Subject;

        copy.Should().NotBeSameAs(outer).And.HaveCount(2);
        copy.Contains(new Dictionary<object, object?> { ["id"] = "2" }).Should().BeTrue();
        // The nested set is hashed by its size, so it must be filled before it goes into the outer set.
        copy.Contains(new HashSet<object?> { "one member" }).Should().BeTrue();
    }

    [Fact]
    public void ShouldFillASetAfterTheSetsItHoldsWhenTheyAreReachedFirst()
    {
        // The nested sets are list siblings reached before the set that holds them. Filled first, the outer set
        // would see two empty copies, equal by size, and keep only one.
        var comparer = new ContentComparer();
        var one = new HashSet<object?>(comparer) { "a" };
        var two = new HashSet<object?>(comparer) { "b", "c" };
        var outer = new HashSet<object?>(comparer) { one, two };

        var copy = new InputCopier(decoderResults: true).Copy(new List<object?> { one, two, outer })
            .Should().BeOfType<List<object?>>().Subject;

        var outerCopy = copy[2].Should().BeOfType<HashSet<object?>>().Subject;
        outerCopy.Should().HaveCount(2);
        outerCopy.Contains(copy[0]).Should().BeTrue();
        outerCopy.Contains(copy[1]).Should().BeTrue();
    }

    [Fact]
    public void ShouldConvertASetAfterTheSetsItHoldsWhenAMapReachesThemLater()
    {
        // The final string-key conversion reaches the set at "x" before the map at "z" that also holds its members.
        var comparer = new ContentComparer();
        var one = new HashSet<object?>(comparer) { "a" };
        var two = new HashSet<object?>(comparer) { "b", "c" };
        var root = new Dictionary<object, object?>
        {
            ["x"] = new HashSet<object?>(comparer) { one, two },
            ["z"] = new Dictionary<object, object?> { ["p"] = one, ["q"] = two }
        };

        var converted = Utils.ToStringKeyDeepNonRecursive(root);

        var set = converted["x"].Should().BeOfType<HashSet<object?>>().Subject;
        var holder = converted["z"].Should().BeOfType<Dictionary<string, object?>>().Subject;
        set.Should().HaveCount(2);
        set.Contains(holder["p"]).Should().BeTrue();
        set.Contains(holder["q"]).Should().BeTrue();
    }

    [Fact]
    public void ShouldFillASetReachedThroughAListBeforeTheSetHoldingTheList()
    {
        var comparer = new ContentComparer();
        var nested = new HashSet<object?>(comparer) { "a" };
        var outer = new HashSet<object?>(comparer) { new List<object?> { nested, null, "s" } };

        var copy = new InputCopier(decoderResults: true).Copy(outer).Should().BeOfType<HashSet<object?>>().Subject;

        var list = copy.Should().ContainSingle().Which.Should().BeOfType<List<object?>>().Subject;
        list.Should().HaveCount(3);
        list[0].Should().BeOfType<HashSet<object?>>().Which.Should().Equal("a");
        list[0].Should().NotBeSameAs(nested);
    }

    [Fact]
    public void ShouldReuseAnEarlierCopyInsideASetFilledByALaterCopy()
    {
        // One copier serves every decoder result: a later set may hold a container an earlier Copy created.
        var comparer = new ContentComparer();
        var nested = new HashSet<object?>(comparer) { "a", "b" };
        var shared = new List<object?> { nested };
        var copier = new InputCopier(decoderResults: true);

        var first = copier.Copy(shared).Should().BeOfType<List<object?>>().Subject;
        var second = copier.Copy(new HashSet<object?>(comparer) { shared, "s" })
            .Should().BeOfType<HashSet<object?>>().Subject;

        second.Should().HaveCount(2);
        second.Contains(first).Should().BeTrue();
        first[0].Should().BeOfType<HashSet<object?>>().Which.Should().HaveCount(2);
    }

    [Fact]
    public void ShouldCopyDualDictionarySetAndAmbiguousPrimitiveEnumerableDecoderResults()
    {
        var child = new Hashtable { ["x"] = "keep" };
        var dualDict = new DualDictionary { ["inner"] = child };
        var dualSet = new DualObjectSet { child };
        var innerMap = new Dictionary<string, object?> { ["k"] = "v" };
        var ambiguous = new AmbiguousPrimitiveSequence(innerMap);
        var bclRange = Enumerable.Range(1, 3);

        var copier = new InputCopier(decoderResults: true);

        var copiedDict = copier.Copy(dualDict).Should().BeOfType<Dictionary<object, object?>>().Subject;
        ReferenceEquals(copiedDict, dualDict).Should().BeFalse();
        copiedDict["inner"].Should().BeOfType<Dictionary<object, object?>>().And.NotBeSameAs(child);

        var copiedSet = copier.Copy(dualSet).Should().BeOfType<HashSet<object?>>().Subject;
        ReferenceEquals(copiedSet, dualSet).Should().BeFalse();
        copiedSet.Should().ContainSingle().Which.Should().BeSameAs(copiedDict["inner"]);

        var copiedAmbiguous = copier.Copy(ambiguous).Should().BeOfType<List<object?>>().Subject;
        copiedAmbiguous.Should().ContainSingle().Which.Should().BeOfType<Dictionary<object, object?>>().And.NotBeSameAs(innerMap);

        copier.Copy(bclRange).Should().BeSameAs(bclRange);
    }

    private sealed class DualDictionary : Dictionary<string, object?>, IEnumerable<int>
    {
        IEnumerator<int> IEnumerable<int>.GetEnumerator() =>
            Keys.Select(k => k.Length).GetEnumerator();
    }

    private sealed class DualObjectSet : HashSet<object?>, IEnumerable<int>
    {
        IEnumerator<int> IEnumerable<int>.GetEnumerator() =>
            Enumerable.Range(0, Count).GetEnumerator();
    }

    private sealed class AmbiguousPrimitiveSequence(Dictionary<string, object?> hidden) : IEnumerable<int>
    {
        public IEnumerator<int> GetEnumerator()
        {
            yield return 1;
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            yield return hidden;
        }
    }
}
