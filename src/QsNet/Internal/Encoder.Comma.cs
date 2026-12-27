#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
using System.Globalization;
using System.Runtime.ExceptionServices;
#if NET6_0_OR_GREATER
using System.Runtime.InteropServices;
#endif
using QsNet.Models;

namespace QsNet.Internal;

// S2333 sees one file at a time; Encoder is split across the Encoder*.cs files.
#pragma warning disable S2333
internal static partial class Encoder
#pragma warning restore S2333
{
    // Work counts one for each list walked and one for each other item in it, and adds up into the parent. A list
    // that is being remembered passes on only one, and a reused list counts as this much.
    // A list below the threshold is cheaper to walk again than to hash and remember, and as the threshold is a
    // constant, walking such lists again keeps shared input linear.
    private const int MinCacheSubtreeWork = 16;

    /// <summary>
    ///     Serializes the dates in a value that a comma list joins, walking nested lists without changing the
    ///     input, like qs <c>serializeJoinedDates</c>. A list that is already being joined renders as empty.
    /// </summary>
    /// <remarks>
    ///     A list in which nothing changes is returned as it is, so a custom encoder still sees the caller's
    ///     instance. The walk uses an explicit stack, so deep nesting cannot overflow the call stack.
    ///     Trusted concrete BCL lists/arrays that complete acyclic, unchanged, and without user-code execution
    ///     are memoised by reference identity for the lifetime of this preparation pass only (above a small
    ///     subtree work threshold that amortises hash-set overhead); any user callback or untrusted sequence
    ///     invalidates the cache immediately.
    /// </remarks>
    internal static object? SerializeJoinedDates(
        object? value,
        DateSerializer? serializeDate,
        CommaDatePrepState? prepState,
        ref InertTypeCache? inertTypes
    )
    {
        if (value is null || IsKnownInertCommaScalar(value, inertTypes))
            return value;

        if (IsDateOrTime(value))
        {
            if (value is DateTime && serializeDate is not null)
                prepState?.Invalidate();
            return SerializeDateValue(value, serializeDate);
        }

        // Classify exact trusted concrete BCL sequences via GetType() BEFORE any interface check
        // (`is IEnumerable`), so IDynamicInterfaceCastable implementations cannot execute caller code
        // while cached entries remain live.
        var rootType = value.GetType();
        var rootTrusted = IsTrustedCleanSequence(value, rootType);
        if (rootTrusted && IsPrimitiveTrustedSequence(value))
            return value;

        if (!rootTrusted)
        {
            if (IsOtherNonExecutableScalar(rootType))
            {
                (inertTypes ??= new InertTypeCache()).Add(rootType);
                return value;
            }

            prepState?.Invalidate();
            if (!MayHoldDates(value))
                return SerializeDateValue(value, serializeDate);
        }

        var ownsState = prepState is null;
        var state = prepState ?? new CommaDatePrepState();
        // An untrusted root can mutate its descendants between yields even without a supplied cache.
        if (!rootTrusted && ownsState)
            state.Invalidate();
        if (rootTrusted && state.IsClean(value))
            return value;

        var ancestors = new HashSet<object>(ReferenceEqualityComparer.Instance) { value };
        var stack = new Stack<DateWalk>();
        try
        {
            stack.Push(new DateWalk((IEnumerable)value, rootTrusted, rootTrusted && !state.CacheDisabled));
            while (true)
            {
                var walk = stack.Peek();
                if (walk.Items.MoveNext())
                {
                    var item = walk.Items.Current;
                    if (item is null || IsKnownInertCommaScalar(item, inertTypes))
                    {
                        walk.Work++;
                        walk.AddUnchanged(item);
                        continue;
                    }

                    if (IsDateOrTime(item))
                    {
                        walk.Work++;
                        if (item is DateTime && serializeDate is not null && !state.CacheDisabled)
                        {
                            MaterializeOpenWalks(stack);
                            state.Invalidate();
                        }

                        walk.AddChanged(SerializeDateValue(item, serializeDate));
                        continue;
                    }

                    var itemType = item.GetType();
                    var itemTrusted = IsTrustedCleanSequence(item, itemType);
                    if (itemTrusted)
                    {
                        if (IsPrimitiveTrustedSequence(item))
                        {
                            walk.Work++;
                            walk.AddUnchanged(item);
                            continue;
                        }

                        if (!ancestors.Add(item))
                        {
                            walk.Work++;
                            walk.AddChanged(string.Empty);
                            continue;
                        }

                        if (state.IsClean(item))
                        {
                            ancestors.Remove(item);
                            walk.Work += MinCacheSubtreeWork;
                            walk.AddUnchanged(item);
                            continue;
                        }

                        stack.Push(new DateWalk((IEnumerable)item, trusted: true, cacheable: !state.CacheDisabled));
                        continue;
                    }

                    if (IsOtherNonExecutableScalar(itemType))
                    {
                        (inertTypes ??= new InertTypeCache()).Add(itemType);
                        walk.Work++;
                        walk.AddUnchanged(item);
                        continue;
                    }

                    // Any remaining unknown/untrusted value (including IDynamicInterfaceCastable, COM/MarshalByRef,
                    // custom IEnumerable<T>, or custom List subclasses) must protect open prefixes, invalidate
                    // cached siblings, and taint open ancestors BEFORE any interface check runs.
                    if (!state.CacheDisabled)
                    {
                        MaterializeOpenWalks(stack);
                        state.Invalidate();
                    }

                    walk.Cacheable = false;

                    if (!MayHoldDates(item))
                    {
                        walk.Work++;
                        var serialized = SerializeDateValue(item, serializeDate);
                        if (!ReferenceEquals(item, serialized))
                            walk.AddChanged(serialized);
                        else
                            walk.AddUnchanged(item);
                    }
                    else if (!ancestors.Add(item))
                    {
                        walk.Work++;
                        walk.AddChanged(string.Empty);
                    }
                    else
                    {
                        stack.Push(new DateWalk((IEnumerable)item, trusted: false, cacheable: false));
                    }

                    continue;
                }

                stack.Pop();
                (walk.Items as IDisposable)?.Dispose();
                ancestors.Remove(walk.Source);
                var result = walk.Changed ? walk.Results! : (object)walk.Source;
                if (!walk.Changed && walk.Cacheable && !state.CacheDisabled && walk.Work >= MinCacheSubtreeWork)
                {
                    state.MarkClean(walk.Source);
                    walk.Work = 1;
                }

                if (stack.Count == 0)
                    return result;

                var parent = stack.Peek();
                parent.Work += walk.Work;
                if (walk.Changed || !ReferenceEquals(walk.Source, result))
                    parent.AddChanged(result);
                else
                {
                    parent.AddUnchanged(result);
                    if (!walk.Cacheable)
                        parent.Cacheable = false;
                }
            }
        }
        finally
        {
            // Dispose every remaining enumerator on exception, even if an earlier Dispose throws,
            // and always release owned cache state in an outer finally.
            try
            {
                Exception? disposeFailure = null;
                while (stack.Count > 0)
                {
                    try
                    {
                        (stack.Pop().Items as IDisposable)?.Dispose();
                    }
                    catch (Exception ex)
                    {
                        disposeFailure ??= ex;
                    }
                }

                if (disposeFailure is not null)
                    ExceptionDispatchInfo.Capture(disposeFailure).Throw();
            }
            finally
            {
                if (ownsState)
                    state.Invalidate();
            }
        }
    }

    private static readonly Type? DynamicInterfaceCastableType =
#if NET6_0_OR_GREATER
        typeof(IDynamicInterfaceCastable);
#else
        Type.GetType("System.Runtime.InteropServices.IDynamicInterfaceCastable");
#endif

    // Reuse recently proven inert exact runtime types, or identify common scalars without an interface cast.
    private static bool IsKnownInertCommaScalar(object value, InertTypeCache? inertTypes) =>
        (inertTypes is not null && inertTypes.Contains(value.GetType())) ||
        value is string or int or long or double or decimal or bool or char
            or byte or sbyte or short or ushort or uint or ulong or float or byte[] or Guid
            or TimeSpan or IntPtr or UIntPtr or Enum;

    // Metadata-only check for remaining non-DateTime/DateTimeOffset values (e.g. exact object, Uri,
    // custom structs/classes, or plain IDictionary instances) that cannot invoke dynamic interface
    // dispatch or iterate as a COMMA sequence.
    private static bool IsOtherNonExecutableScalar(Type type)
    {
        if (type == typeof(object))
            return true;

        if (type.IsCOMObject || typeof(MarshalByRefObject).IsAssignableFrom(type))
            return false;

        if (DynamicInterfaceCastableType is not null && DynamicInterfaceCastableType.IsAssignableFrom(type))
            return false;

        return !typeof(IEnumerable).IsAssignableFrom(type) || typeof(IDictionary).IsAssignableFrom(type)
                                                           || GenericDictionary.Of(type) is not null;
    }

    // Trusted concrete sequences whose exact element type is already excluded by MayHoldDates.
    private static bool IsPrimitiveTrustedSequence(object value) =>
        value is string[] or int[] or long[] or double[] or decimal[] or bool[] or char[]
            or List<string> or List<int> or List<long> or List<double> or List<decimal> or List<bool>
            or List<char>;

    // A list of strings holds no date, so there is nothing to walk or copy. Exact types only: enumerating
    // anything else may run the caller's code.
    private static bool HoldsOnlyText(object value)
    {
        var type = value.GetType();
        if (type == typeof(string[]) || type == typeof(List<string>))
            return true;
        if (type != typeof(List<object?>) && type != typeof(object?[]))
            return false;

        var list = (IList<object?>)value;
        for (var i = 0; i < list.Count; i++)
            if (list[i] is not (null or string))
                return false;
        return true;
    }

    private static void MaterializeOpenWalks(Stack<DateWalk> stack)
    {
        foreach (var open in stack)
            open.MaterializePrefix();
    }

    private static object? SerializeDateValue(object? value, DateSerializer? serializeDate) =>
        value is DateTime dt
            ? serializeDate?.Invoke(dt) ?? dt.ToString("o")
            : ToIsoText(value) ?? value;

    private static bool IsDateOrTime(object value) =>
#if NET6_0_OR_GREATER
        value is DateTime or DateTimeOffset or DateOnly or TimeOnly;
#else
        value is DateTime or DateTimeOffset || IsDateOnlyOrTimeOnly(value);

    // The netstandard2.0 build has neither type, but the runtime it is used on may.
    private static readonly Type? DateOnlyType = Type.GetType("System.DateOnly");

    private static readonly Type? TimeOnlyType = Type.GetType("System.TimeOnly");

    private static bool IsDateOnlyOrTimeOnly(object value)
    {
        var type = value.GetType();
        return type == DateOnlyType || type == TimeOnlyType;
    }
#endif

    // The ISO 8601 text of a DateTimeOffset, DateOnly or TimeOnly, whatever the culture, or null for another value.
    // A DateTime is not one of them: DateSerializer writes it.
    private static string? ToIsoText(object? value) =>
        value switch
        {
            DateTimeOffset offset => offset.ToString("O", CultureInfo.InvariantCulture),
#if NET6_0_OR_GREATER
            DateOnly date => date.ToString("O", CultureInfo.InvariantCulture),
            TimeOnly time => time.ToString("O", CultureInfo.InvariantCulture),
#else
            not null when IsDateOnlyOrTimeOnly(value) =>
                ((IFormattable)value).ToString("O", CultureInfo.InvariantCulture),
#endif
            _ => null
        };

    // A sequence of strings or numbers is not walked: it cannot hold a date.
    private static bool MayHoldDates(object? value) =>
        IsSequence(value)
        && value is not (IEnumerable<string> or IEnumerable<int> or IEnumerable<long> or IEnumerable<double>
            or IEnumerable<decimal> or IEnumerable<bool> or IEnumerable<char>);

    // Whether reading a sequence here leaves it unchanged for whoever reads it next.
    private static bool CanEnumerateAgain(IEnumerable value) =>
        value is ICollection or ICollection<object?> or IReadOnlyCollection<object?>;

    // Exact concrete BCL sequence types whose enumeration cannot execute user code or mutate state.
    private static bool IsTrustedCleanSequence(object value, Type type)
    {
        if (type == typeof(List<object?>) || type == typeof(object?[]) || type == typeof(ArrayList))
            return true;

        if (value is Array array)
            return array.Rank == 1 && array.GetLowerBound(0) == 0;

        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>);
    }

    /// <summary>
    ///     The exact runtime types already proven inert by metadata classification during one encode.
    ///     It says nothing about collection contents, so it is independent of the clean collection set
    ///     and may outlive invalidation. Types are compared by reference and never matched by subclass.
    ///     The first four are held in fields; any further ones go into a set, so none is evicted.
    /// </summary>
    internal sealed class InertTypeCache
    {
        private Type? _t0, _t1, _t2, _t3;
        private HashSet<Type>? _overflow;

        public bool Contains(Type type) =>
            ReferenceEquals(type, _t0) || ReferenceEquals(type, _t1)
            || ReferenceEquals(type, _t2) || ReferenceEquals(type, _t3)
            || (_overflow is not null && _overflow.Contains(type));

        public void Add(Type type)
        {
            if (Contains(type))
                return;

            if (_t0 is null)
                _t0 = type;
            else if (_t1 is null)
                _t1 = type;
            else if (_t2 is null)
                _t2 = type;
            else if (_t3 is null)
                _t3 = type;
            else
                (_overflow ??= new HashSet<Type>()).Add(type);
        }
    }

    internal sealed class CommaDatePrepState
    {
        private HashSet<object>? _clean;

        public bool CacheDisabled { get; private set; }

        public int CleanCount => _clean?.Count ?? 0;

        public bool IsClean(object container) =>
            !CacheDisabled && _clean is not null && _clean.Contains(container);

        public void MarkClean(object container)
        {
            if (CacheDisabled)
                return;

            _clean ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
            _clean.Add(container);
        }

        public void Invalidate()
        {
            CacheDisabled = true;
            _clean?.Clear();
        }
    }

    private sealed class DateWalk
    {
        private readonly IList? _trustedList;
        private int _acceptedCount;

        public DateWalk(IEnumerable source, bool trusted, bool cacheable)
        {
            Source = source;
            _trustedList = trusted ? source as IList : null;
            var items = source.GetEnumerator();
            try
            {
                Changed = !trusted && !CanEnumerateAgain(source);
            }
            catch
            {
                (items as IDisposable)?.Dispose();
                throw;
            }

            Items = items;
            Cacheable = cacheable && !Changed;
            Results = _trustedList is not null && Cacheable ? null : [];
            Work = 1;
        }

        public IEnumerable Source { get; }
        public IEnumerator Items { get; }
        public List<object?>? Results { get; private set; }
        public bool Changed { get; private set; }
        public bool Cacheable { get; set; }
        public int Work { get; set; }

        public void MaterializePrefix()
        {
            if (Results is not null)
                return;

            var list = _trustedList!;
            var snapshot = new List<object?>(list.Count);
            for (var i = 0; i < _acceptedCount; i++)
                snapshot.Add(list[i]);
            Results = snapshot;
        }

        public void AddUnchanged(object? item)
        {
            Results?.Add(item);
            _acceptedCount++;
        }

        public void AddChanged(object? result)
        {
            MaterializePrefix();
            Changed = true;
            Cacheable = false;
            Results!.Add(result);
            _acceptedCount++;
        }
    }

    /// <summary>
    ///     Determines whether a value should be treated as a list-like sequence for encoding.
    /// </summary>
    /// <param name="value">The value to inspect.</param>
    /// <returns>
    ///     <see langword="true" /> for enumerable non-string, non-dictionary, non-byte-array values.
    /// </returns>
    private static bool IsSequence(object? value) =>
        value is IEnumerable and not string and not IDictionary and not byte[] && GenericDictionary.Of(value) is null;
}
