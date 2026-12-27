using BenchmarkDotNet.Attributes;
using QsNet;

/// <summary>
///     Decode scaling: time per workload at growing sizes. A linear implementation shows a ~4x ratio per 4x size;
///     a quadratic one ~16x. Run with <c>--filter "*ScalingBenchmarks*"</c>, or use <c>--scaling</c> for a quick table.
/// </summary>
[MemoryDiagnoser]
[HideColumns("Job", "Error", "StdDev", "Median")]
public class ScalingBenchmarks
{
    private object _input = null!;

    [Params("duplicates", "push", "indexed", "reversed", "sparse", "nested", "mixed", "overflow", "strict",
        "flat", "comma", "object-indexed", "object-pairs")]
    public string Workload { get; set; } = "duplicates";

    [Params(1000, 4000, 16000)] public int Size { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _input = Workloads.Input(Workload, Size);
    }

    [Benchmark]
    public Dictionary<string, object?> Decode()
    {
        return Workloads.Run(Workload, _input, Size);
    }
}
