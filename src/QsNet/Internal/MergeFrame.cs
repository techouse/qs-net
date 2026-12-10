#if NETSTANDARD2_0
using System.Collections.Generic;
#endif

namespace QsNet.Internal;

/// <summary>
///     Mutable frame used by <c>Utils.Merge</c> to merge two containers without recursion.
///     A frame either walks a source list into a target list (qs <c>source.forEach</c>) or walks the
///     keys of a source map or list into a target map (qs <c>Object.keys(source).reduce</c>).
/// </summary>
internal sealed class MergeFrame
{
    private MergeFrame(object originalTarget, object originalSource, MergeFrame? parent, object? slot)
    {
        OriginalTarget = originalTarget;
        OriginalSource = originalSource;
        Parent = parent;
        Slot = slot;
    }

    /// <summary>The target as passed to merge, used for the active-pair cycle guard.</summary>
    public object OriginalTarget { get; }

    /// <summary>The source as passed to merge, used for the active-pair cycle guard.</summary>
    public object OriginalSource { get; }

    /// <summary>The frame that receives this frame's result, or <see langword="null" /> for the root merge.</summary>
    public MergeFrame? Parent { get; }

    /// <summary>The list index (<see cref="int" />) or map key that receives this frame's result in its parent.</summary>
    public object? Slot { get; }

    /// <summary>Target list for list-into-list merges.</summary>
    public List<object?>? TargetList { get; private set; }

    /// <summary>Source items for list-into-list merges.</summary>
    public IList<object?>? SourceList { get; private set; }

    /// <summary>Number of source items to visit, fixed when the walk starts.</summary>
    public int SourceCount { get; private set; }

    /// <summary>Next source position to visit.</summary>
    public int Index { get; set; }

    /// <summary>Target map for map merges.</summary>
    public Dictionary<object, object?>? Accumulator { get; private set; }

    /// <summary>Snapshot of the source entries for map merges.</summary>
    public List<KeyValuePair<object, object?>>? SourceEntries { get; private set; }

    /// <summary>Whether the source of a map merge is an overflow map.</summary>
    public bool SourceIsOverflow { get; private set; }

    /// <summary>Tracked max index of an overflow source.</summary>
    public long SourceMaxIndex { get; private set; }

    /// <summary>Whether this frame was registered in the active-pair cycle guard.</summary>
    public bool Tracked { get; set; }

    /// <summary>Whether a list result goes back into a set, because the original target was a set.</summary>
    public bool ResultIsSet { get; set; }

    public static MergeFrame ForLists(
        object originalTarget,
        object originalSource,
        List<object?> target,
        IList<object?> source,
        MergeFrame? parent,
        object? slot
    ) =>
        new(originalTarget, originalSource, parent, slot)
        {
            TargetList = target,
            SourceList = source,
            SourceCount = source.Count
        };

    public static MergeFrame ForMap(
        object originalTarget,
        object originalSource,
        Dictionary<object, object?> accumulator,
        List<KeyValuePair<object, object?>> sourceEntries,
        bool sourceIsOverflow,
        long sourceMaxIndex,
        MergeFrame? parent,
        object? slot
    ) =>
        new(originalTarget, originalSource, parent, slot)
        {
            Accumulator = accumulator,
            SourceEntries = sourceEntries,
            SourceIsOverflow = sourceIsOverflow,
            SourceMaxIndex = sourceMaxIndex
        };
}
