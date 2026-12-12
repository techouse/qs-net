using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using FluentAssertions;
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
        "duplicates", "push", "indexed", "reversed", "sparse", "nested", "mixed", "overflow"
    ];

    private static string Query(string workload, int n)
    {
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
            : new DecodeOptions { ParameterLimit = n + 10, ListLimit = n * 8 + 10 };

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

    [Fact]
    public void ShouldKeepTheResultOfTheLinearPathsIdentical()
    {
        // The in-place append for repeated keys and the lazy single-index list change cost, not output.
        Qs.Decode("a=1&a=2&a=3", new DecodeOptions()).Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = new List<object?> { "1", "2", "3" } });
        Qs.Decode("a[3]=x&a[1]=y", new DecodeOptions()).Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = new List<object?> { "y", "x" } });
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
            double Best(int n)
            {
                var query = Query(workload, n);
                var options = Options(workload, n);
                for (var i = 0; i < 3; i++) Qs.Decode(query, options);
                GC.Collect();
                var best = double.MaxValue;
                for (var r = 0; r < 5; r++)
                {
                    var sw = Stopwatch.StartNew();
                    Qs.Decode(query, options);
                    best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                }

                return best;
            }

            var ratio = Best(16000) / Math.Max(Best(4000), 0.01);
            ratio.Should().BeLessThan(12.0, $"{workload}: 4x the pairs should cost about 4x (quadratic is 16x)");
        }
    }
}
