using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Stage B2 regression tests for Grd7- (decode-wide shared lazy-enumerable identity under DEC-12 Option A),
///     Grd8A (mutable generic-only ICollection&lt;object?&gt; liveness), and 9433 (TryAppend custom-collection count trust).
/// </summary>
public class StageBLazyAndTryAppendTests
{
    private sealed class OneShotSequence(params object?[] items) : IEnumerable<object?>
    {
        public int Enumerations { get; private set; }

        public IEnumerator<object?> GetEnumerator()
        {
            Enumerations++;
            if (Enumerations > 1)
                throw new InvalidOperationException("OneShotSequence re-enumerated");
            foreach (var item in items)
                yield return item;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    ///     Mutable generic-only ICollection&lt;object?&gt; that implements neither non-generic ICollection
    ///     nor IReadOnlyCollection&lt;object?&gt; (Grd8A differentiator).
    /// </summary>
    private sealed class GenericOnlyCollection(params object?[] initial) : ICollection<object?>
    {
        private readonly List<object?> _inner = [.. initial];

        public int Count => _inner.Count;
        public bool IsReadOnly => false;
        public void Add(object? item) => _inner.Add(item);
        public void Clear() => _inner.Clear();
        public bool Contains(object? item) => _inner.Contains(item);
        public void CopyTo(object?[] array, int arrayIndex) => _inner.CopyTo(array, arrayIndex);
        public bool Remove(object? item) => _inner.Remove(item);
        public IEnumerator<object?> GetEnumerator() => _inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    ///     Custom collection whose declared Count (1) disagrees with its actual enumeration (2 items),
    ///     implementing ICollection, IReadOnlyCollection&lt;object?&gt;, and IEnumerable&lt;object?&gt; (9433).
    /// </summary>
    private sealed class InconsistentCountCollection(params object?[] items)
        : ICollection, IReadOnlyCollection<object?>
    {
        public int Enumerations { get; private set; }
        public int Count => 1;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public void CopyTo(Array array, int index) => throw new NotSupportedException();

        public IEnumerator<object?> GetEnumerator()
        {
            Enumerations++;
            foreach (var item in items)
                yield return item;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    ///     Custom generic ICollection&lt;object?&gt; whose Count (1) and CopyTo disagree with GetEnumerator (2 items).
    /// </summary>
    private sealed class InconsistentGenericCollection(params object?[] items) : ICollection<object?>
    {
        public int Enumerations { get; private set; }
        public int Count => 1;
        public bool IsReadOnly => true;
        public void Add(object? item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(object? item) => items.Contains(item);

        public void CopyTo(object?[] array, int arrayIndex) =>
            throw new InvalidOperationException("CopyTo must not be trusted over GetEnumerator");

        public bool Remove(object? item) => throw new NotSupportedException();

        public IEnumerator<object?> GetEnumerator()
        {
            Enumerations++;
            foreach (var item in items)
                yield return item;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    ///     Custom non-generic IList whose Count (1) underreports its actual yielded elements,
    ///     optionally throwing on a second enumeration.
    /// </summary>
    private sealed class InconsistentTypedList(bool throwOnSecondEnumeration, params object?[] items) : IList
    {
        public InconsistentTypedList(params object?[] items) : this(false, items)
        {
        }

        public int Enumerations { get; private set; }
        public int Count => 1;
        public bool IsFixedSize => true;
        public bool IsReadOnly => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        public object? this[int index]
        {
            get => items[index];
            set => throw new NotSupportedException();
        }

        public int Add(object? value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(object? value) => items.Contains(value);
        public int IndexOf(object? value) => Array.IndexOf(items, value);
        public void Insert(int index, object? value) => throw new NotSupportedException();
        public void Remove(object? value) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
        public void CopyTo(Array array, int index) => throw new NotSupportedException();

        public IEnumerator GetEnumerator()
        {
            if (++Enumerations > 1 && throwOnSecondEnumeration)
                throw new InvalidOperationException("InconsistentTypedList enumerated more than once");
            foreach (var item in items)
                yield return item;
        }
    }

    /// <summary>
    ///     Subclass of List&lt;object?&gt; overriding ICollection.Count and reimplementing enumeration.
    /// </summary>
    private sealed class LyingListSubclass(params object?[] items)
        : List<object?>, ICollection, IEnumerable<object?>
    {
        public int Enumerations { get; private set; }
        int ICollection.Count => 1;

        IEnumerator<object?> IEnumerable<object?>.GetEnumerator()
        {
            Enumerations++;
            foreach (var item in items)
                yield return item;
        }

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<object?>)this).GetEnumerator();
    }

    [Fact]
    public void SharedOneShotSequenceAcrossFoldedAndPlainKeysPreservesAliasGrowth()
    {
        // DEC-12 Option A: a=S&a[]=x&b=S keeps shared identity & growth visibility (matching main f71f1af).
        var seq1 = new OneShotSequence("only");
        var opts1 = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seq1 : v
        };
        var res1 = Qs.Decode("a=S&a[]=x&b=S", opts1);
        seq1.Enumerations.Should().Be(1);
        ReferenceEquals(res1["a"], res1["b"]).Should().BeTrue();
        CompatJson.ToJson(res1).Should().Be("{\"a\":[\"only\",\"x\"],\"b\":[\"only\",\"x\"]}");

        // Alias appearing BEFORE the folded group: b=S&a=S&a[]=x.
        var seq2 = new OneShotSequence("only");
        var opts2 = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seq2 : v
        };
        var res2 = Qs.Decode("b=S&a=S&a[]=x", opts2);
        seq2.Enumerations.Should().Be(1);
        ReferenceEquals(res2["a"], res2["b"]).Should().BeTrue();
        CompatJson.ToJson(res2).Should().Be("{\"b\":[\"only\",\"x\"],\"a\":[\"only\",\"x\"]}");

        // Nested alias: b=B where B=[S] observes the folded growth without mutating caller B.
        var seq3 = new OneShotSequence("only");
        var callerBox = new List<object?> { seq3 };
        var opts3 = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value
                ? v switch { "S" => seq3, "B" => callerBox, _ => v }
                : v
        };
        var res3 = Qs.Decode("a=S&a[]=x&b=B", opts3);
        seq3.Enumerations.Should().Be(1);
        CompatJson.ToJson(res3).Should().Be("{\"a\":[\"only\",\"x\"],\"b\":[[\"only\",\"x\"]]}");
        var copiedBox = res3["b"].Should().BeOfType<List<object?>>().Subject;
        ReferenceEquals(copiedBox, callerBox).Should().BeFalse();
        ReferenceEquals(copiedBox[0], res3["a"]).Should().BeTrue();
        ReferenceEquals(callerBox[0], seq3).Should().BeTrue();

        // Two folded groups sharing S observe combined shared growth (matching main).
        var seq4 = new OneShotSequence("only");
        var opts4 = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seq4 : v
        };
        var res4 = Qs.Decode("a=S&a[]=x&c=S&c[]=y", opts4);
        seq4.Enumerations.Should().Be(1);
        ReferenceEquals(res4["a"], res4["c"]).Should().BeTrue();
        CompatJson.ToJson(res4).Should().Be("{\"a\":[\"only\",\"x\",\"y\"],\"c\":[\"only\",\"x\",\"y\"]}");

        // Same one-shot S appearing twice as plain `a` plus `a[]` and external alias `b=S`:
        // plain duplicate detaches `a` from `b` (matching List<object?> on main), with single enumeration.
        var seq5 = new OneShotSequence("only");
        var opts5 = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seq5 : v
        };
        var res5 = Qs.Decode("a=S&a[]=b&a=S&b=S", opts5);
        seq5.Enumerations.Should().Be(1);
        ReferenceEquals(res5["a"], res5["b"]).Should().BeFalse();
        CompatJson.ToJson(res5).Should().Be("{\"a\":[\"only\",\"b\",\"only\"],\"b\":[\"only\"]}");

        // Bracket-first folding a[]=S&a=x&b=S shares the inner copy without mutating it.
        var seq6 = new OneShotSequence("only");
        var opts6 = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seq6 : v
        };
        var res6 = Qs.Decode("a[]=S&a=x&b=S", opts6);
        seq6.Enumerations.Should().Be(1);
        CompatJson.ToJson(res6).Should().Be("{\"a\":[[\"only\"],\"x\"],\"b\":[\"only\"]}");
        var aList6 = res6["a"].Should().BeOfType<List<object?>>().Subject;
        ReferenceEquals(aList6[0], res6["b"]).Should().BeTrue();

        // Nested one-shot sequence S yielding one-shot S2 shared with c=S2: both enumerated once.
        var nestedInner = new OneShotSequence("deep");
        var nestedOuter = new OneShotSequence(nestedInner);
        var res7 = Qs.Decode(
            "a=S&a[]=x&c=S2",
            new DecodeOptions
            {
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value
                    ? v switch { "S" => nestedOuter, "S2" => nestedInner, _ => v }
                    : v
            }
        );
        nestedOuter.Enumerations.Should().Be(1);
        nestedInner.Enumerations.Should().Be(1);
        CompatJson.ToJson(res7).Should().Be("{\"a\":[[\"deep\"],\"x\"],\"c\":[\"deep\"]}");
        ReferenceEquals(res7["a"].Should().BeOfType<List<object?>>().Subject[0], res7["c"]).Should().BeTrue();

        // Soft & strict ListLimit = 1 overflow on folded alias: preserves main's growth visibility on b (DEC-12 Option A).
        var seqOverflowSoft = new OneShotSequence("only");
        var resOverflowSoft = Qs.Decode(
            "a=S&a[]=x&b=S",
            new DecodeOptions
            {
                ListLimit = 1,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seqOverflowSoft : v
            }
        );
        seqOverflowSoft.Enumerations.Should().Be(1);
        CompatJson.ToJson(resOverflowSoft).Should().Be("{\"a\":{\"0\":\"only\",\"1\":\"x\"},\"b\":[\"only\",\"x\"]}");

        var seqOverflowStrict = new OneShotSequence("only");
        var overflowStrictAct = () => Qs.Decode(
            "a=S&a[]=x&b=S",
            new DecodeOptions
            {
                ListLimit = 1,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seqOverflowStrict : v
            }
        );
        overflowStrictAct.Should().Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 1 element allowed in a list.");
        seqOverflowStrict.Enumerations.Should().Be(1);
    }

