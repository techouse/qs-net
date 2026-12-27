using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Regression and invariant tests for Stage E NET-M13 (COMMA shared-sublist preprocessing).
/// </summary>
public class StageECommaDagTests
{
    private static List<object?> MakeDag(int depth, object? leaf = null)
    {
        List<object?> node = [leaf ?? "x"];
        for (var i = 0; i < depth; i++)
            node = [node, node];
        return node;
    }

    private sealed class CountingListSubclass(IEnumerable<object?> items) : List<object?>(items), IEnumerable
    {
        public int EnumCalls { get; private set; }

        IEnumerator IEnumerable.GetEnumerator()
        {
            EnumCalls++;
            return base.GetEnumerator();
        }
    }

    private sealed class MutatingEnumerable(object?[] items, Action onEnumerate) : IEnumerable
    {
        public int DisposedCount { get; private set; }

        public IEnumerator GetEnumerator()
        {
            onEnumerate();
            return new TrackingEnumerator(items, () => DisposedCount++);
        }
    }

    private sealed class OneShotEnumerable(object?[] items, bool throwOnSecond = true) : IEnumerable
    {
        public int Enumerations { get; private set; }
        public int Disposed { get; private set; }

        public IEnumerator GetEnumerator()
        {
            Enumerations++;
            if (throwOnSecond && Enumerations > 1)
                throw new InvalidOperationException("One-shot sequence enumerated twice!");
            return new TrackingEnumerator(items, () => Disposed++);
        }
    }

    private sealed class ThrowingEnumerable(Action onDispose) : IEnumerable
    {
        public IEnumerator GetEnumerator() => new ThrowingEnumerator(onDispose);

        private sealed class ThrowingEnumerator(Action onDispose) : IEnumerator, IDisposable
        {
            public object? Current => null;
            public bool MoveNext() => throw new InvalidOperationException("enumerator boom");
            public void Reset() => throw new NotSupportedException();
            public void Dispose() => onDispose();
        }
    }

    private sealed class TrackingEnumerator(object?[] items, Action onDispose) : IEnumerator, IDisposable
    {
        private int _index = -1;
        public object? Current => items[_index];
        public bool MoveNext() => ++_index < items.Length;
        public void Reset() => throw new NotSupportedException();
        public void Dispose() => onDispose();
    }

    // Without reuse the depth-40 cases would never end, so reuse is checked at depth 16 first and the suite fails
    // instead of hanging. A visit allocates, and there are 2^17 of them at that depth without reuse.
    private static void AssertSharedSublistsAreReused(object dag)
    {
        var input = new Dictionary<string, object?> { ["a"] = new object?[] { dag } };
        var options = new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            EncodeValuesOnly = true,
            Encoder = (_, _, _) => "."
        };

