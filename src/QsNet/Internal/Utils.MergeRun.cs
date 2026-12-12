#if NETSTANDARD2_0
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
    ) =>
        new MergeRun(options, activePairs).Run(target, source);

    /// <summary>
    ///     One iterative merge. Each <see cref="MergeFrame" /> on the stack is a container pair whose walk is in
    ///     progress; a nested pair pushes a new frame, and a finished frame hands its result to its parent.
    /// </summary>
    private sealed class MergeRun(DecodeOptions options, HashSet<ContainerPair>? activePairs)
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
                var position = frame.Index++;
                var i = frame.SourceIndices is { } indices ? indices[position] : position;
                var item = sourceList[i];
                if (item is Undefined)
                    continue;

                if (i >= targetList.Count || targetList[i] is Undefined)
                {
                    // Padding a list up to a far index costs that index, so it becomes a sparse one instead,
                    // unless other places share it (a copy of the caller's list), which must see the write.
                    if (i > targetList.Count && targetList is List<object?> dense && !IsInputList(dense))
                        targetList = frame.TargetList = ToSparseList(dense);

                    SetAt(targetList, i, item);
                    continue;
                }

                var targetItem = targetList[i];
                // Two objects merge (a date is one too, though not a container); anything else is appended.
                if (!IsJsObject(targetItem) || !IsJsObject(item))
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

        private object ListResult(MergeFrame frame, IList<object?> targetList)
        {
            if (frame.ResultIsSet)
                return ToSet(targetList);

            if (targetList.Count <= options.ListLimit || CountElements(targetList) <= options.ListLimit)
                return targetList;

            if (options.ThrowOnLimitExceeded)
                throw CreateListLimitExceededException(options.ListLimit);

            return MarkOverflow(ArrayToObject(targetList), targetList.Count - 1);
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
                var sourceValue = frame.SourceValueAt(position);
                if (frame.IntoOverflow)
                {
                    if (MergeIntoOverflowKey(frame, accumulator, key, sourceValue))
                        return;

                    continue;
                }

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

        private static SparseList ToSparseList(List<object?> list)
        {
            var sparse = new SparseList();
            foreach (var item in list)
                sparse.Add(item);
            CopyMetadata(list, sparse);
            return sparse;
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
            if (!parent.IntoOverflow)
                TrackKey(parent, slot!);
        }

        /// <summary>
        ///     Bookkeeping after a source key has been written into the accumulator, like the end of qs's reduce
        ///     callback: overflow and conflict maps track their largest index.
        /// </summary>
        private static void TrackKey(MergeFrame frame, object key)
        {
            var acc = frame.Accumulator!;
            if (frame.SourceIsOverflow && !IsOverflow(acc))
                MarkOverflow(acc, MaxNumericIndex(acc, frame.SourceMaxIndex));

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
                !IsGeneratedIndex(frame.OriginalSource, generatedIndex))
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
            // Only a hole is the absence of a value; null, "", 0 and false are values to merge.
            if (source is Undefined)
            {
                value = target;
                return false;
            }

            if (!IsContainer(source))
            {
                value = MergeScalar(target, source, options);
                return false;
            }

            if (!IsContainer(target))
            {
                value = MergeIntoScalar(target, source!, options);
                return false;
            }

            var pair = new ContainerPair(target!, source!);
            if (activePairs is not null && !activePairs.Add(pair))
            {
                // This pair is already being merged further up: a cycle brought it back.
                value = target;
                return false;
            }

            var frame = CreateFrame(target!, source!, parent, slot, out value);
            if (frame is null)
            {
                activePairs?.Remove(pair);
                return false;
            }

            frame.Tracked = activePairs is not null;
            _stack.Push(frame);
            return true;
        }

        private static MergeFrame? CreateFrame(
            object target,
            object source,
            MergeFrame? parent,
            object? slot,
            out object? value
        )
        {
            value = null;
            if (target is ISet<object?> targetSet && IsListLike(source))
                return CreateSetFrame(targetSet, source, parent, slot, out value);

            if (ArrayLikeOverflowTarget(target, source) is { } overflowTarget)
            {
                var overflowFrame = CreateMapFrame(target, overflowTarget, source, parent, slot);
                overflowFrame.IntoOverflow = true;
                return overflowFrame;
            }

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

        /// <summary>
        ///     An array, or an overflow map that stands for one, merged into another merges as an array (see
        ///     <see cref="MergeIntoOverflowKey" />). Returns the overflow map to merge into, converting a list
        ///     target, or <see langword="null" /> when the pair is not two arrays.
        /// </summary>
        private static Dictionary<object, object?>? ArrayLikeOverflowTarget(object target, object source)
        {
            if (!IsListLike(source))
            {
                if (!IsOverflow(source) || IsConflict(target))
                    return null;

                if (IsListLike(target) && target is not ISet<object?>)
                {
                    var list = AsMutableList(target);
                    var converted = ArrayToObject(list);
                    MarkOverflow(converted, list.Count - 1);
                    return converted;
                }
            }

            return target is IDictionary map && IsOverflow(target) && !IsNamedOverflow(target)
                ? AsMutableMap(map)
                : null;
        }

        // Legacy QsNet set semantics: sets of maps merge position by position, anything else is a union.
        private static MergeFrame? CreateSetFrame(
            ISet<object?> targetSet,
            object source,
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
            foreach (var i in PresentIndices(sourceItems))
                union.Add(AsSetMember(sourceItems[i]));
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
            var elements = CountElements(sourceList);
            var indexKeys = new List<object>(elements);
            var indices = new List<int>(elements);
            foreach (var i in PresentIndices(sourceList))
            {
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

        private static bool AllMapsOrHoles(IList<object?> items)
        {
            foreach (var i in PresentIndices(items))
                if (items[i] is not IDictionary)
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
