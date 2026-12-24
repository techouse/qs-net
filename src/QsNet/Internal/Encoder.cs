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
using System.Text;
using QsNet.Enums;
using QsNet.Models;

namespace QsNet.Internal;

/// <summary>
///     A helper class for encoding data into a query string format.
/// </summary>
internal static class Encoder
{
    private static readonly Formatter IdentityFormatter = s => s;
    private static readonly ListFormatGenerator IndicesGenerator = ListFormat.Indices.GetGenerator();
    private static readonly ListFormatGenerator BracketsGenerator = ListFormat.Brackets.GetGenerator();
    private static readonly ListFormatGenerator RepeatGenerator = ListFormat.Repeat.GetGenerator();
    private static readonly ListFormatGenerator CommaGenerator = ListFormat.Comma.GetGenerator();
    private static readonly List<object?> EmptyValues = [];

    /// <summary>
    ///     Encodes the given data into a query string format.
    /// </summary>
    /// <param name="data">The data to encode; can be any type.</param>
    /// <param name="undefined">If true, will not encode undefined values.</param>
    /// <param name="sideChannel">A dictionary for tracking cyclic references.</param>
    /// <param name="prefix">An optional prefix for the encoded string.</param>
    /// <param name="generateArrayPrefix">A generator for array prefixes.</param>
    /// <param name="commaRoundTrip">If true, uses comma for array encoding.</param>
    /// <param name="commaCompactNulls">When true (and using comma arrays), drops null entries before joining.</param>
    /// <param name="allowEmptyLists">If true, allows empty lists in the output.</param>
    /// <param name="strictNullHandling">If true, handles nulls strictly.</param>
    /// <param name="skipNulls">If true, skips null values in the output.</param>
    /// <param name="encodeDotInKeys">If true, encodes dots in keys.</param>
    /// <param name="encoder">An optional custom encoder function.</param>
    /// <param name="serializeDate">An optional date serializer function.</param>
    /// <param name="sort">An optional sorter for keys.</param>
    /// <param name="filter">An optional filter to apply to the data.</param>
    /// <param name="allowDots">If true, allows dots in keys.</param>
    /// <param name="format">The format to use for encoding (default is RFC3986).</param>
    /// <param name="formatter">A custom formatter function.</param>
    /// <param name="encodeValuesOnly">If true, only encodes values without keys.</param>
    /// <param name="charset">The character encoding to use (default is UTF-8).</param>
    /// <param name="addQueryPrefix">If true, adds a '?' prefix to the output.</param>
    /// <param name="depth">Maximum nesting depth; null allows unlimited depth.</param>
    /// <returns>The encoded result.</returns>
    public static object Encode(
        object? data,
        bool undefined,
        SideChannelFrame sideChannel,
        string? prefix = null,
        ListFormatGenerator? generateArrayPrefix = null,
        bool? commaRoundTrip = null,
        bool commaCompactNulls = false,
        bool allowEmptyLists = false,
        bool strictNullHandling = false,
        bool skipNulls = false,
        bool encodeDotInKeys = false,
        ValueEncoder? encoder = null,
        DateSerializer? serializeDate = null,
        Comparison<object?>? sort = null,
        IFilter? filter = null,
        bool allowDots = false,
        Format format = Format.Rfc3986,
        Formatter? formatter = null,
        bool encodeValuesOnly = false,
        Encoding? charset = null,
        bool addQueryPrefix = false,
        int? depth = null
    )
    {
        var fmt = formatter ?? IdentityFormatter;
        var cs = charset ?? Encoding.UTF8;
        var gen = generateArrayPrefix ?? IndicesGenerator;

        var isCommaGen = ReferenceEquals(gen, CommaGenerator);
        var crt = commaRoundTrip ?? isCommaGen;
        var compactNulls = commaCompactNulls && isCommaGen;
        var keyPrefix = prefix ?? (addQueryPrefix ? "?" : "");

        if (
            TryEncodeLinearMapChain(
                data,
                undefined,
                sideChannel,
                keyPrefix,
                gen,
                crt,
                compactNulls,
                allowEmptyLists,
                strictNullHandling,
                skipNulls,
                encodeDotInKeys,
                encoder,
                serializeDate,
                sort,
                filter,
                allowDots,
                fmt,
                encodeValuesOnly,
                cs,
                depth,
                out var linearResult
            )
        )
            return linearResult!;

        var keyPrefixPath = KeyPathNode.FromMaterialized(keyPrefix);

        var stack = new Stack<EncodeFrame>();
        stack.Push(
            new EncodeFrame(
                data,
                undefined,
                sideChannel,
                keyPrefixPath,
                gen,
                crt,
                compactNulls,
                allowEmptyLists,
                strictNullHandling,
                skipNulls,
                encodeDotInKeys,
                encoder,
                serializeDate,
                sort,
                filter,
                allowDots,
                format,
                fmt,
                encodeValuesOnly,
                cs,
                addQueryPrefix,
                depth,
                0
            )
        );

        object? lastResult = null;
        string? lastBracketKey = null;
        string? lastBracketSegment = null;
        string? lastDotKey = null;
        string? lastDotSegment = null;

        while (stack.Count > 0)
        {
            var frame = stack.Peek();

            switch (frame.Phase)
            {
                case EncodePhase.Start:
                    {
                        if (frame.MaxDepth.HasValue && frame.CurrentDepth > frame.MaxDepth.Value)
                        {
                            // Release this traversal's ancestors without removing caller-owned entries.
                            foreach (var pending in stack)
                                if (pending is { IsCycleTracked: true, CycleKey: not null })
                                    pending.SideChannel.Exit(pending.CycleKey);

                            throw new InvalidOperationException(
                                $"Input depth exceeded depth option of {frame.MaxDepth}"
                            );
                        }

                        var obj = frame.Data;
                        string? pathText = null;

                        if (frame.Filter is FunctionFilter ff)
                            obj = ff.Function(GetPathText(), obj);

                        if (obj is DateTime dt)
                            obj = frame.SerializeDate is null ? dt.ToString("o") : frame.SerializeDate(dt);
                        else if (ToIsoText(obj) is { } iso)
                            obj = iso;
                        else if (
                            ReferenceEquals(frame.Generator, CommaGenerator)
                            && IsSequence(obj)
                            && !HoldsOnlyText(obj!)
                            && obj is IEnumerable seq
                        )
                        {
                            // The comma format joins a nested list into the same value, so the dates in it are
                            // serialized too. The list being walked is not an ancestor of its own elements yet.
                            // The list is only replaced when an element changed, or when it can be read only once.
                            // Check trust before touching Count so untrusted ICollection implementations do not
                            // observe an extra Count call or altered exception order.
                            var outerTrusted = IsTrustedCleanSequence(seq, seq.GetType());
                            var normalized = outerTrusted
                                ? new List<object?>(((ICollection)seq).Count)
                                : new List<object?>();
                            var changed = !outerTrusted && !CanEnumerateAgain(seq);
                            var sharedPrep = outerTrusted ? new CommaDatePrepState() : null;
                            // Exact-type metadata is safe to share even when the sequence itself is not trusted.
                            InertTypeCache? inertTypes = null;
                            try
                            {
                                foreach (var raw in seq)
                                {
                                    var serialized = SerializeJoinedDates(raw, frame.SerializeDate, sharedPrep,
                                        ref inertTypes);
                                    changed |= !ReferenceEquals(serialized, raw);
                                    normalized.Add(serialized);
                                }
                            }
                            finally
                            {
                                sharedPrep?.Invalidate();
                            }

                            if (changed)
                                obj = normalized;
                        }

                        var isMap = obj is IDictionary;
                        var isSequence = false;
                        if (isMap || obj is IEnumerable and not string and not byte[])
                        {
                            // Active-path tracking keeps cycle checks O(1) regardless of nesting depth.
                            if (!frame.SideChannel.Enter(obj!))
                                throw new InvalidOperationException("Cyclic object value");

                            frame.IsCycleTracked = true;
                            frame.CycleKey = obj;

                            // A dictionary with only generic interfaces is written as an ordinary copy of itself.
                            // Cycles are tracked by the value the copy was made from.
                            if (!isMap)
                            {
                                if (GenericDictionary.Of(obj) is { } generic)
                                    obj = generic.Copy(obj!);
                                else
                                    isSequence = true;
                            }
                        }

                        if (!frame.Undefined && obj is null)
                        {
                            if (frame.StrictNullHandling)
                            {
                                var keyOnly = frame.Formatter(
                                    frame is { Encoder: not null, EncodeValuesOnly: false }
                                        ? frame.Encoder(GetPathText(), frame.Charset, frame.Format)
                                        : GetPathText()
                                );
                                FinishFrame(keyOnly);
                                continue;
                            }

                            obj = "";
                        }

                        if (Utils.IsNonNullishPrimitive(obj, frame.SkipNulls) || obj is byte[])
                        {
                            if (frame.Encoder == null)
                            {
                                var s = obj switch
                                {
                                    bool b => b ? "true" : "false",
                                    byte[] bytes => BytesToString(bytes, frame.Charset),
                                    _ => Utils.ToJsString(obj)
                                };
                                FinishFrame($"{frame.Formatter(GetPathText())}={frame.Formatter(s)}");
                                continue;
                            }

                            var keyPart = frame.EncodeValuesOnly
                                ? GetPathText()
                                : frame.Encoder(GetPathText(), frame.Charset, frame.Format);
                            // The elements of a comma list are encoded already; only its key is left to encode.
                            // Like qs `encodeKeysOnly`, only the unchanged joined text skips the encoder.
                            var valuePart = frame.EncodedJoin is { } join && obj is string text
                                                                          && string.Equals(text, join,
                                                                              StringComparison.Ordinal)
                                ? join
                                : frame.Encoder(obj, frame.Charset, frame.Format);
                            FinishFrame($"{frame.Formatter(keyPart)}={frame.Formatter(valuePart)}");
                            continue;
                        }

                        if (frame.Undefined)
                        {
                            FinishFrame(EmptyValues);
                            continue;
                        }

                        frame.Obj = obj;
                        frame.IsSeq = isSequence;
                        frame.IsCommaGenerator = ReferenceEquals(frame.Generator, CommaGenerator);
                        frame.SeqList = frame.IsSeq && obj is IEnumerable en
                            ? MaterializeObjectList(en)
                            : null;

                        int? commaEffectiveLength = null;
                        List<object?> objKeys;

                        if (frame is { IsCommaGenerator: true, IsSeq: true })
                        {
                            var commaItems = frame.SeqList!;
                            List<object?> itemsForJoin;
                            if (frame.CompactNulls)
                            {
                                itemsForJoin = new List<object?>(commaItems.Count);
                                foreach (var item in commaItems)
                                    if (item is not null)
                                        itemsForJoin.Add(item);
                            }
                            else
                                itemsForJoin = commaItems;

                            commaEffectiveLength = itemsForJoin.Count;

                            var strings = new List<string>(itemsForJoin.Count);
                            // Like qs, each element is encoded on its own, so a comma inside an element is written as
                            // %2C while the separator stays a literal comma. The encoder sees the original element.
                            if (frame.Encoder is not null)
                                foreach (var el in itemsForJoin)
                                    strings.Add(
                                        el is null
                                            ? string.Empty
                                            : frame.Encoder(el, frame.Charset, frame.Format)
                                    );
                            else
                                foreach (var el in itemsForJoin)
                                    strings.Add(
                                        el is byte[] bytes
                                            ? BytesToString(bytes, frame.Charset)
                                            : Utils.ToJsString(el, frame.Charset)
                                    );

                            if (strings.Count != 0)
                            {
                                // A lone null is null; a list of only "" is the empty string, not null.
                                object? joined = itemsForJoin.Count == 1 && itemsForJoin[0] is null
                                    ? null
                                    : string.Join(",", strings);
                                objKeys = [new Dictionary<string, object?> { { "value", joined } }];
                            }
                            else
                                objKeys = [new Dictionary<string, object?> { { "value", Undefined.Create() } }];
                        }
                        else if (frame.Filter is IterableFilter wl)
                            objKeys = MaterializeObjectList(wl.Iterable);
                        else
                        {
                            switch (frame.Obj)
                            {
                                case IDictionary map:
                                    objKeys = MaterializeObjectList(map.Keys);
                                    break;
                                case Array arr:
                                    objKeys = new List<object?>(arr.Length);
                                    for (var i = 0; i < arr.Length; i++) objKeys.Add(i);
                                    break;
                                case IList list:
                                    objKeys = new List<object?>(list.Count);
                                    for (var i = 0; i < list.Count; i++) objKeys.Add(i);
                                    break;
                                default:
                                    if (frame is { IsSeq: true, SeqList: not null })
                                    {
                                        objKeys = new List<object?>(frame.SeqList.Count);
                                        for (var i = 0; i < frame.SeqList.Count; i++) objKeys.Add(i);
                                    }
                                    else
                                        objKeys = [];

                                    break;
                            }

                            if (frame.Sort != null)
                                Utils.StableSort(objKeys, frame.Sort);
                        }

                        frame.ObjKeys = objKeys;

                        // Keys are dot-encoded once, where they join the path (top-level key or child segment),
                        // so the separator dots that allowDots adds stay literal.
                        var shouldAppendRoundTrip =
                            frame is { CommaRoundTrip: true, IsSeq: true } && commaEffectiveLength == 1;

                        frame.AdjustedPath = shouldAppendRoundTrip
                            ? frame.Path.Append("[]")
                            : frame.Path;

                        if (frame is { AllowEmptyLists: true, IsSeq: true } && frame.SeqList!.Count == 0)
                        {
                            var emptyListKey = frame.AdjustedPath!.Materialize();
                            if (frame is { Encoder: not null, EncodeValuesOnly: false })
                                emptyListKey = frame.Encoder(emptyListKey, frame.Charset, frame.Format);
                            FinishFrame(frame.Formatter(emptyListKey) + "[]");
                            continue;
                        }

                        frame.Index = 0;
                        frame.Phase = EncodePhase.Iterate;
                        break;

                        string GetPathText() => pathText ??= frame.Path.Materialize();
                    }
                case EncodePhase.Iterate:
                    {
                        var objKeys = frame.ObjKeys;
                        if (objKeys is null || frame.Index >= objKeys.Count)
                        {
                            FinishFrame(frame.Values ?? EmptyValues);
                            continue;
                        }

                        var key = objKeys[frame.Index++];

                        // A null filter entry names no key, below the top level too.
                        if (key is null or Undefined)
                            continue;

                        object? value = null;
                        var valueUndefined = true;

                        // Names and list indices are never a dictionary; only a filter gives another kind of key.
                        var wrapper = key as IDictionary;
                        if (wrapper is null && key is not (string or int))
                            wrapper = GenericDictionary.Of(key)?.Copy(key);
                        if (wrapper is not null && wrapper.Contains("value") && wrapper["value"] is not Undefined)
                        {
                            value = wrapper["value"];
                            valueUndefined = false;
                        }
                        else
                        {
                            switch (frame.Obj)
                            {
                                case IDictionary<object, object?> dObj
                                    when key is not null && dObj.TryGetValue(key, out var got):
                                    value = got;
                                    valueUndefined = false;
                                    break;
                                case IDictionary<object, object?>:
                                    break;
                                case IDictionary<string, object?> dStr:
                                    {
                                        var ks = StringifyKey(key);
                                        if (dStr.TryGetValue(ks, out var got))
                                        {
                                            value = got;
                                            valueUndefined = false;
                                        }

                                        break;
                                    }
                                case IDictionary map:
                                    if (key is not null && map.Contains(key))
                                    {
                                        value = map[key];
                                        valueUndefined = false;
                                    }

                                    break;
                                case Array arr:
                                    {
                                        if (TryGetIndex(key, out var idx) && (uint)idx < (uint)arr.Length)
                                        {
                                            value = arr.GetValue(idx);
                                            valueUndefined = false;
                                        }

                                        break;
                                    }
                                case IList list:
                                    {
                                        if (TryGetIndex(key, out var idx) && (uint)idx < (uint)list.Count)
                                        {
                                            value = list[idx];
                                            valueUndefined = false;
                                        }

                                        break;
                                    }
                                default:
                                    if (frame.IsSeq)
                                    {
                                        var idx = CoerceIndexOrMinusOne(key);
                                        var list2 = frame.SeqList!;
                                        if ((uint)idx < (uint)list2.Count)
                                        {
                                            value = list2[idx];
                                            valueUndefined = false;
                                        }
                                    }

                                    break;
                            }
                        }

                        if (frame.SkipNulls && value is null)
                            continue;

                        var keyStr = StringifyKey(key);
                        var encodedKey = keyStr;
#if NETSTANDARD2_0
                    if (frame is { AllowDots: true, EncodeDotInKeys: true } && keyStr.IndexOf('.') >= 0)
                        encodedKey = keyStr.Replace(".", "%2E");
#else
                        if (frame is { AllowDots: true, EncodeDotInKeys: true } && keyStr.Contains('.', StringComparison.Ordinal))
                            encodedKey = keyStr.Replace(".", "%2E", StringComparison.Ordinal);
#endif

                        KeyPathNode keyPath;
                        if (frame.Obj is IEnumerable and not string and not IDictionary)
                            // Known list-format generators are mapped to lightweight segment appends.
                            keyPath = ReferenceEquals(frame.Generator, IndicesGenerator)
                                ? frame.AdjustedPath!.Append(GetBracketSegment(encodedKey))
                                : BuildSequenceChildPath(frame.AdjustedPath!, encodedKey, frame.Generator);
                        else if (frame.AllowDots)
                            keyPath = frame.AdjustedPath!.Append(GetDotSegment(encodedKey));
                        else
                            keyPath = frame.AdjustedPath!.Append(GetBracketSegment(encodedKey));

                        // Comma lists already joined their encoded elements; maps below a comma list still encode.
                        var childEncoder = frame is { IsCommaGenerator: true, EncodeValuesOnly: true, IsSeq: true }
                            ? null
                            : frame.Encoder;
                        var encodedJoin = frame is { IsCommaGenerator: true, IsSeq: true } && key is IDictionary
                            ? value as string
                            : null;

                        frame.Phase = EncodePhase.AwaitChild;
                        stack.Push(
                            new EncodeFrame(
                                value,
                                valueUndefined,
                                frame.SideChannel,
                                keyPath,
                                frame.Generator,
                                frame.CommaRoundTrip,
                                frame.CompactNulls,
                                frame.AllowEmptyLists,
                                frame.StrictNullHandling,
                                frame.SkipNulls,
                                frame.EncodeDotInKeys,
                                childEncoder,
                                frame.SerializeDate,
                                frame.Sort,
                                frame.Filter,
                                frame.AllowDots,
                                frame.Format,
                                frame.Formatter,
                                frame.EncodeValuesOnly,
                                frame.Charset,
                                frame.AddQueryPrefix,
                                frame.MaxDepth,
                                frame.CurrentDepth + 1
                            )
                            { EncodedJoin = encodedJoin }
                        );
                        break;
                    }
                case EncodePhase.AwaitChild:
                    var values = frame.Values;
                    if (lastResult is List<object?> listResult)
                    {
                        if (listResult.Count != 0)
                        {
                            values ??= new List<object?>(listResult.Count);
                            foreach (var item in listResult)
                                values.Add(item);
                        }
                    }
                    else
                    {
                        values ??= [];
                        values.Add(lastResult);
                    }

                    frame.Values = values;

                    frame.Phase = EncodePhase.Iterate;
                    break;
                default:
                    throw new InvalidOperationException("Unknown encode phase.");
            }
        }

        return lastResult!;

        void FinishFrame(object? result)
        {
            var completed = stack.Pop();
            if (completed is { IsCycleTracked: true, CycleKey: not null })
                completed.SideChannel.Exit(completed.CycleKey);

            lastResult = result;
        }

        string GetBracketSegment(string encodedKey)
        {
            if (string.Equals(lastBracketKey, encodedKey, StringComparison.Ordinal))
                return lastBracketSegment!;

            var segment = string.Concat("[", encodedKey, "]");
            lastBracketKey = encodedKey;
            lastBracketSegment = segment;
            return segment;
        }

        string GetDotSegment(string encodedKey)
        {
            if (string.Equals(lastDotKey, encodedKey, StringComparison.Ordinal))
                return lastDotSegment!;

            var segment = string.Concat(".", encodedKey);
            lastDotKey = encodedKey;
            lastDotSegment = segment;
            return segment;
        }
    }

