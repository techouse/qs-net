#if NETSTANDARD2_0
using System.Collections.Generic;
#endif
using System;
using System.Collections;
using System.Runtime.CompilerServices;
using QsNet.Models;

namespace QsNet.Internal;

/// <summary>
///     Bounds what one decode reads, copies and scans when its input holds a container in several places, such as one
///     list a custom decoder returns for several values.
/// </summary>
/// <remarks>
///     <para>
///         Nothing is counted until a container is met a second time, by identity, in the input or among the values a
///         custom decoder returned. Counted are the entries each merge walks, the entries of each list or map that
///         merging copies or scans, and what combining a repeated key or turning a comma group past the list limit
///         into a map copies, and the entries of each container that a set with a comparer of the caller is given, as
///         that comparer may read them. A hole of a list built from index keys is not an entry, except where decode
///         walks or copies that list as a source once more. Numeric entity conversion and compaction are not counted.
///     </para>
///     <para>
///         The limit follows the size of the input: the length of its top-level keys, the entries of each container the
///         caller or the decoder gave, counted once, each value of a query string, and the items that comma values of
///         object or pair input split into. A sequence that is no collection adds its entries when a merge reads it.
///         What decode builds itself is never part of it. Past the limit, decoding stops with
///         <see cref="InvalidOperationException" />.
///     </para>
///     <para>
///         The containers a decoder returns are only noted when they arrive. They are looked through once the count
///         passes what any input may use, or decode drops a value, so an ordinary decode does not pay for it.
///     </para>
/// </remarks>
internal sealed class MergeBudget
{
    /// <summary>One decode may merge this many entries, or more if its input is large.</summary>
    private const long MaxMergedEntries = 100_000;

    /// <summary>One decode may merge this many times the size of its input.</summary>
    private const long MaxMergedEntriesFactor = 10;

    private static readonly object Marked = new();

    // The containers a custom decoder gave that are not looked through yet, each with the count at that time.
    private List<(object Container, long At)>? _returned;

    // The containers already looked through: meeting one of them again starts the counting. Held weakly, as one
    // that decode has dropped and nothing else holds cannot be met again.
    private ConditionalWeakTable<object, object>? _met;

    // The containers of other than standard types whose entries are in the size. Held weakly, like the ones above.
    private ConditionalWeakTable<object, object>? _sized;

    // The lists that combining built, and their copies. Nothing else holds them.
    private HashSet<object>? _combined;

    // The lists with holes that decode has walked or copied. Held weakly, as decode drops most of them after one walk.
    private ConditionalWeakTable<object, object>? _holed;

    // The count when a container was first met a second time.
    private long _from = long.MaxValue;

    private long _spent;

    // The query parts whose keys are not known yet.
    private List<string>? _parts;
    private int _partCount;
    private int _partsSized;

    /// <summary>The size of the input apart from its top-level keys.</summary>
    public long Entries { get; set; }

    /// <summary>The length of the top-level keys of the input.</summary>
    public long KeyLength { get; set; }

    /// <summary>The items that comma values of object or pair input split into.</summary>
    public long CommaItems { get; set; }

    /// <summary>
    ///     Reads more of the input, to complete its size. Called once, only when the count is about to pass the limit;
    ///     it may set the next step.
    /// </summary>
    public Action? ReadRest { get; set; }

    /// <summary>Whether the input can hold a container in several places.</summary>
    public bool MayCount => _from != long.MaxValue || _met is not null || _returned is { Count: > 0 };

    /// <summary>
    ///     Gives the query parts to be read, at most <paramref name="count" /> of which are parameters. Until the keys
    ///     are known, the limit allows for the longest they can be.
    /// </summary>
    public void Reading(List<string> parts, int count)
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

    /// <summary>Sets the length of the top-level keys, once all of them are known.</summary>
    public void KeysRead(long length)
    {
        KeyLength = length;
        _parts = null;
    }

    /// <summary>Notes a container a custom decoder returned, or one held by a container of its own type.</summary>
    public void Returned(object container) => (_returned ??= []).Add((container, _spent));

