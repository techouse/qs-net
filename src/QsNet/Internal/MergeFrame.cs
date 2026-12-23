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
    public IList<object?>? TargetList { get; set; }

    /// <summary>Source items for list merges, read when each position is visited.</summary>
    public IList<object?>? SourceList { get; set; }

    /// <summary>For a sparse source list: the positions of its elements, ascending.</summary>
    public List<long>? SourceIndices { get; private init; }

    /// <summary>Number of source items to visit, fixed when the walk starts.</summary>
    public int SourceCount { get; private set; }

    /// <summary>The number of source entries the walk visits.</summary>
    public int WalkLength => SourceKeys?.Count ?? SourceCount;

    /// <summary>Next source position to visit.</summary>
    public int Index { get; set; }

    /// <summary>Target map for map merges.</summary>
    public Dictionary<object, object?>? Accumulator { get; private set; }

    /// <summary>Snapshot of the source keys for map merges (qs <c>Object.keys(source)</c>).</summary>
    public List<object>? SourceKeys { get; private init; }

    /// <summary>Source map of a map merge; each value is read when its key is visited.</summary>
    public System.Collections.IDictionary? SourceMap { get; private init; }

    /// <summary>For a list source merged into a map: the list index of each entry in <see cref="SourceKeys" />.</summary>
    private List<long>? SourceKeyIndices { get; init; }

    /// <summary>
    ///     Whether the source of a map merge is an overflow map. Read live, like qs <c>isOverflow(source)</c> after
    ///     each key: an aliased source can become an overflow map during a nested merge of this walk.
    /// </summary>
    public bool SourceIsOverflow => SourceMap is not null && Utils.IsOverflow(SourceMap);

    /// <summary>Current tracked max index of an overflow source.</summary>
    public long SourceMaxIndex => SourceIsOverflow ? Utils.GetOverflowMaxIndex(SourceMap!) : -1;

    /// <summary>Whether this frame was registered in the active-pair cycle guard.</summary>
    public bool Tracked { get; set; }

    /// <summary>Canonical target registered in the active-pair cycle guard.</summary>
    public object? TrackedTarget { get; set; }

    /// <summary>Canonical source registered in the active-pair cycle guard.</summary>
    public object? TrackedSource { get; set; }

    /// <summary>
    ///     Whether the source merges into an overflow map the way an array merges into an array (qs
    ///     <c>mergeIntoOverflow</c>), instead of key by key.
    /// </summary>
    public bool IntoOverflow { get; set; }

    /// <summary>Whether a list result goes back into a set, because the original target was a set.</summary>
    public bool ResultIsSet { get; set; }

    public static MergeFrame ForLists(
        object originalTarget,
        object originalSource,
        IList<object?> target,
        IList<object?> source,
        MergeFrame? parent,
        object? slot
    )
    {
        // Only the elements of a sparse source are visited, like qs `Object.keys(source)`.
        var indices = source is SparseList sparse ? new List<long>(sparse.PresentLongIndices()) : null;
        return new MergeFrame(originalTarget, originalSource, parent, slot)
        {
            TargetList = target,
            SourceList = source,
            SourceIndices = indices,
            SourceCount = indices?.Count ?? source.Count
        };
    }

    public static MergeFrame ForMap(
        object originalTarget,
        object originalSource,
        System.Collections.IDictionary source,
        Dictionary<object, object?> accumulator,
        List<object> sourceKeys,
        MergeFrame? parent,
        object? slot
    ) =>
        new(originalTarget, originalSource, parent, slot)
        {
            Accumulator = accumulator,
            SourceKeys = sourceKeys,
            SourceMap = source
        };

    public static MergeFrame ForListIntoMap(
        object originalTarget,
        object originalSource,
        IList<object?> source,
        Dictionary<object, object?> accumulator,
        List<object> sourceKeys,
        List<long> sourceKeyIndices,
        MergeFrame? parent,
        object? slot
    ) =>
        new(originalTarget, originalSource, parent, slot)
        {
            Accumulator = accumulator,
            SourceKeys = sourceKeys,
            SourceList = source,
            SourceKeyIndices = sourceKeyIndices
        };

    /// <summary>Reads the current source value for the key at <paramref name="position" />.</summary>
    public object? SourceValueAt(int position) =>
        SourceMap is not null
            ? SourceMap[SourceKeys![position]]
            : Utils.GetListItem(SourceList!, SourceKeyIndices![position]);
}
