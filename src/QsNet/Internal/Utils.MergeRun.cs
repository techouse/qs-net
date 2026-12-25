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
    ///     already in <paramref name="activePairs" /> (Decision D6) when it is provided, and counting what it visits
    ///     against <paramref name="budget" /> when that is provided.
    /// </summary>
    internal static object? Merge(
        object? target,
        object? source,
        DecodeOptions options,
        HashSet<ContainerPair>? activePairs,
        MergeBudget? budget = null
    ) =>
        new MergeRun(options, activePairs, budget).Run(target, source);

    /// <summary>
    ///     One iterative merge. Each <see cref="MergeFrame" /> on the stack is a container pair whose walk is in
    ///     progress; a nested pair pushes a new frame, and a finished frame hands its result to its parent.
    /// </summary>
    private sealed class MergeRun(DecodeOptions options, HashSet<ContainerPair>? activePairs, MergeBudget? budget)
    {
        private readonly Stack<MergeFrame> _stack = new();
        private object? _result;

        public object? Run(object? target, object? source)
        {
            if (!TryPush(target, source, null, null, out var immediate))
                return immediate;

            while (_stack.Count > 0)
            {
                var frame = _stack.Peek();
                if (frame.TargetList is not null)
                    WalkList(frame);
                else
                    WalkMap(frame);
            }

            return _result;
        }

        // qs `source.forEach` for a list merged into a list.
        private void WalkList(MergeFrame frame)
        {
            var targetList = frame.TargetList!;
            var sourceList = frame.SourceList!;
            while (frame.Index < frame.SourceCount)
            {
                var i = frame.Index++;
                var item = sourceList[i];
                if (item is Undefined)
                    continue;

                if (i >= targetList.Count || targetList[i] is Undefined)
                {
                    SetAt(targetList, i, item);
                    continue;
                }

                var targetItem = targetList[i];
                if (!IsContainer(targetItem) || !IsContainer(item))
                {
                    targetList.Add(item);
                    continue;
                }

                if (TryPush(targetItem, item, frame, i, out var merged))
                    return;

                targetList[i] = merged;
            }

            Finish(frame);
            Deliver(frame.Parent, frame.Slot, ListResult(frame, targetList));
        }

        private object ListResult(MergeFrame frame, List<object?> targetList)
        {
            if (frame.ResultIsSet)
            {
                budget?.Spend(targetList.Count);
                return ToSet(targetList);
            }

            if (!HasMoreElementsThan(targetList, options.ListLimit))
                return targetList;

            // A map built from the list reads all of it.
            budget?.Spend(targetList.Count);

            if (options.ThrowOnLimitExceeded)
                throw CreateListLimitExceededException(options.ListLimit);

            return MarkOverflow(ArrayToObject(targetList), targetList.Count - 1);
        }

        // qs `Object.keys(source).reduce` for a map or list merged into a map.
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
                var sourceValue = frame.SourceValueAt(position);
                if (accumulator.TryGetValue(key, out var existing))
                {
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

        private void Finish(MergeFrame frame)
        {
            _stack.Pop();
            if (frame.Tracked)
                activePairs!.Remove(new ContainerPair(frame.OriginalTarget, frame.OriginalSource));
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
                list[(int)slot!] = value;
                return;
            }

            parent.Accumulator![slot!] = value;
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
                // Finding the largest index scans the map.
                budget?.Spend(acc.Count);
                MarkOverflow(acc, MaxNumericIndex(acc, frame.SourceMaxIndex));
            }

            if (IsOverflow(acc))
                TrackOverflowKey(frame, acc, key);

            if (IsConflict(acc) && TryParseCanonicalIndex(key, out var conflictIndex) &&
                conflictIndex > GetConflictIndex(acc))
                MarkConflict(acc, conflictIndex);
        }

        private static void TrackOverflowKey(MergeFrame frame, Dictionary<object, object?> acc, object key)
        {
            if (TryParseCanonicalIndex(key, out var overflowIndex))
            {
                if (overflowIndex > GetOverflowMaxIndex(acc))
                    MarkOverflow(acc, overflowIndex);
                return;
            }

            if (!frame.SourceIsOverflow || key is not string generatedKey ||
                !TryParseDecimalIndex(generatedKey, 19, out var generatedIndex) ||
                !IsGeneratedIndex(frame.OriginalSource, generatedIndex))
                return;

            // An index generated past 2^53 - 1 keeps its provenance in the target, so later shifts move it.
            RecordGeneratedIndex(acc, generatedIndex);
            if (generatedIndex > GetOverflowMaxIndex(acc))
                MarkOverflow(acc, generatedIndex);
        }

        /// <summary>
        ///     Merges what needs no walk and returns <see langword="false" /> with the result, or pushes a frame
        ///     for a container pair and returns <see langword="true" />.
        /// </summary>
        private bool TryPush(object? target, object? source, MergeFrame? parent, object? slot, out object? value)
        {
            value = null;
            if (IsFalsy(source))
            {
                value = target;
                return false;
            }

            if (!IsContainer(source))
            {
                value = MergeScalar(target, source!, options, budget);
                return false;
            }

            if (!IsContainer(target))
            {
                value = MergeIntoScalar(target, source!, options, budget);
                return false;
            }

            var pair = new ContainerPair(target!, source!);
            if (activePairs is not null && !activePairs.Add(pair))
            {
                // This pair is already being merged further up: a cycle brought it back.
                value = target;
                return false;
            }

            var frame = CreateFrame(target!, source!, parent, slot, out value, out var unionRead);
            if (budget is not null)
                CountMerge(target!, source!, frame, value, unionRead);

            if (frame is null)
            {
                activePairs?.Remove(pair);
                return false;
            }

            frame.Tracked = activePairs is not null;
            _stack.Push(frame);
            return true;
        }

        // One for the merge and the entries it walks, and a target it had to copy. A set union has no walk: count
        // the entries it read of the source, and the larger of its target and itself, as it holds once what the
        // default comparer takes for equal. A sequence that is no collection says its length only once it is read,
        // so what was read of one here is added to the size.
        private void CountMerge(object target, object source, MergeFrame? frame, object? union, int unionRead)
        {
            if (frame is null)
            {
                budget!.SizeRead(source, unionRead);
                budget.Spend(1 + unionRead + Math.Max(MergeBudget.SizeOf(target), MergeBudget.SizeOf(union)));
                return;
            }

            var copy = (object?)frame.TargetList ?? frame.Accumulator!;
            if (frame.SourceList is { } read)
                budget!.SizeRead(source, read.Count);
            if (!ReferenceEquals(copy, target))
                budget!.SizeRead(target, MergeBudget.SizeOf(copy));

            var walked = frame.WalkLength;
            budget!.Spend(1 + walked);
            if (frame.SourceList is { } list)
                budget.Holes(list, list.Count - walked);
            if (!ReferenceEquals(copy, target))
                budget.Spend(MergeBudget.SizeOf(copy));
        }

        private static MergeFrame? CreateFrame(
            object target,
            object source,
            MergeFrame? parent,
            object? slot,
            out object? value,
            out int unionRead
        )
        {
            value = null;
            unionRead = 0;
            if (target is ISet<object?> targetSet && IsListLike(source))
                return CreateSetFrame(targetSet, source, parent, slot, out value, out unionRead);

            if (!IsListLike(target))
                return CreateMapFrame(target, AsMutableMap((IDictionary)target), source, parent, slot);

            var targetList = AsMutableList(target);
            if (IsListLike(source))
                return MergeFrame.ForLists(target, source, targetList, AsReadOnlyList(source), parent, slot);

            var mergeTarget = ArrayToObject(targetList);
            // The list may have grown past its last conflict, so continue after its last index.
            if (IsConflict(target))
                MarkConflict(mergeTarget, targetList.Count - 1);
            return CreateMapFrame(target, mergeTarget, source, parent, slot);
        }

        // Legacy QsNet set semantics: sets of maps merge position by position, anything else is a union.
        private static MergeFrame? CreateSetFrame(
            ISet<object?> targetSet,
            object source,
            MergeFrame? parent,
            object? slot,
            out object? value,
            out int unionRead
        )
        {
            var sourceItems = AsReadOnlyList(source);
            unionRead = 0;
            if (AllMapsOrUndefined(targetSet) && AllMapsOrUndefined(sourceItems))
            {
                value = null;
                var frame = MergeFrame.ForLists(
                    targetSet,
                    source,
                    MaterializeList(targetSet),
                    sourceItems,
                    parent,
                    slot
                );
                frame.ResultIsSet = true;
                return frame;
            }

            var union = ToSet(MaterializeList(targetSet));
            unionRead = sourceItems.Count;
            foreach (var item in sourceItems)
                if (item is not Undefined)
                    union.Add(item);
            value = union;
            return null;
        }

        private static MergeFrame CreateMapFrame(
            object originalTarget,
            Dictionary<object, object?> accumulator,
            object source,
            MergeFrame? parent,
            object? slot
        )
        {
            if (source is IDictionary sourceMap)
            {
                // Object.keys() order, so aliased values are read at the same point of the walk as in qs.
                var keys = InJavaScriptKeyOrder(sourceMap.Keys);
                return MergeFrame.ForMap(originalTarget, sourceMap, accumulator, keys, parent, slot);
            }

            // Object.keys() of a JavaScript array: the indices of its elements, skipping holes.
            var sourceList = AsReadOnlyList(source);
            var indexKeys = new List<object>(sourceList.Count);
            var indices = new List<int>(sourceList.Count);
            for (var i = 0; i < sourceList.Count; i++)
            {
                if (sourceList[i] is Undefined)
                    continue;

                indexKeys.Add(IndexKey(i));
                indices.Add(i);
            }

            return MergeFrame.ForListIntoMap(
                originalTarget,
                source,
                sourceList,
                accumulator,
                indexKeys,
                indices,
                parent,
                slot
            );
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
