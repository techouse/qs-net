using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace QsNet.Internal;

/// <summary>
///     Bounds what one decode reads, copies and scans when its input holds a container in several places, such as one
///     list a custom decoder returns for several values.
/// </summary>
/// <remarks>
///     <para>
///         Decoding stops with <see cref="InvalidOperationException" /> when the count passes the limit. Only what is
///         counted after a container is met a second time, by identity, in the input or among the values a custom
///         decoder returned, stops it: without one the work is linear in the input.
///     </para>
///     <para>
///         Counted are the entries each merge walks, the entries of each list or map that merging copies or scans, and
///         what the parser copies or appends while it combines a repeated key, folds a plain key with its <c>[]</c>
///         spelling, or converts a comma group past the list limit, and the entries of each container that a set with a
///         comparer of the caller is given, as that comparer may read them. Turning a list into text for numeric entities,
///         and compacting the result, are linear and not counted.
///     </para>
///     <para>
///         The limit follows the size of the input: the length of its top-level keys, the entries of each container the
///         caller or the decoder gave, counted once, the values of a query string, and the items that comma values of
///         object or pair input split into. A sequence that is no collection adds its entries when a merge reads it.
///         What decode builds itself is never part of it.
///     </para>
///     <para>
///         Most decodes stay far below the limit, so what a decoder returns is only noted down, and read for repeats
///         and size once the count has passed <see cref="MaxMergedEntries" /> or decode drops a value.
///     </para>
/// </remarks>
internal sealed class MergeBudget
{
    /// <summary>One decode may merge this many entries, or more if its input is large.</summary>
    internal const long MaxMergedEntries = 100_000;

    /// <summary>One decode may merge this many times the size of its input.</summary>
    internal const long MaxMergedEntriesFactor = 10;

    private static readonly object InSize = new();
    private static readonly object NotInSize = new();

    // The containers the decoder returned that are not yet read, each with what had been counted when it came.
    private List<(object Container, long At)>? _returned;

    // The containers already met among those.
    private HashSet<object>? _met;

    // The containers whose entries are in the size.
    private HashSet<object>? _sized;

    // The containers read and discarded before copying, whose entries are in the size. Held weakly so dropped ones
    // can be collected.
    private ConditionalWeakTable<object, object>? _sizedWeak;

    // The containers looked through because decode dropped a value, and whether their entries are in the size. Held
    // weakly: one that nothing else holds cannot be met again.
    private ConditionalWeakTable<object, object>? _dropped;

    // The lists and maps that combining built, which nothing else holds.
    private HashSet<object>? _combined;

    // What had been counted when a container was first met twice.
    private long _from = long.MaxValue;

    // What was taken back, and how much of it counts against the limit.
    private List<(long At, long Entries)>? _refunds;
    private long _refunded;

    // The parts of a query string while their keys are not known yet.
    private IReadOnlyList<string>? _parts;
    private int _partCount;
    private int _partsSized;
    private long _keyLength;

    /// <summary>Whether the input holds a container in more than one place.</summary>
    /// <remarks>Reading it looks through what the decoder has returned so far.</remarks>
    public bool Shared
    {
        get
        {
            LookThroughReturned();
            return _from != long.MaxValue;
        }
        set
        {
            if (value)
                MetTwice(Spent);
        }
    }

    /// <summary>The size of the input apart from its top-level keys and the values of a query string.</summary>
    public long Entries { get; set; }

    /// <summary>The values of a query string, each item of a comma value included.</summary>
    public long QueryValues { get; set; }

    /// <summary>The items that comma values of object or pair input split into.</summary>
    public long CommaItems { get; set; }

    /// <summary>
    ///     Says how many items comma values may split into while that is not known. Asked once, only when the count is
    ///     about to pass the limit.
    /// </summary>
    public Func<long>? MayCommaItems { get; set; }

    /// <summary>The length of the top-level keys of the input.</summary>
    public long KeyLength
    {
        get => _keyLength;
        set
        {
            _keyLength = value;
            _parts = null;
        }
    }

    /// <summary>Everything counted so far, whether or not a container is held twice.</summary>
    public long Spent { get; private set; }

    private long Limit
    {
        get
        {
            if (_parts is not null)
                for (; _partsSized < _partCount; _partsSized++)
                    _keyLength += LongestKey(_parts[_partsSized]);
            return Math.Max(MaxMergedEntries, MaxMergedEntriesFactor * (Entries + QueryValues + CommaItems + _keyLength));
        }
    }

