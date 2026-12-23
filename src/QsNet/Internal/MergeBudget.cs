using System;
using System.Collections;
using System.Collections.Generic;

namespace QsNet.Internal;

/// <summary>
///     Bounds the merging one decode does when its input holds a container in several places, such as one list a
///     custom decoder returns for several values.
/// </summary>
/// <remarks>
///     <para>
///         Decoding stops with <see cref="InvalidOperationException" /> when merging repeated references to one
///         container visits too many entries. Without a shared container the work is linear in the input, so nothing
///         is counted.
///     </para>
///     <para>
///         Counted are the entries each merge walks, the entries of each list or map that merging copies, and what
///         folding a plain key with its <c>[]</c> spelling appends or copies. The parser's combining of a repeated
///         key is not: it copies lists before any of this has grown them.
///     </para>
/// </remarks>
internal sealed class MergeBudget
{
    /// <summary>One decode may merge this many entries, or more if its input is large.</summary>
    internal const long MaxMergedEntries = 100_000;

    /// <summary>One decode may merge this many times the size of its input.</summary>
    internal const long MaxMergedEntriesFactor = 10;

    private long _limit = MaxMergedEntries;
    private long _spent;

    /// <summary>Whether the input holds a container in more than one place.</summary>
    public bool Shared { get; set; }

    /// <summary>
    ///     The size of the input apart from its top-level keys: the entries of its containers and its pairs. A
    ///     sequence of primitive values that is not copied is left out, as counting it would enumerate it.
    /// </summary>
    public long Entries { get; set; }

    /// <summary>Sets the limit for the <see cref="Entries" /> and the top-level keys of the input.</summary>
    public void AllowFor(IEnumerable<string> keys)
    {
        var size = Entries;
        foreach (var key in keys)
            size += key.Length;
        _limit = Math.Max(MaxMergedEntries, MaxMergedEntriesFactor * size);
    }

    /// <summary>Counts <paramref name="entries" /> that are walked or copied.</summary>
    /// <exception cref="InvalidOperationException">The entries are past the limit.</exception>
    public void Spend(long entries)
    {
        _spent += entries;
        if (_spent > _limit)
            throw new InvalidOperationException(
                $"Merge limit exceeded. Only {_limit} entries may be merged when the input holds a container in several places."
            );
    }

    /// <summary>The number of entries of a list, map or set, without the holes of a sparse list.</summary>
    internal static long SizeOf(object? container) =>
        container switch
        {
            SparseList sparse => sparse.ElementCount,
            ICollection collection => collection.Count,
            ICollection<object?> set => set.Count,
            _ => 0
        };
}