    [Fact]
    public void SharedOneShotSequenceAcrossPlainDuplicatesAndNestedBoxesEnumeratesOnce()
    {
        // Plain duplicate a=S&a=x&b=S (no brackets): enumerates once, matches List<object?> semantics.
        var seq1 = new OneShotSequence("only");
        var opts1 = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seq1 : v
        };
        var res1 = Qs.Decode("a=S&a=x&b=S", opts1);
        seq1.Enumerations.Should().Be(1);
        CompatJson.ToJson(res1).Should().Be("{\"a\":[\"only\",\"x\"],\"b\":[\"only\"]}");

        // Reverse order: b=S&a=S&a=x.
        var seq2 = new OneShotSequence("only");
        var opts2 = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seq2 : v
        };
        var res2 = Qs.Decode("b=S&a=S&a=x", opts2);
        seq2.Enumerations.Should().Be(1);
        CompatJson.ToJson(res2).Should().Be("{\"b\":[\"only\"],\"a\":[\"only\",\"x\"]}");

        // Nested box on plain duplicate: a=S&a=x&b=B where B=[S], and nested container M inside S.
        var inner = new List<object?> { "m" };
        var seq3 = new OneShotSequence(inner);
        var box3 = new List<object?> { seq3 };
        var opts3 = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value
                ? v switch { "S" => seq3, "B" => box3, "M" => inner, _ => v }
                : v
        };
        var res3 = Qs.Decode("a=S&a=x&b=B&c=M", opts3);
        seq3.Enumerations.Should().Be(1);
        CompatJson.ToJson(res3).Should().Be("{\"a\":[[\"m\"],\"x\"],\"b\":[[[\"m\"]]],\"c\":[\"m\"]}");
        var aList3 = res3["a"].Should().BeOfType<List<object?>>().Subject;
        var bOuter = res3["b"].Should().BeOfType<List<object?>>().Subject;
        var bInner = bOuter[0].Should().BeOfType<List<object?>>().Subject;
        ReferenceEquals(aList3[0], res3["c"]).Should().BeTrue();
        ReferenceEquals(bInner[0], res3["c"]).Should().BeTrue();
        ReferenceEquals(res3["c"], inner).Should().BeFalse();

        // Plain duplicate followed by bracket fold: a=S&a=x&a[]=y&b=S keeps plain-duplicate isolation on `b`
        // for both direct List<object?> (matching main & frozen) and OneShotSequence (1 enumeration).
        foreach (var comma in new[] { false, true })
        {
            var seq4 = new OneShotSequence("only");
            var res4 = Qs.Decode(
                "a=S&a=x&a[]=y&b=S",
                new DecodeOptions
                {
                    Comma = comma,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seq4 : v
                }
            );
            seq4.Enumerations.Should().Be(1);
            ReferenceEquals(res4["a"], res4["b"]).Should().BeFalse();
            CompatJson.ToJson(res4).Should().Be("{\"a\":[\"only\",\"x\",\"y\"],\"b\":[\"only\"]}");

            var list4 = new List<object?> { "only" };
            var listRes4 = Qs.Decode(
                "a=S&a=z&a[]=x&b=S",
                new DecodeOptions
                {
                    Comma = comma,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? list4 : v
                }
            );
            ReferenceEquals(listRes4["a"], listRes4["b"]).Should().BeFalse();
            CompatJson.ToJson(listRes4).Should().Be("{\"a\":[\"only\",\"z\",\"x\"],\"b\":[\"only\"]}");

            var list4Lim2 = new List<object?> { "only" };
            var listRes4Lim2 = Qs.Decode(
                "a=S&a=z&a[]=x&b=S",
                new DecodeOptions
                {
                    Comma = comma,
                    ListLimit = 2,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? list4Lim2 : v
                }
            );
            CompatJson.ToJson(listRes4Lim2)
                .Should()
                .Be("{\"a\":{\"0\":\"only\",\"1\":\"z\",\"2\":\"x\"},\"b\":[\"only\"]}");
        }
    }

    [Fact]
    public void CyclicContainerAndUntouchedSequencesPreserveIsolationAndLaziness()
    {
        // Self-cyclic list shared across folded group and alias preserves cycle and isolates caller.
        var cycle = new List<object?>();
        cycle.Add(cycle);
        var cycleOpts = new DecodeOptions
        {
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "C" ? cycle : v
        };
        var cycleRes = Qs.Decode("a=C&a[]=x&b=C", cycleOpts);
        cycle.Count.Should().Be(1);
        var copyA = cycleRes["a"].Should().BeOfType<List<object?>>().Subject;
        ReferenceEquals(copyA, cycle).Should().BeFalse();
        ReferenceEquals(copyA, cycleRes["b"]).Should().BeTrue();
        copyA.Count.Should().Be(2);
        ReferenceEquals(copyA[0], copyA).Should().BeTrue();
        copyA[1].Should().Be("x");

        // Untouched sequences are never enumerated (Duplicates.First, Duplicates.Last, ParameterLimit).
        var untouched1 = new OneShotSequence("never");
        Qs.Decode(
            "a=first&a=U",
            new DecodeOptions
            {
                Duplicates = Duplicates.First,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "U" ? untouched1 : v
            }
        )["a"].Should().Be("first");
        untouched1.Enumerations.Should().Be(0);

        var untouched2 = new OneShotSequence("never");
        Qs.Decode(
            "a=U&a=last",
            new DecodeOptions
            {
                Duplicates = Duplicates.Last,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "U" ? untouched2 : v
            }
        )["a"].Should().Be("last");
        untouched2.Enumerations.Should().Be(0);

        var untouched3 = new OneShotSequence("never");
        Qs.Decode(
            "a=1&b=U",
            new DecodeOptions
            {
                ParameterLimit = 1,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "U" ? untouched3 : v
            }
        ).Should().NotContainKey("b");
        untouched3.Enumerations.Should().Be(0);
    }

    [Fact]
    public void MutableGenericOnlyCollectionMatchesListLivenessOnFoldedReplay()
    {
        // Grd8A: a=G&a=u&a[]=v&b=t where decoding `t` appends "later" to G.
        var list = new List<object?> { "init" };
        var listRes = Qs.Decode(
            "a=G&a=u&a[]=v&b=t",
            new DecodeOptions
            {
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "G") return list;
                    if (v == "t") list.Add("later");
                    return v;
                }
            }
        );

        var genCol = new GenericOnlyCollection("init");
        var genRes = Qs.Decode(
            "a=G&a=u&a[]=v&b=t",
            new DecodeOptions
            {
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "G") return genCol;
                    if (v == "t") genCol.Add("later");
                    return v;
                }
            }
        );

        CompatJson.ToJson(listRes).Should().Be("{\"a\":[\"init\",\"later\",\"u\",\"v\"],\"b\":\"t\"}");
        CompatJson.ToJson(genRes).Should().Be(CompatJson.ToJson(listRes));

        // Without bracket folding, plain duplicate combines eagerly before `t` mutates G (both match).
        var genCol2 = new GenericOnlyCollection("init");
        var plainRes = Qs.Decode(
            "a=G&a=u&b=t",
            new DecodeOptions
            {
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "G") return genCol2;
                    if (v == "t") genCol2.Add("later");
                    return v;
                }
            }
        );
        CompatJson.ToJson(plainRes).Should().Be("{\"a\":[\"init\",\"u\"],\"b\":\"t\"}");
    }

    [Fact]
    public void CustomCollectionsWithInconsistentCountEnforceSoftAndStrictLimitsWithSingleEnumeration()
    {
        // 9433 Dual (ICollection + IReadOnlyCollection<object?>): soft ListLimit = 3 -> overflow map, 1 enumeration.
        var dualSoft = new InconsistentCountCollection("one", "two");
        var softRes = Qs.Decode(
            "a=x&a=y&a=D",
            new DecodeOptions
            {
                ListLimit = 3,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "D" ? dualSoft : v
            }
        );
        dualSoft.Enumerations.Should().Be(1);
        CompatJson.ToJson(softRes).Should().Be("{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"one\",\"3\":\"two\"}}");

        // 9433 Dual: strict ListLimit = 3 -> throws List limit exceeded (3), 1 enumeration.
        var dualStrict = new InconsistentCountCollection("one", "two");
        var strictAct = () => Qs.Decode(
            "a=x&a=y&a=D",
            new DecodeOptions
            {
                ListLimit = 3,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "D" ? dualStrict : v
            }
        );
        strictAct.Should().Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 3 elements allowed in a list.");
        dualStrict.Enumerations.Should().Be(1);

        // Within limit (ListLimit = 4): appends cleanly in 1 enumeration.
        var dualFit = new InconsistentCountCollection("one", "two");
        var fitRes = Qs.Decode(
            "a=x&a=y&a=D",
            new DecodeOptions
            {
                ListLimit = 4,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "D" ? dualFit : v
            }
        );
        dualFit.Enumerations.Should().Be(1);
        CompatJson.ToJson(fitRes).Should().Be("{\"a\":[\"x\",\"y\",\"one\",\"two\"]}");

        // Custom generic ICollection<object?> with lying Count / CopyTo: single-enumerated, never calls CopyTo.
        var genDual = new InconsistentGenericCollection("one", "two");
        var genSoft = Qs.Decode(
            "a=x&a=y&a=D",
            new DecodeOptions
            {
                ListLimit = 3,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "D" ? genDual : v
            }
        );
        genDual.Enumerations.Should().Be(1);
        CompatJson.ToJson(genSoft).Should().Be("{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"one\",\"3\":\"two\"}}");

        // Custom non-generic IList with lying Count: soft & strict ListLimit = 3 + comma mode.
        var listDualSoft = new InconsistentTypedList("one", "two");
        var listSoftRes = Qs.Decode(
            "a=x&a=y&a=D",
            new DecodeOptions
            {
                ListLimit = 3,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "D" ? listDualSoft : v
            }
        );
        listDualSoft.Enumerations.Should().Be(1);
        CompatJson.ToJson(listSoftRes).Should().Be("{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"one\",\"3\":\"two\"}}");

        var listDualStrict = new InconsistentTypedList("one", "two");
        var listStrictAct = () => Qs.Decode(
            "a=x&a=y&a=D",
            new DecodeOptions
            {
                ListLimit = 3,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "D" ? listDualStrict : v
            }
        );
        listStrictAct.Should().Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 3 elements allowed in a list.");
        listDualStrict.Enumerations.Should().Be(1);

        var commaDual = new InconsistentTypedList("one", "two");
        var commaRes = Qs.Decode(
            "a=D",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "D" ? commaDual : v
            }
        );
        commaDual.Enumerations.Should().Be(1);
        CompatJson.ToJson(commaRes).Should().Be("{\"a\":{\"0\":\"one\",\"1\":\"two\"}}");

        // Left-operand Dual (a=D&a=x&a=y) enforces ListLimit = 3 with single enumeration too.
        var leftDual = new InconsistentCountCollection("one", "two");
        var leftDualRes = Qs.Decode(
            "a=D&a=x&a=y",
            new DecodeOptions
            {
                ListLimit = 3,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "D" ? leftDual : v
            }
        );
        leftDual.Enumerations.Should().Be(1);
        CompatJson.ToJson(leftDualRes).Should().Be("{\"a\":{\"0\":\"one\",\"1\":\"two\",\"2\":\"x\",\"3\":\"y\"}}");

        // Comma-mode folded replay with throwing single-pass custom IList & List<object?> subclass reads once.
        var onePassListSoft = new InconsistentTypedList(throwOnSecondEnumeration: true, "m", "n");
        var commaFoldSoft = Qs.Decode(
            "a=S&a[]=x",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 3,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? onePassListSoft : v
            }
        );
        onePassListSoft.Enumerations.Should().Be(1);
        CompatJson.ToJson(commaFoldSoft).Should().Be("{\"a\":[\"m\",\"n\",\"x\"]}");

        var onePassListStrict = new InconsistentTypedList(throwOnSecondEnumeration: true, "m", "n");
        var commaFoldStrict = Qs.Decode(
            "a=S&a[]=x",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 3,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? onePassListStrict : v
            }
        );
        onePassListStrict.Enumerations.Should().Be(1);
        CompatJson.ToJson(commaFoldStrict).Should().Be("{\"a\":[\"m\",\"n\",\"x\"]}");

        var lyingSub = new LyingListSubclass("m", "n");
        var commaSub = Qs.Decode(
            "a=S&a[]=x",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 3,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? lyingSub : v
            }
        );
        lyingSub.Enumerations.Should().Be(1);
        CompatJson.ToJson(commaSub).Should().Be("{\"a\":[\"m\",\"n\",\"x\"]}");

        // Comma-mode ReadOnlyCollection<object?> preserves later mutations, shared aliases, and folded growth.
        var backing = new List<object?> { "init" };
        var readOnlyView = backing.AsReadOnly();
        var commaLive = Qs.Decode(
            "a=S&b=t&c=S",
            new DecodeOptions
            {
                Comma = true,
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "S") return readOnlyView;
                    if (v == "t") backing.Add("later");
                    return v;
                }
            }
        );
        ReferenceEquals(commaLive["a"], commaLive["c"]).Should().BeTrue();
        CompatJson.ToJson(commaLive).Should().Be("{\"a\":[\"init\",\"later\"],\"b\":\"t\",\"c\":[\"init\",\"later\"]}");

        var backing2 = new List<object?> { "init" };
        var readOnlyView2 = backing2.AsReadOnly();
        var commaAlias = Qs.Decode(
            "a=S&b=S",
            new DecodeOptions
            {
                Comma = true,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? readOnlyView2 : v
            }
        );
        ReferenceEquals(commaAlias["a"], commaAlias["b"]).Should().BeTrue();

        var backing3 = new List<object?> { "init" };
        var readOnlyView3 = backing3.AsReadOnly();
        var commaFoldedAlias = Qs.Decode(
            "a=S&a[]=x&b=S",
            new DecodeOptions
            {
                Comma = true,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? readOnlyView3 : v
            }
        );
        ReferenceEquals(commaFoldedAlias["a"], commaFoldedAlias["b"]).Should().BeTrue();
        CompatJson.ToJson(commaFoldedAlias).Should().Be("{\"a\":[\"init\",\"x\"],\"b\":[\"init\",\"x\"]}");

        // Comma-mode soft promotion of a 1-item ReadOnlyCollection alias still matches main: a overflows, b grows as list.
        var backing4 = new List<object?> { "init" };
        var readOnlyView4 = backing4.AsReadOnly();
        var commaSoftPromo = Qs.Decode(
            "a=S&a[]=x&b=S",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? readOnlyView4 : v
            }
        );
        CompatJson.ToJson(commaSoftPromo).Should().Be("{\"a\":{\"0\":\"init\",\"1\":\"x\"},\"b\":[\"init\",\"x\"]}");
    }

    [Fact]
    public void CommaModeEnforcesTokenTimeLimitsOnDiscardedDuplicatesAndLaterMutations()
    {
        // Strict comma validation must fire at token time even when Duplicates.First/Last discards the token.
        foreach (var (query, duplicates) in new[]
                 {
                     ("a=first&a=S", Duplicates.First),
                     ("a=S&a=last", Duplicates.Last)
                 })
        {
            var roView = new List<object?> { "init", "second" }.AsReadOnly();
            var roAct = () => Qs.Decode(
                query,
                new DecodeOptions
                {
                    Comma = true,
                    ThrowOnLimitExceeded = true,
                    ListLimit = 1,
                    Duplicates = duplicates,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? roView : v
                }
            );
            roAct.Should().Throw<InvalidOperationException>()
                .WithMessage("List limit exceeded. Only 1 element allowed in a list.");

            var colView = new Collection<object?> { "init", "second" };
            var colAct = () => Qs.Decode(
                query,
                new DecodeOptions
                {
                    Comma = true,
                    ThrowOnLimitExceeded = true,
                    ListLimit = 1,
                    Duplicates = duplicates,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? colView : v
                }
            );
            colAct.Should().Throw<InvalidOperationException>()
                .WithMessage("List limit exceeded. Only 1 element allowed in a list.");

            var customList = new InconsistentTypedList(throwOnSecondEnumeration: true, "m", "n");
            var customAct = () => Qs.Decode(
                query,
                new DecodeOptions
                {
                    Comma = true,
                    ThrowOnLimitExceeded = true,
                    ListLimit = 1,
                    Duplicates = duplicates,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? customList : v
                }
            );
            customAct.Should().Throw<InvalidOperationException>()
                .WithMessage("List limit exceeded. Only 1 element allowed in a list.");
            customList.Enumerations.Should().Be(1);

            // Genuinely lazy discarded sequences remain unread in comma mode.
            var untouched = new OneShotSequence("x", "y");
            var lazyRes = Qs.Decode(
                query,
                new DecodeOptions
                {
                    Comma = true,
                    ThrowOnLimitExceeded = true,
                    ListLimit = 1,
                    Duplicates = duplicates,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? untouched : v
                }
            );
            lazyRes["a"].Should().Be(duplicates == Duplicates.First ? "first" : "last");
            untouched.Enumerations.Should().Be(0);
        }

        // Later mutation during a subsequent token must not retroactively fail or promote an already-accepted token:
        // direct List<object?> and ReadOnlyCollection<object?> behave identically in both soft and strict modes.
        foreach (var strict in new[] { false, true })
        {
            var directData = new List<object?> { "init" };
            var directRes = Qs.Decode(
                "a=S&b=t",
                new DecodeOptions
                {
                    Comma = true,
                    ListLimit = 1,
                    ThrowOnLimitExceeded = strict,
                    DecoderWithKind = (v, _, k) =>
                    {
                        if (k != DecodeKind.Value) return v;
                        if (v == "S") return directData;
                        if (v == "t") directData.Add("later");
                        return v;
                    }
                }
            );

            var wrappedData = new List<object?> { "init" };
            var wrappedView = wrappedData.AsReadOnly();
            var wrappedRes = Qs.Decode(
                "a=S&b=t",
                new DecodeOptions
                {
                    Comma = true,
                    ListLimit = 1,
                    ThrowOnLimitExceeded = strict,
                    DecoderWithKind = (v, _, k) =>
                    {
                        if (k != DecodeKind.Value) return v;
                        if (v == "S") return wrappedView;
                        if (v == "t") wrappedData.Add("later");
                        return v;
                    }
                }
            );

            CompatJson.ToJson(directRes).Should().Be("{\"a\":[\"init\",\"later\"],\"b\":\"t\"}");
            CompatJson.ToJson(wrappedRes).Should().Be(CompatJson.ToJson(directRes));
        }

        // A later occurrence of the same mutated wrapper sees the grown length at its own token time.
        var softMutData = new List<object?> { "init" };
        var softMutView = softMutData.AsReadOnly();
        var softMutRes = Qs.Decode(
            "a=S&b=t&c=S",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "S") return softMutView;
                    if (v == "t") softMutData.Add("later");
                    return v;
                }
            }
        );
        CompatJson.ToJson(softMutRes)
            .Should()
            .Be("{\"a\":[\"init\",\"later\"],\"b\":\"t\",\"c\":{\"0\":\"init\",\"1\":\"later\"}}");

        var strictMutData = new List<object?> { "init" };
        var strictMutView = strictMutData.AsReadOnly();
        var strictMutAct = () => Qs.Decode(
            "a=S&b=t&c=S",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "S") return strictMutView;
                    if (v == "t") strictMutData.Add("later");
                    return v;
                }
            }
        );
        strictMutAct.Should().Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 1 element allowed in a list.");

        // ReadOnlyCollection wrapping a lying IList<object?> still checks real element count in comma mode.
        var wrappedLying = new ReadOnlyCollection<object?>(new LyingListSubclass("m", "n"));
        var wrappedLyingRes = Qs.Decode(
            "a=S",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? wrappedLying : v
            }
        );
        CompatJson.ToJson(wrappedLyingRes).Should().Be("{\"a\":{\"0\":\"m\",\"1\":\"n\"}}");

        // ReadOnlyCollection wrapping a single-pass custom backing is read once for in-limit a=S and a=S&a[]=x.
        foreach (var strict in new[] { false, true })
        {
            var singlePassBacking = new CustomCountBacking(declaredCount: 1, throwOnSecondEnumeration: true, "only");
            var singlePassView = new ReadOnlyCollection<object?>(singlePassBacking);
            var singlePassRes = Qs.Decode(
                "a=S",
                new DecodeOptions
                {
                    Comma = true,
                    ListLimit = 3,
                    ThrowOnLimitExceeded = strict,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? singlePassView : v
                }
            );
            singlePassBacking.Enumerations.Should().Be(1);
            CompatJson.ToJson(singlePassRes).Should().Be("{\"a\":[\"only\"]}");

            var foldBacking = new CustomCountBacking(declaredCount: 1, throwOnSecondEnumeration: true, "only");
            var foldView = new ReadOnlyCollection<object?>(foldBacking);
            var foldRes = Qs.Decode(
                "a=S&a[]=x",
                new DecodeOptions
                {
                    Comma = true,
                    ListLimit = 3,
                    ThrowOnLimitExceeded = strict,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? foldView : v
                }
            );
            foldBacking.Enumerations.Should().Be(1);
            CompatJson.ToJson(foldRes).Should().Be("{\"a\":[\"only\",\"x\"]}");
        }

        // Strict validation uses real element count (not over-reported Count=9) for wrapped and direct backings.
        foreach (var comma in new[] { false, true })
            foreach (var query in new[] { "a=S&a=x", "a=S&a=x,y" })
            {
                var overReporting = new CustomCountBacking(declaredCount: 9, throwOnSecondEnumeration: false, "only");
                var overView = new ReadOnlyCollection<object?>(overReporting);
                var overRes = Qs.Decode(
                    query,
                    new DecodeOptions
                    {
                        Comma = comma,
                        ListLimit = 3,
                        ThrowOnLimitExceeded = true,
                        DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? overView : v
                    }
                );
                var expected = query == "a=S&a=x"
                    ? "{\"a\":[\"only\",\"x\"]}"
                    : comma
                        ? "{\"a\":[\"only\",\"x\",\"y\"]}"
                        : "{\"a\":[\"only\",\"x,y\"]}";
                CompatJson.ToJson(overRes).Should().Be(expected);
            }

        // In-place mutation of a trusted ReadOnlyCollection backing (same Count) and nested wrappers stay live.
        var elemData = new List<object?> { "init" };
        var nestedTrusted = new ReadOnlyCollection<object?>(new Collection<object?>(elemData));
        var elemMutRes = Qs.Decode(
            "a=S&b=t",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "S") return nestedTrusted;
                    if (v == "t") elemData[0] = "changed";
                    return v;
                }
            }
        );
        CompatJson.ToJson(elemMutRes).Should().Be("{\"a\":[\"changed\"],\"b\":\"t\"}");

        // Pass-through ReadOnlyCollection<T> subclass over a trusted List<T> stays live in comma mode,
        // preserving edits, alias identity, and token-time strict checks on later occurrences.
        var subData = new List<object?> { "only" };
        var subView = new PassThroughReadOnlyList(subData);
        var subRes20 = Qs.Decode(
            "a=S&b=t&c=S",
            new DecodeOptions
            {
                Comma = true,
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "S") return subView;
                    if (v == "t")
                    {
                        subData[0] = "changed";
                        subData.Add("later");
                    }
                    return v;
                }
            }
        );
        ReferenceEquals(subRes20["a"], subRes20["c"]).Should().BeTrue();
        CompatJson.ToJson(subRes20)
            .Should()
            .Be("{\"a\":[\"changed\",\"later\"],\"b\":\"t\",\"c\":[\"changed\",\"later\"]}");

        var subStrictData = new List<object?> { "only" };
        var subStrictView = new PassThroughReadOnlyList(subStrictData);
        var subStrictAct = () => Qs.Decode(
            "a=S&b=t&c=S",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "S") return subStrictView;
                    if (v == "t")
                    {
                        subStrictData[0] = "changed";
                        subStrictData.Add("later");
                    }
                    return v;
                }
            }
        );
        subStrictAct.Should().Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 1 element allowed in a list.");

        // Pass-through subclass over an untrusted single-pass backing still snapshots once, and a
        // ReadOnlyCollection subclass overriding Count still uses real enumeration.
        var subSingleBacking = new CustomCountBacking(declaredCount: 1, throwOnSecondEnumeration: true, "only");
        var subSingleView = new PassThroughReadOnlyList(subSingleBacking);
        var subSingleRes = Qs.Decode(
            "a=S&a[]=x",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 3,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? subSingleView : v
            }
        );
        subSingleBacking.Enumerations.Should().Be(1);
        CompatJson.ToJson(subSingleRes).Should().Be("{\"a\":[\"only\",\"x\"]}");

        var lyingRoSub = new LyingReadOnlyList(new List<object?> { "m", "n" });
        var lyingRoRes = Qs.Decode(
            "a=S",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? lyingRoSub : v
            }
        );
        CompatJson.ToJson(lyingRoRes).Should().Be("{\"a\":{\"0\":\"m\",\"1\":\"n\"}}");
    }

    [Fact]
    public void PlainCombinedGroupDoesNotInheritAdditionsFromEarlierSharedGrowthGroup()
    {
        foreach (var comma in new[] { false, true })
            foreach (var query in new[] { "a=S&a[]=x&b=S&b=z&b[]=y", "b=S&b=z&b[]=y&a=S&a[]=x" })
            {
                // Default ListLimit = 20: direct List<object?> stays isolated between `a` and plain-combined `b`.
                var list20 = new List<object?> { "only" };
                var res20 = Qs.Decode(
                    query,
                    new DecodeOptions
                    {
                        Comma = comma,
                        DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? list20 : v
                    }
                );
                ReferenceEquals(res20["a"], res20["b"]).Should().BeFalse();
                CompatJson.ToJson(res20["a"]).Should().Be("[\"only\",\"x\"]");
                CompatJson.ToJson(res20["b"]).Should().Be("[\"only\",\"z\",\"y\"]");

                // Soft & strict ListLimit = 3: `b` has 3 elements (not 4), so neither overflows nor throws.
                foreach (var strict in new[] { false, true })
                {
                    var list3 = new List<object?> { "only" };
                    var res3 = Qs.Decode(
                        query,
                        new DecodeOptions
                        {
                            Comma = comma,
                            ListLimit = 3,
                            ThrowOnLimitExceeded = strict,
                            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? list3 : v
                        }
                    );
                    ReferenceEquals(res3["a"], res3["b"]).Should().BeFalse();
                    CompatJson.ToJson(res3["a"]).Should().Be("[\"only\",\"x\"]");
                    CompatJson.ToJson(res3["b"]).Should().Be("[\"only\",\"z\",\"y\"]");
                }

                // OneShotSequence also keeps `b` uncontaminated in a single enumeration.
                var seq = new OneShotSequence("only");
                var seqRes = Qs.Decode(
                    query,
                    new DecodeOptions
                    {
                        Comma = comma,
                        ListLimit = 3,
                        ThrowOnLimitExceeded = true,
                        DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seq : v
                    }
                );
                seq.Enumerations.Should().Be(1);
                ReferenceEquals(seqRes["a"], seqRes["b"]).Should().BeFalse();
                CompatJson.ToJson(seqRes["a"]).Should().Be("[\"only\",\"x\"]");
                CompatJson.ToJson(seqRes["b"]).Should().Be("[\"only\",\"z\",\"y\"]");
            }

        // Shared child identity inside an isolated group is preserved while outer additions do not leak.
        var child = new List<object?> { "m" };
        var outer = new List<object?> { child };
        var childRes = Qs.Decode(
            "a=S&a[]=x&b=S&b=z&b[]=y&c=M",
            new DecodeOptions
            {
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value
                    ? v switch { "S" => outer, "M" => child, _ => v }
                    : v
            }
        );
        var aList = childRes["a"].Should().BeOfType<List<object?>>().Subject;
        var bList = childRes["b"].Should().BeOfType<List<object?>>().Subject;
        ReferenceEquals(aList, bList).Should().BeFalse();
        ReferenceEquals(aList[0], childRes["c"]).Should().BeTrue();
        ReferenceEquals(bList[0], childRes["c"]).Should().BeTrue();
        CompatJson.ToJson(childRes)
            .Should()
            .Be("{\"a\":[[\"m\"],\"x\"],\"b\":[[\"m\"],\"z\",\"y\"],\"c\":[\"m\"]}");

        // Positive control: two uncombined folded groups sharing S still see the same grown list.
        var shared = new List<object?> { "only" };
        var positiveRes = Qs.Decode(
            "a=S&a[]=x&b=S&b[]=y",
            new DecodeOptions
            {
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? shared : v
            }
        );
        ReferenceEquals(positiveRes["a"], positiveRes["b"]).Should().BeTrue();
        CompatJson.ToJson(positiveRes)
            .Should()
            .Be("{\"a\":[\"only\",\"x\",\"y\"],\"b\":[\"only\",\"x\",\"y\"]}");
    }

    [Fact]
    public void StandardBclListsAndArrayWrappersPreserveLiveEditsAndStrictValidationInCommaMode()
    {
        // Exact ArrayList and ArrayList.ReadOnly/FixedSize/Synchronized/Adapter preserve edits at limit 20
        // and reject a grown second occurrence at strict limit 1, without retroactively rejecting the first.
        Func<ArrayList, IList>[] arrayListForms =
        [
            data => data,
            ArrayList.ReadOnly,
            ArrayList.FixedSize,
            ArrayList.Synchronized,
            data => ArrayList.Adapter(data)
        ];

        foreach (var wrap in arrayListForms)
        {
            foreach (var comma in new[] { false, true })
            {
                var data20 = new ArrayList { "only" };
                var view20 = wrap(data20);
                var res20 = Qs.Decode(
                    "a=S&b=t&c=S",
                    new DecodeOptions
                    {
                        Comma = comma,
                        DecoderWithKind = (v, _, k) =>
                        {
                            if (k != DecodeKind.Value) return v;
                            if (v == "S") return view20;
                            if (v == "t")
                            {
                                data20[0] = "changed";
                                data20.Add("later");
                            }
                            return v;
                        }
                    }
                );
                ReferenceEquals(res20["a"], res20["c"]).Should().BeTrue();
                CompatJson.ToJson(res20)
                    .Should()
                    .Be("{\"a\":[\"changed\",\"later\"],\"b\":\"t\",\"c\":[\"changed\",\"later\"]}");

                // First token alone (a=S&b=t) is accepted at strict limit 1 even when t later grows data.
                var dataFirst = new ArrayList { "only" };
                var viewFirst = wrap(dataFirst);
                var resFirst = Qs.Decode(
                    "a=S&b=t",
                    new DecodeOptions
                    {
                        Comma = comma,
                        ListLimit = 1,
                        ThrowOnLimitExceeded = true,
                        DecoderWithKind = (v, _, k) =>
                        {
                            if (k != DecodeKind.Value) return v;
                            if (v == "S") return viewFirst;
                            if (v == "t")
                            {
                                dataFirst[0] = "changed";
                                dataFirst.Add("later");
                            }
                            return v;
                        }
                    }
                );
                CompatJson.ToJson(resFirst).Should().Be("{\"a\":[\"changed\",\"later\"],\"b\":\"t\"}");
            }

            // Comma = true, strict limit 1 rejects the grown second occurrence `c=S`.
            var dataStrict = new ArrayList { "only" };
            var viewStrict = wrap(dataStrict);
            var strictAct = () => Qs.Decode(
                "a=S&b=t&c=S",
                new DecodeOptions
                {
                    Comma = true,
                    ListLimit = 1,
                    ThrowOnLimitExceeded = true,
                    DecoderWithKind = (v, _, k) =>
                    {
                        if (k != DecodeKind.Value) return v;
                        if (v == "S") return viewStrict;
                        if (v == "t")
                        {
                            dataStrict[0] = "changed";
                            dataStrict.Add("later");
                        }
                        return v;
                    }
                }
            );
            strictAct.Should().Throw<InvalidOperationException>()
                .WithMessage("List limit exceeded. Only 1 element allowed in a list.");

            // Comma = false, strict limit 1 has no comma token check and preserves edits.
            var dataNoComma = new ArrayList { "only" };
            var viewNoComma = wrap(dataNoComma);
            var noCommaRes = Qs.Decode(
                "a=S&b=t&c=S",
                new DecodeOptions
                {
                    Comma = false,
                    ListLimit = 1,
                    ThrowOnLimitExceeded = true,
                    DecoderWithKind = (v, _, k) =>
                    {
                        if (k != DecodeKind.Value) return v;
                        if (v == "S") return viewNoComma;
                        if (v == "t")
                        {
                            dataNoComma[0] = "changed";
                            dataNoComma.Add("later");
                        }
                        return v;
                    }
                }
            );
            ReferenceEquals(noCommaRes["a"], noCommaRes["c"]).Should().BeTrue();
            CompatJson.ToJson(noCommaRes)
                .Should()
                .Be("{\"a\":[\"changed\",\"later\"],\"b\":\"t\",\"c\":[\"changed\",\"later\"]}");
        }

        // Standard ArrayList wrapper over an untrusted single-pass backing still reads only once.
        var wrappedSingle = new CustomCountBacking(declaredCount: 1, throwOnSecondEnumeration: true, "only");
        var wrappedAlRes = Qs.Decode(
            "a=S&a[]=x",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 3,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? ArrayList.ReadOnly(wrappedSingle) : v
            }
        );
        wrappedSingle.Enumerations.Should().Be(1);
        CompatJson.ToJson(wrappedAlRes).Should().Be("{\"a\":[\"only\",\"x\"]}");

        // Wrapped byte[] views (Array.AsReadOnly, Collection<byte>, nested, pass-through subclass) stay live,
        // while direct byte[] remains an opaque scalar value.
        Func<byte[], IList>[] byteWrappers =
        [
            Array.AsReadOnly,
            d => new Collection<byte>(d),
            d => new ReadOnlyCollection<byte>(Array.AsReadOnly(d)),
            d => new PassThroughReadOnlyBytes(d)
        ];
        foreach (var wrapBytes in byteWrappers)
        {
            byte[] bytes = [1];
            var byteView = wrapBytes(bytes);
            var byteRes = Qs.Decode(
                "a=S&b=t&c=S",
                new DecodeOptions
                {
                    Comma = true,
                    DecoderWithKind = (v, _, k) =>
                    {
                        if (k != DecodeKind.Value) return v;
                        if (v == "S") return byteView;
                        if (v == "t") bytes[0] = 2;
                        return v;
                    }
                }
            );
            ReferenceEquals(byteRes["a"], byteRes["c"]).Should().BeTrue();
            CompatJson.ToJson(byteRes).Should().Be("{\"a\":[2],\"b\":\"t\",\"c\":[2]}");
        }

        // Direct byte[] remains an opaque scalar (never triggers comma ListLimit=1 and is not spread on duplicate).
        byte[] rawBytes = [1, 2];
        var rawRes = Qs.Decode(
            "a=B&b=B",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "B" ? rawBytes : v
            }
        );
        CompatJson.ToJson(rawRes).Should().Be("{\"a\":[1,2],\"b\":[1,2]}");

        var rawDupRes = Qs.Decode(
            "a=B&a=x",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 2,
                ThrowOnLimitExceeded = true,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "B" ? rawBytes : v
            }
        );
        CompatJson.ToJson(rawDupRes).Should().Be("{\"a\":[[1,2],\"x\"]}");

        // ReadOnlyCollection<T> over ArraySegment<T> preserves live backing-array edits in comma mode.
        int[] intBuf = [1];
        var intSegView = new ReadOnlyCollection<int>(new ArraySegment<int>(intBuf));
        var intSegRes = Qs.Decode(
            "a=S&b=t&c=S",
            new DecodeOptions
            {
                Comma = true,
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "S") return intSegView;
                    if (v == "t") intBuf[0] = 2;
                    return v;
                }
            }
        );
        ReferenceEquals(intSegRes["a"], intSegRes["c"]).Should().BeTrue();
        CompatJson.ToJson(intSegRes).Should().Be("{\"a\":[2],\"b\":\"t\",\"c\":[2]}");

        string[] strBuf = ["only"];
        var strSegView = new ReadOnlyCollection<string>(new ArraySegment<string>(strBuf));
        var strSegRes = Qs.Decode(
            "a=S&b=t&c=S",
            new DecodeOptions
            {
                Comma = true,
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "S") return strSegView;
                    if (v == "t") strBuf[0] = "changed";
                    return v;
                }
            }
        );
        ReferenceEquals(strSegRes["a"], strSegRes["c"]).Should().BeTrue();
        CompatJson.ToJson(strSegRes).Should().Be("{\"a\":[\"changed\"],\"b\":\"t\",\"c\":[\"changed\"]}");

        // ObservableCollection<T> & ReadOnlyObservableCollection<T> also preserve edits & strict limits.
        var obs = new ObservableCollection<object?> { "only" };
        var roObs = new ReadOnlyObservableCollection<object?>(obs);
        var obsRes = Qs.Decode(
            "a=S&b=t&c=S",
            new DecodeOptions
            {
                Comma = true,
                DecoderWithKind = (v, _, k) =>
                {
                    if (k != DecodeKind.Value) return v;
                    if (v == "S") return roObs;
                    if (v == "t")
                    {
                        obs[0] = "changed";
                        obs.Add("later");
                    }
                    return v;
                }
            }
        );
        ReferenceEquals(obsRes["a"], obsRes["c"]).Should().BeTrue();
        CompatJson.ToJson(obsRes)
            .Should()
            .Be("{\"a\":[\"changed\",\"later\"],\"b\":\"t\",\"c\":[\"changed\",\"later\"]}");

        // Live BCL views matrix: SortedList (key/value & synchronized), generic SortedList<K,V> wrapped & direct,
        // non-generic & generic OrderedDictionary views, StringCollection, BindingList<T>, and ImmutableList.Builder.
        (string Expected, Func<(object View, Action Mutate)> Factory)[] liveViews =
        [
            ("[\"changed\",\"later\"]", () =>
            {
                var sl = new SortedList { { "only", "only" } };
                return (sl.GetValueList(), () => { sl["only"] = "changed"; sl.Add("two", "later"); });
            }),
            ("[\"only\",\"two\"]", () =>
            {
                var sl = new SortedList { { "only", "only" } };
                return (sl.GetKeyList(), () => { sl["only"] = "changed"; sl.Add("two", "later"); });
            }),
            ("[\"changed\",\"later\"]", () =>
            {
                var sl = SortedList.Synchronized(new SortedList { { "only", "only" } });
                return (sl.GetValueList(), () => { sl["only"] = "changed"; sl.Add("two", "later"); });
            }),
            ("[\"changed\",\"later\"]", () =>
            {
                var gsl = new SortedList<string, string> { { "only", "only" } };
                return (new ReadOnlyCollection<string>(gsl.Values), () => { gsl["only"] = "changed"; gsl.Add("two", "later"); });
            }),
            ("[\"only\",\"two\"]", () =>
            {
                var gsl = new SortedList<string, string> { { "only", "only" } };
                return (new ReadOnlyCollection<string>(gsl.Keys), () => { gsl["only"] = "changed"; gsl.Add("two", "later"); });
            }),
            ("[\"changed\",\"later\"]", () =>
            {
                var od = new OrderedDictionary { { "only", "only" } };
                return (od.Values, () => { od["only"] = "changed"; od.Add("two", "later"); });
            }),
            ("[\"only\",\"two\"]", () =>
            {
                var od = new OrderedDictionary { { "only", "only" } };
                return (od.Keys, () => { od["only"] = "changed"; od.Add("two", "later"); });
            }),
            ("[\"changed\",\"later\"]", () =>
            {
                var god = new OrderedDictionary<string, string> { { "only", "only" } };
                return (god.Values, () => { god["only"] = "changed"; god.Add("two", "later"); });
            }),
            ("[\"changed\",\"later\"]", () =>
            {
                var god = new OrderedDictionary<string, string> { { "only", "only" } };
                return (new ReadOnlyCollection<string>(god.Values), () => { god["only"] = "changed"; god.Add("two", "later"); });
            }),
            ("[\"only\",\"two\"]", () =>
            {
                var god = new OrderedDictionary<string, string> { { "only", "only" } };
                return (god.Keys, () => { god["only"] = "changed"; god.Add("two", "later"); });
            }),
            ("[\"changed\",\"later\"]", () =>
            {
                var sc = new StringCollection { "only" };
                return (sc, () => { sc[0] = "changed"; sc.Add("later"); });
            }),
            ("[\"changed\",\"later\"]", () =>
            {
                var bl = new BindingList<object?> { "only" };
                return (bl, () => { bl[0] = "changed"; bl.Add("later"); });
            }),
            ("[\"changed\",\"later\"]", () =>
            {
                var ib = ImmutableList.CreateBuilder<object?>();
                ib.Add("only");
                return (ib, () => { ib[0] = "changed"; ib.Add("later"); });
            })
        ];

        foreach (var (expected, factory) in liveViews)
        {
            foreach (var comma in new[] { false, true })
            {
                var (view20, mutate20) = factory();
                var res20 = Qs.Decode(
                    "a=S&b=t&c=S",
                    new DecodeOptions
                    {
                        Comma = comma,
                        DecoderWithKind = (v, _, k) =>
                        {
                            if (k != DecodeKind.Value) return v;
                            if (v == "S") return view20;
                            if (v == "t") mutate20();
                            return v;
                        }
                    }
                );
                ReferenceEquals(res20["a"], res20["c"]).Should().BeTrue();
                CompatJson.ToJson(res20).Should().Be($"{{\"a\":{expected},\"b\":\"t\",\"c\":{expected}}}");

                foreach (var strict in new[] { false, true })
                {
                    var (viewSingle, mutateSingle) = factory();
                    var resSingle = Qs.Decode(
                        "a=S&b=t",
                        new DecodeOptions
                        {
                            Comma = comma,
                            ListLimit = strict ? 1 : 20,
                            ThrowOnLimitExceeded = strict,
                            DecoderWithKind = (v, _, k) =>
                            {
                                if (k != DecodeKind.Value) return v;
                                if (v == "S") return viewSingle;
                                if (v == "t") mutateSingle();
                                return v;
                            }
                        }
                    );
                    CompatJson.ToJson(resSingle).Should().Be($"{{\"a\":{expected},\"b\":\"t\"}}");
                }
            }

            // Comma = true, strict limit 1 rejects the grown second occurrence `c=S`.
            var (viewStrict, mutateStrict) = factory();
            var strictViewAct = () => Qs.Decode(
                "a=S&b=t&c=S",
                new DecodeOptions
                {
                    Comma = true,
                    ListLimit = 1,
                    ThrowOnLimitExceeded = true,
                    DecoderWithKind = (v, _, k) =>
                    {
                        if (k != DecodeKind.Value) return v;
                        if (v == "S") return viewStrict;
                        if (v == "t") mutateStrict();
                        return v;
                    }
                }
            );
            strictViewAct.Should().Throw<InvalidOperationException>()
                .WithMessage("List limit exceeded. Only 1 element allowed in a list.");

            // Comma = false, strict limit 1 has no comma token check and keeps live edits.
            var (viewNoComma, mutateNoComma) = factory();
            var noCommaViewRes = Qs.Decode(
                "a=S&b=t&c=S",
                new DecodeOptions
                {
                    Comma = false,
                    ListLimit = 1,
                    ThrowOnLimitExceeded = true,
                    DecoderWithKind = (v, _, k) =>
                    {
                        if (k != DecodeKind.Value) return v;
                        if (v == "S") return viewNoComma;
                        if (v == "t") mutateNoComma();
                        return v;
                    }
                }
            );
            ReferenceEquals(noCommaViewRes["a"], noCommaViewRes["c"]).Should().BeTrue();
            CompatJson.ToJson(noCommaViewRes).Should().Be($"{{\"a\":{expected},\"b\":\"t\",\"c\":{expected}}}");
        }

        // A SortedList subclass returning a custom IList view still enforces real count in a single pass.
        var customSlView = new InconsistentTypedList(throwOnSecondEnumeration: true, "one", "two");
        var customSl = new CustomViewSortedList(customSlView);
        var customSlRes = Qs.Decode(
            "a=S",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? customSl.GetValueList() : v
            }
        );
        customSlView.Enumerations.Should().Be(1);
        CompatJson.ToJson(customSlRes).Should().Be("{\"a\":{\"0\":\"one\",\"1\":\"two\"}}");
    }

    private sealed class CustomViewSortedList(IList view) : SortedList
    {
        public override IList GetValueList() => view;
    }

    private sealed class PassThroughReadOnlyBytes(IList<byte> list) : ReadOnlyCollection<byte>(list);

    private sealed class PassThroughReadOnlyList(IList<object?> list) : ReadOnlyCollection<object?>(list);

    private sealed class LyingReadOnlyList(IList<object?> list) : ReadOnlyCollection<object?>(list), ICollection
    {
        int ICollection.Count => 1;
    }

    private sealed class CustomCountBacking(int declaredCount, bool throwOnSecondEnumeration, params object?[] items)
        : List<object?>, IList<object?>, ICollection
    {
        public int Enumerations { get; private set; }
        int ICollection.Count => declaredCount;
        int ICollection<object?>.Count => declaredCount;

        IEnumerator<object?> IEnumerable<object?>.GetEnumerator()
        {
            if (++Enumerations > 1 && throwOnSecondEnumeration)
                throw new InvalidOperationException("CustomCountBacking enumerated more than once");
            foreach (var item in items)
                yield return item;
        }

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<object?>)this).GetEnumerator();
    }

    [Fact]
    public void SoftOverflowAliasGrowthMatchesMainContractAtLowLimitsAndPreOverflowedGroups()
    {
        foreach (var comma in new[] { false, true })
        {
            // When `a[]` already overflows at ListLimit = 1, `b=S` stays unmutated (matching main).
            var seqPreOverflow = new OneShotSequence("only");
            var preOverflowRes = Qs.Decode(
                "a=S&a[]=x&a[]=y&b=S",
                new DecodeOptions
                {
                    Comma = comma,
                    ListLimit = 1,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seqPreOverflow : v
                }
            );
            seqPreOverflow.Enumerations.Should().Be(1);
            CompatJson.ToJson(preOverflowRes)
                .Should()
                .Be("{\"a\":{\"0\":\"only\",\"1\":\"x\",\"2\":\"y\"},\"b\":[\"only\"]}");

            // When `ListLimit <= 0`, `a[]` itself would overflow on main, so `b=S` stays unmutated.
            foreach (var nonPositiveLimit in new[] { 0, -1 })
            {
                var seqLow = new OneShotSequence("only");
                var lowRes = Qs.Decode(
                    "a=S&a[]=x&b=S",
                    new DecodeOptions
                    {
                        Comma = comma,
                        ListLimit = nonPositiveLimit,
                        DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seqLow : v
                    }
                );
                seqLow.Enumerations.Should().Be(1);
                CompatJson.ToJson(lowRes)
                    .Should()
                    .Be("{\"a\":{\"0\":\"only\",\"1\":\"x\"},\"b\":[\"only\"]}");
            }

            // Nested box alias B=[S] at ListLimit = -1 stays unchanged.
            var seqBoxNeg = new OneShotSequence("only");
            var callerBoxNeg = new List<object?> { seqBoxNeg };
            var boxNegRes = Qs.Decode(
                "a=S&a[]=x&b=B",
                new DecodeOptions
                {
                    Comma = comma,
                    ListLimit = -1,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value
                        ? v switch { "S" => seqBoxNeg, "B" => callerBoxNeg, _ => v }
                        : v
                }
            );
            seqBoxNeg.Enumerations.Should().Be(1);
            // Under Comma = true, `B` itself (length 1 > -1) becomes an overflow map `{"0":["only"]}`,
            // while the inner aliased sequence `S` stays unmutated in both comma modes.
            var expectedBox = comma ? "{\"0\":[\"only\"]}" : "[[\"only\"]]";
            CompatJson.ToJson(boxNegRes)
                .Should()
                .Be($"{{\"a\":{{\"0\":\"only\",\"1\":\"x\"}},\"b\":{expectedBox}}}");

            // At ListLimit = 2, `a[]` = ["x", "y"] is within limit, so shared alias receives full folded growth.
            var seqTwo = new OneShotSequence("only");
            var twoRes = Qs.Decode(
                "a=S&a[]=x&a[]=y&b=S",
                new DecodeOptions
                {
                    Comma = comma,
                    ListLimit = 2,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seqTwo : v
                }
            );
            seqTwo.Enumerations.Should().Be(1);
            CompatJson.ToJson(twoRes)
                .Should()
                .Be("{\"a\":{\"0\":\"only\",\"1\":\"x\",\"2\":\"y\"},\"b\":[\"only\",\"x\",\"y\"]}");

            // Multi-item S at ListLimit = 2 (in-limit `a[]`) still grows by both `x` and `y` before promotion.
            var seqPair = new OneShotSequence("p", "q");
            var pairRes = Qs.Decode(
                "a=S&a[]=x&a[]=y&b=S",
                new DecodeOptions
                {
                    Comma = comma,
                    ListLimit = 2,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seqPair : v
                }
            );
            seqPair.Enumerations.Should().Be(1);
            CompatJson.ToJson(pairRes)
                .Should()
                .Be("{\"a\":{\"0\":\"p\",\"1\":\"q\",\"2\":\"x\",\"3\":\"y\"},\"b\":[\"p\",\"q\",\"x\",\"y\"]}");

            // When `a[]` already overflows at ListLimit = 2 (3 bracket tokens), `b=S` stays completely unmutated
            // (no partial growth of "x" before promotion on "y").
            var seqPreOverflow2 = new OneShotSequence("only");
            var preOverflow2Res = Qs.Decode(
                "a=S&a[]=x&a[]=y&a[]=z&b=S",
                new DecodeOptions
                {
                    Comma = comma,
                    ListLimit = 2,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seqPreOverflow2 : v
                }
            );
            seqPreOverflow2.Enumerations.Should().Be(1);
            CompatJson.ToJson(preOverflow2Res)
                .Should()
                .Be("{\"a\":{\"0\":\"only\",\"1\":\"x\",\"2\":\"y\",\"3\":\"z\"},\"b\":[\"only\"]}");

            // When plain `a` already overflowed (`a=S&a=z`), `b=S` stays unmutated.
            var seqPlainOverflow = new OneShotSequence("only");
            var plainOverflowRes = Qs.Decode(
                "a=S&a=z&a[]=x&b=S",
                new DecodeOptions
                {
                    Comma = comma,
                    ListLimit = 1,
                    DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? seqPlainOverflow : v
                }
            );
            seqPlainOverflow.Enumerations.Should().Be(1);
            CompatJson.ToJson(plainOverflowRes)
                .Should()
                .Be("{\"a\":{\"0\":\"only\",\"1\":\"z\",\"2\":\"x\"},\"b\":[\"only\"]}");
        }

        // When comma mode overflows `a=S` itself at ListLimit = 1, boxed alias B=[S] stays unmutated.
        var commaOverList = new List<object?> { "p", "q" };
        var commaOverBox = new List<object?> { commaOverList };
        var commaOverRes = Qs.Decode(
            "a=S&a[]=x&b=B",
            new DecodeOptions
            {
                Comma = true,
                ListLimit = 1,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value
                    ? v switch { "S" => commaOverList, "B" => commaOverBox, _ => v }
                    : v
            }
        );
        CompatJson.ToJson(commaOverRes)
            .Should()
            .Be("{\"a\":{\"0\":\"p\",\"1\":\"q\",\"2\":\"x\"},\"b\":[[\"p\",\"q\"]]}");
    }

    [Fact]
    public void OrdinaryBclCollectionsPreserveExistingBehavior()
    {
        var bclList = new List<object?> { "p", "q" };
        var objArray = new object?[] { "r", "s" };
        var intArray = new[] { 1, 2 };
        var intList = new List<int> { 3, 4 };
        var primSet = new HashSet<int> { 7 };

        var res = Qs.Decode(
            "a=x&a=L&b=y&b=OA&c=z&c=IA&d=w&d=IL&e=PS",
            new DecodeOptions
            {
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value
                    ? v switch
                    {
                        "L" => bclList,
                        "OA" => objArray,
                        "IA" => intArray,
                        "IL" => intList,
                        "PS" => primSet,
                        _ => v
                    }
                    : v
            }
        );

        CompatJson.ToJson(res["a"]).Should().Be("[\"x\",\"p\",\"q\"]");
        CompatJson.ToJson(res["b"]).Should().Be("[\"y\",\"r\",\"s\"]");
        CompatJson.ToJson(res["c"]).Should().Be("[\"z\",1,2]");
        CompatJson.ToJson(res["d"]).Should().Be("[\"w\",3,4]");
        ReferenceEquals(res["e"], primSet).Should().BeTrue();
        bclList.Should().Equal("p", "q");
    }

    private sealed class NonGenericOnlyList(params object?[] items) : IList
    {
        private readonly ArrayList _inner = new(items);
        public object? this[int index] { get => _inner[index]; set => _inner[index] = value; }
        public bool IsFixedSize => false;
        public bool IsReadOnly => false;
        public int Count => _inner.Count;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public int Add(object? value) => _inner.Add(value);
        public void Clear() => _inner.Clear();
        public bool Contains(object? value) => _inner.Contains(value);
        public void CopyTo(Array array, int index) => _inner.CopyTo(array, index);
        public IEnumerator GetEnumerator() => _inner.GetEnumerator();
        public int IndexOf(object? value) => _inner.IndexOf(value);
        public void Insert(int index, object? value) => _inner.Insert(index, value);
        public void Remove(object? value) => _inner.Remove(value);
        public void RemoveAt(int index) => _inner.RemoveAt(index);
    }

    private sealed class ConstantHashComparer : IEqualityComparer<object?>
    {
        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
        public int GetHashCode(object obj) => 1;
    }

    [Fact]
    public void ShouldSkipEmptyKeysFallbackOnUntrustedIListAndCountDefaultImmutableArrayInCustomSet()
    {
        // Empty key before `=` is skipped before ParameterLimit accounting
        Qs.Decode("=ignored&a=1", new DecodeOptions { ParameterLimit = 1 })
            .Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "1" });

        // Custom non-generic IList returned by custom decoder falls back cleanly from TryAppend
        var customList = new NonGenericOnlyList("p", "q");
        var res = Qs.Decode(
            "a=x&a=y&a=CL",
            new DecodeOptions
            {
                ListLimit = 10,
                DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "CL" ? customList : v
            }
        );
        CompatJson.ToJson(res["a"]).Should().Be("[\"x\",\"y\",\"p\",\"q\"]");

        // Default (uninitialized) ImmutableArray<int> in MergeBudget.Hashing does not throw during budget sizing
        var budget = new MergeBudget();
        budget.Hashing(new ConstantHashComparer(), [default(ImmutableArray<int>)]);
    }
}