    /// <summary>
    ///     Says which parts of a query string are about to be read, at most <paramref name="count" /> of them as
    ///     parameters. Until their keys are known, the limit allows for the longest they can be.
    /// </summary>
    public void Reading(IReadOnlyList<string> parts, int count)
    {
        _parts = parts;
        _partCount = count;
    }

    /// <summary>Says that a part is no parameter, so that the parameter limit lets one more through.</summary>
    public void Skipped()
    {
        if (_parts is not null && _partCount < _parts.Count)
            _partCount++;
    }

    /// <summary>Notes down a container a custom decoder returned, to be looked through if it comes to that.</summary>
    public void Returned(object container) => (_returned ??= []).Add((container, Spent));

    /// <summary>
    ///     Says that decode dropped a value. What was noted down is looked through now, as noting holds it: a dropped
    ///     container would otherwise stay in memory until decode ends.
    /// </summary>
    public void Dropped() => LookThroughReturned(dropped: true);

    /// <summary>Notes down <paramref name="item" />, found in a container only decode reads, if it is one too.</summary>
    public void Held(object? item)
    {
        if (item is IDictionary || Utils.IsListLike(item))
            Returned(item!);
    }

    /// <summary>
    ///     Takes in a container that decode has just read into <paramref name="items" />. A custom or lazy one is not
    ///     read again later, so what it holds is noted down here.
    /// </summary>
    public void Read(object container, List<object?> items)
    {
        if (Size(container, items.Count) && !Decoder.IsStandardCollection(container))
            foreach (var item in items)
                Held(item);
    }

    /// <summary>Adds the entries of a container of the input to its size, once.</summary>
    /// <returns><see langword="false" /> if they were there already.</returns>
    public bool Size(object container, long entries)
    {
        if (IsSizedWeakly(container) || IsSizedAsDropped(container) || !(_sized ??= NewSet()).Add(container))
            return false;

        Entries += entries;
        return true;
    }

    /// <summary>
    ///     Adds the entries decode read from a non-standard container that may be discarded to the size, once, holding
    ///     the container weakly so a dropped one can be collected. A standard collection is measured where it is looked
    ///     through instead.
    /// </summary>
    /// <returns><see langword="false" /> if the container is standard or its entries were already in the size.</returns>
    public bool SizeRead(object container, long entries)
    {
        if (Decoder.IsStandardCollection(container) || IsSized(container))
            return false;

        (_sizedWeak ??= new ConditionalWeakTable<object, object>()).Add(container, InSize);
        Entries += entries;
        return true;
    }

    /// <summary>
    ///     Adds what a merge has just read of a sequence that is no collection to the size of the input, once. Its count
    ///     is known only from that read.
    /// </summary>
    public void SizeSequence(object source, long entries)
    {
        if (source is not (ICollection or ICollection<object?>))
            Size(source, entries);
    }

    /// <summary>Whether the entries of <paramref name="container" /> are in the size.</summary>
    public bool IsSized(object container) =>
        _sized?.Contains(container) == true || IsSizedWeakly(container) || IsSizedAsDropped(container);

    private bool IsSizedWeakly(object container) =>
        _sizedWeak is not null && _sizedWeak.TryGetValue(container, out _);

    private bool IsSizedAsDropped(object container) =>
        _dropped is not null && _dropped.TryGetValue(container, out var state) && ReferenceEquals(state, InSize);

    /// <summary>Records a container that combining the values of a key made.</summary>
    public void Combined(object container) => (_combined ??= NewSet()).Add(container);

    /// <summary>Whether combining made <paramref name="container" />.</summary>
    public bool IsCombined(object container) => _combined?.Contains(container) == true;

    /// <summary>
    ///     Counts what a comparer of the caller may read to add <paramref name="members" /> to a set: the entries of
    ///     each container among them. The default comparer and a reference comparer read none.
    /// </summary>
    /// <exception cref="InvalidOperationException">The count is past the limit.</exception>
    public void Hashing(IEqualityComparer<object?> comparer, List<object?> members)
    {
        if (ReferenceEquals(comparer, EqualityComparer<object?>.Default)
            || comparer.GetType().FullName == "System.Collections.Generic.ReferenceEqualityComparer")
            return;

        var entries = 0L;
        foreach (var member in members)
            entries += EntriesOf(member);
        Spend(entries);
    }