        var before = GC.GetAllocatedBytesForCurrentThread();
        var output = Qs.Encode(input, options);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        output.Should().Be("a=.");
        allocated.Should().BeLessThan(1_000_000, "each shared sublist is walked once");
    }

    [Fact]
    public void CleanSharedDag_LinearPreprocessing_AndPreservesOriginalIdentity()
    {
        object?[] smallArray = ["x"];
        var smallArrayList = new ArrayList { "x" };
        for (var i = 0; i < 16; i++)
        {
            smallArray = [smallArray, smallArray];
            smallArrayList = new ArrayList { smallArrayList, smallArrayList };
        }

        AssertSharedSublistsAreReused(MakeDag(16));
        AssertSharedSublistsAreReused(smallArray);
        AssertSharedSublistsAreReused(smallArrayList);

        // Depth 40 would take 2^41 - 1 (~2.2 trillion) visits without memoisation.
        var dag = MakeDag(40);
        object? received = null;

        var output = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { dag } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (v, _, _) =>
                {
                    received = v;
                    return ".";
                }
            }
        );

        output.Should().Be("a=.");
        ReferenceEquals(received, dag).Should().BeTrue();

        // Trusted object?[] and ArrayList DAGs also stay linear and preserve identity.
        object?[] arrDag = ["x"];
        for (var i = 0; i < 40; i++)
            arrDag = [arrDag, arrDag];
        received = null;

        var arrOut = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new object?[] { arrDag } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (v, _, _) =>
                {
                    received = v;
                    return ".";
                }
            }
        );
        arrOut.Should().Be("a=.");
        ReferenceEquals(received, arrDag).Should().BeTrue();

        var alDag = new ArrayList { "x" };
        for (var i = 0; i < 40; i++)
            alDag = new ArrayList { alDag, alDag };
        received = null;

        var alOut = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new ArrayList { alDag } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (v, _, _) =>
                {
                    received = v;
                    return ".";
                }
            }
        );
        alOut.Should().Be("a=.");
        ReferenceEquals(received, alDag).Should().BeTrue();
    }

    [Fact]
    public void WideSharedChild_AndEqualNonIdenticalLists_PreserveIdentity()
    {
        var child = Enumerable.Repeat<object?>("x", 200).ToList();
        var wide = Enumerable.Repeat<object?>(child, 200).ToList();
        var seen = new List<object?>();

        var output = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = wide },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (v, _, _) =>
                {
                    seen.Add(v);
                    return ".";
                }
            }
        );

        seen.Count.Should().Be(200);
        seen.Should().AllSatisfy(x => ReferenceEquals(x, child).Should().BeTrue());
        output.Should().Be("a=" + string.Join(",", Enumerable.Repeat(".", 200)));

        var e1 = new List<object?> { "x", "y" };
        var e2 = new List<object?> { "x", "y" };
        seen.Clear();
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { e1, e2 } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (v, _, _) =>
                {
                    seen.Add(v);
                    return ".";
                }
            }
        ).Should().Be("a=.,.");

        ReferenceEquals(seen[0], e1).Should().BeTrue();
        ReferenceEquals(seen[1], e2).Should().BeTrue();
        ReferenceEquals(seen[0], seen[1]).Should().BeFalse();
    }

    [Fact]
    public void SharedSubgraphWithDates_AndDateTimeOffset_InvokesEveryLogicalOccurrence()
    {
        var dt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var dag = MakeDag(6, dt); // 2^6 = 64 logical occurrences
        var count = 0;

        var output = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { dag } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = _ => $"D{++count}",
                Encoder = (_, _, _) => "."
            }
        );
        output.Should().Be("a=.");
        count.Should().Be(64);

        var dto = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
        var dtoList = new List<object?> { dto };
        var dtoOut = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { dtoList, dtoList } },
            new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true }
        );
        dtoOut.Should().Contain("2026-02-03T04%3A05%3A06.0000000%2B00%3A00");
    }

    [Fact]
    public void AstraCounterexample_MutatingSibling_TopAndNestedTrigger()
    {
        var d1 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var d2 = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // Top-level trigger: [s, date, s]
        var sTop = new List<object?>();
        var yearsTop = new List<int>();
        var receivedTop = new List<object?>();
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { sTop, d1, sTop } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = dt =>
                {
                    yearsTop.Add(dt.Year);
                    if (yearsTop.Count == 1)
                        sTop.Add(d2);
                    return $"T{yearsTop.Count}";
                },
                Encoder = (v, _, _) =>
                {
                    receivedTop.Add(v);
                    return ".";
                }
            }
        ).Should().Be("a=.,.,.");

        yearsTop.Should().Equal(2026, 2027);
        ReferenceEquals(receivedTop[0], sTop).Should().BeTrue();
        receivedTop[1].Should().Be("T1");
        receivedTop[2].Should().BeOfType<List<object?>>().Which.Should().Equal("T2");

        // Nested trigger: [s, [date], s]
        var sNested = new List<object?>();
        var yearsNested = new List<int>();
        var receivedNested = new List<object?>();
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { sNested, new List<object?> { d1 }, sNested } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = dt =>
                {
                    yearsNested.Add(dt.Year);
                    if (yearsNested.Count == 1)
                        sNested.Add(d2);
                    return $"T{yearsNested.Count}";
                },
                Encoder = (v, _, _) =>
                {
                    receivedNested.Add(v);
                    return ".";
                }
            }
        ).Should().Be("a=.,.,.");

        yearsNested.Should().Equal(2026, 2027);
        receivedNested[2].Should().BeOfType<List<object?>>().Which.Should().Equal("T2");

        // Above cache work threshold (>= 16 elements): s definitely enters cache on visit #1,
        // then callback appends a date and visit #2 MUST observe the mutation.
        var sCached = Enumerable.Repeat<object?>("k", 20).ToList();
        var yearsCached = new List<int>();
        var receivedCached = new List<object?>();
        Qs.Encode(
            new Dictionary<string, object?>
            {
                ["a"] = new List<object?> { sCached, new List<object?> { d1 }, sCached }
            },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = dt =>
                {
                    yearsCached.Add(dt.Year);
                    if (yearsCached.Count == 1)
                        sCached.Add(d2);
                    return $"C{yearsCached.Count}";
                },
                Encoder = (v, _, _) =>
                {
                    receivedCached.Add(v);
                    return ".";
                }
            }
        ).Should().Be("a=.,.,.");

        yearsCached.Should().Equal(2026, 2027);
        ReferenceEquals(receivedCached[0], sCached).Should().BeTrue();
        var updatedCached = receivedCached[2].Should().BeOfType<List<object?>>().Subject;
        updatedCached.Count.Should().Be(21);
        updatedCached[20].Should().Be("C2");
    }

    [Fact]
    public void CallbackMutations_RemoveReplaceCycleDeepenAncestorThrowReentrant()
    {
        var d1 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var d2 = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // 1. Remove element from visited sibling
        var sRm = new List<object?> { "keep", "drop" };
        var seenRm = new List<object?>();
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { sRm, new List<object?> { d1 }, sRm } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = _ =>
                {
                    sRm.RemoveAt(1);
                    return "T";
                },
                Encoder = (v, _, _) =>
                {
                    seenRm.Add(v is IEnumerable<object?> l ? l.ToList() : v);
                    return ".";
                }
            }
        );
        seenRm[2].Should().BeEquivalentTo(new object?[] { "keep" });

        // 2. Replace nested container with date-holding list
        var sRep = new List<object?> { new List<object?> { "clean" } };
        var repCalls = 0;
        var seenRep = new List<object?>();
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { sRep, new List<object?> { d1 }, sRep } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = _ =>
                {
                    repCalls++;
                    if (repCalls == 1)
                        sRep[0] = new List<object?> { d2 };
                    return $"R{repCalls}";
                },
                Encoder = (v, _, _) =>
                {
                    seenRep.Add(v);
                    return ".";
                }
            }
        );
        repCalls.Should().Be(2);
        ((List<object?>)((List<object?>)seenRep[2]!)[0]!).Should().Equal("R2");

        // 3. Introduce a cycle into visited sibling
        var sCyc = new List<object?> { "x" };
        var seenCyc = new List<object?>();
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { sCyc, new List<object?> { d1 }, sCyc } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = _ =>
                {
                    sCyc.Add(sCyc);
                    return "C";
                },
                Encoder = (v, _, _) =>
                {
                    seenCyc.Add(v);
                    return ".";
                }
            }
        );
        ((List<object?>)seenCyc[2]!).Should().Equal("x", "");

        // 4. Deepen visited sibling with nested date
        var sDeep = new List<object?> { "v" };
        var deepCalls = 0;
        var seenDeep = new List<object?>();
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { sDeep, new List<object?> { d1 }, sDeep } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = _ =>
                {
                    deepCalls++;
                    if (deepCalls == 1)
                        sDeep.Add(new List<object?> { new List<object?> { d2 } });
                    return $"P{deepCalls}";
                },
                Encoder = (v, _, _) =>
                {
                    seenDeep.Add(v);
                    return ".";
                }
            }
        );
        deepCalls.Should().Be(2);
        var deepNested = (List<object?>)seenDeep[2]!;
        deepNested[0].Should().Be("v");
        ((List<object?>)((List<object?>)deepNested[1]!)[0]!).Should().Equal("P2");

        // 5. Mutate already-visited slot of active ancestor array (preserves pre-callback prefix)
        object?[] ancArr = ["orig", d1, "tail"];
        object? receivedAnc = null;
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { ancArr } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = _ =>
                {
                    ancArr[0] = "MUTATED";
                    return "A";
                },
                Encoder = (v, _, _) =>
                {
                    receivedAnc = v;
                    return ".";
                }
            }
        );
        ((List<object?>)receivedAnc!).Should().Equal("orig", "A", "tail");

        // 6. Mutating active List<object?> (index set or Add) throws standard fail-fast InvalidOperationException
        var failFastSet = new List<object?> { "orig", d1, "tail" };
        Action actFailFastSet = () => Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { failFastSet } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = _ =>
                {
                    failFastSet[0] = "MUTATED";
                    return "A";
                }
            }
        );
        actFailFastSet.Should().Throw<InvalidOperationException>();

        var failFast = new List<object?> { "orig", d1, "tail" };
        Action actFailFast = () => Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { failFast } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = _ =>
                {
                    failFast.Add("extra");
                    return "A";
                }
            }
        );
        actFailFast.Should().Throw<InvalidOperationException>();

        // 7. Exception inside callback disposes active enumerators and propagates
        var disposed = 0;
        var wrapper = new OneShotEnumerable([new List<object?> { d1 }]);
        Action actThrow = () => Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { wrapper } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = _ => throw new ApplicationException("callback boom")
            }
        );
        actThrow.Should().Throw<ApplicationException>().WithMessage("callback boom");
        wrapper.Disposed.Should().Be(1);

        var throwEnum = new ThrowingEnumerable(() => disposed++);
        Action actEnumThrow = () => Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { throwEnum } },
            new EncodeOptions { ListFormat = ListFormat.Comma }
        );
        actEnumThrow.Should().Throw<InvalidOperationException>().WithMessage("enumerator boom");
        disposed.Should().Be(1);

        // 8. Re-entrant Qs.Encode inside callback has isolated cache state
        var innerDag = MakeDag(25);
        string? innerOut = null;
        var outerOut = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { new List<object?> { d1 } } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = _ =>
                {
                    innerOut = Qs.Encode(
                        new Dictionary<string, object?> { ["b"] = new List<object?> { innerDag } },
                        new EncodeOptions
                        {
                            ListFormat = ListFormat.Comma,
                            EncodeValuesOnly = true,
                            Encoder = (_, _, _) => "N"
                        }
                    );
                    return "OUTER";
                }
            }
        );
        outerOut.Should().Be("a=OUTER");
        innerOut.Should().Be("b=N");
    }

    [Fact]
    public void UntrustedCollections_SingleUse_ReadOnlyWrapper_AndMutatingEnumerables_AreNeverCached()
    {
        // Custom List<object?> subclass must never be cached and must taint parent.
        var custom = new CountingListSubclass(["x", "y"]);
        var parent = new List<object?> { custom };
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { parent, parent } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (_, _, _) => "."
            }
        ).Should().Be("a=.,.");
        custom.EnumCalls.Should().Be(2);

        // ReadOnlyCollection wrapping custom list must not be cached.
        var customWrapped = new CountingListSubclass(["x"]);
        var ro = new ReadOnlyCollection<object?>(customWrapped);
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { ro, ro } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (_, _, _) => "."
            }
        ).Should().Be("a=.,.");
        customWrapped.EnumCalls.Should().Be(2);

        // Single-use IEnumerable is materialized once and disposed cleanly.
        var oneShot = new OneShotEnumerable(["x", "y"]);
        var outShot = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { oneShot } },
            new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true }
        );
        outShot.Should().Be("a=x%2Cy");
        oneShot.Enumerations.Should().Be(1);
        oneShot.Disposed.Should().Be(1);

        // Mutating untrusted enumerable invalidates previously cached sibling even without DateSerializer!
        var d2 = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var sib = new List<object?>();
        var mutEnum = new MutatingEnumerable(["m"], () =>
        {
            if (sib.Count == 0)
                sib.Add(d2);
        });
        var seenMut = new List<object?>();
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { sib, mutEnum, sib } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = dt => $"Y{dt.Year}",
                Encoder = (v, _, _) =>
                {
                    seenMut.Add(v);
                    return ".";
                }
            }
        );
        ((List<object?>)seenMut[2]!).Should().Equal("Y2027");
        mutEnum.DisposedCount.Should().Be(1);

        // Untrusted outer enumerable mutating a repeated child between yields must NOT reuse cache across yields!
        var outerSib = new List<object?>();
        var outerYields = 0;
        var seenOuter = new List<object?>();
        IEnumerable<object?> MutatingOuter()
        {
            yield return outerSib;
            outerYields++;
            outerSib.Add(d2);
            yield return outerSib;
        }

        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = MutatingOuter() },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = dt => $"Y{dt.Year}",
                Encoder = (v, _, _) =>
                {
                    seenOuter.Add(v);
                    return ".";
                }
            }
        );
        outerYields.Should().Be(1);
        ((List<object?>)seenOuter[1]!).Should().Equal("Y2027");
    }

    [Theory]
    [InlineData(15, false, false)]
    [InlineData(20, false, false)]
    [InlineData(15, true, false)]
    [InlineData(15, false, true)]
    [InlineData(15, true, true)]
    public void ShouldRevisitSiblingMutatedByUntrustedInnerSequence(
        int initialCount,
        bool trustedOuter,
        bool repeatableInner
    )
    {
        var date = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var dates = new List<DateTime>();
        var captured = new List<object?>();
        var defaultSibling = Enumerable.Repeat<object?>("x", initialCount).ToList();
        var encodedSibling = new List<object?>(defaultSibling);
        var items = string.Join("%2C", defaultSibling);

        var rendered = Qs.Encode(
            MakeInput(defaultSibling),
            new EncodeOptions { ListFormat = ListFormat.Comma, DateSerializer = SerializeDate }
        );
        dates.Should().Equal(date);
        rendered.Should().Be($"a={items}%2C01%2F01%2F2027%2000%3A00%3A00%2C{items}%2CY2027");
        dates.Clear();

        Qs.Encode(
            MakeInput(encodedSibling),
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = SerializeDate,
                Encoder = (value, _, _) =>
                {
                    captured.Add(value);
                    return ".";
                }
            }
        ).Should().Be("a=.");
        dates.Should().Equal(date);
        var pair = captured.Should().ContainSingle().Which.Should().BeAssignableTo<IList<object?>>().Subject;
        pair.Should().HaveCount(2);
        pair[0].Should().BeSameAs(encodedSibling);
        pair[1].Should().NotBeSameAs(encodedSibling);
        encodedSibling.Should().Equal(Enumerable.Repeat<object?>("x", initialCount).Append(date));
        pair[1].Should().BeAssignableTo<IList<object?>>().Subject.Should()
            .Equal(Enumerable.Repeat<object?>("x", initialCount).Append("Y2027"));

        string SerializeDate(DateTime value)
        {
            dates.Add(value);
            return "Y2027";
        }

        Dictionary<string, object?> MakeInput(List<object?> sibling)
        {
            IEnumerable<object?> Inner()
            {
                yield return sibling;
                sibling.Add(date);
                yield return sibling;
            }

            var inner = repeatableInner ? new RepeatablePair(Inner) : Inner();
            return new Dictionary<string, object?> { ["a"] = trustedOuter ? new object?[] { inner } : Outer() };

            IEnumerable<object?> Outer()
            {
                yield return inner;
            }
        }
    }

    private sealed class RepeatablePair(Func<IEnumerable<object?>> enumerate) : IReadOnlyCollection<object?>
    {
        public int Count => 2;
        public IEnumerator<object?> GetEnumerator() => enumerate().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void Cycles_AndDeepNarrowChains_AreHandledIterativelyWithoutCachingCycles()
    {
        var cyc = new List<object?> { "x" };
        cyc.Add(cyc);
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { cyc, "y" } },
            new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true }
        ).Should().Be("a=x%2C,y");

        var ca = new List<object?> { "a" };
        var cb = new List<object?> { "b" };
        ca.Add(cb);
        cb.Add(ca);
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { ca, ca } },
            new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true }
        ).Should().Be("a=a%2Cb%2C,a%2Cb%2C");

        List<object?> deep = ["z"];
        for (var i = 0; i < 3000; i++)
            deep = [deep];
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { deep } },
            new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true }
        ).Should().Be("a=z");
    }

    [Fact]
    public void DeepChain_RemembersOneListInSeveral()
    {
        // Each list holds the next. Work counts from the remembered list below, not from the bottom of the chain.
        List<object?> chain = ["z"];
        for (var i = 1; i < 160; i++)
            chain = [chain];

        var state = new Encoder.CommaDatePrepState();
        Encoder.InertTypeCache? inertTypes = null;
        Encoder.SerializeJoinedDates(chain, null, state, ref inertTypes).Should().BeSameAs(chain);

        state.CleanCount.Should().BeInRange(1, 160 / 15);
    }

    [Fact]
    public void ListThatMetACycle_IsNotRemembered_AboveTheWorkThreshold()
    {
        // 20 items, so the list is long enough to be remembered if the cycle did not rule it out.
        var cyclic = Enumerable.Repeat<object?>("x", 20).ToList();
        cyclic.Add(cyclic);
        var seen = new List<object?>();

        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { cyclic, cyclic } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (value, _, _) =>
                {
                    seen.Add(value);
                    return ".";
                }
            }
        ).Should().Be("a=.,.");

        seen.Should().HaveCount(2);
        foreach (var value in seen)
        {
            value.Should().NotBeSameAs(cyclic);
            value.Should().BeOfType<List<object?>>().Which.Should()
                .Equal(Enumerable.Repeat<object?>("x", 20).Append(""));
        }
    }

    [Fact]
    public void RememberedList_RemovedByTheSerializer_IsCollectableDuringTheCallback()
    {
        var (input, parent, removed) = MakeParentOfARememberedList();
        bool? aliveInSerializer = null;

        Qs.Encode(
            input,
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = _ =>
                {
                    parent.RemoveAt(0);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    aliveInSerializer = removed.IsAlive;
                    return "T";
                }
            }
        );

        aliveInSerializer.Should().BeFalse();
    }

    // Not inlined, so that no local of the test keeps the list alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Dictionary<string, object?> Input, List<object?> Parent, WeakReference Removed)
        MakeParentOfARememberedList()
    {
        var child = Enumerable.Repeat<object?>("x", 20).ToList();
        var parent = new List<object?> { child, "y" };
        var date = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var input = new Dictionary<string, object?> { ["a"] = new List<object?> { parent, date } };
        return (input, parent, new WeakReference(child));
    }

    [Fact]
    public void ListEditedByTheSerializer_AfterAnEarlierDateWasReplaced_Throws()
    {
        var d1 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var d2 = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var list = new List<object?> { d1, d2, "tail" };
        var calls = 0;

        Action act = () => Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { list } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = _ =>
                {
                    if (++calls == 2)
                        list[2] = "edited";
                    return "T";
                }
            }
        );

        act.Should().Throw<InvalidOperationException>();
        calls.Should().Be(2);
    }

    private sealed class DynamicCastHook(Action onEnumerableCheck) : IDynamicInterfaceCastable
    {
        public bool IsInterfaceImplemented(RuntimeTypeHandle interfaceType, bool throwIfNotImplemented)
        {
            if (interfaceType.Equals(typeof(IEnumerable).TypeHandle))
                onEnumerableCheck();
            return false;
        }

        public RuntimeTypeHandle GetInterfaceImplementation(RuntimeTypeHandle interfaceType) =>
            throw new NotSupportedException();
    }

    private sealed class CountingArrayList : ArrayList
    {
        public int CountReads { get; private set; }
        public List<char> CallLog { get; } = [];

        public override int Count
        {
            get
            {
                CountReads++;
                CallLog.Add('C');
                return base.Count;
            }
        }

        public override IEnumerator GetEnumerator()
        {
            CallLog.Add('G');
            return base.GetEnumerator();
        }
    }

    private sealed class ThrowingCountCollection(object?[] items) : ICollection
    {
        public int Count => throw new InvalidOperationException("Count should not be called");
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public void CopyTo(Array array, int index) => items.CopyTo(array, index);
        public IEnumerator GetEnumerator() => items.GetEnumerator();
    }

    [Fact]
    public void DynamicInterfaceCastable_ProtectsPrefixesAndInvalidatesCacheBeforeChecks()
    {
        var d2 = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // Direct outer-level hook mutating a previously cached 20-element sibling
        var directSibling = Enumerable.Repeat<object?>("x", 20).ToList();
        var directHook = new DynamicCastHook(() =>
        {
            if (directSibling.Count == 20)
                directSibling.Add(d2);
        });
        var seenDirect = new List<object?>();
        var directCalls = 0;
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new object?[] { directSibling, directHook, directSibling } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = dt =>
                {
                    directCalls++;
                    return $"year{dt.Year}";
                },
                Encoder = (v, _, _) =>
                {
                    seenDirect.Add(v);
                    return ".";
                }
            }
        ).Should().Be("a=.,.,.");
        directCalls.Should().Be(1);
        seenDirect[0].Should().BeSameAs(directSibling);
        seenDirect[2].Should().NotBeSameAs(directSibling);
        ((IList)seenDirect[2]!)[20].Should().Be("year2027");

        // Nested hook inside ["prefix", hook] mutating previously cached sibling
        var nestedSibling = Enumerable.Repeat<object?>("x", 20).ToList();
        var nestedHook = new DynamicCastHook(() =>
        {
            if (nestedSibling.Count == 20)
                nestedSibling.Add(d2);
        });
        var seenNested = new List<object?>();
        var nestedCalls = 0;
        Qs.Encode(
            new Dictionary<string, object?>
            {
                ["a"] = new object?[] { nestedSibling, new object?[] { "prefix", nestedHook }, nestedSibling }
            },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = dt =>
                {
                    nestedCalls++;
                    return $"year{dt.Year}";
                },
                Encoder = (v, _, _) =>
                {
                    seenNested.Add(v);
                    return ".";
                }
            }
        ).Should().Be("a=.,.,.");
        nestedCalls.Should().Be(1);
        seenNested[0].Should().BeSameAs(nestedSibling);
        seenNested[2].Should().NotBeSameAs(nestedSibling);
        ((IList)seenNested[2]!)[20].Should().Be("year2027");

        // Inner array ["original", hook, date] where hook overwrites slot 0 before a later date forces a copy
        var innerArray = new object?[3];
        innerArray[0] = "original";
        innerArray[1] = new DynamicCastHook(() => innerArray[0] = "changed");
        innerArray[2] = d2;
        var seenPrefix = new List<object?>();
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new object?[] { innerArray } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                DateSerializer = dt => $"year{dt.Year}",
                Encoder = (v, _, _) =>
                {
                    seenPrefix.Add(v);
                    return ".";
                }
            }
        ).Should().Be("a=.");
        var copiedInner = (IList)seenPrefix[0]!;
        copiedInner[0].Should().Be("original");
        copiedInner[2].Should().Be("year2027");
    }

    [Fact]
    public void UntrustedOuterCollection_DoesNotReadExtraCountOrChangeExceptionOrder()
    {
        var d1 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var xs = new CountingArrayList { d1 };
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = xs },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = _ => $"reads{xs.CountReads}"
            }
        ).Should().Be("a=reads1");
        string.Concat(xs.CallLog).Should().Be("GCCC");

        // Nested date inside untrusted CountingArrayList also reads Count only once before DateSerializer
        var xsNested = new CountingArrayList { new object?[] { d1 } };
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = xsNested },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = _ => $"reads{xsNested.CountReads}"
            }
        ).Should().Be("a=reads1");
        string.Concat(xsNested.CallLog).Should().Be("GCCC");

        // Clean untrusted CountingArrayList preserves the full baseline enumeration and Count trace.
        var xsClean = new CountingArrayList { "x" };
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = xsClean },
            new EncodeOptions { ListFormat = ListFormat.Comma }
        ).Should().Be("a=x");
        string.Concat(xsClean.CallLog).Should().Be("GCCCCGCCC");

        // Custom ICollection with throwing Count still serializes the date without touching Count first
        var throwingCount = new ThrowingCountCollection([d1]);
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = throwingCount },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = dt => $"year{dt.Year}"
            }
        ).Should().Be("a=year2026");
    }

    [Fact]
    public void CustomPrimitiveIterators_SkipEnumerationAndTaintAncestors()
    {
        var stringEnumRuns = 0;
        IEnumerable<string> LazyStrings()
        {
            stringEnumRuns++;
            yield return "alpha";
        }

        var intEnumRuns = 0;
        IEnumerable<int> LazyInts()
        {
            intEnumRuns++;
            yield return 42;
        }

        // Above-threshold parent holding a custom IEnumerable<string> / IEnumerable<int>
        var parentStr = Enumerable.Repeat<object?>("x", 20).Append(LazyStrings()).ToList();
        var grandStr = new List<object?> { parentStr };

        // Direct internal prep-state assertion without any auxiliary hook:
        // seeding a clean 20-item sibling and then traversing grandStr/grandInt must disable the cache,
        // evict the seed, keep leaf/parent/grand uncached, and skip enumerating the primitive iterators.
        var seed = Enumerable.Repeat<object?>("s", 20).ToList();
        var prepStr = new Encoder.CommaDatePrepState();
        Encoder.InertTypeCache? inertTypes = null;
        Encoder.SerializeJoinedDates(seed, null, prepStr, ref inertTypes).Should().BeSameAs(seed);
        prepStr.IsClean(seed).Should().BeTrue();
        Encoder.SerializeJoinedDates(grandStr, null, prepStr, ref inertTypes).Should().BeSameAs(grandStr);
        prepStr.CacheDisabled.Should().BeTrue();
        prepStr.CleanCount.Should().Be(0);
        prepStr.IsClean(seed).Should().BeFalse();
        prepStr.IsClean(parentStr).Should().BeFalse();
        prepStr.IsClean(grandStr).Should().BeFalse();
        stringEnumRuns.Should().Be(0);

        var parentInt = Enumerable.Repeat<object?>("x", 20).Append(LazyInts()).ToList();
        var grandInt = new List<object?> { parentInt };
        var prepInt = new Encoder.CommaDatePrepState();
        Encoder.SerializeJoinedDates(seed, null, prepInt, ref inertTypes).Should().BeSameAs(seed);
        Encoder.SerializeJoinedDates(grandInt, null, prepInt, ref inertTypes).Should().BeSameAs(grandInt);
        prepInt.CacheDisabled.Should().BeTrue();
        prepInt.CleanCount.Should().Be(0);
        prepInt.IsClean(parentInt).Should().BeFalse();
        prepInt.IsClean(grandInt).Should().BeFalse();
        intEnumRuns.Should().Be(0);

        // Normal rendering still runs each generator twice for [parentStr, parentStr].
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { parentStr, parentStr } },
            new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true }
        ).Should().Contain("alpha");
        stringEnumRuns.Should().Be(2);
    }

    private sealed class InertCustomScalar(string label)
    {
        public override string ToString() => label;
    }

    private class TrackedSequence(object? item, bool throwOnDispose) : IEnumerable
    {
        public int Gets { get; private set; }
        public int Disposed { get; private set; }

        public IEnumerator GetEnumerator()
        {
            Gets++;
            return new TrackedEnumerator(item, () =>
            {
                Disposed++;
                if (throwOnDispose)
                    throw new InvalidOperationException("dispose");
            });
        }

        private sealed class TrackedEnumerator(object? value, Action onDispose) : IEnumerator, IDisposable
        {
            private int _pos;
            public object? Current => value;
            public bool MoveNext() => _pos++ == 0;
            public void Reset() => throw new NotSupportedException();
            public void Dispose() => onDispose();
        }
    }

    private sealed class ThrowingClassificationSequence() : TrackedSequence(null, false), IDynamicInterfaceCastable
    {
        public bool IsInterfaceImplemented(RuntimeTypeHandle interfaceType, bool throwIfNotImplemented) =>
            interfaceType.Equals(typeof(ICollection).TypeHandle)
                ? throw new InvalidOperationException("classification")
                : false;

        public RuntimeTypeHandle GetInterfaceImplementation(RuntimeTypeHandle interfaceType) =>
            throw new NotSupportedException();
    }

    [Fact]
    public void OrdinaryInertScalars_AsPrefixesOrLeaves_KeepSharedDagPreprocessingLinear()
    {
        object[] scalars =
        [
            "plain",
            TimeSpan.Zero,
            DayOfWeek.Friday,
            new object(),
            (nint)1,
            new Uri("https://example.com"),
            new InertCustomScalar("poco"),
            new Dictionary<string, object?> { ["k"] = "v" }
        ];

        // Warm JIT before checking bounded allocations
        _ = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new object?[] { TimeSpan.Zero, MakeDag(10) } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (_, _, _) => "."
            }
        );

        foreach (var scalar in scalars)
        {
            // 1. Unrelated scalar prefix before a shared depth-16 DAG must stay linear (not ~25 MB exponential)
            var dagPrefix = MakeDag(16);
            object? receivedPrefix = null;
            var optsPrefix = new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (v, _, _) =>
                {
                    receivedPrefix = v;
                    return ".";
                }
            };
            var prefixInput = new Dictionary<string, object?> { ["a"] = new object?[] { scalar, dagPrefix } };
            var beforePrefix = GC.GetAllocatedBytesForCurrentThread();
            var outPrefix = Qs.Encode(prefixInput, optsPrefix);
            var prefixAlloc = GC.GetAllocatedBytesForCurrentThread() - beforePrefix;
            outPrefix.Should().Be("a=.,.");
            receivedPrefix.Should().BeSameAs(dagPrefix);
            prefixAlloc.Should().BeLessThan(128_000, $"scalar prefix {scalar.GetType().Name} must not disable caching");

            // 2. Scalar inside the leaf of a shared depth-16 DAG must also stay linear
            var dagLeaf = MakeDag(16, scalar);
            object? receivedLeaf = null;
            var optsLeaf = new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (v, _, _) =>
                {
                    receivedLeaf = v;
                    return ".";
                }
            };
            var leafInput = new Dictionary<string, object?> { ["a"] = new object?[] { dagLeaf } };
            var beforeLeaf = GC.GetAllocatedBytesForCurrentThread();
            var outLeaf = Qs.Encode(leafInput, optsLeaf);
            var leafAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeLeaf;
            outLeaf.Should().Be("a=.");
            receivedLeaf.Should().BeSameAs(dagLeaf);
            leafAlloc.Should().BeLessThan(128_000, $"scalar leaf {scalar.GetType().Name} must not disable caching");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldClassifyAnEnumerableUriSubclassSeparatelyFromUri(bool nested)
    {
        var date = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        object?[] values = [new Uri("https://example.com/a"), new Uri("https://example.com/b"), new EnumerableUri(date)];
        var dates = new List<DateTime>();

        var result = Qs.Encode(
            new Dictionary<string, object?> { ["a"] = nested ? new object?[] { values } : values },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = value =>
                {
                    dates.Add(value);
                    return "Y2027";
                }
            }
        );

        var separator = nested ? "%2C" : ",";
        result.Should().Be($"a=https%3A%2F%2Fexample.com%2Fa{separator}https%3A%2F%2Fexample.com%2Fb{separator}Y2027");
        dates.Should().Equal(date);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldEncodeLinqProjectedAndAlternatingInertTypesLikePlainArrays(bool dot)
    {
        var rng = new Random(42);
        var options = dot
            ? new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true, Encoder = (_, _, _) => "." }
            : new EncodeOptions { ListFormat = ListFormat.Comma };

        object?[] Build(int count, Func<int, bool> pickDictionary) =>
            Enumerable.Range(0, count)
                .Select(i => pickDictionary(i)
                    ? (object?)new Dictionary<string, object?> { ["x"] = i }
                    : new Uri("https://example.com/" + i))
                .ToArray();

        foreach (var values in new[]
                 {
                     Build(64, _ => true), Build(64, _ => false), Build(64, i => i % 2 == 0),
                     Build(64, _ => rng.Next(2) == 0)
                 })
        {
            var expected = Qs.Encode(new Dictionary<string, object?> { ["a"] = values }, options);
            Qs.Encode(new Dictionary<string, object?> { ["a"] = values.Select(v => v) }, options).Should().Be(expected);
            Qs.Encode(new Dictionary<string, object?> { ["a"] = new object?[] { values.Select(v => v) } }, options)
                .Should().Be(Qs.Encode(new Dictionary<string, object?> { ["a"] = new object?[] { values } }, options));
        }
    }

    [Fact]
    public void ShouldClassifyAnEnumerableUriSubclassSeparatelyWhenTypesAlternate()
    {
        var date = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var dates = new List<DateTime>();
        object?[] values =
        [
            new Uri("https://example.com/a"), new Dictionary<string, object?> { ["x"] = 1 },
            new Uri("https://example.com/b"), new Dictionary<string, object?> { ["x"] = 2 },
            new EnumerableUri(date), new Uri("https://example.com/c")
        ];

        foreach (var input in new object[] { values, values.Select(v => v) })
        {
            dates.Clear();
            var result = Qs.Encode(
                new Dictionary<string, object?> { ["a"] = input },
                new EncodeOptions
                {
                    ListFormat = ListFormat.Comma,
                    EncodeValuesOnly = true,
                    DateSerializer = value =>
                    {
                        dates.Add(value);
                        return "Y2027";
                    }
                }
            );

            result.Should().Contain("Y2027");
            dates.Should().Equal(date);
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    public void ShouldEncodeMoreRotatingInertTypesThanTheFixedSlotsHold(int typeCount)
    {
        Func<int, object>[] makers =
        [
            i => new Dictionary<string, object?> { ["x"] = i },
            i => new Uri("https://example.com/" + i),
            i => new DateOnly(2026, 1, 1 + i % 28),
            i => new Version(1, i),
            i => new BigInteger(i),
            i => new TimeOnly(i % 24, 0),
            i => new Dictionary<string, string> { ["y"] = "z" },
            i => (Half)i
        ];
        var values = Enumerable.Range(0, 64).Select(i => (object?)makers[i % typeCount](i)).ToArray();
        var options = new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false };
        // One value per encode cannot rotate, so it renders each type without reusing the others.
        var expected = "a=" + string.Join(",", values.Select(v =>
            Qs.Encode(new Dictionary<string, object?> { ["a"] = new[] { v } }, options)[2..]));

        foreach (var input in new object[] { values, values.Select(v => v), new object?[] { values } })
            Qs.Encode(new Dictionary<string, object?> { ["a"] = input }, options).Should().Be(expected);
    }

    [Fact]
    public void ShouldClassifyASubclassSeparatelyOnceTheFixedSlotsAreFull()
    {
        var date = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var dates = new List<DateTime>();
        object?[] values =
        [
            new Dictionary<string, object?>(), new DateOnly(2026, 1, 1), new Version(1, 2), new BigInteger(3),
            new Uri("https://example.com/a"), new EnumerableUri(date)
        ];

        foreach (var input in new object[] { values, values.Select(v => v), new object?[] { values } })
        {
            dates.Clear();
            var result = Qs.Encode(
                new Dictionary<string, object?> { ["a"] = input },
                new EncodeOptions
                {
                    ListFormat = ListFormat.Comma,
                    Encode = false,
                    DateSerializer = value =>
                    {
                        dates.Add(value);
                        return "Y2027";
                    }
                }
            );

            result.Should().EndWith(",https://example.com/a,Y2027");
            dates.Should().Equal(date);
        }
    }

    private sealed class EnumerableUri(DateTime date) : Uri("https://example.com/sequence"), IEnumerable
    {
        public IEnumerator GetEnumerator() => new object?[] { date }.GetEnumerator();
    }

    [Fact]
    public void EnumeratorDisposal_DisposesAcquiredIteratorsOnConstructorAndDoubleFaultExceptions()
    {
        // 1. Frame constructor failure during CanEnumerateAgain disposes the newly acquired iterator
        var bad = new ThrowingClassificationSequence();
        var actCtor = () => Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new object?[] { new object?[] { bad } } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Encoder = (_, _, _) => "."
            }
        );
        actCtor.Should().Throw<InvalidOperationException>().WithMessage("classification");
        bad.Gets.Should().Be(1);
        bad.Disposed.Should().Be(1);

        // 2. Unwind loop disposes parent even when child Dispose throws during date-serializer exception
        var child = new TrackedSequence(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), throwOnDispose: true);
        var parent = new TrackedSequence(child, throwOnDispose: false);
        var actDoubleFault = () => Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new object?[] { parent } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                DateSerializer = _ => throw new InvalidOperationException("date")
            }
        );
        actDoubleFault.Should().Throw<InvalidOperationException>().WithMessage("dispose");
        child.Gets.Should().Be(1);
        child.Disposed.Should().Be(1);
        parent.Gets.Should().Be(1);
        parent.Disposed.Should().Be(1);
    }

    private sealed class CustomCyclicList : List<object?>;

    private sealed class CustomMarshalByRefScalar : MarshalByRefObject
    {
        public override string ToString() => "mbr";
    }

    [Fact]
    public void ShouldHandlePrimitiveTrustedSequencesUntrustedCyclesAndMarshalByRefInCommaLists()
    {
        // Primitive trusted sequence (int[]) at top level and nested inside a comma list
        Qs.Encode(
            new Dictionary<string, object?>
            {
                ["a"] = new List<object?> { new[] { 1, 2 }, new List<object?> { new[] { 3, 4 }, "x" } }
            },
            new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false }
        ).Should().Be("a=1,2,3,4,x");

        // Untrusted cyclic list subclass inside a comma list
        var cyclic = new CustomCyclicList { "p" };
        cyclic.Add(cyclic);
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { cyclic, "x" } },
            new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false }
        ).Should().Be("a=p,,x");

        // MarshalByRefObject scalar inside a comma list
        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { new CustomMarshalByRefScalar(), "x" } },
            new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false }
        ).Should().Be("a=mbr,x");

        // InertTypeCache ignores duplicate additions and CommaDatePrepState ignores MarkClean after Invalidate
        var cache = new Encoder.InertTypeCache();
        cache.Add(typeof(Uri));
        cache.Add(typeof(Uri));
        cache.Contains(typeof(Uri)).Should().BeTrue();

        var prep = new Encoder.CommaDatePrepState();
        var cleanCandidate = new List<object?> { "a" };
        prep.Invalidate();
        prep.MarkClean(cleanCandidate);
        prep.IsClean(cleanCandidate).Should().BeFalse();
    }
}