    /// <summary>Notes <paramref name="item" />, held by a container that only decode reads, if it is one, too.</summary>
    public void Held(object? item)
    {
        if (item is IDictionary || Utils.IsListLike(item))
            Returned(item!);
    }

    /// <summary>
    ///     Says that decode dropped a value. What was noted is looked through now, as noting holds it: a dropped
    ///     container would otherwise stay in memory until decode ends.
    /// </summary>
    public void Dropped() => LookThrough();

    /// <summary>
    ///     Records that a container was met a second time: now, or, in input that was all there
    ///     <paramref name="fromStart" />, before anything was counted.
    /// </summary>
    public void MetTwice(bool fromStart) => _from = fromStart ? 0 : Math.Min(_from, _spent);

    /// <summary>
    ///     Adds the entries decode read from a container to the size, once. A standard collection is measured where it is
    ///     looked through instead.
    /// </summary>
    public void SizeRead(object container, long entries)
    {
        if (IsStandardCollection(container))
            return;

        _sized ??= new ConditionalWeakTable<object, object>();
        if (_sized.TryGetValue(container, out _))
            return;

        _sized.Add(container, Marked);
        Entries += entries;
    }

    /// <summary>
    ///     Takes in a container that decode has just copied to <paramref name="items" />: its size, and what it holds,
    ///     as the copy no longer tells where that came from.
    /// </summary>
    public void Read(object container, IEnumerable<object?> items)
    {
        if (IsStandardCollection(container) || IsSized(container))
            return;

        foreach (var item in items)
            Held(item);
        SizeRead(container, SizeOf(items));
    }