    // As SizeOf, and also for a standard collection of numbers that does not say its count without its type, such as a
    // HashSet<int>. Counting one reads no more than the comparer may.
    private static long EntriesOf(object? member)
    {
        if (member is string || member is not IEnumerable items)
            return 0;

        try
        {
            var entries = SizeOf(member);
            if (entries > 0 || member is ICollection || !Decoder.IsStandardCollection(member))
                return entries;

            foreach (var _ in items)
                entries++;
            return entries;
        }
        catch (InvalidOperationException)
        {
            // The default value of a list struct, such as ImmutableArray<T>, holds nothing.
            return 0;
        }
    }

    /// <summary>Counts <paramref name="entries" />.</summary>
    /// <exception cref="InvalidOperationException">The count is past the limit.</exception>
    public void Spend(long entries)
    {
        Spent += entries;
        Check();
    }

    /// <summary>Takes back entries, counted when <see cref="Spent" /> was <paramref name="at" />.</summary>
    public void Refund(long at, long entries)
    {
        (_refunds ??= []).Add((at, entries));
        _refunded += Since(at, entries);
    }

    /// <summary>Throws if more has been counted than the input allows.</summary>
    /// <exception cref="InvalidOperationException">The count is past the limit.</exception>
    public void Check()
    {
        if (Spent <= MaxMergedEntries || !Shared)
            return;

        var limit = Limit;
        if (Spent - _from - _refunded > limit && MayCommaItems is { } items)
        {
            MayCommaItems = null;
            CommaItems = items();
            limit = Limit;
        }

        if (Spent - _from - _refunded > limit)
            throw new InvalidOperationException(
                $"Merge limit exceeded. Only {limit} entries may be merged when the input holds a container in several places."
            );
    }

    private void MetTwice(long at)
    {
        if (at >= _from)
            return;

        _from = at;
        _refunded = 0;
        if (_refunds is not null)
            foreach (var (refundedAt, entries) in _refunds)
                _refunded += Since(refundedAt, entries);
    }

    // How many of the entries counted from `at` on came after a container was first met twice.
    private long Since(long at, long entries) => Math.Max(0, Math.Min(entries, at + entries - _from));

    // Reads the containers noted down since the last time, and those inside them: one met twice starts the merge
    // limit, and each adds its entries to the size of the input once. Only standard collections are read here, so no
    // caller code runs; others are measured when decode reads them.
    private void LookThroughReturned(bool dropped = false)
    {
        if (_returned is not { Count: > 0 })
            return;

        // Most containers hold none, so the stack is made only for one that does.
        Stack<object>? pending = null;
        foreach (var (returned, at) in _returned)
        {
            var container = returned;
            while (true)
            {
                var standard = Decoder.IsStandardCollection(container);
                if (!Meet(container, dropped, standard))
                    MetTwice(at);
                else if (standard)
                {
                    var entries = 0L;
                    try
                    {
                        foreach (var item in container is IDictionary map ? map.Values : (IEnumerable)container)
                        {
                            entries++;
                            if (item is IDictionary || Utils.IsListLike(item))
                                (pending ??= new Stack<object>()).Push(item!);
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        // The default value of a list struct, such as ImmutableArray<T>, cannot be read. Decode may
                        // have dropped it unread; where it does need it, reading it fails there.
                    }

                    if (!dropped)
                        Size(container, entries);
                    else if (_sized?.Contains(container) != true && !IsSizedWeakly(container))
                        Entries += entries;
                }

                if (pending is not { Count: > 0 })
                    break;
                container = pending.Pop();
            }
        }

        _returned.Clear();
    }

    // Records a container that is looked through, and says whether it is the first time.
    private bool Meet(object container, bool dropped, bool standard)
    {
        if (_dropped is not null && _dropped.TryGetValue(container, out _))
            return false;

        if (!dropped)
            return (_met ??= NewSet()).Add(container);

        if (_met?.Contains(container) == true)
            return false;

        (_dropped ??= new ConditionalWeakTable<object, object>()).Add(container, standard ? InSize : NotInSize);
        return true;
    }

    // The longest the key of a part can be. It ends at an `=`, at the latest the last one.
    private static int LongestKey(string part)
    {
        var end = part.LastIndexOf('=');
        return end < 0 ? part.Length : end;
    }

    private static HashSet<object> NewSet() => new(ReferenceEqualityComparer.Instance);

    /// <summary>The number of entries of a list, map or set, without the holes of a sparse list.</summary>
    internal static long SizeOf(object? container) =>
        container switch
        {
            SparseList sparse => sparse.ElementCount,
            ICollection collection => collection.Count,
            ICollection<object?> set => set.Count,
            // Such as an ArraySegment<string>. A type of the caller is not asked, as that runs its code.
            IReadOnlyCollection<object?> items when Decoder.IsStandardCollection(container) => items.Count,
            _ => 0
        };
}
