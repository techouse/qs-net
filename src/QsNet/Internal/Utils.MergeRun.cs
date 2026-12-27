#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using QsNet.Models;

namespace QsNet.Internal;

// S2333 sees one file at a time; Utils is split across Utils.cs, Utils.Merge.cs and Utils.MergeRun.cs.
#pragma warning disable S2333
internal static partial class Utils
#pragma warning restore S2333
{
    /// <summary>
    ///     Merges <paramref name="source" /> into <paramref name="target" /> like qs <c>utils.merge</c>,
    ///     updating containers in place. Implemented iteratively to avoid stack overflows on deep structures.
    /// </summary>
    /// <param name="target">The target object to merge into.</param>
    /// <param name="source">The source object to merge from.</param>
    /// <param name="options">Optional decode options for merging behavior.</param>
    /// <returns>The merged object.</returns>
    internal static object? Merge(object? target, object? source, DecodeOptions? options = null) =>
        Merge(target, source, options ?? new DecodeOptions(), null);

    /// <summary>
    ///     Merges <paramref name="source" /> into <paramref name="target" />, skipping container pairs that are
    ///     already in <paramref name="activePairs" /> (Decision D6) when it is provided.
    /// </summary>
    internal static object? Merge(
        object? target,
        object? source,
        DecodeOptions options,
        HashSet<ContainerPair>? activePairs
    )
    {
        Dictionary<List<object?>, SparseList>? unused = null;
        return new MergeRun(options, activePairs, ref unused, false).Run(target, source, out _);
    }

    /// <summary>
    ///     Merges <paramref name="source" /> into <paramref name="target" /> while recording any dense list
    ///     promoted to an origin-backed <see cref="SparseList" /> in <paramref name="promotedLists" /> so all
    ///     live aliases stay coherent through merging and compaction.
    /// </summary>
    internal static object? Merge(
        object? target,
        object? source,
        DecodeOptions options,
        HashSet<ContainerPair>? activePairs,
        ref Dictionary<List<object?>, SparseList>? promotedLists,
        MergeBudget? budget = null
    )
    {
        var result = new MergeRun(options, activePairs, ref promotedLists, true, budget)
            .Run(target, source, out var updatedPromoted);
        promotedLists = updatedPromoted;
        return result;
    }

    /// <summary>
    ///     One iterative merge. Each <see cref="MergeFrame" /> on the stack is a container pair whose walk is in
    ///     progress; a nested pair pushes a new frame, and a finished frame hands its result to its parent.
    /// </summary>
    private sealed class MergeRun(
        DecodeOptions options,
        HashSet<ContainerPair>? activePairs,
        ref Dictionary<List<object?>, SparseList>? promotedLists,
        bool trackPromotions,
        MergeBudget? budget = null
    )
    {
        private const int MaxPostCycleMerges = 65_536;
        private readonly Stack<MergeFrame> _stack = new();
        private Dictionary<List<object?>, SparseList>? _promoted = promotedLists;
        private Dictionary<object, object>? _conversionOrigins;
        private bool _sawCycle;
        private int _postCycleMerges;
        private object? _result;

        public object? Run(
            object? target,
            object? source,
            out Dictionary<List<object?>, SparseList>? updatedPromoted
        )
        {
            if (!TryPush(target, source, null, null, out var immediate))
            {
                updatedPromoted = _promoted;
                return immediate;
            }

            while (_stack.Count > 0)
            {
                var frame = _stack.Peek();
                UsePromotedLists(frame);
                if (frame.TargetList is not null)
                    WalkList(frame);
                else
                    WalkMap(frame);
            }

            updatedPromoted = _promoted;
            return _result;
        }

        private object? Resolve(object? value) => ResolvePromoted(value, _promoted);

        // A merge that builds a list or map from another one copies its entries, however small the source is.
        private void CountCopy(object? result, object? from)
        {
            if (budget is null || ReferenceEquals(result, from) || !IsContainer(result))
                return;

            var entries = MergeBudget.SizeOf(result);
            if (IsContainer(from))
                budget.SizeSequence(from!, entries);
            // A set holds once what the default comparer takes for equal, so the set it was made from can have more.
            if (from is ISet<object?>)
                entries = Math.Max(entries, MergeBudget.SizeOf(from));
            budget.Spend(entries);
        }

        // A nested merge can promote a list that an outer frame walks. That frame takes the sparse list when it
        // is next used, so a promotion does not have to search the whole stack.
        private void UsePromotedLists(MergeFrame frame)
        {
            frame.TargetList = (IList<object?>?)Resolve(frame.TargetList);
            frame.SourceList = (IList<object?>?)Resolve(frame.SourceList);
        }

        private object Canonical(object value)
        {
            var current = value is SparseList { Origin: { } origin } ? origin : value;
            if (_conversionOrigins is not null)
                while (_conversionOrigins.TryGetValue(current, out var parent))
                    current = parent;
            return current;
        }

        private void RecordConversion(object converted, object canonicalOrigin)
        {
            if (activePairs is not null && !ReferenceEquals(converted, canonicalOrigin))
                (_conversionOrigins ??= new Dictionary<object, object>(ReferenceEqualityComparer.Instance))[converted] =
                    canonicalOrigin;
        }

        private SparseList PromoteList(List<object?> dense, bool keepOrigin)
        {
            budget?.Spend(dense.Count);
            var sparse = ToSparseList(dense, keepOrigin ? dense : null);
            if (keepOrigin)
                (_promoted ??= new Dictionary<List<object?>, SparseList>(ReferenceEqualityComparer.Instance))[dense] =
                    sparse;

            return sparse;
        }

        // qs `source.forEach` for a list merged into a list.
        private void WalkList(MergeFrame frame)
        {
            var targetList = frame.TargetList!;
            var sourceList = frame.SourceList!;
            while (frame.Index < frame.SourceCount)
            {
                var position = frame.Index++;
                long i = frame.SourceIndices is { } indices ? indices[position] : position;
                var item = Resolve(GetListItem(sourceList, i));
                if (item is Undefined)
                    continue;

                var targetLength = LogicalLengthOf(targetList);
                if (i >= targetLength || GetListItem(targetList, i) is Undefined)
                {
                    // Padding a list up to a far index costs that index, so promote it to a sparse list.
                    // Keeping its dense origin links every live alias (maps, lists, sets, cycles) to the
                    // same list during merging and in-place compaction.
                    if (i > targetLength && targetList is List<object?> dense)
                    {
                        targetList = PromoteList(dense, trackPromotions && !frame.ResultIsSet);
                        frame.TargetList = targetList;
                    }

                    SetAt(targetList, i, item);
                    continue;
                }

                var targetItem = Resolve(GetListItem(targetList, i));
                // Two objects merge (a date is one too, though not a container); anything else is appended.
                if (!IsJsObject(targetItem) || !IsJsObject(item))
                {
                    targetList.Add(item);
                    continue;
                }

                if (TryPush(targetItem, item, frame, i, out var merged))
                    return;

                targetList = frame.TargetList!;
                sourceList = frame.SourceList!;
                SetAt(targetList, i, merged);
            }

            Finish(frame);
            var result = ListResult(frame, targetList);
            CountCopy(result, targetList);
            Deliver(frame.Parent, frame.Slot, result);
        }

        private object ListResult(MergeFrame frame, IList<object?> targetList)
        {
            if (frame.ResultIsSet)
            {
                var set = ToSet(targetList, ref _promoted, trackPromotions);
                RecordConversion(set, frame.OriginalTarget);
                return set;
            }

            var targetLength = LogicalLengthOf(targetList);
            if (targetLength <= options.ListLimit || CountElements(targetList) <= options.ListLimit)
                return targetList;

            if (options.ThrowOnLimitExceeded)
                throw CreateListLimitExceededException(options.ListLimit);

            var overflow = MarkOverflow(ArrayToObject(targetList), targetLength - 1);
            RecordConversion(overflow, frame.OriginalTarget);
            return overflow;
        }

        // qs `Object.keys(source).reduce` for a map or list merged into a map, or `mergeIntoOverflow`.
        private void WalkMap(MergeFrame frame)
        {
            var accumulator = frame.Accumulator!;
            var keys = frame.SourceKeys!;
            while (frame.Index < keys.Count)
            {
                var position = frame.Index++;
                var key = keys[position];
                // Read the value now, not when the walk started: an earlier nested merge may have updated it
                // when the source is aliased elsewhere in the tree (qs reads source[key] in its reduce).
                var sourceValue = Resolve(frame.SourceValueAt(position));
                if (frame.IntoOverflow)
                {
                    if (MergeIntoOverflowKey(frame, accumulator, key, sourceValue))
                        return;

                    continue;
                }

                if (accumulator.TryGetValue(key, out var existing))
                {
                    existing = Resolve(existing);
                    if (TryPush(existing, sourceValue, frame, key, out var merged))
                        return;

                    accumulator[key] = merged;
                }
                else
                    accumulator[key] = sourceValue;

                TrackKey(frame, key);
            }

            Finish(frame);
            Deliver(frame.Parent, frame.Slot, accumulator);
        }

        /// <summary>
        ///     One key of qs <c>mergeIntoOverflow</c>: a free index takes the value, two objects at the same index
        ///     merge, and any other value at a taken index is appended after the highest one. Returns
        ///     <see langword="true" /> when a nested merge pushed a frame.
        /// </summary>
        private bool MergeIntoOverflowKey(MergeFrame frame, Dictionary<object, object?> overflow, object key, object? item)
        {
            if (!overflow.TryGetValue(key, out var targetItem))
            {
                overflow[key] = item;
                if (!TrackOverflowKey(frame, overflow, key))
                    MarkNamedOverflow(overflow);
                return false;
            }

            targetItem = Resolve(targetItem);
            if (!IsJsObject(targetItem) || !IsJsObject(item))
            {
                AppendOverflow(overflow, item);
                return false;
            }

            if (TryPush(targetItem, item, frame, key, out var merged))
                return true;

            overflow[key] = merged;
            return false;
        }

        private static SparseList ToSparseList(List<object?> list, List<object?>? origin)
        {
            var sparse = new SparseList(origin);
            foreach (var item in list)
                sparse.Add(item);
            CopyMetadata(list, sparse);
            return sparse;
        }

        private void Finish(MergeFrame frame)
        {
            _stack.Pop();
            if (frame.Tracked)
                activePairs!.Remove(new ContainerPair(frame.TrackedTarget!, frame.TrackedSource!));
        }

        private void Deliver(MergeFrame? parent, object? slot, object? value)
        {
            if (parent is null)
            {
                _result = value;
                return;
            }

            if (parent.TargetList is { } list)
            {
                SetAt((IList<object?>)Resolve(list)!, (long)slot!, value);
                return;
            }

            parent.Accumulator![slot!] = value;
            if (!parent.IntoOverflow)
                TrackKey(parent, slot!);
        }

        /// <summary>
        ///     Bookkeeping after a source key has been written into the accumulator, like the end of qs's reduce
        ///     callback: overflow and conflict maps track their largest index.
        /// </summary>
        private void TrackKey(MergeFrame frame, object key)
        {
            var acc = frame.Accumulator!;
            if (frame.SourceIsOverflow && !IsOverflow(acc))
            {
                // Finding the largest index scans the map, once.
                budget?.Spend(acc.Count);
                MarkOverflow(acc, MaxNumericIndex(acc, frame.SourceMaxIndex));
            }

            if (IsOverflow(acc))
            {
                // An object merged into an overflow map makes it an object past the limit.
                MarkNamedOverflow(acc);
                TrackOverflowKey(frame, acc, key);
            }

            if (IsConflict(acc) && TryParseCanonicalIndex(key, out var conflictIndex) &&
                conflictIndex > GetConflictIndex(acc))
                MarkConflict(acc, conflictIndex);
        }

        /// <summary>
        ///     Tracks the largest index of an overflow map after <paramref name="key" /> was written. Returns
        ///     <see langword="false" /> when the key is not an index.
        /// </summary>
        private static bool TrackOverflowKey(MergeFrame frame, Dictionary<object, object?> acc, object key)
        {
            if (TryParseCanonicalIndex(key, out var overflowIndex))
            {
                if (overflowIndex > GetOverflowMaxIndex(acc))
                    MarkOverflow(acc, overflowIndex);
                return true;
            }

            if (!frame.SourceIsOverflow || key is not string generatedKey ||
                !TryParseDecimalIndex(generatedKey, 19, out var generatedIndex) ||
                !IsGeneratedIndex(frame.SourceMap!, generatedIndex))
                return false;

            // An index generated past 2^53 - 1 keeps its provenance in the target, so later shifts move it.
            RecordGeneratedIndex(acc, generatedIndex);
            if (generatedIndex > GetOverflowMaxIndex(acc))
                MarkOverflow(acc, generatedIndex);
            return true;
        }

        /// <summary>
        ///     Merges what needs no walk and returns <see langword="false" /> with the result, or pushes a frame
        ///     for a container pair and returns <see langword="true" />.
        /// </summary>
        private bool TryPush(object? target, object? source, MergeFrame? parent, object? slot, out object? value)
        {
            value = null;
            target = Resolve(target);
            source = Resolve(source);
            // Only a hole is the absence of a value; null, "", 0 and false are values to merge.
            if (source is Undefined)
            {
                value = target;
                return false;
            }

            if (!IsContainer(source))
            {
                value = MergeScalar(target, source, options);
                CountCopy(value, target);
                if (IsContainer(target) && IsContainer(value) && !ReferenceEquals(target, value))
                    RecordConversion(value!, Canonical(target!));
                return false;
            }

            if (!IsContainer(target))
            {
                value = MergeIntoScalar(target, source!, options);
                CountCopy(value, source);
                return false;
            }

            var canonicalTarget = Canonical(target!);
            var canonicalSource = Canonical(source!);
            var pair = new ContainerPair(canonicalTarget, canonicalSource);
            if (activePairs is not null && !activePairs.Add(pair))
            {
                // This pair is already being merged further up: a cycle brought it back.
                _sawCycle = true;
                value = target;
                return false;
            }

            if (_sawCycle && ++_postCycleMerges > MaxPostCycleMerges)
            {
                activePairs?.Remove(pair);
                throw new InvalidOperationException("Cyclic merge expansion limit exceeded.");
            }

            var frame = CreateFrame(target!, source!, canonicalTarget, canonicalSource, parent, slot, out value);
            // The size takes what was read here before anything is counted against it.
            if (frame is not null)
            {
                if (frame.SourceList is { } read)
                    budget?.SizeSequence(source!, read.Count);
                CountCopy((object?)frame.Accumulator ?? frame.TargetList, target);
            }

            // One for the merge itself, and the entries it walks. A set union has no walk: count the new set.
            budget?.Spend(1 + (frame?.WalkLength ?? MergeBudget.SizeOf(value)));

            if (frame is null)
            {
                activePairs?.Remove(pair);
                return false;
            }

            if (activePairs is not null)
            {
                frame.Tracked = true;
                frame.TrackedTarget = canonicalTarget;
                frame.TrackedSource = canonicalSource;
            }
            _stack.Push(frame);
            return true;
        }

        private MergeFrame? CreateFrame(
            object target,
            object source,
            object canonicalTarget,
            object canonicalSource,
            MergeFrame? parent,
            object? slot,
            out object? value
        )
        {
            value = null;
            if (target is ISet<object?> targetSet && IsListLike(source))
                return CreateSetFrame(targetSet, source, canonicalTarget, canonicalSource, parent, slot, out value);

            if (ArrayLikeOverflowTarget(target, source, canonicalTarget) is { } overflowTarget)
            {
                var overflowFrame = CreateMapFrame(canonicalTarget, overflowTarget, source, canonicalSource, parent, slot);
                overflowFrame.IntoOverflow = true;
                return overflowFrame;
            }

            if (!IsListLike(target))
                return CreateMapFrame(canonicalTarget, AsMutableMap((IDictionary)target), source, canonicalSource, parent, slot);

            var targetList = AsMutableList(target);
            if (IsListLike(source))
                return MergeFrame.ForLists(canonicalTarget, canonicalSource, targetList, AsReadOnlyList(source), parent, slot);

            var mergeTarget = ArrayToObject(targetList);
            RecordConversion(mergeTarget, canonicalTarget);
            // The list may have grown past its last conflict, so continue after its last index.
            if (IsConflict(target))
                MarkConflict(mergeTarget, LogicalLengthOf(targetList) - 1);
            return CreateMapFrame(canonicalTarget, mergeTarget, source, canonicalSource, parent, slot);
        }

        /// <summary>
        ///     An array, or an overflow map that stands for one, merged into another merges as an array (see
        ///     <see cref="MergeIntoOverflowKey" />). Returns the overflow map to merge into, converting a list
        ///     target, or <see langword="null" /> when the pair is not two arrays.
        /// </summary>
        private Dictionary<object, object?>? ArrayLikeOverflowTarget(object target, object source, object canonicalTarget)
        {
            if (!IsListLike(source))
            {
                if (!IsOverflow(source) || IsConflict(target))
                    return null;

                if (IsListLike(target) && target is not ISet<object?>)
                {
                    var list = AsMutableList(target);
                    var converted = ArrayToObject(list);
                    MarkOverflow(converted, LogicalLengthOf(list) - 1);
                    RecordConversion(converted, canonicalTarget);
                    return converted;
                }
            }

            return target is IDictionary map && IsOverflow(target) && !IsNamedOverflow(target)
                ? AsMutableMap(map)
                : null;
        }

        // Legacy QsNet set semantics: sets of maps merge position by position, anything else is a union.
        private MergeFrame? CreateSetFrame(
            ISet<object?> targetSet,
            object source,
            object canonicalTarget,
            object canonicalSource,
            MergeFrame? parent,
            object? slot,
            out object? value
        )
        {
            var sourceItems = AsReadOnlyList(source);
            if (AllMapsOrUndefined(targetSet) && AllMapsOrHoles(sourceItems))
            {
                value = null;
                var frame = MergeFrame.ForLists(
                    canonicalTarget,
                    canonicalSource,
                    MaterializeList(targetSet),
                    sourceItems,
                    parent,
                    slot
                );
                frame.ResultIsSet = true;
                return frame;
            }

            // The union can be much smaller than the source it walks, so count that here.
            budget?.SizeSequence(source, sourceItems.Count);
            budget?.Spend(MergeBudget.SizeOf(sourceItems));
            var union = ToSet(MaterializeList(targetSet), ref _promoted, trackPromotions);
            foreach (var i in PresentIndices(sourceItems))
                union.Add(AsSetMember(Resolve(GetListItem(sourceItems, i)), ref _promoted, trackPromotions));
            // It can be smaller than the target too, as it holds once what the default comparer takes for equal.
            budget?.Spend(Math.Max(0, targetSet.Count - union.Count));
            RecordConversion(union, canonicalTarget);
            value = union;
            return null;
        }

        private static MergeFrame CreateMapFrame(
            object originalTarget,
            Dictionary<object, object?> accumulator,
            object source,
            object originalSource,
            MergeFrame? parent,
            object? slot
        )
        {
            if (source is IDictionary sourceMap)
            {
                // Object.keys() order, so aliased values are read at the same point of the walk as in qs.
                var keys = InJavaScriptKeyOrder(sourceMap.Keys);
                return MergeFrame.ForMap(originalTarget, originalSource, sourceMap, accumulator, keys, parent, slot);
            }

            // Object.keys() of a JavaScript array: the indices of its elements, skipping holes.
            var sourceList = AsReadOnlyList(source);
            var elements = CountElements(sourceList);
            var indexKeys = new List<object>(elements);
            var indices = new List<long>(elements);
            foreach (var i in PresentIndices(sourceList))
            {
                indexKeys.Add(IndexKey(i));
                indices.Add(i);
            }

            return MergeFrame.ForListIntoMap(
                originalTarget,
                originalSource,
                sourceList,
                accumulator,
                indexKeys,
                indices,
                parent,
                slot
            );
        }

        private static bool AllMapsOrHoles(IList<object?> items)
        {
            foreach (var i in PresentIndices(items))
                if (GetListItem(items, i) is not IDictionary)
                    return false;
            return true;
        }

        private static bool AllMapsOrUndefined(IEnumerable items)
        {
            foreach (var item in items)
                if (item is not IDictionary and not Undefined)
                    return false;
            return true;
        }
    }
}