    private static bool TryEncodeLinearMapChain(
        object? data,
        bool undefined,
        SideChannelFrame sideChannel,
        string prefix,
        ListFormatGenerator generator,
        bool commaRoundTrip,
        bool compactNulls,
        bool allowEmptyLists,
        bool strictNullHandling,
        bool skipNulls,
        bool encodeDotInKeys,
        ValueEncoder? encoder,
        DateSerializer? serializeDate,
        Comparison<object?>? sort,
        IFilter? filter,
        bool allowDots,
        Formatter formatter,
        bool encodeValuesOnly,
        Encoding charset,
        int? depth,
        out object? result
    )
    {
        result = null;

        if (
            depth.HasValue
            || undefined
            || encoder is not null
            || sort is not null
            || filter is not null
            || allowDots
            || encodeDotInKeys
            || encodeValuesOnly
            || strictNullHandling
            || skipNulls
            || allowEmptyLists
            || !ReferenceEquals(generator, IndicesGenerator)
            || commaRoundTrip
            || compactNulls
            || data is not IDictionary
        )
            return false;

        var path = new StringBuilder(prefix);
        var current = data;
        var entered = new List<object>();

        try
        {
            while (true)
            {
                switch (current)
                {
                    case IDictionary map when !sideChannel.Enter(map):
                        throw new InvalidOperationException("Cyclic object value");
                    case IDictionary map:
                        entered.Add(map);

                        if (map.Count != 1)
                            return false;

                        DictionaryEntry only = default;
                        var found = false;
                        foreach (DictionaryEntry entry in map)
                        {
                            only = entry;
                            found = true;
                            break;
                        }

                        if (!found)
                            return false;

                        path.Append('[').Append(StringifyKey(only.Key)).Append(']');
                        current = only.Value;
                        continue;
                    case DateTime dt:
                        current = serializeDate is null ? dt.ToString("o") : serializeDate(dt);
                        continue;
                    case null:
                        result = new List<object?>
                        {
                            $"{formatter(path.ToString())}={formatter(string.Empty)}"
                        };
                        return true;
                }

                current = ToIsoText(current) ?? current;
                if (!Utils.IsNonNullishPrimitive(current) && current is not byte[]) return false;
                var value = current switch
                {
                    bool b => b ? "true" : "false",
                    byte[] bytes => BytesToString(bytes, charset),
                    _ => Utils.ToJsString(current)
                };
                result = new List<object?>
                {
                    $"{formatter(path.ToString())}={formatter(value)}"
                };
                return true;
            }
        }
        finally
        {
            for (var i = entered.Count - 1; i >= 0; i--)
                sideChannel.Exit(entered[i]);
        }
    }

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

