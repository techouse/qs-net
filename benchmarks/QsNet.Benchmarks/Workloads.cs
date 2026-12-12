using System.Text;
using QsNet;
using QsNet.Models;

/// <summary>
///     Scaling workloads shared by <see cref="ScalingBenchmarks" /> and the <c>--scaling</c> probe.
///     Every workload takes the number of key/value pairs <c>n</c> and runs one decode.
/// </summary>
internal static class Workloads
{
    public static readonly int[] Sizes = [250, 500, 1000, 2000, 4000, 8000, 16000, 32000];

    public static readonly string[] Names =
    [
        "duplicates", "push", "indexed", "reversed", "sparse", "nested", "mixed",
        "overflow", "strict", "flat", "comma", "object-indexed", "object-pairs"
    ];

    /// <summary>Limits are raised above <c>n</c> so the workload is real and not cut off.</summary>
    private static DecodeOptions Options(int n, bool strict = false)
    {
        return new DecodeOptions
        {
            ParameterLimit = n + 10,
            ListLimit = n * 8 + 10,
            ThrowOnLimitExceeded = strict
        };
    }

    public static string Query(string name, int n)
    {
        if (name == "comma")
            return "a=" + string.Join(",", Enumerable.Range(0, n));

        var sb = new StringBuilder(n * 12);
        for (var i = 0; i < n; i++)
        {
            if (i > 0) sb.Append('&');
            switch (name)
            {
                case "duplicates": sb.Append("a=").Append(i); break;
                case "push": sb.Append("a[]=").Append(i); break;
                case "indexed":
                case "strict": sb.Append("a[").Append(i).Append("]=x"); break;
                case "reversed": sb.Append("a[").Append(n - 1 - i).Append("]=x"); break;
                case "sparse": sb.Append("a[").Append(i * 4).Append("]=x"); break;
                case "nested": sb.Append("a[").Append(i / 4).Append("][").Append(i % 4).Append("]=x"); break;
                case "mixed":
                    // scalar, then container, then scalar... under one key
                    if (i % 2 == 0) sb.Append("a=").Append(i);
                    else sb.Append("a[k").Append(i).Append("]=y");
                    break;
                case "overflow": sb.Append("a=").Append(i); break; // default arrayLimit (20): soft overflow
                case "flat": sb.Append('k').Append(i).Append("=v"); break;
                default: throw new ArgumentException(name);
            }
        }

        return sb.ToString();
    }

    public static object Input(string name, int n)
    {
        switch (name)
        {
            case "object-indexed":
            {
                var d = new Dictionary<string, object?>(n);
                for (var i = 0; i < n; i++) d["a[" + i + "]"] = "x";
                return d;
            }
            case "object-pairs":
            {
                var l = new List<KeyValuePair<string, object?>>(n);
                for (var i = 0; i < n; i++) l.Add(new KeyValuePair<string, object?>("a", i.ToString()));
                return l;
            }
            default:
                return Query(name, n);
        }
    }

    public static Dictionary<string, object?> Run(string name, object input, int n)
    {
        if (name == "comma")
            return Qs.Decode(input, new DecodeOptions { Comma = true, ListLimit = n + 10 });
        var opts = name == "overflow" ? new DecodeOptions { ParameterLimit = n + 10 } : Options(n, name == "strict");
        return Qs.Decode(input, opts);
    }
}
