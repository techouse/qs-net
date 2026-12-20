using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Structural guards against quadratic decoding. The default tests compare the bytes allocated for a query of
///     <c>n</c> pairs and one of <c>4n</c>: allocation is deterministic and, for linear code, grows about 4x
///     (copying a list per repeated key, or a hole-filled list per indexed key, grows about 16x). No timings are
///     involved. <see cref="ShouldScaleLinearlyInTime" /> measures time, so it is opt-in (<c>RUN_PERF_TESTS=true</c>).
/// </summary>
public class DecodeScalingTests
{
    private const int Small = 2000;
    private const int Large = 8000;

    public static TheoryData<string> Workloads =>
    [
        "duplicates", "push", "indexed", "reversed", "sparse", "nested", "mixed", "overflow",
        "folded-many-pairs", "folded-hot-pair"
    ];

    private static string Query(string workload, int n)
    {
        if (workload == "folded-many-pairs")
        {
            var folded = new StringBuilder(n * 24);
            for (var i = 0; i < n; i++)
            {
                if (i > 0) folded.Append('&');
                folded.Append("k").Append(i).Append("=0");
            }
            for (var i = 0; i < n; i++)
                folded.Append("&k").Append(i).Append("[]=1");
            for (var i = 0; i < n; i++)
                folded.Append("&k").Append(i).Append("=2");
            return folded.ToString();
        }

        var sb = new StringBuilder(n * 12);
        for (var i = 0; i < n; i++)
        {
            if (i > 0) sb.Append('&');
            switch (workload)
            {
                case "duplicates":
                case "overflow":
                    sb.Append("a=").Append(i);
                    break;
                case "push":
                    sb.Append("a[]=").Append(i);
                    break;
                case "indexed":
                    sb.Append("a[").Append(i).Append("]=x");
                    break;
                case "reversed":
                    sb.Append("a[").Append(n - 1 - i).Append("]=x");
                    break;
                case "sparse":
                    sb.Append("a[").Append(i * 4).Append("]=x");
                    break;
                case "nested":
                    sb.Append("a[").Append(i / 4).Append("][").Append(i % 4).Append("]=x");
                    break;
                case "folded-hot-pair":
                    if (i % 2 == 0) sb.Append("a=").Append(i);
                    else sb.Append("a[]=").Append(i);
                    break;
                default: // mixed scalars and containers under one key
                    if (i % 2 == 0) sb.Append("a=").Append(i);
                    else sb.Append("a[k").Append(i).Append("]=y");
                    break;
            }
        }

        return sb.ToString();
    }

    private static DecodeOptions Options(string workload, int n) =>
        workload == "overflow"
            ? new DecodeOptions { ParameterLimit = n + 10 } // the default list limit: soft overflow
            : new DecodeOptions { ParameterLimit = n * 4 + 10, ListLimit = n * 8 + 10 };

    private static long Allocated(string workload, int n)
    {
        var query = Query(workload, n);
        var options = Options(workload, n);
        Qs.Decode(query, options); // warm up: JIT and one-time caches
        var before = GC.GetAllocatedBytesForCurrentThread();
        Qs.Decode(query, options);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Theory]
    [MemberData(nameof(Workloads))]
    public void ShouldAllocateLinearlyWithTheNumberOfPairs(string workload)
    {
        var small = Allocated(workload, Small);
        var large = Allocated(workload, Large);

        // 4x the pairs: linear is ~4x, quadratic ~16x. 7 leaves room for list and dictionary growth steps.
        ((double)large / small).Should().BeLessThan(7.0, $"{workload} must not allocate quadratically");
    }

    [Theory]
    [InlineData("b[]=b")]
    [InlineData("a[]=b")]
    public void ShouldAllocateLinearlyForRepeatedConstantSizeLazyEnumerables(string prefix)
    {
        static IEnumerable<object?> LazyOne()
        {
            yield return "x";
        }

        var options = new DecodeOptions
        {
            ParameterLimit = 20_000,
            ListLimit = 20_000,
            DecoderWithKind = (v, _, k) => k == DecodeKind.Value && v == "S" ? LazyOne() : v
        };

        string Build(int n)
        {
            var sb = new StringBuilder(prefix.Length + n * 4);
            sb.Append(prefix);
            for (var i = 0; i < n; i++)
                sb.Append("&a=S");
            return sb.ToString();
        }

        var smallQuery = Build(2_000);
        var largeQuery = Build(8_000);
        Qs.Decode(smallQuery, options); // warm up

        var beforeSmall = GC.GetAllocatedBytesForCurrentThread();
        Qs.Decode(smallQuery, options);
        var smallBytes = GC.GetAllocatedBytesForCurrentThread() - beforeSmall;

        var beforeLarge = GC.GetAllocatedBytesForCurrentThread();
        Qs.Decode(largeQuery, options);
        var largeBytes = GC.GetAllocatedBytesForCurrentThread() - beforeLarge;

        ((double)largeBytes / smallBytes).Should()
            .BeLessThan(7.0, $"repeated lazy enumerables with {prefix} must not allocate quadratically");
    }

