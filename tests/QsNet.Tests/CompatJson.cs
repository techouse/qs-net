using System.Collections;
using System.Collections.Generic;
using System.Text;

namespace QsNet.Tests;

/// <summary>
///     Serializes decoded values as JSON with JavaScript key order, to compare them with qs reference output.
/// </summary>
internal static class CompatJson
{
    internal static string ToJson(object? value)
    {
        var sb = new StringBuilder();
        Write(value);
        return sb.ToString();

        void Write(object? v)
        {
            switch (v)
            {
                case null:
                    sb.Append("null");
                    break;
                case string s:
                    sb.Append('"').Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
                    break;
                case IDictionary<string, object?> map:
                    sb.Append('{');
                    var first = true;
                    foreach (var key in SortedKeys(map.Keys))
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Write(key);
                        sb.Append(':');
                        Write(map[key]);
                    }

                    sb.Append('}');
                    break;
                case IEnumerable<object?> list:
                    sb.Append('[');
                    var firstItem = true;
                    foreach (var item in list)
                    {
                        if (!firstItem) sb.Append(',');
                        firstItem = false;
                        Write(item);
                    }

                    sb.Append(']');
                    break;
                default:
                    sb.Append(v);
                    break;
            }
        }
    }

    // JavaScript key order: canonical integer keys ascending, then the other keys in insertion order.
    private static List<string> SortedKeys(IEnumerable<string> keys)
    {
        var numeric = new List<(ulong Index, string Key)>();
        var other = new List<string>();
        foreach (var key in keys)
            if (key.Length > 0 && (key == "0" || key[0] != '0') && ulong.TryParse(key, out var index) &&
                index <= 4294967294UL && index.ToString() == key)
                numeric.Add((index, key));
            else
                other.Add(key);

        numeric.Sort((a, b) => a.Index.CompareTo(b.Index));
        var result = new List<string>(numeric.Count + other.Count);
        foreach (var (_, key) in numeric)
            result.Add(key);
        result.AddRange(other);
        return result;
    }
}
