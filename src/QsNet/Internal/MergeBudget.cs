using System;
using System.Collections;
using System.Collections.Generic;

namespace QsNet.Internal;

/// <summary>
///     Bounds what one decode reads, copies and scans when its input holds a container in several places, such as one
///     list a custom decoder returns for several values.
/// </summary>
/// <remarks>
///     <para>
///         Decoding stops with <see cref="InvalidOperationException" /> when the count passes the limit. Nothing is
///         counted until a container is met a second time, by identity, in the input or among the values a custom
///         decoder returned: without one the work is linear in the input.
///     </para>
///     <para>
///         Counted are the entries each merge walks, the entries of each list or map that merging copies or scans, and
///         what the parser copies or appends while it combines a repeated key, folds a plain key with its <c>[]</c>
///         spelling, or converts a comma group past the list limit. Turning a list into text for numeric entities,
///         and compacting the result, are linear and not counted.
///     </para>
///     <para>
///         The limit follows the size of the input: the length of its top-level keys, the entries of each container the
///         caller or the decoder gave, counted once, and the items that comma values of object or pair input split
///         into. What decode builds itself is never part of it.
///     </para>
/// </remarks>
internal sealed class MergeBudget
{
    /// <summary>One decode may merge this many entries, or more if its input is large.</summary>
    internal const long MaxMergedEntries = 100_000;

    /// <summary>One decode may merge this many times the size of its input.</summary>
    internal const long MaxMergedEntriesFactor = 10;

    // The containers a custom decoder returned, and those inside them.
    private HashSet<object>? _returned;

    // The containers whose entries are in the size, and those decode made, which never are.
    private HashSet<object>? _sized;

    // The lists and maps that combining built, which nothing else holds.
    private HashSet<object>? _combined;

    /// <summary>Whether the input holds a container in more than one place.</summary>
    public bool Shared { get; set; }

    /// <summary>The size of the input apart from its top-level keys.</summary>
    public long Entries { get; set; }

    /// <summary>The length of the top-level keys of the input.</summary>
    public long KeyLength { get; set; }

    /// <summary>The entries counted so far.</summary>
    public long Spent { get; private set; }

    private long Limit => Math.Max(MaxMergedEntries, MaxMergedEntriesFactor * (Entries + KeyLength));

    /// <summary>
    ///     Records a container a custom decoder returned. Returns <see langword="false" />, and starts the counting,
    ///     if it was returned before.
    /// </summary>
    public bool Meet(object container)
    {
        if ((_returned ??= NewSet()).Add(container))
            return true;

        Shared = true;
        return false;
    }

    /// <summary>Adds the entries of a container of the input to its size, once.</summary>
    public void Size(object container, long entries)
    {
        if ((_sized ??= NewSet()).Add(container))
            Entries += entries;
    }

    /// <summary>Records a container that decode made, which is not part of the size of the input.</summary>
    public void Made(object container) => (_sized ??= NewSet()).Add(container);

    /// <summary>Records a container that combining the values of a key made.</summary>
    public void Combined(object container)
    {
        Made(container);
        (_combined ??= NewSet()).Add(container);
    }

    /// <summary>Whether combining made <paramref name="container" />.</summary>
    public bool IsCombined(object container) => _combined?.Contains(container) == true;

    /// <summary>Counts <paramref name="entries" />, once the input holds a container in several places.</summary>
    /// <exception cref="InvalidOperationException">The count is past the limit.</exception>
    public void Spend(long entries)
    {
        if (!Shared)
            return;

        Spent += entries;
        Check();
    }

    /// <summary>Takes back entries that are about to be counted again.</summary>
    public void Refund(long entries) => Spent -= entries;

    /// <summary>Throws if more has been counted than the input allows.</summary>
    /// <exception cref="InvalidOperationException">The count is past the limit.</exception>
    public void Check()
    {
        if (Shared && Spent > Limit)
            throw new InvalidOperationException(
                $"Merge limit exceeded. Only {Limit} entries may be merged when the input holds a container in several places."
            );
    }

    private static HashSet<object> NewSet() => new(ReferenceEqualityComparer.Instance);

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