    // Shapes that leave holes, at indices that grow with the number of pairs, so anything that pays per hole
    // grows about 16x. "Roots" shapes repeat a small sparse list under many keys.
    private static readonly string[] SparseShapeNames =
    [
        "root-index", "named-then-index", "diagonal", "second-write", "roots-index", "roots-name-then-index",
        "roots-index-then-name", "roots-scalar-then-index", "roots-index-then-zero", "roots-push-then-index",
        "roots-brackets"
    ];

    public static TheoryData<string> SparseShapes => [.. SparseShapeNames];

    private static string SparseQuery(string shape, int n, int index)
    {
        var sb = new StringBuilder(n * 24);
        for (var i = 0; i < n; i++)
        {
            if (i > 0) sb.Append('&');
            var root = "a" + i;
            switch (shape)
            {
                case "root-index":
                    sb.Append('[').Append(i).Append("]=x");
                    break;
                case "named-then-index":
                    sb.Append(i == 0 ? "a[k]=z&" : "").Append("a[").Append(i).Append("]=x");
                    break;
                case "diagonal":
                    sb.Append("a[").Append(i).Append("][").Append(i).Append("]=x");
                    break;
                case "second-write":
                    sb.Append("a[").Append(i).Append("][").Append(index).Append("]=x&a[").Append(i).Append("][0]=y");
                    break;
                case "roots-index":
                    sb.Append(root).Append('[').Append(index).Append("]=0");
                    break;
                case "roots-name-then-index":
                    sb.Append(root).Append("[name]=y&").Append(root).Append('[').Append(index).Append("]=0");
                    break;
                case "roots-index-then-name":
                    sb.Append(root).Append('[').Append(index).Append("]=0&").Append(root).Append("[name]=y");
                    break;
                case "roots-scalar-then-index":
                    sb.Append(root).Append("=s&").Append(root).Append('[').Append(index).Append("]=0");
                    break;
                case "roots-index-then-zero":
                    sb.Append(root).Append('[').Append(index).Append("]=0&").Append(root).Append("[0]=y");
                    break;
                case "roots-push-then-index":
                    sb.Append(root).Append("[]=s&").Append(root).Append('[').Append(index).Append("]=0");
                    break;
                default:
                    sb.Append(root).Append("[][").Append(index).Append("]=0");
                    break;
            }
        }

        return sb.ToString();
    }

    private static long Allocated(string query, DecodeOptions options)
    {
        Qs.Decode(query, options); // warm up
        var before = GC.GetAllocatedBytesForCurrentThread();
        Qs.Decode(query, options);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static DecodeOptions SparseOptions => new() { ParameterLimit = 100_000, ListLimit = 1_000_000 };

    [Theory]
    [MemberData(nameof(SparseShapes))]
    public void ShouldNotPayForTheHolesOfSparseLists(string shape)
    {
        var small = Allocated(SparseQuery(shape, 500, 500), SparseOptions);
        var large = Allocated(SparseQuery(shape, 2000, 2000), SparseOptions);
        ((double)large / small).Should().BeLessThan(7.0, $"{shape} must not allocate per hole");

        // The same number of pairs at a far index must cost about the same as at a near one.
        if (!shape.StartsWith("roots", StringComparison.Ordinal) && shape != "second-write")
            return;

        var near = Allocated(SparseQuery(shape, 200, 10), SparseOptions);
        var far = Allocated(SparseQuery(shape, 200, 100_000), SparseOptions);
        ((double)far / near).Should().BeLessThan(1.5, $"{shape} must cost the same at a far index");
    }

    public static TheoryData<string> CallbackValues => ["int-array", "int-list", "dictionary", "object-list"];

    [Theory]
    [MemberData(nameof(CallbackValues))]
    public void ShouldAppendRepeatedDecoderResultsInLinearTime(string kind)
    {
        object value = kind switch
        {
            "int-array" => new[] { 1 },
            "int-list" => new List<int> { 1 },
            "dictionary" => new Dictionary<string, object?> { ["b"] = "c" },
            _ => new List<object?> { 1 }
        };
        var options = SparseOptions.CopyWith(decoderWithKind: (v, _, k) => k == DecodeKind.Value ? value : v);

        long For(int n)
        {
            var query = Query("duplicates", n);
            var result = (System.Collections.IList)Qs.Decode(query, options)["a"]!;
            result.Count.Should().Be(n);
            return Allocated(query, options);
        }

        ((double)For(4000) / For(1000)).Should().BeLessThan(7.0, $"repeated {kind} values must not copy the list");
    }

    [Fact]
    public void ShouldNotPayForHolesInUnsharedObjectInputListsWhilePreservingSharedAliases()
    {
        // Stage D N-3 / K1 equivalent: uniquely referenced object-input lists promote to SparseList on wide gaps.
        static long AllocatedObjectRows(int n)
        {
            var data = new Dictionary<string, object?>(n * 2);
            for (var i = 0; i < n; i++)
            {
                data[$"r{i}"] = new List<object?> { "old" };
                data[$"r{i}[{4 * n}]"] = "new";
            }

            var opts = new DecodeOptions { ListLimit = 4 * n + 10, ParameterLimit = 2 * n + 10 };
            Qs.Decode(data, opts);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var result = Qs.Decode(data, opts);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            result["r0"].Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());
            return bytes;
        }

        var small = AllocatedObjectRows(500);
        var large = AllocatedObjectRows(2000);
        ((double)large / small).Should().BeLessThan(7.0, "prefilled unshared object-input rows must scale linearly");

        // Single far index (10_000_000) stays tiny instead of allocating ~268 MB of Undefined slots.
        var farInput = new Dictionary<string, object?> { ["a"] = new List<object?> { "x" }, ["a[10000000]"] = "y" };
        var farOpts = new DecodeOptions { ListLimit = 50_000_000 };
        Qs.Decode(farInput, farOpts);
        var beforeFar = GC.GetAllocatedBytesForCurrentThread();
        var farResult = Qs.Decode(farInput, farOpts);
        var farBytes = GC.GetAllocatedBytesForCurrentThread() - beforeFar;
        farResult["a"].Should().BeEquivalentTo(new List<object?> { "x", "y" }, o => o.WithStrictOrdering());
        farBytes.Should().BeLessThan(512 * 1024, "a single far index on an unshared input list must not allocate per hole");

        // Shared and cyclic caller lists keep reference identity and never mutate the caller's list.
        var shared = new List<object?> { "old" };
        var aliased = Qs.Decode(
            new Dictionary<string, object?>
            {
                ["a"] = shared,
                ["b"] = shared,
                ["a[17]"] = "new",
                ["c"] = "base",
                ["c[]"] = shared
            });
        ReferenceEquals(aliased["a"], aliased["b"]).Should().BeTrue();
        aliased["a"].Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());
        aliased["c"].Should().BeEquivalentTo(new List<object?> { "base", "old", "new" }, o => o.WithStrictOrdering());
        shared.Should().BeEquivalentTo(new List<object?> { "old" }, o => o.WithStrictOrdering());

