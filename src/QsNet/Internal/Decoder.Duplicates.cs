#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using System.Runtime.CompilerServices;
using QsNet.Models;

namespace QsNet.Internal;

// S2333 sees one file at a time; Decoder is split across the Decoder*.cs files.
#pragma warning disable S2333
internal static partial class Decoder
#pragma warning restore S2333
{
    private static object? CopyUnownedOverflow(object? value)
    {
        if (!Utils.IsOverflow(value) || value is not IDictionary overflow)
            return value;

        var copy = new Dictionary<object, object?>(overflow.Count);
        foreach (DictionaryEntry entry in overflow)
            copy[entry.Key] = entry.Value;
        Utils.CopyMetadata(overflow, copy);
        return copy;
    }

    private static bool IsLazyEnumerable(object? value) =>
        value is IEnumerable<object?> and not (ICollection or ICollection<object?> or IReadOnlyCollection<object?>);

    private readonly record struct TrustedListInfo(
        bool InheritsBclContract,
        PropertyInfo? ItemsProperty,
        FieldInfo? InnerListField,
        bool WrappedOnly = false
    );

    private static readonly ConcurrentDictionary<Type, TrustedListInfo> TrustedListTypeCache = new();

    private static TrustedListInfo InspectListType(Type type)
    {
        if (type == typeof(ArrayList) || type == typeof(StringCollection))
            return new TrustedListInfo(true, null, null);

        if (type.IsSealed
            && type.Namespace == "System.Collections.Immutable"
            && type.Assembly.GetName().Name == "System.Collections.Immutable")
            return new TrustedListInfo(true, null, null);

        if (type == typeof(SortedList))
            return new TrustedListInfo(true, null, null, WrappedOnly: true);

        const BindingFlags nonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        // Standard BCL ArrayList and SortedList wrappers/views live as nested types of their owner.
        if (type.DeclaringType == typeof(ArrayList) || type.DeclaringType == typeof(SortedList))
        {
            var field = type.GetField("_list", nonPublicInstance)
                        ?? type.GetField("_baseList", nonPublicInstance)
                        ?? type.GetField("sortedList", nonPublicInstance)
                        ?? type.GetField("_sortedList", nonPublicInstance);
            if (field is not null)
                return new TrustedListInfo(true, null, field);
        }

        if (type.DeclaringType == typeof(OrderedDictionary))
        {
            var field = type.GetField("_objects", nonPublicInstance);
            if (field is not null)
                return new TrustedListInfo(true, null, field);
        }

        if (type.DeclaringType is { IsGenericType: true } declaring)
        {
            var declaringDef = declaring.GetGenericTypeDefinition();
            if (declaringDef == typeof(SortedList<,>))
            {
                var field = type.GetField("_dict", nonPublicInstance);
                if (field is not null)
                    return new TrustedListInfo(true, null, field);
            }

            if (declaring.Assembly == typeof(SortedList<,>).Assembly
                && declaringDef.FullName == "System.Collections.Generic.OrderedDictionary`2")
            {
                var field = type.GetField("_dictionary", nonPublicInstance);
                if (field is not null)
                    return new TrustedListInfo(true, null, field);
            }
        }

        if (type.IsGenericType)
        {
            var topDef = type.GetGenericTypeDefinition();
            if (topDef == typeof(ArraySegment<>))
                return new TrustedListInfo(true, null, null);

            if (topDef == typeof(SortedList<,>)
                || (type.Assembly == typeof(SortedList<,>).Assembly
                    && topDef.FullName == "System.Collections.Generic.OrderedDictionary`2"))
                return new TrustedListInfo(true, null, null, WrappedOnly: true);
        }

        for (var cur = type; cur is not null && cur != typeof(object); cur = cur.BaseType)
        {
            if (!cur.IsGenericType)
                continue;

            var def = cur.GetGenericTypeDefinition();
            var isList = def == typeof(List<>);
            var isWrapper = def == typeof(ReadOnlyCollection<>) || def == typeof(Collection<>);
            if (!isList && !isWrapper)
                continue;

            if (cur != type && !InheritsCountAndEnumerationFrom(type, cur))
                return default;

            var itemsProp = isWrapper
                ? cur.GetProperty("Items", nonPublicInstance)
                : null;
            return new TrustedListInfo(true, itemsProp, null);
        }

        return default;
    }

    private static bool InheritsCountAndEnumerationFrom(Type derivedType, Type bclBaseType)
    {
        foreach (var iface in derivedType.GetInterfaces())
        {
            var isRelevant =
                iface == typeof(ICollection)
                || iface == typeof(IEnumerable)
                || (iface.IsGenericType
                    && (iface.GetGenericTypeDefinition() == typeof(ICollection<>)
                        || iface.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                        || iface.GetGenericTypeDefinition() == typeof(IReadOnlyCollection<>)));
            if (!isRelevant)
                continue;

            var map = derivedType.GetInterfaceMap(iface);
            for (var i = 0; i < map.InterfaceMethods.Length; i++)
            {
                var name = map.InterfaceMethods[i].Name;
                if ((name == "get_Count" || name == "GetEnumerator")
                    && map.TargetMethods[i].DeclaringType != bclBaseType)
                    return false;
            }
        }

        return true;
    }

    private static bool IsTrustedCountCollection(object value)
    {
        var current = value;
        var isWrapped = false;
        while (true)
        {
            if (current is Array)
                return isWrapped || current is not byte[];

            var type = current.GetType();
            if (type == typeof(List<object?>))
                return true;

            var info = TrustedListTypeCache.GetOrAdd(type, InspectListType);
            if (!info.InheritsBclContract || (info.WrappedOnly && !isWrapped))
                return false;

            object? inner;
            if (info.ItemsProperty is not null)
                inner = info.ItemsProperty.GetValue(current);
            else if (info.InnerListField is not null)
                inner = info.InnerListField.GetValue(current);
            else
                return true;

            if (inner is null)
                return false;

            current = inner;
            isWrapped = true;
        }
    }

    private static object? SnapshotLazyEnumerable(
        object? value,
        ref ConditionalWeakTable<object, List<object?>>? lazySnapshots,
        MergeBudget? budget
    )
    {
        // A string is never lazy.
        if (value is string)
            return value;

        if (value is not null && lazySnapshots is not null && lazySnapshots.TryGetValue(value, out var cached))
            return cached;

        if (!IsLazyEnumerable(value))
            return value;

        var items = new List<object?>();
        foreach (var item in (IEnumerable<object?>)value!)
            items.Add(item);
        (lazySnapshots ??= new ConditionalWeakTable<object, List<object?>>()).Add(value!, items);
        budget?.Read(value!, items);
        return items;
    }

    private static object? MaterializeUntrustedCollection(object? value, MergeBudget? budget)
    {
        // A string is kept as it is; it is the usual value, so it skips the checks below.
        if (value is null or string || Utils.IsOverflow(value) || IsTrustedCountCollection(value))
            return value;

        if (value is IEnumerable<object?> items)
        {
            var materialized = new List<object?>();
            foreach (var item in items)
                materialized.Add(item);
            budget?.Read(value, materialized);
            return materialized;
        }

        if (value is IList typed and not byte[])
        {
            var materialized = new List<object?>();
            foreach (var item in typed)
                materialized.Add(item);
            budget?.Read(value, materialized);
            return materialized;
        }

        return value;
    }

    private static object CombineDuplicateValue(
        object? existing,
        object? value,
        bool own,
        DecodeOptions options,
        ref ConditionalWeakTable<object, List<object?>>? lazySnapshots,
        MergeBudget? budget
    )
    {
        var left = own
            ? existing
            : MaterializeUntrustedCollection(SnapshotLazyEnumerable(existing, ref lazySnapshots, budget), budget);
        var right = MaterializeUntrustedCollection(SnapshotLazyEnumerable(value, ref lazySnapshots, budget), budget);
        if (own && left is List<object?> list)
        {
            var before = list.Count;
            if (TryAppend(list, right, options.ListLimit))
            {
                // Appending in place counts the entries of the value, not those of the list it joins.
                budget?.Spend(list.Count - before);
                return list;
            }
        }

        // `CombineWithLimit` mutates a mutable overflow target in place, so copy one that was not created here.
        var target = own ? left : CopyUnownedOverflow(left);
        var combined = Utils.CombineWithLimit(target, right, options);
        budget?.Combined(combined);
        // A map that grows in place reads the value; anything else is built from both.
        budget?.Spend(ReferenceEquals(combined, left) ? JoinedEntries(right) : MergeBudget.SizeOf(combined));
        return combined;
    }

    // The entries a value adds to the list or map it joins: a list is spread, and anything else, such as a map or a
    // byte[], is one entry however much it holds.
    private static long JoinedEntries(object? value) =>
        value is IEnumerable<object?> or IList and not byte[] || Utils.IsOverflow(value) ? MergeBudget.SizeOf(value) : 1;

    /// <summary>
    ///     Rebuilds paired plain and <c>[]</c> spellings in arrival order under whichever spelling appeared first
    ///     (upstream Node <c>qs</c> commit <c>0ca5fa89</c>, without JS-only <c>__proto__</c> substring exclusion
    ///     because QsNet treats all string keys uniformly as data).
    /// </summary>
    private static void FoldBracketSpellings(
        Dictionary<string, object?> obj,
        List<string> logKeys,
        List<object?> logValues,
        DecodeOptions options,
        InputCopier? copier,
        MergeBudget? budget,
        List<(string Key, long At, long Entries)>? combineCounts,
        ref ConditionalWeakTable<object, List<object?>>? lazySnapshots
    )
    {
        var keys = new List<string>(obj.Keys);
        var bases = new List<string>();
        foreach (var key in keys)
        {
            if (key.Length <= 2 || !key.EndsWith("[]", StringComparison.Ordinal))
                continue;

            var baseKey = key.Substring(0, key.Length - 2);
            if (!baseKey.EndsWith("[]", StringComparison.Ordinal) && obj.ContainsKey(baseKey))
                bases.Add(baseKey);
        }

        if (bases.Count == 0)
            return;

        var segmentsOf = new Dictionary<string, List<string>>(keys.Count, StringComparer.Ordinal);
        var root = new KeyTreeNode();
        try
        {
            foreach (var key in keys)
            {
                var segments = SplitKeyIntoSegments(key, options.AllowDots, options.Depth, options.StrictDepth);
                segmentsOf[key] = segments;
                var node = root;
                foreach (var seg in segments)
                {
                    if (!node.Next.TryGetValue(seg, out var child))
                    {
                        child = new KeyTreeNode();
                        node.Next[seg] = child;
                    }

                    node = child;
                    node.Passes++;
                }

                node.Ends++;
            }
        }
        catch (InvalidOperationException)
        {
            // `StrictDepth` throws here; leave keys intact so `ParseKeys` throws in original order.
            return;
        }

        var valsByGroup = new Dictionary<string, List<object?>>(StringComparer.Ordinal);
        foreach (var baseKey in bases)
        {
            var baseSegments = segmentsOf[baseKey];
            var bracketKey = baseKey + "[]";
            var bracketSegments = segmentsOf[bracketKey];
            var foldable = bracketSegments.Count == baseSegments.Count + 1
                           && bracketSegments[baseSegments.Count] == "[]"
                           && !IsBracketedAsciiDigits(baseSegments[baseSegments.Count - 1]);
            var node = root;
            if (foldable)
            {
                for (var s = 0; s < baseSegments.Count; s++)
                {
                    var seg = baseSegments[s];
                    if (seg == "[]" || (s > 0 && node.Ends != 0))
                    {
                        foldable = false;
                        break;
                    }

                    node = node.Next[seg];
                }
            }

            var bracketVal = obj[bracketKey];
            if (foldable && node.Passes == 2 && !ShouldCreateEmptyList(options, bracketVal))
                valsByGroup[baseKey] = [];
        }

        if (valsByGroup.Count == 0)
            return;

        var firstByGroup = new Dictionary<string, string>(valsByGroup.Count, StringComparer.Ordinal);
        var groupOrder = new List<string>(valsByGroup.Count);
        for (var idx = 0; idx < logKeys.Count; idx++)
        {
            var entryKey = logKeys[idx];
            var group = entryKey.EndsWith("[]", StringComparison.Ordinal)
                ? entryKey.Substring(0, entryKey.Length - 2)
                : entryKey;
            if (!valsByGroup.TryGetValue(group, out var groupVals))
                continue;

            if (!firstByGroup.ContainsKey(group))
            {
                firstByGroup[group] = entryKey;
                groupOrder.Add(group);
            }

            groupVals.Add(logValues[idx]);
        }

        // Pass 1: copy all group values through the shared InputCopier before any group grows a shared
        // container in place, and shallow-detach top-level list/overflow operands of isolated groups so an
        // earlier group's shared growth never leaks into a plain-combined group (DEC-12 Option A).
        var plainOriginalByGroup = new bool[groupOrder.Count];
        var allowListGrowthByGroup = new bool[groupOrder.Count];
        for (var g = 0; g < groupOrder.Count; g++)
        {
            var group = groupOrder[g];
            var survivor = firstByGroup[group];
            var vals = valsByGroup[group];
            // Only grow a copier-owned shared container in place when `obj[group]` still holds the exact
            // original first token (neither combined with an earlier plain duplicate nor comma-promoted).
            var plainStillOriginal = survivor == group && ReferenceEquals(obj[group], vals[0]);
            plainOriginalByGroup[g] = plainStillOriginal;
            allowListGrowthByGroup[g] = plainStillOriginal
                                        && options.ListLimit >= 1
                                        && !Utils.IsOverflow(obj[group + "[]"]);
            if (copier is not null)
                for (var v = 0; v < vals.Count; v++)
                    vals[v] = copier.Copy(vals[v]);
        }

        // Folding builds these keys again from their values, so what combining them counted is taken back.
        if (budget is not null && combineCounts is not null)
            foreach (var (key, at, entries) in combineCounts)
                if (valsByGroup.ContainsKey(key.EndsWith("[]", StringComparison.Ordinal)
                        ? key.Substring(0, key.Length - 2)
                        : key))
                    budget.Refund(at, entries);

        // A group that still holds its first plain value can grow that list in place, so the other groups take a
        // copy of it as it was.
        HashSet<object>? growing = null;
        for (var g = 0; g < groupOrder.Count; g++)
            if (plainOriginalByGroup[g] && valsByGroup[groupOrder[g]][0] is List<object?> first)
                (growing ??= new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(first);

        if (growing is not null)
            for (var g = 0; g < groupOrder.Count; g++)
            {
                if (plainOriginalByGroup[g])
                    continue;

                var vals = valsByGroup[groupOrder[g]];
                for (var v = 0; v < vals.Count; v++)
                    if (vals[v] is List<object?> sharedList && growing.Contains(sharedList))
                    {
                        vals[v] = new List<object?>(sharedList);
                        budget?.Spend(sharedList.Count);
                    }
            }

        // Pass 2: fold each group in arrival order.
        for (var g = 0; g < groupOrder.Count; g++)
        {
            var group = groupOrder[g];
            var survivor = firstByGroup[group];
            var otherKey = survivor == group ? group + "[]" : group;
            var plainStillOriginal = plainOriginalByGroup[g];
            var allowListSharedGrowth = allowListGrowthByGroup[g];
            var vals = valsByGroup[group];

            var folded = vals[0];
            var firstOwned = copier is not null
                             && (folded is List<object?> || Utils.IsOverflow(folded))
                             && copier.IsOwned(folded);
            // Whether the first value is grown in place, so its other occurrences need what it held before that.
            var ownFirst = firstOwned && (folded is List<object?> ? allowListSharedGrowth : plainStillOriginal);
            if (ownFirst && folded is List<object?> ownedFirstList)
            {
                List<object?>? selfSnapshot = null;
                for (var v = 1; v < vals.Count; v++)
                    if (ReferenceEquals(vals[v], ownedFirstList))
                    {
                        if (selfSnapshot is null)
                        {
                            selfSnapshot = [.. ownedFirstList];
                            budget?.Spend(selfSnapshot.Count);
                        }

                        vals[v] = selfSnapshot;
                    }
            }
            else if (firstOwned && Utils.IsOverflow(folded) && folded is IDictionary ownedFirstOverflow)
            {
                object? selfSnapshot = null;
                for (var v = 1; v < vals.Count; v++)
                    if (ReferenceEquals(vals[v], ownedFirstOverflow))
                        vals[v] = selfSnapshot ??= CopyUnownedOverflow(ownedFirstOverflow);
            }

            if (allowListSharedGrowth && !options.ThrowOnLimitExceeded && firstOwned && folded is List<object?> ownedList)
            {
                // Grow the shared copier-owned list in place before soft promotion so shared aliases observe
                // the same growth as main's merge-then-promote path (DEC-12 Option A), only when the plain
                // token was uncombined, `a[]` did not overflow independently, and `ListLimit >= 1`.
                for (var v = 1; v < vals.Count; v++)
                {
                    var before = ownedList.Count;
                    if (vals[v] is IEnumerable<object?> items)
                        ownedList.AddRange(items);
                    else
                        ownedList.Add(vals[v]);
                    budget?.Spend(ownedList.Count - before);
                }

                if (ownedList.Count > options.ListLimit)
                {
                    folded = Utils.MarkListOverflow(ownedList);
                    budget?.Spend(ownedList.Count);
                }
            }
            else
            {
                for (var v = 1; v < vals.Count; v++)
                    folded = CombineDuplicateValue(
                        folded,
                        vals[v],
                        own: v > 1 || ownFirst,
                        options,
                        ref lazySnapshots,
                        budget
                    );
            }

            copier?.TrackOwned(folded);
            obj.Remove(otherKey);
            obj[survivor] = folded;
        }
    }

    /// <summary>
    ///     Combines a repeated key's value into the existing one. A list or overflow map this parse created for
    ///     the key by an earlier combine is grown in place while it stays within
    ///     <see cref="DecodeOptions.ListLimit" /> (copying a list for every repeat would make a key repeated
    ///     <c>n</c> times cost <c>O(n²)</c>); everything else, including the step past the limit and any borrowed
    ///     overflow map, takes <see cref="Utils.CombineWithLimit" /> on an owned target.
    /// </summary>
    internal static object CombineDuplicate(
        string key,
        object? existing,
        object? value,
        DecodeOptions options,
        ref Dictionary<string, object>? ownedContainers,
        MergeBudget? budget = null
    )
    {
        ConditionalWeakTable<object, List<object?>>? lazySnapshots = null;
        return CombineDuplicate(key, existing, value, options, ref ownedContainers, ref lazySnapshots, budget);
    }

    private static object CombineDuplicate(
        string key,
        object? existing,
        object? value,
        DecodeOptions options,
        ref Dictionary<string, object>? ownedContainers,
        ref ConditionalWeakTable<object, List<object?>>? lazySnapshots,
        MergeBudget? budget
    )
    {
        var own = existing is not null
                  && ownedContainers is not null
                  && ownedContainers.TryGetValue(key, out var owned)
                  && ReferenceEquals(owned, existing);

        var combined = CombineDuplicateValue(existing, value, own, options, ref lazySnapshots, budget);
        // Grown in place, so the key owns it already.
        if (own && ReferenceEquals(combined, existing))
            return combined;
        if (combined is List<object?> || Utils.IsOverflow(combined))
            (ownedContainers ??= new Dictionary<string, object>(StringComparer.Ordinal))[key] = combined;
        else
            ownedContainers?.Remove(key);
        return combined;
    }

    /// <summary>
    ///     Appends <paramref name="value" /> to <paramref name="list" /> as <see cref="Utils.CombineWithLimit" />
    ///     would: a known-consistent BCL list or array is spread one level, anything else that is not a sequence
    ///     or overflow map is appended as one element. Returns <see langword="false" />, leaving the list alone,
    ///     when the result would pass the limit or the value needs the general path.
    /// </summary>
    private static bool TryAppend(List<object?> list, object? value, int limit)
    {
        // The usual value: one element, if the list has room for it.
        if (value is string)
        {
            if (list.Count >= limit)
                return false;
            list.Add(value);
            return true;
        }

        if (value is List<object?> exactList && exactList.GetType() == typeof(List<object?>))
        {
            if (list.Count > limit - exactList.Count)
                return false;
            list.AddRange(exactList);
            return true;
        }

        if (value is Array arr and not byte[])
        {
            if (list.Count > limit - arr.Length)
                return false;
            foreach (var item in arr)
                list.Add(item);
            return true;
        }

        if (value is IList typed and not byte[] && IsTrustedCountCollection(typed))
        {
            if (list.Count > limit - typed.Count)
                return false;
            foreach (var item in typed)
                list.Add(item);
            return true;
        }

        if (value is IEnumerable<object?> sequence)
        {
            // Such as an ArraySegment<T> or an ImmutableHashSet<T>, which are trusted but no IList.
            if (!IsTrustedCountCollection(value) || list.Count > limit - MergeBudget.SizeOf(value))
                return false;
            foreach (var item in sequence)
                list.Add(item);
            return true;
        }

        if (value is IList and not byte[])
            return false;

        if (list.Count >= limit || Utils.IsOverflow(value))
            return false;
        list.Add(value);
        return true;
    }

    /// <summary>Whether reading <paramref name="value" /> runs no caller code.</summary>
    internal static bool IsStandardCollection(object value)
    {
        if (value is not IList && value.GetType() is { IsGenericType: true } type)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Dictionary<,>) || definition == typeof(HashSet<>))
                return true;
        }

        // Not every such list is an IList: an ArraySegment<T> and the values of a SortedList<TKey, TValue> are not.
        return IsTrustedCountCollection(value);
    }
}