    private static KeyPathNode BuildSequenceChildPath(
        KeyPathNode adjustedPath,
        string encodedKey,
        ListFormatGenerator generator
    )
    {
        if (ReferenceEquals(generator, BracketsGenerator))
            return adjustedPath.Append("[]");

        if (ReferenceEquals(generator, RepeatGenerator) || ReferenceEquals(generator, CommaGenerator))
            return adjustedPath;

        // Unknown generators may produce arbitrary shape; preserve behavior via one materialized fallback.
        return KeyPathNode.FromMaterialized(
            generator(adjustedPath.Materialize(), encodedKey)
        );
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

    /// <summary>
    ///     Converts an object key into a non-null string representation.
    /// </summary>
    /// <param name="key">The key to stringify.</param>
    /// <returns>The key text, or an empty string when the key is null.</returns>
    private static string StringifyKey(object? key) => key is null ? string.Empty : Utils.ToKeyString(key);

    /// <summary>
    ///     Parses integer-like keys used for list/array element lookup.
    /// </summary>
    /// <param name="key">Candidate key value.</param>
    /// <param name="index">Parsed index when the method returns <see langword="true" />.</param>
    /// <returns>
    ///     <see langword="true" /> when the key is an accepted integer representation; otherwise
    ///     <see langword="false" />.
    /// </returns>
    private static bool TryGetIndex(object? key, out int index)
    {
        switch (key)
        {
            case int i:
                index = i;
                return true;
            case long l and >= int.MinValue and <= int.MaxValue:
                index = (int)l;
                return true;
            case short s:
                index = s;
                return true;
            case sbyte sb:
                index = sb;
                return true;
            case byte b:
                index = b;
                return true;
            case ushort us:
                index = us;
                return true;
            case uint ui and <= int.MaxValue:
                index = (int)ui;
                return true;
            case ulong ul and <= int.MaxValue:
                index = (int)ul;
                return true;
            case string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed):
                index = parsed;
                return true;
        }

        index = -1;
        return false;
    }

    /// <summary>
    ///     Attempts to parse an index key and returns <c>-1</c> when parsing fails.
    /// </summary>
    /// <param name="key">Candidate key value.</param>
    /// <returns>The parsed index, or <c>-1</c> when unavailable.</returns>
    private static int CoerceIndexOrMinusOne(object? key) => TryGetIndex(key, out var idx) ? idx : -1;

    /// <summary>
    ///     Decodes byte content using the preferred charset with UTF-8 fallback on decoder failures.
    /// </summary>
    /// <param name="bytes">The bytes to decode.</param>
    /// <param name="charset">Preferred character set.</param>
    /// <returns>A decoded string representation.</returns>
    internal static string BytesToString(byte[] bytes, Encoding charset)
    {
        try
        {
            return charset.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.UTF8.GetString(bytes);
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8.GetString(bytes);
        }
    }

    /// <summary>
    ///     Materializes an enumerable into a list of boxed objects.
    /// </summary>
    /// <param name="source">Source enumerable to materialize.</param>
    /// <returns>A list containing all source elements.</returns>
    private static List<object?> MaterializeObjectList(IEnumerable source)
    {
        return source is ICollection collection ? [with(collection.Count), .. source] : [.. source];
    }
}