        var cyclic = new List<object?>();
        cyclic.Add(cyclic);
        var cycRes = Qs.Decode(new Dictionary<string, object?> { ["a"] = cyclic, ["a[17]"] = "x" });
        var cycOut = (List<object?>)cycRes["a"]!;
        ReferenceEquals(cycOut[0], cycOut).Should().BeTrue();
        cycOut[1].Should().Be("x");
        cyclic.Count.Should().Be(1);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 17)]
    [InlineData(true, 1)]
    [InlineData(true, 17)]
    public void ShouldPreserveWritesThroughIndirectlySharedContainers(bool strictMerge, int index)
    {
        var opts = new DecodeOptions { StrictMerge = strictMerge };

        // Structured input: shared map m whose descendant list x is copied into a via [a]=m.
        var m = new Dictionary<string, object?> { ["x"] = new List<object?> { "old" } };
        var first = new Dictionary<string, object?> { ["k"] = "k" };
        var structured = Qs.Decode(
            new Dictionary<string, object?>
            {
                ["a"] = first,
                ["[a]"] = m,
                ["b"] = m,
                [$"a[x][{index}]"] = "new"
            },
            opts);
        var ax = (List<object?>)((Dictionary<string, object?>)structured["a"]!)["x"]!;
        var bx = (List<object?>)((Dictionary<string, object?>)structured["b"]!)["x"]!;
        ReferenceEquals(ax, bx).Should().BeTrue();
        ax.Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());
        ((List<object?>)m["x"]!).Should().BeEquivalentTo(new List<object?> { "old" }, o => o.WithStrictOrdering());
        first.Keys.Should().Equal("k");

        // Custom decoder callback returning the same map m across parameters.
        var cbMap = new Dictionary<string, object?> { ["x"] = new List<object?> { "old" } };
        var cbFirst = new Dictionary<string, object?> { ["k"] = "k" };
        var cbOpts = opts.CopyWith(decoder: (s, _) => s == "M" ? cbMap : s == "A" ? cbFirst : s);
        var cbResult = Qs.Decode($"a=A&[a]=M&b=M&a[x][{index}]=new", cbOpts);
        var cbAx = (List<object?>)((Dictionary<string, object?>)cbResult["a"]!)["x"]!;
        var cbBx = (List<object?>)((Dictionary<string, object?>)cbResult["b"]!)["x"]!;
        ReferenceEquals(cbAx, cbBx).Should().BeTrue();
        cbAx.Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());
        ((List<object?>)cbMap["x"]!).Should().BeEquivalentTo(new List<object?> { "old" }, o => o.WithStrictOrdering());

        // Deeply nested list/map sharing + conflict path + shallow snapshot preservation.
        var deep = new List<object?> { new Dictionary<string, object?> { ["x"] = new List<object?> { "old" } } };
        var deepRes = Qs.Decode(
            new Dictionary<string, object?>
            {
                ["a"] = "scalar",
                ["[a]"] = deep,
                ["b"] = deep,
                [$"a[1][x][{index}]"] = "new"
            },
            opts);
        var deepA = (List<object?>)((Dictionary<string, object?>)((List<object?>)deepRes["a"]!)[1]!)["x"]!;
        var deepB = (List<object?>)((Dictionary<string, object?>)((List<object?>)deepRes["b"]!)[0]!)["x"]!;
        ReferenceEquals(deepA, deepB).Should().BeTrue();
        deepA.Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());

        // Shallow snapshot b[]=L stays detached from a=L while keeping inner element references shared.
        var inner = new List<object?> { "old" };
        var outer = new List<object?> { inner };
        var snapRes = Qs.Decode(
            new Dictionary<string, object?>
            {
                ["a"] = outer,
                ["b[]"] = outer,
                [$"a[0][{index}]"] = "new",
                ["a[2]"] = "tail"
            },
            opts);
        var snapA = (List<object?>)snapRes["a"]!;
        var snapB = (List<object?>)snapRes["b"]!;
        ReferenceEquals(snapA, snapB).Should().BeFalse();
        snapA.Count.Should().Be(2);
        snapB.Count.Should().Be(1);
        ReferenceEquals(snapA[0], snapB[0]).Should().BeTrue();
        ((List<object?>)snapB[0]!).Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());
        inner.Should().BeEquivalentTo(new List<object?> { "old" }, o => o.WithStrictOrdering());
    }

    [Theory]
    [InlineData(false, 1, "a")]
    [InlineData(false, 17, "a")]
    [InlineData(false, 17, "b")]
    [InlineData(true, 1, "a")]
    [InlineData(true, 17, "a")]
    [InlineData(true, 17, "b")]
    public void ShouldPreserveIdentityWhenMergingCreatesNewAliasesBeforeSparsePromotion(
        bool strictMerge,
        int index,
        string writeRoot
    )
    {
        var opts = new DecodeOptions { StrictMerge = strictMerge };

        // 1. Empty shared map m receives inserted list a[x]=l, then [b]=m aliases l into b, then gap write.
        var m1 = new Dictionary<string, object?>();
        var l1 = new List<object?> { "old" };
        var first1 = new Dictionary<string, object?> { ["k"] = "k" };
        var r1 = Qs.Decode(
            new Dictionary<string, object?>
            {
                ["a"] = m1,
                ["a[x]"] = l1,
                ["b"] = first1,
                ["[b]"] = m1,
                [$"{writeRoot}[x][{index}]"] = "new"
            },
            opts);
        var ax1 = (List<object?>)((Dictionary<string, object?>)r1["a"]!)["x"]!;
        var bx1 = (List<object?>)((Dictionary<string, object?>)r1["b"]!)["x"]!;
        ReferenceEquals(ax1, bx1).Should().BeTrue();
        ax1.Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());
        l1.Should().BeEquivalentTo(new List<object?> { "old" }, o => o.WithStrictOrdering());
        m1.Should().BeEmpty();

        // 2. Custom decoder callback variant of inserted list into shared empty map.
        var m2 = new Dictionary<string, object?>();
        var l2 = new List<object?> { "old" };
        var first2 = new Dictionary<string, object?> { ["k"] = "k" };
        var cbOpts2 = opts.CopyWith(decoder: (s, _) => s == "M" ? m2 : s == "L" ? l2 : s == "A" ? first2 : s);
        var r2 = Qs.Decode($"a=M&a[x]=L&b=A&[b]=M&{writeRoot}[x][{index}]=new", cbOpts2);
        var ax2 = (List<object?>)((Dictionary<string, object?>)r2["a"]!)["x"]!;
        var bx2 = (List<object?>)((Dictionary<string, object?>)r2["b"]!)["x"]!;
        ReferenceEquals(ax2, bx2).Should().BeTrue();
        ax2.Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());

        // 3. Decoder-created list a[x][]=old inserted into shared empty map (both structured and callback).
        var m3 = new Dictionary<string, object?>();
        var r3 = Qs.Decode(
            new Dictionary<string, object?>
            {
                ["a"] = m3,
                ["a[x][]"] = "old",
                ["b[k]"] = "k",
                ["[b]"] = m3,
                [$"{writeRoot}[x][{index}]"] = "new"
            },
            opts);
        var ax3 = (List<object?>)((Dictionary<string, object?>)r3["a"]!)["x"]!;
        var bx3 = (List<object?>)((Dictionary<string, object?>)r3["b"]!)["x"]!;
        ReferenceEquals(ax3, bx3).Should().BeTrue();
        ax3.Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());

        var m4 = new Dictionary<string, object?>();
        var cbOpts4 = opts.CopyWith(decoder: (s, _) => s == "M" ? m4 : s);
        var r4 = Qs.Decode($"a=M&a[x][]=old&b[k]=k&[b]=M&{writeRoot}[x][{index}]=new", cbOpts4);
        var ax4 = (List<object?>)((Dictionary<string, object?>)r4["a"]!)["x"]!;
        var bx4 = (List<object?>)((Dictionary<string, object?>)r4["b"]!)["x"]!;
        ReferenceEquals(ax4, bx4).Should().BeTrue();
        ax4.Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());

        // 4. Overflow map target b[20]=seed with limit 20, positional HashSet map merge, and nested list slot.
        var m5 = new Dictionary<string, object?>();
        var r5 = Qs.Decode(
            new Dictionary<string, object?>
            {
                ["a"] = m5,
                ["a[x][]"] = "old",
                ["b[20]"] = "seed",
                ["[b]"] = m5,
                [$"{writeRoot}[x][{index}]"] = "new"
            },
            opts);
        var ax5 = (List<object?>)((Dictionary<string, object?>)r5["a"]!)["x"]!;
        var bx5 = (List<object?>)((Dictionary<string, object?>)r5["b"]!)["x"]!;
        ReferenceEquals(ax5, bx5).Should().BeTrue();
        ax5.Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());

        var m6 = new Dictionary<string, object?>();
        var set6 = new HashSet<object?> { new Dictionary<string, object?> { ["k"] = "k" } };
        var cbOpts6 = opts.CopyWith(decoder: (s, _) => s == "M" ? m6 : s == "S" ? set6 : s);
        var r6 = Qs.Decode($"a=M&a[x][]=old&b=S&b[0]=M&a[x][{index}]=new", cbOpts6);
        var ax6 = (List<object?>)((Dictionary<string, object?>)r6["a"]!)["x"]!;
        Dictionary<string, object?>? setMember6 = null;
        foreach (var member in (HashSet<object?>)r6["b"]!)
            if (member is Dictionary<string, object?> dict)
                setMember6 = dict;
        setMember6.Should().NotBeNull();
        var bx6 = (List<object?>)setMember6!["x"]!;
        ReferenceEquals(ax6, bx6).Should().BeTrue();
        ax6.Should().BeEquivalentTo(new List<object?> { "old", "new" }, o => o.WithStrictOrdering());
    }

    [Fact]
    public void ShouldTerminateBoundedlyOnRepeatedCyclicListOverflowMergesAndExtremeSparseLimits()
    {
        // Stage C4-R3 R3-M1: repeated merges of a cyclic list that overflows during an active merge
        // must terminate with bounded memory instead of generating an unbounded chain of overflow maps.
        var innerMap = new Dictionary<string, object?> { ["y"] = new HashSet<object?> { "s" } };
        var cyclicList = new List<object?> { innerMap };
        cyclicList.Add(cyclicList);
        var mapB = new Dictionary<string, object?> { ["x"] = "t" };
        var listP = new List<object?> { "s" };
        var cyclicOpts = new DecodeOptions
        {
            StrictMerge = true,
            AllowSparseLists = true,
            ListLimit = 8,
            Depth = 15,
            Decoder = (s, _) => s switch
            {
                "L" => cyclicList,
                "B" => mapB,
                "P" => listP,
                _ => s
            }
        };

        var beforeCyclic = GC.GetAllocatedBytesForCurrentThread();
        var cyclicResult = Qs.Decode(
            "a=L&b=B&c=L&a[5]=new&b[x]=P&a[]=L&a[k]=t&a[7]=s&c[]=L&a[0]=L",
            cyclicOpts
        );
        var cyclicAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeCyclic;
        cyclicResult.Should().ContainKeys("a", "b", "c");
        cyclicAlloc.Should().BeLessThan(8 * 1024 * 1024, "cyclic overflow merge must terminate in bounded memory");
        // Verify caller inputs were never mutated.
        cyclicList.Count.Should().Be(2);
        ReferenceEquals(cyclicList[1], cyclicList).Should().BeTrue();
        mapB.Keys.Should().Equal("x");
        listP.Should().Equal("s");

        // Follow-up write through an alias after a cyclic merge still works normally.
        var afterAlias = Qs.Decode(
            "a=L&b=B&c=L&a[5]=new&b[x]=P&a[]=L&a[k]=t&a[7]=s&c[]=L&a[0]=L&a[0][extra]=ok",
            cyclicOpts
        );
        ((Dictionary<string, object?>)((Dictionary<string, object?>)afterAlias["a"]!)["0"]!)["extra"]
            .Should().Be("ok");

        // Stage C4-R3 R3-L1: logical sparse length crossing Int32.MaxValue stays intact in 64-bit
        // arithmetic without wrapping or throwing OverflowException / ArgumentOutOfRangeException.
        var maxLimit = new DecodeOptions { ListLimit = int.MaxValue };
        Qs.Decode("a=x&a[2147483646]=y", maxLimit)["a"]
            .Should().BeEquivalentTo(new List<object?> { "x", "y" }, o => o.WithStrictOrdering());
        Qs.Decode("a[2147483646]=x&a=y&[a]=z", maxLimit)["a"]
            .Should().BeEquivalentTo(new List<object?> { "x", "y", "z" }, o => o.WithStrictOrdering());
        Qs.Decode("a[2147483646]=x&a=y&a[k]=v", maxLimit)["a"]
            .Should().BeEquivalentTo(
                new Dictionary<string, object?> { ["2147483646"] = "x", ["2147483647"] = "y", ["k"] = "v" }
            );
        Action denseOverflow = () => Qs.Decode(
            "a[2147483646]=x&a=y",
            new DecodeOptions { ListLimit = int.MaxValue, AllowSparseLists = true }
        );
        denseOverflow.Should().Throw<InvalidOperationException>();

        // Stage C4-R4 R4-L1: dense sparse-list materialization rejects lengths past CLR Array.MaxLength
        // before allocating or clearing an origin list.
        Action aboveMaxArrayLength = () => Qs.Decode(
            "a[2147483646]=x",
            new DecodeOptions { ListLimit = int.MaxValue, AllowSparseLists = true }
        );
        aboveMaxArrayLength.Should().Throw<InvalidOperationException>();

        Action firstUnsupportedLength = () => Qs.Decode(
            $"a[{SparseList.MaxDenseListLength}]=x",
            new DecodeOptions { ListLimit = int.MaxValue, AllowSparseLists = true }
        );
        firstUnsupportedLength.Should().Throw<InvalidOperationException>();

        Action appendedPastMaxArrayLength = () => Qs.Decode(
            "a[2147483645]=x&a=y",
            new DecodeOptions { ListLimit = int.MaxValue, AllowSparseLists = true }
        );
        appendedPastMaxArrayLength.Should().Throw<InvalidOperationException>();

        var preservedOrigin = new List<object?> { "keep" };
        var oversizedSparse = new SparseList(preservedOrigin);
        oversizedSparse[SparseList.MaxDenseListLength] = "x";
        Action toDensePastMax = () => oversizedSparse.ToDenseList();
        toDensePastMax.Should().Throw<InvalidOperationException>();
        Action materializePastMax = () => oversizedSparse.MaterializeInto(preservedOrigin, allowSparseLists: true);
        materializePastMax.Should().Throw<InvalidOperationException>();
        preservedOrigin.Should().Equal("keep");
    }

    [Fact]
    public void ShouldNotLoseWritesOrTripCycleGuardOnAcyclicSharedGraphsAfterListToMapConversion()
    {
        // Stage C4-R4 R4-M1: merging a converted map (originating from a list) into a shared target must
        // remove the exact canonical pair from activePairs on Finish so subsequent acyclic merges execute.
        static Dictionary<string, object?> BuildDag(object yk)
        {
            var x = new Dictionary<string, object?> { ["k"] = new List<object?> { "x" } };
            var y = new Dictionary<string, object?> { ["k"] = yk };
            var t = new Dictionary<string, object?> { ["k"] = new Dictionary<string, object?>() };
            var a = new Dictionary<string, object?> { ["one"] = x, ["two"] = t, ["three"] = t };
            var b = new Dictionary<string, object?> { ["one"] = y, ["two"] = x, ["three"] = x };
            return new Dictionary<string, object?> { ["a"] = a, ["[a]"] = b };
        }

        // Structured and callback inputs with map, overflow list, and overflow scalar conversions.
        var mapResult = Qs.Decode(
            BuildDag(new Dictionary<string, object?> { ["v"] = "q" }),
            new DecodeOptions { StrictMerge = true }
        );
        var mapA = (Dictionary<string, object?>)mapResult["a"]!;
        var mapTwoK = (Dictionary<string, object?>)((Dictionary<string, object?>)mapA["two"]!)["k"]!;
        var mapThreeK = (Dictionary<string, object?>)((Dictionary<string, object?>)mapA["three"]!)["k"]!;
        ReferenceEquals(mapTwoK, mapThreeK).Should().BeTrue();
        mapTwoK["0"].Should().BeEquivalentTo(new List<object?> { "x", "x" }, o => o.WithStrictOrdering());
        mapTwoK["v"].Should().BeEquivalentTo(new List<object?> { "q", "q" }, o => o.WithStrictOrdering());

        foreach (var overflowYk in new object[] { new List<object?> { "q" }, "q" })
        {
            var ovResult = Qs.Decode(
                BuildDag(overflowYk),
                new DecodeOptions { StrictMerge = true, ListLimit = 1 }
            );
            var ovA = (Dictionary<string, object?>)ovResult["a"]!;
            var ovTwoK = (Dictionary<string, object?>)((Dictionary<string, object?>)ovA["two"]!)["k"]!;
            ovTwoK["0"].Should().BeEquivalentTo(
                new Dictionary<string, object?> { ["0"] = "x", ["1"] = "x" }
            );
            ovTwoK["1"].Should().BeEquivalentTo(
                new Dictionary<string, object?> { ["0"] = "q", ["1"] = "q" }
            );
        }

        // Direct Utils.Merge must leave activePairs completely empty after completing an acyclic DAG.
        var directX = new Dictionary<object, object?> { ["k"] = new List<object?> { "x" } };
        var directY = new Dictionary<object, object?> { ["k"] = new Dictionary<object, object?> { ["v"] = "q" } };
        var directT = new Dictionary<object, object?> { ["k"] = new Dictionary<object, object?>() };
        var directA = new Dictionary<object, object?> { ["one"] = directX, ["two"] = directT, ["three"] = directT };
        var directB = new Dictionary<object, object?> { ["one"] = directY, ["two"] = directX, ["three"] = directX };
        var activePairs = new HashSet<ContainerPair>();
        _ = Utils.Merge(directA, directB, new DecodeOptions { StrictMerge = true }, activePairs);
        activePairs.Should().BeEmpty();

        // Large acyclic shared-map graph (65,537 shared pairs after the conversion) must not falsely trip
        // the post-cycle expansion limit.
        var bigX = new Dictionary<string, object?> { ["k"] = new List<object?> { "x" } };
        var bigY = new Dictionary<string, object?> { ["k"] = new Dictionary<string, object?> { ["v"] = "q" } };
        var bigT = new Dictionary<string, object?> { ["k"] = new Dictionary<string, object?>() };
        var sharedU = new Dictionary<string, object?>();
        var sharedV = new Dictionary<string, object?>();
        var bigA = new Dictionary<string, object?> { ["one"] = bigX, ["two"] = bigT, ["three"] = bigT };
        var bigB = new Dictionary<string, object?> { ["one"] = bigY, ["two"] = bigX, ["three"] = bigX };
        for (var i = 0; i < 65_537; i++)
        {
            var key = $"k{i}";
            bigA[key] = sharedU;
            bigB[key] = sharedV;
        }

        var bigOpts = new DecodeOptions
        {
            StrictMerge = true,
            Decoder = (s, _) => s == "A" ? bigA : s == "B" ? bigB : s
        };
        var bigResult = Qs.Decode("a=A&[a]=B", bigOpts);
        ((Dictionary<string, object?>)bigResult["a"]!).Count.Should().Be(65_540);
    }

    [Fact]
    public void ShouldPromoteAListThatIsAlsoTheSourceOfTheEnclosingMergeWithoutSplittingIt()
    {
        // `[t]=D` merges D into T = [D], so the walk over D (the outer source) merges D[0] = [, , , , , "x"]
        // into T[0] = D (the inner target). Index 5 is past D's length, so D is promoted to a sparse list while
        // the outer frame is still reading it. qs 6.17.2 gives d = [["x"], "x"]. It leaves the second reference
        // to D uncompacted (t = [[["x"], <4 holes>, "x"]]). Upstream fixed that after 6.17.2 (qs 9e15288,
        // "compact an array reached from more than one place everywhere it is reached"), and QsNet already
        // follows the fix: the list stays one list.
        var d = new List<object?>();
        var t = new List<object?> { d };
        var options = new DecodeOptions
        {
            Decoder = (s, _) => s switch
            {
                "D" => d,
                "T" => t,
                _ => s
            }
        };

        var result = Qs.Decode("d=D&t=T&d[0][5]=x&[t]=D", options);

        var dOut = (List<object?>)result["d"]!;
        dOut.Should().HaveCount(2);
        dOut[0].Should().BeEquivalentTo(new List<object?> { "x" });
        dOut[1].Should().Be("x");
        var tOut = (List<object?>)result["t"]!;
        tOut.Should().ContainSingle();
        tOut[0].Should().BeSameAs(dOut, "D is one list, however many places reach it");

        // The caller's lists are copied, never written.
        d.Should().BeEmpty();
        t.Should().ContainSingle().Which.Should().BeSameAs(d);
    }

    [Fact]
    public void ShouldBoundMergesAfterACycleAtTheDocumentedLimit()
    {
        // Decision D6: after a cycle is detected, one merge run allows 65,536 further container merges and then
        // throws instead of expanding without bound. Node qs 6.17.2 has no bound. Within the bound QsNet
        // returns what qs returns. For {a: A, "[a]": B} with A.self = A, B.self = B, n keys on A sharing one
        // child {} and n keys on B sharing one child {v: "ok"}, qs gives a = {self, k0..k(n-1)}, with every
        // k_i the same object, whose v holds n "ok" values (arrayLimit 100,000).
        static (Dictionary<string, object?> Input, Dictionary<string, object?> U, Dictionary<string, object?> V)
            Build(int n, bool selfEdges)
        {
            var u = new Dictionary<string, object?>();
            var v = new Dictionary<string, object?> { ["v"] = "ok" };
            var a = new Dictionary<string, object?>();
            var b = new Dictionary<string, object?>();
            if (selfEdges)
            {
                a["self"] = a;
                b["self"] = b;
            }

            for (var i = 0; i < n; i++)
            {
                a[$"k{i}"] = u;
                b[$"k{i}"] = v;
            }

            return (new Dictionary<string, object?> { ["a"] = a, ["[a]"] = b }, u, v);
        }

        var options = new DecodeOptions { ListLimit = 100_000 };

        const int atLimit = 65_536;
        var (input, u, v) = Build(atLimit, true);
        var merged = (Dictionary<string, object?>)Qs.Decode(input, options)["a"]!;
        merged.Should().HaveCount(atLimit + 1);
        merged["self"].Should().BeSameAs(merged);
        var child = (Dictionary<string, object?>)merged["k0"]!;
        merged[$"k{atLimit - 1}"].Should().BeSameAs(child);
        var values = (List<object?>)child["v"]!;
        values.Should().HaveCount(atLimit).And.OnlyContain(x => (string?)x == "ok");
        u.Should().BeEmpty();
        v.Should().ContainSingle().Which.Value.Should().Be("ok");

        // One merge more, after the cycle, is refused, and the caller's containers are left alone.
        var (pastInput, pastU, pastV) = Build(atLimit + 1, true);
        Action past = () => Qs.Decode(pastInput, options);
        past.Should().Throw<InvalidOperationException>().WithMessage("Cyclic merge expansion limit exceeded.");
        pastU.Should().BeEmpty();
        pastV.Should().ContainSingle().Which.Value.Should().Be("ok");

        // Without a cycle there is no bound.
        var (acyclic, _, _) = Build(atLimit + 1, false);
        var acyclicChild = (Dictionary<string, object?>)((Dictionary<string, object?>)Qs.Decode(acyclic, options)["a"]!)["k0"]!;
        ((List<object?>)acyclicChild["v"]!).Should().HaveCount(atLimit + 1);
    }

    [Fact]
    public void ShouldKeepTheResultOfTheLinearPathsIdentical()
    {
        // The in-place append for repeated keys and the lazy single-index list change cost, not output.
        Qs.Decode("a=1&a=2&a=3", new DecodeOptions()).Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = new List<object?> { "1", "2", "3" } },
            o => o.WithStrictOrdering());
        Qs.Decode("a[3]=x&a[1]=y", new DecodeOptions()).Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = new List<object?> { "y", "x" } },
            o => o.WithStrictOrdering());
        Qs.Decode("a[3]=x&a[1]=y", new DecodeOptions { AllowSparseLists = true }).Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = new List<object?> { null, "y", null, "x" } },
            o => o.WithStrictOrdering());
        Qs.Decode("a[2]=x", new DecodeOptions { AllowSparseLists = true }).Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = new List<object?> { null, null, "x" } },
            o => o.WithStrictOrdering());
    }

    [PerfFact]
    public void ShouldScaleLinearlyInTime()
    {
        foreach (var workload in new[] { "duplicates", "push", "indexed", "reversed", "sparse", "nested" })
        {
            ShouldScaleLinearly(workload, n => Query(workload, n), n => Options(workload, n));
        }

        foreach (var shape in SparseShapeNames)
            ShouldScaleLinearly(shape, n => SparseQuery(shape, n, n), _ => SparseOptions);
    }

    private static void ShouldScaleLinearly(
        string workload,
        Func<int, string> queryFor,
        Func<int, DecodeOptions> optionsFor
    )
    {
        const int smallSize = 4000;
        const int largeSize = 16000;
        const int warmupCount = 5;
        const int sampleCount = 9;
        var smallQuery = queryFor(smallSize);
        var largeQuery = queryFor(largeSize);
        var smallOptions = optionsFor(smallSize);
        var largeOptions = optionsFor(largeSize);

        for (var i = 0; i < warmupCount; i++)
        {
            Qs.Decode(smallQuery, smallOptions);
            Qs.Decode(largeQuery, largeOptions);
        }

        GC.Collect();
        var smallSamples = new double[sampleCount];
        var largeSamples = new double[sampleCount];
        for (var i = 0; i < sampleCount; i++)
        {
            if (i % 2 == 0)
            {
                smallSamples[i] = Elapsed(smallQuery, smallOptions);
                largeSamples[i] = Elapsed(largeQuery, largeOptions);
            }
            else
            {
                largeSamples[i] = Elapsed(largeQuery, largeOptions);
                smallSamples[i] = Elapsed(smallQuery, smallOptions);
            }
        }

        Array.Sort(smallSamples);
        Array.Sort(largeSamples);
        // The fastest runs carry the least noise from the GC and the scheduler, so compare those.
        var ratio = largeSamples[0] / Math.Max(smallSamples[0], 0.01);
        ratio.Should().BeLessThan(12.0, $"{workload}: 4x the pairs should cost about 4x (quadratic is 16x)");
    }

    private static double Elapsed(string query, DecodeOptions options)
    {
        var sw = Stopwatch.StartNew();
        Qs.Decode(query, options);
        return sw.Elapsed.TotalMilliseconds;
    }
}
