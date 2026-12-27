#if NETSTANDARD2_0
using System;
using System.Collections.Generic;
#endif
using System.Collections;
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
// S2333 sees one file at a time; Encoder is split across the Encoder*.cs files.
#pragma warning disable S2333
internal static partial class Encoder
#pragma warning restore S2333
{
    private static readonly Formatter IdentityFormatter = s => s;
    private static readonly ListFormatGenerator IndicesGenerator = ListFormat.Indices.GetGenerator();
    private static readonly ListFormatGenerator BracketsGenerator = ListFormat.Brackets.GetGenerator();
    private static readonly ListFormatGenerator RepeatGenerator = ListFormat.Repeat.GetGenerator();
    private static readonly ListFormatGenerator CommaGenerator = ListFormat.Comma.GetGenerator();
    private static readonly List<object?> EmptyValues = [];

    private static readonly Type? DynamicInterfaceCastableType =
#if NET6_0_OR_GREATER
        typeof(IDynamicInterfaceCastable);
#else
        Type.GetType("System.Runtime.InteropServices.IDynamicInterfaceCastable");

    // The netstandard2.0 build has neither type, but the runtime it is used on may.
    private static readonly Type? DateOnlyType = Type.GetType("System.DateOnly");

    private static readonly Type? TimeOnlyType = Type.GetType("System.TimeOnly");
#endif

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
                                    when dObj.TryGetValue(key, out var got):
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
                                    if (map.Contains(key))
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
