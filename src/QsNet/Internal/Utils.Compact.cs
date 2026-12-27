#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using QsNet.Models;

namespace QsNet.Internal;

// S2333 sees one file at a time; Utils is split across the Utils*.cs files.
#pragma warning disable S2333
internal static partial class Utils
#pragma warning restore S2333
{
    /// <summary>
    ///     Compact a nested Dictionary or List structure by removing all Undefined values.
    /// </summary>
    /// <param name="root">The root of the Dictionary or List structure to compact.</param>
    /// <param name="allowSparseLists">If true, allows sparse Lists (i.e., Lists with Undefined values).</param>
    /// <returns>The compacted Dictionary or List structure.</returns>
    public static Dictionary<object, object?> Compact(
        Dictionary<object, object?> root,
        bool allowSparseLists = false
    ) => Compact(root, allowSparseLists, null);

    internal static Dictionary<object, object?> Compact(
        Dictionary<object, object?> root,
        bool allowSparseLists,
        Dictionary<List<object?>, SparseList>? promotedLists
    )
    {
        var stack = new Stack<object>();
        stack.Push(root);

        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance) { root };
        var convertedMaps = new Dictionary<object, Dictionary<object, object?>>(ReferenceEqualityComparer.Instance);
        var convertedLists = new Dictionary<object, List<object?>>(ReferenceEqualityComparer.Instance);

        while (stack.Count > 0)
        {
            var node = stack.Pop();

            switch (node)
            {
                // A dictionary is not written while it is enumerated: netstandard2.0 hosts such as Mono and
                // .NET Framework invalidate the enumerator even when only a value is replaced.
                case Dictionary<object, object?> dict:
                    {
                        List<object>? removed = null;
                        List<KeyValuePair<object, object?>>? replaced = null;
                        foreach (var kv in dict)
                        {
                            if (kv.Value is Undefined)
                            {
                                (removed ??= []).Add(kv.Key);
                                continue;
                            }

                            var next = Visit(kv.Value);
                            if (!ReferenceEquals(next, kv.Value))
                                (replaced ??= []).Add(new KeyValuePair<object, object?>(kv.Key, next));
                        }

                        if (replaced is not null)
                            foreach (var kv in replaced)
                                dict[kv.Key] = kv.Value;
                        if (removed is not null)
                            foreach (var k in removed)
                                dict.Remove(k);
                        break;
                    }

                // allow mixed nested maps
                case Dictionary<string, object?> dictS:
                    {
                        List<string>? removed = null;
                        List<KeyValuePair<string, object?>>? replaced = null;
                        foreach (var kv in dictS)
                        {
                            if (kv.Value is Undefined)
                            {
                                (removed ??= []).Add(kv.Key);
                                continue;
                            }

                            var next = Visit(kv.Value);
                            if (!ReferenceEquals(next, kv.Value))
                                (replaced ??= []).Add(new KeyValuePair<string, object?>(kv.Key, next));
                        }

                        if (replaced is not null)
                            foreach (var kv in replaced)
                                dictS[kv.Key] = kv.Value;
                        if (removed is not null)
                            foreach (var k in removed)
                                dictS.Remove(k);
                        break;
                    }

                case HashSet<object?> set:
                    // Sets hold no holes; walk their members so nested maps and lists are compacted too.
                    foreach (var member in set)
                        if (member is Dictionary<object, object?> or Dictionary<string, object?> or List<object?>
                                or HashSet<object?> && visited.Add(member!))
                            stack.Push(member!);
                    break;

                case List<object?> list:
                    {
                        // A promoted list is rewritten only when the walk reaches it, here or through its sparse
                        // list: one that the result no longer holds is never built, however long it is.
                        if (promotedLists is not null && promotedLists.TryGetValue(list, out var promoted)
                                                      && !convertedLists.ContainsKey(promoted))
                            Materialize(promoted, list);

                        // One forward pass: removing holes one by one would shift the tail each time.
                        var write = 0;
                        for (var i = 0; i < list.Count; i++)
                        {
                            var item = list[i];
                            if (item is Undefined)
                            {
                                if (!allowSparseLists)
                                    continue;
                                item = null;
                            }
                            else
                                item = Visit(item);

                            list[write++] = item;
                        }

                        if (write < list.Count)
                            list.RemoveRange(write, list.Count - write);
                        break;
                    }
            }
        }

        return root;

        // Rewrites the list a sparse list replaced, so every alias of it sees the final elements.
        void Materialize(SparseList sparse, List<object?> origin)
        {
            sparse.MaterializeInto(origin, allowSparseLists);
            CopyMetadata(sparse, origin);
            convertedLists[sparse] = origin;
        }

        // What belongs where value is: itself, or its converted form. Queues containers that need walking.
        object? Visit(object? value)
        {
            switch (value)
            {
                // Without sparse lists only the elements are kept, so the holes are never built.
                case SparseList sparse:
                    {
                        if (convertedLists.TryGetValue(sparse, out var cached))
                            return cached;

                        if (sparse.Origin is { } origin)
                        {
                            Materialize(sparse, origin);
                            if (visited.Add(origin))
                                stack.Push(origin);
                            return origin;
                        }

                        var list = allowSparseLists ? sparse.ToDenseList() : sparse.ToCompactList();
                        convertedLists[sparse] = list;
                        visited.Add(list);
                        stack.Push(list);
                        return list;
                    }
                case Dictionary<object, object?> or Dictionary<string, object?> or List<object?> or HashSet<object?>:
                    if (visited.Add(value))
                        stack.Push(value);
                    return value;
                // Fallback for non-generic IDictionary (e.g. Hashtable)
                case IDictionary id:
                    {
                        if (convertedMaps.TryGetValue(id, out var cached))
                            return cached;
                        if (!visited.Add(id))
                            return id;

                        var converted = ToObjectKeyedDictionary(id);
                        convertedMaps[id] = converted;
                        stack.Push(converted);
                        return converted;
                    }
                default:
                    return value;
            }
        }
    }

    /// <summary>
    ///     Transforms an IDictionary into a Dictionary with object keys.
    /// </summary>
    /// <param name="src"></param>
    /// <returns></returns>
    internal static Dictionary<object, object?> ToObjectKeyedDictionary(IDictionary src)
    {
        var dict = new Dictionary<object, object?>(src.Count);
        foreach (DictionaryEntry de in src)
            dict[de.Key] = de.Value;
        return dict;
    }

    /// <summary>
    ///     Helper to convert an IDictionary to Dictionary&lt;string, object?&gt;.
    /// </summary>
    /// <param name="dictionary">The dictionary to convert</param>
    /// <returns>A Dictionary&lt;string, object?&gt; with string keys</returns>
    internal static Dictionary<string, object?> ConvertDictionaryToStringKeyed(
        IDictionary dictionary
    )
    {
        if (dictionary is Dictionary<string, object?> strDict)
            return strDict;

        var result = new Dictionary<string, object?>(dictionary.Count);
        foreach (DictionaryEntry de in dictionary)
            result[StringifyKey(de.Key)] = de.Value;

        return result;
    }

    /// <summary>
    ///     Converts a nested structure with object keys to a Dictionary with string keys.
    ///     This method performs a deep conversion, handling circular references and preserving identity.
    /// </summary>
    /// <param name="root"></param>
    /// <param name="budget">The merge limit of the decode, which counts what a set's comparer may read.</param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    internal static Dictionary<string, object?> ToStringKeyDeepNonRecursive(object root, MergeBudget? budget = null)
    {
        if (root is not IDictionary srcRoot)
            throw new ArgumentException("Root must be an IDictionary", nameof(root));

        var visited = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(object src, object dst)>();
        // Sets are filled once their members are converted, as their comparer may read a member's contents.
        var setFills = new List<(HashSet<object?> Target, List<object?> Members)>();

        var top = new Dictionary<string, object?>(srcRoot.Count);
        visited[srcRoot] = top;
        stack.Push((srcRoot, top));

        while (stack.Count > 0)
        {
            var (src, dst) = stack.Pop();

            switch (src)
            {
                // Dictionary node ➜ Dictionary<string, object?>
                case IDictionary sd when dst is Dictionary<string, object?> dd:
                    foreach (DictionaryEntry de in sd)
                        dd[StringifyKey(de.Key)] = ConvertChild(de.Value, visited, stack);
                    break;

                // Set node ➜ HashSet<object?> with the same comparer (legacy set semantics)
                case HashSet<object?> srcSet when dst is HashSet<object?> dstSet:
                    {
                        var members = new List<object?>(srcSet.Count);
                        foreach (var item in srcSet)
                            members.Add(ConvertChild(item, visited, stack));
                        setFills.Add((dstSet, members));
                        break;
                    }

                // List node ➜ List<object?>
                case IList srcList when dst is List<object?> dstList:
                    foreach (var item in srcList)
                        dstList.Add(ConvertChild(item, visited, stack));
                    break;
            }
        }

        if (setFills.Count > 0)
            SetFiller.Fill(
                setFills, new HashSet<object>(visited.Values, ReferenceEqualityComparer.Instance).Contains, budget);
        return top;
    }

    /// <summary>
    ///     Returns the converted counterpart of a child value for <see cref="ToStringKeyDeepNonRecursive" />,
    ///     queueing a container it has not converted yet. A shared container converts to one shared result.
    /// </summary>
    private static object? ConvertChild(
        object? value,
        Dictionary<object, object> visited,
        Stack<(object src, object dst)> stack
    )
    {
        switch (value)
        {
            // Preserve identity for already string-keyed child maps
            case Dictionary<string, object?> stringKeyed:
                if (!visited.ContainsKey(stringKeyed))
                    visited[stringKeyed] = stringKeyed;
                return stringKeyed;
            case IDictionary or HashSet<object?> or IList when visited.TryGetValue(value, out var existing):
                return existing;
            case IDictionary map:
                {
                    var converted = new Dictionary<string, object?>(map.Count);
                    visited[map] = converted;
                    stack.Push((map, converted));
                    return converted;
                }
            case HashSet<object?> set:
                {
                    var converted = new HashSet<object?>(set.Comparer);
                    visited[set] = converted;
                    stack.Push((set, converted));
                    return converted;
                }
            case IList list:
                {
                    var converted = new List<object?>(list.Count);
                    visited[list] = converted;
                    stack.Push((list, converted));
                    return converted;
                }
            default:
                return value;
        }
    }

    /// <summary>
    ///     Converts an object key to a non-null string representation.
    /// </summary>
    /// <param name="key">The key to stringify.</param>
    /// <returns>The key as a string, or an empty string when the key is null.</returns>
    private static string StringifyKey(object? key) => key is null ? string.Empty : ToKeyString(key);
}
