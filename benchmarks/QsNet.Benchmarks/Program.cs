using System.Diagnostics;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;

if (args.Length > 0 && args[0] == "--scaling")
{
    // dotnet run -c Release -- --scaling [workload,...] [maxSize]
    var names = args.Length > 1 && args[1] != "all" ? args[1].Split(',') : Workloads.Names;
    var max = args.Length > 2 ? int.Parse(args[2]) : 16000;
    Console.WriteLine($"# {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, " +
                      $"Release, warm-up 3 runs, best of 5 (ms)");
    Console.WriteLine("workload".PadRight(16) + string.Join("", Workloads.Sizes.Where(s => s <= max).Select(s => s.ToString().PadLeft(10))) + "   x4 ratio (4k->16k)");
    foreach (var name in names)
    {
        var row = new List<double>();
        foreach (var n in Workloads.Sizes.Where(s => s <= max))
        {
            var input = Workloads.Input(name, n);
            for (var i = 0; i < 3; i++) Workloads.Run(name, input, n);
            var best = double.MaxValue;
            var reps = n >= 16000 ? 3 : 5;
            for (var r = 0; r < reps; r++)
            {
                var sw = Stopwatch.StartNew();
                Workloads.Run(name, input, n);
                best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
            }

            row.Add(best);
        }

        var sizes = Workloads.Sizes.Where(s => s <= max).ToList();
        var i4 = sizes.IndexOf(4000);
        var i16 = sizes.IndexOf(16000);
        var ratio = i4 >= 0 && i16 >= 0 ? (row[i16] / row[i4]).ToString("0.0") : "-";
        Console.WriteLine(name.PadRight(16) + string.Join("", row.Select(v => v.ToString("0.00").PadLeft(10))) + "   " + ratio);
    }

    return;
}

var config = DefaultConfig.Instance.AddDiagnoser(MemoryDiagnoser.Default);

// If no args were provided, run everything by default
var effectiveArgs = (args?.Length ?? 0) == 0 ? ["--filter", "*"] : args;

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(effectiveArgs, config);