    /// <summary>Records a list that combining built, or a copy of one.</summary>
    public void Combined(object list) =>
        (_combined ??= new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(list);

    /// <summary>Whether combining built <paramref name="list" />, or what it is a copy of.</summary>
    public bool IsCombined(object list) => _combined?.Contains(list) == true;

    /// <summary>
    ///     Counts the holes of a list that decode walks or copies as a source, from the second time on, as each time
    ///     may write them into another list. The first time of a list that index keys made is not counted.
    /// </summary>
    /// <exception cref="InvalidOperationException">The count is past the limit.</exception>
    public void Holes(object source, long holes)
    {
        if (holes <= 0)
            return;

        _holed ??= new ConditionalWeakTable<object, object>();
        if (_holed.TryGetValue(source, out _))
            Spend(holes);
        else
            _holed.Add(source, Marked);
    }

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

    // As SizeOf, and also for a HashSet of numbers, which says its count only with its type. It is counted by reading
    // it, no more than the comparer may; only a standard one is read, so no caller code runs.
    private static long EntriesOf(object? member)
    {
        var entries = SizeOf(member);
        if (entries > 0 || member is string or ICollection || member is not IEnumerable items
            || !IsStandardCollection(member))
            return entries;

        foreach (var _ in items)
            entries++;
        return entries;
    }

    /// <summary>Counts <paramref name="entries" />.</summary>
    /// <exception cref="InvalidOperationException">The count is past the limit.</exception>
    public void Spend(long entries)
    {
        _spent += entries;
        Check();
    }

    /// <summary>Throws if more has been counted than the input allows.</summary>
    /// <exception cref="InvalidOperationException">The count is past the limit.</exception>
    public void Check()
    {
        if (_spent <= MaxMergedEntries)
            return;

        LookThrough();
        if (_from == long.MaxValue)
            return;

        if (_parts is not null)
            for (; _partsSized < _partCount; _partsSized++)
                KeyLength += LongestKey(_parts[_partsSized]);

        var limit = Limit;
        while (_spent - _from > limit && ReadRest is { } readRest)
        {
            ReadRest = null;
            readRest();
            limit = Limit;
        }

        if (_spent - _from > limit)
            throw new InvalidOperationException(
                $"Merge limit exceeded. Only {limit} entries may be merged when the input holds a container in several places."
            );
    }

    private long Limit =>
        Math.Max(MaxMergedEntries, MaxMergedEntriesFactor * (Entries + KeyLength + CommaItems));

    // The longest the key of a part can be. It ends at an `=`, at the latest the last one.
    private static int LongestKey(string part)
    {
        var end = part.LastIndexOf('=');
        return end < 0 ? part.Length : end;
    }

    // Looks through the containers noted since the last time: one met twice starts the counting at the count of the
    // second time, and each standard one adds its entries to the size once. Only arrays and the standard list,
    // dictionary and set types are read, so no caller code runs here. Another type is measured where decode reads it,
    // and the copy of it notes what it holds.
    private void LookThrough()
    {
        if (_returned is not { Count: > 0 })
            return;

        _met ??= new ConditionalWeakTable<object, object>();
        var pending = new Stack<object>();
        foreach (var (returned, at) in _returned)
        {
            pending.Push(returned);
            while (pending.Count > 0)
            {
                var container = pending.Pop();
                if (_met.TryGetValue(container, out _))
                {
                    _from = Math.Min(_from, at);
                    continue;
                }

                _met.Add(container, Marked);
                if (!IsStandardCollection(container))
                    continue;

                foreach (var item in container is IDictionary map ? map.Values : (IEnumerable)container)
                {
                    Entries++;
                    if (item is IDictionary || Utils.IsListLike(item))
                        pending.Push(item!);
                }
            }
        }

        _returned.Clear();
    }

    /// <summary>
    ///     Combines the values of a repeated key like <see cref="Utils.CombineWithLimit" />, counting what that copies.
    /// </summary>
    /// <remarks>
    ///     A list that combining built is extended in place, as nothing else holds it, so only the new entries are
    ///     copied and counted. The result is the same either way.
    /// </remarks>
    public object CombineRepeated(object? existing, object? value, DecodeOptions options)
    {
        if (existing is List<object?> list && IsCombined(list))
        {
            var had = list.Count;
            var appended = Utils.AppendWithLimit(list, Measured(value), options);
            // A list that became a map is copied as a whole.
            Spend(ReferenceEquals(appended, list) ? list.Count - had : SizeOf(appended));
            return appended;
        }

        // Only a map grows in place here, and then only the value is read.
        var count = existing is Dictionary<object, object?> map ? map.Count : 0;
        // Combining walks a value that joins an overflow map, and copies one that joins a list.
        var combined = Utils.CombineWithLimit(
            Measured(existing),
            Measured(value, Utils.IsOverflow(existing)),
            options
        );
        Spend(ReferenceEquals(combined, existing) ? SizeOf(combined) - count : SizeOf(combined));
        if (combined is List<object?>)
            Combined(combined);
        return combined;
    }

    // What combining spreads. One that is not looked through is measured as it is read, and what it holds is noted:
    // the combined list no longer tells where that came from.
    private object? Measured(object? value, bool walked = false)
    {
        var spread = Utils.AsSpreadable(value);
        if (value is null || spread is not IEnumerable<object?> items || IsStandardCollection(value))
            return spread;

        // A typed list has been copied to be spread. Another collection is copied here, in the way a list adds it.
        if (ReferenceEquals(spread, value))
        {
            if (walked || value is not ICollection<object?> collection)
                return MeasuredAsRead(value, items);
            items = new List<object?>(collection);
        }

        Read(value, items);
        return items;
    }

    private IEnumerable<object?> MeasuredAsRead(object source, IEnumerable<object?> items)
    {
        var first = !IsSized(source);
        var entries = 0L;
        foreach (var item in items)
        {
            entries++;
            if (first)
                Held(item);
            yield return item;
        }

        SizeRead(source, entries);
    }

    private bool IsSized(object container) => _sized is not null && _sized.TryGetValue(container, out _);

    /// <summary>The number of entries of a list, map or set, or 0 if it does not say.</summary>
    internal static long SizeOf(object? container) =>
        container switch
        {
            ICollection collection => collection.Count,
            ICollection<object?> set => set.Count,
            _ => 0
        };

    /// <summary>Whether <paramref name="value" /> can be read without running caller code.</summary>
    internal static bool IsStandardCollection(object value)
    {
        if (value is Array)
            return true;

        var type = value.GetType();
        if (!type.IsGenericType)
            return false;

        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(List<>) || definition == typeof(Dictionary<,>) || definition == typeof(HashSet<>);
    }
}
