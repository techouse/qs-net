using System;
using System.Collections;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Dictionaries that have only generic interfaces are written like any other dictionary.
/// </summary>
public class EncodeGenericDictionaryTests
{
    // Each makes a dictionary with the same entries, in the same order.
    private static readonly Dictionary<string, Func<List<KeyValuePair<string, object?>>, object>> Kinds = new()
    {
        ["ExpandoObject"] = entries =>
        {
            IDictionary<string, object?> expando = new ExpandoObject();
            foreach (var entry in entries)
                expando[entry.Key] = entry.Value;
            return expando;
        },
        ["IDictionary<string, object?>"] = entries => new Mutable<string, object?>(entries),
        ["IReadOnlyDictionary<string, object?>"] = entries => new ReadOnly<string, object?>(entries),
        ["IDictionary<object, object?>"] = entries => new Mutable<object, object?>(
            entries.Select(e => new KeyValuePair<object, object?>(e.Key, e.Value)))
    };

    public static TheoryData<string> KindNames => [.. Kinds.Keys];

    private static List<KeyValuePair<string, object?>> Entries(Func<List<KeyValuePair<string, object?>>, object> make)
    {
        return
        [
            new("z", "1 2"),
            new("a.b", new List<object?> { "c", null, "d,e" }),
            new("n", null),
            new("when", new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc)),
            new("in", make([new("y", new byte[] { 0x68, 0x69 }), new("x", new List<object?>())])),
            new("flag", true),
            new("", "empty")
        ];
    }

    private static object Plain(List<KeyValuePair<string, object?>> entries)
    {
        var map = new Dictionary<string, object?>();
        foreach (var entry in entries)
            map[entry.Key] = entry.Value;
        return map;
    }

    // Root, nested, in a list, in a list of lists and beside plain values.
    private static IEnumerable<object> Placements(Func<List<KeyValuePair<string, object?>>, object> make)
    {
        yield return make(Entries(make));
        yield return new Dictionary<string, object?> { ["a"] = make(Entries(make)) };
        yield return new Dictionary<string, object?> { ["a"] = new List<object?> { make(Entries(make)) } };
        yield return new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { "v", new List<object?> { make(Entries(make)), "w" } }
        };
        yield return new Dictionary<string, object?> { ["a"] = new object?[] { make([]), "v" }, ["b"] = make([]) };
        yield return new List<object?> { make(Entries(make)) };
    }

    private static IEnumerable<EncodeOptions> Options()
    {
        foreach (var format in new[] { ListFormat.Indices, ListFormat.Brackets, ListFormat.Repeat, ListFormat.Comma })
        {
            yield return new EncodeOptions { ListFormat = format };
            yield return new EncodeOptions { ListFormat = format, Encode = false, AllowDots = true };
            yield return new EncodeOptions { ListFormat = format, AllowDots = true, EncodeDotInKeys = true };
            yield return new EncodeOptions { ListFormat = format, EncodeValuesOnly = true, SkipNulls = true };
            yield return new EncodeOptions { ListFormat = format, StrictNullHandling = true, AllowEmptyLists = true };
            yield return new EncodeOptions
            {
                ListFormat = format,
                CommaRoundTrip = true,
                CommaCompactNulls = true,
                Charset = Encoding.Latin1,
                AddQueryPrefix = true
            };
            yield return new EncodeOptions
            {
                ListFormat = format,
                Sort = (x, y) => string.CompareOrdinal(x?.ToString(), y?.ToString())
            };
            yield return new EncodeOptions
            {
                ListFormat = format,
                Filter = new IterableFilter(new object?[] { "a", "in", "z", "y", 0, 1, "0", "a.b", null })
            };
            yield return new EncodeOptions
            {
                ListFormat = format,
                Filter = new FunctionFilter((prefix, value) => prefix.EndsWith("z]") ? "f" : value)
            };
        }
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public void Encode_WritesItLikeADictionaryWhereverItIs(string kind)
    {
        var expected = Placements(Plain).ToList();
        var actual = Placements(Kinds[kind]).ToList();

        foreach (var options in Options())
            for (var i = 0; i < expected.Count; i++)
                Qs.Encode(actual[i], options).Should().Be(Qs.Encode(expected[i], options),
                    "placement {0} with {1}", i, options);
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public void Encode_GivesACustomEncoderTheSameCalls(string kind)
    {
        foreach (var format in new[] { ListFormat.Indices, ListFormat.Brackets, ListFormat.Repeat })
        {
            var expected = Placements(Plain).Select(data => Calls(data, format)).ToList();
            var actual = Placements(Kinds[kind]).Select(data => Calls(data, format)).ToList();

            actual.Should().BeEquivalentTo(expected, o => o.WithStrictOrdering());
        }

        return;

        static List<string> Calls(object data, ListFormat format)
        {
            var calls = new List<string>();
            Qs.Encode(data, new EncodeOptions
            {
                ListFormat = format,
                Encoder = (value, _, _) =>
                {
                    calls.Add(value?.ToString() ?? "null");
                    return "e";
                }
            });
            return calls;
        }
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public void Encode_ThrowsForACycleLikeADictionary(string kind)
    {
        var entries = new List<KeyValuePair<string, object?>> { new("b", "c") };
        var map = Kinds[kind](entries);
        Set(map, "self", map);
        var list = new List<object?>();
        var holder = Kinds[kind]([new("list", list)]);
        list.Add(holder);

        foreach (var data in new object[] { map, holder })
        {
            var act = () => Qs.Encode(new Dictionary<string, object?> { ["a"] = data });
            act.Should().Throw<InvalidOperationException>().WithMessage("Cyclic object value");
        }

        // A comma list writes it as a map, so it goes no further.
        Qs.Encode(new Dictionary<string, object?> { ["a"] = list },
                new EncodeOptions { ListFormat = ListFormat.Comma, Encode = false })
            .Should().Be("a=[object Object]");
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public void Encode_CountsItsDepthLikeADictionary(string kind)
    {
        foreach (var depth in new[] { 0, 1, 2, 3, 4 })
        {
            var options = new EncodeOptions { Depth = depth };
            Outcome(Kinds[kind]).Should().Be(Outcome(Plain), "MaxDepth {0}", depth);
            continue;

            string Outcome(Func<List<KeyValuePair<string, object?>>, object> make)
            {
                var data = new Dictionary<string, object?>
                {
                    ["a"] = make([new("b", make([new("c", new List<object?> { make([new("d", "e")]) })]))])
                };
                try
                {
                    return Qs.Encode(data, options);
                }
                catch (InvalidOperationException e)
                {
                    return e.Message;
                }
            }
        }
    }

    [Fact]
    public void Encode_WritesAJsonObjectLikeADictionary()
    {
        var json = new JsonObject
        {
            ["b"] = "c",
            ["list"] = new JsonArray(1, null, true),
            ["in"] = new JsonObject { ["d"] = 2.5 }
        };

        Qs.Encode(json, new EncodeOptions { Encode = false })
            .Should().Be("b=c&list[0]=1&list[1]=&list[2]=true&in[d]=2.5");
        Qs.Encode(new Dictionary<string, object?> { ["a"] = json }, new EncodeOptions { Encode = false })
            .Should().Be("a[b]=c&a[list][0]=1&a[list][1]=&a[list][2]=true&a[in][d]=2.5");
        Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { json } },
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma })
            .Should().Be("a=[object Object]");
    }

    [Fact]
    public void Encode_WritesOtherKeyAndValueTypesInEnumerationOrder()
    {
        var mutable = new Mutable<int, int>([new(2, 20), new(1, 10)]);
        var readOnly = new ReadOnly<string, string>([new("b", "1"), new("a", "2")]);
        var both = new Dictionary<string, object?> { ["m"] = mutable, ["r"] = readOnly };

        Qs.Encode(both, new EncodeOptions { Encode = false }).Should().Be("m[2]=20&m[1]=10&r[b]=1&r[a]=2");
        Qs.Encode(mutable, new EncodeOptions { Encode = false }).Should().Be("2=20&1=10");
        Qs.Encode(both, new EncodeOptions { Encode = false, Filter = new IterableFilter(new object?[] { "m", 1, "2" }) })
            .Should().Be("m[1]=10");
    }

    [Fact]
    public void Encode_TakesADictionaryFromAFunctionFilter()
    {
        foreach (var replaced in new[] { "", "a" })
        {
            var options = new EncodeOptions
            {
                Encode = false,
                Filter = new FunctionFilter((prefix, value) =>
                    prefix == replaced ? new ReadOnly<string, int>([new("x", 1)]) : value)
            };

            Qs.Encode(new Dictionary<string, object?> { ["a"] = "v" }, options)
                .Should().Be(replaced.Length == 0 ? "x=1" : "a[x]=1");
        }
    }

    [Fact]
    public void Encode_TakesTheValueOfAnIterableFilterEntry()
    {
        IDictionary<string, object?> entry = new ExpandoObject();
        entry["value"] = "v";
        var options = new EncodeOptions { Encode = false, Filter = new IterableFilter(new object?[] { "a", entry }) };

        // Like any dictionary entry with a "value", it gives the value; its key is the text of the entry itself.
        Qs.Encode(new Dictionary<string, object?> { ["a"] = new Dictionary<string, object?> { ["b"] = "c" } }, options)
            .Should().Be("a[System.Dynamic.ExpandoObject]=v");
    }

    [Fact]
    public void Encode_LeavesATypeThatIsAlsoAListAsAList()
    {
        var options = new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = new ListAndDictionary() }, options)
            .Should().Be("a=x,y");
        Qs.Encode(new Dictionary<string, object?> { ["a"] = new GenericListAndDictionary() }, options)
            .Should().Be("a=x,y");
        Qs.Encode(new Dictionary<string, object?> { ["a"] = new EnumerableAndDictionary() }, options)
            .Should().Be("a=x,y");
    }

    [Theory]
    [InlineData("entries")]
    [InlineData("values")]
    public void Encode_ReadsTheEntriesOfADictionaryWhoseOtherEnumeratorGivesSomethingElse(string other)
    {
        var options = new EncodeOptions { Encode = false };
        var map = new OtherEnumerator(other);

        Qs.Encode(map, options).Should().Be("x=1&y=2");
        Qs.Encode(new Dictionary<string, object?> { ["a"] = map }, options).Should().Be("a[x]=1&a[y]=2");
    }

    [Fact]
    public void Encode_PassesOnWhatTheEnumeratorOfADictionaryThrows()
    {
        var act = () => Qs.Encode(new Dictionary<string, object?> { ["a"] = new OtherEnumerator("throws") });

        act.Should().Throw<NotSupportedException>().WithMessage("own");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Encode_WritesTheTextOfABytesInANestedCommaList(bool encode, bool latin1)
    {
        var charset = latin1 ? Encoding.Latin1 : Encoding.UTF8;
        var options = new EncodeOptions { ListFormat = ListFormat.Comma, Encode = encode, Charset = charset };
        var bytes = charset.GetBytes("é b");
        var nested = new List<object?> { new List<object?> { bytes, "c" }, new object?[] { new List<object?> { bytes } } };
        var text = new List<object?> { new List<object?> { "é b", "c" }, new object?[] { new List<object?> { "é b" } } };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = nested }, options)
            .Should().Be(Qs.Encode(new Dictionary<string, object?> { ["a"] = text }, options))
            .And.NotContain("Byte");
    }

    private static void Set(object map, string key, object? value)
    {
        switch (map)
        {
            case IDictionary<string, object?> strings:
                strings[key] = value;
                break;
            case IDictionary<object, object?> objects:
                objects[key] = value;
                break;
            case ReadOnly<string, object?> readOnly:
                readOnly.Entries.Add(new KeyValuePair<string, object?>(key, value));
                break;
        }
    }

    private sealed class ReadOnly<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> entries)
        : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
    {
        public List<KeyValuePair<TKey, TValue>> Entries { get; } = entries.ToList();
        public TValue this[TKey key] => Entries.First(e => e.Key.Equals(key)).Value;
        public IEnumerable<TKey> Keys => Entries.Select(e => e.Key);
        public IEnumerable<TValue> Values => Entries.Select(e => e.Value);
        public int Count => Entries.Count;
        public bool ContainsKey(TKey key) => Entries.Any(e => e.Key.Equals(key));

        public bool TryGetValue(TKey key, out TValue value)
        {
            var found = ContainsKey(key);
            value = found ? this[key] : default!;
            return found;
        }

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => Entries.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class Mutable<TKey, TValue> : IDictionary<TKey, TValue> where TKey : notnull
    {
        private readonly OrderedDictionary<TKey, TValue> _map = new();

        public Mutable(IEnumerable<KeyValuePair<TKey, TValue>> entries)
        {
            foreach (var entry in entries)
                _map.Add(entry.Key, entry.Value);
        }

        public TValue this[TKey key]
        {
            get => _map[key];
            set => _map[key] = value;
        }

        public ICollection<TKey> Keys => _map.Keys;
        public ICollection<TValue> Values => _map.Values;
        public int Count => _map.Count;
        public bool IsReadOnly => false;
        public void Add(TKey key, TValue value) => _map.Add(key, value);
        public void Add(KeyValuePair<TKey, TValue> item) => _map.Add(item.Key, item.Value);
        public void Clear() => _map.Clear();
        public bool Contains(KeyValuePair<TKey, TValue> item) => _map.Contains(item);
        public bool ContainsKey(TKey key) => _map.ContainsKey(key);

        public void CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) =>
            ((ICollection<KeyValuePair<TKey, TValue>>)_map).CopyTo(array, arrayIndex);

        public bool Remove(TKey key) => _map.Remove(key);
        public bool Remove(KeyValuePair<TKey, TValue> item) => _map.Remove(item.Key);
        public bool TryGetValue(TKey key, out TValue value) => _map.TryGetValue(key, out value!);
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => _map.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ListAndDictionary : List<object?>, IReadOnlyDictionary<string, int>
    {
        public ListAndDictionary() : base(["x", "y"]) { }
        public int this[string key] => 1;
        public IEnumerable<string> Keys => ["k"];
        public IEnumerable<int> Values => [1];
        public bool ContainsKey(string key) => true;

        public bool TryGetValue(string key, out int value)
        {
            value = 1;
            return true;
        }

        IEnumerator<KeyValuePair<string, int>> IEnumerable<KeyValuePair<string, int>>.GetEnumerator() =>
            new List<KeyValuePair<string, int>> { new("k", 1) }.GetEnumerator();
    }

    // The enumerator without a type gives DictionaryEntry items or the values, unlike the one with a type.
    private sealed class OtherEnumerator(string other) : IReadOnlyDictionary<string, int>
    {
        private readonly Dictionary<string, int> _map = new() { ["x"] = 1, ["y"] = 2 };
        public int this[string key] => _map[key];
        public IEnumerable<string> Keys => _map.Keys;
        public IEnumerable<int> Values => _map.Values;
        public int Count => _map.Count;
        public bool ContainsKey(string key) => _map.ContainsKey(key);
        public bool TryGetValue(string key, out int value) => _map.TryGetValue(key, out value);

        public IEnumerator<KeyValuePair<string, int>> GetEnumerator() =>
            other == "throws" ? throw new NotSupportedException("own") : _map.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() =>
            other == "entries" ? ((IDictionary)_map).GetEnumerator() : _map.Values.GetEnumerator();
    }

    [Fact]
    public void ShouldPreserveReferenceDistinctValueEqualKeysInGenericDictionary()
    {
        var k1 = new ValueEqualKey("a");
        var k2 = new ValueEqualKey("b");
        var generic = new GenericOnlyRefKeyDict(
        [
            new KeyValuePair<ValueEqualKey, object?>(k1, "1"),
            new KeyValuePair<ValueEqualKey, object?>(k2, "2")
        ]);
        var raw = new EncodeOptions { Encode = false };

        Qs.Encode(generic, raw).Should().Be("a=1&b=2");
        Qs.Encode(new Dictionary<string, object?> { ["root"] = generic }, raw)
            .Should().Be("root[a]=1&root[b]=2");

        var sorted = new EncodeOptions
        {
            Encode = false,
            Sort = (a, b) => string.CompareOrdinal(b?.ToString(), a?.ToString())
        };
        Qs.Encode(new Dictionary<string, object?> { ["root"] = generic }, sorted)
            .Should().Be("root[b]=2&root[a]=1");

        var filtered = new EncodeOptions
        {
            Encode = false,
            Filter = new IterableFilter(new object[] { "root", k2 })
        };
        Qs.Encode(new Dictionary<string, object?> { ["root"] = generic }, filtered)
            .Should().Be("root[b]=2");

        // Cover PreservedKeyDictionary surface directly (reference overwrite, value fallback, enumeration).
        var dict = new QsNet.Internal.PreservedKeyDictionary(2);
        dict.Add(k1, "1");
        dict[k2] = "2";
        dict[k1] = "1b";
        dict.Count.Should().Be(2);
        dict.IsFixedSize.Should().BeFalse();
        dict.IsReadOnly.Should().BeFalse();
        dict.IsSynchronized.Should().BeFalse();
        dict.SyncRoot.Should().BeSameAs(dict);
        dict.Keys.Count.Should().Be(2);
        dict.Values.Count.Should().Be(2);
        dict[k1].Should().Be("1b");
        dict[k2].Should().Be("2");
        dict.Contains(new ValueEqualKey("probe")).Should().BeTrue();
        dict[new ValueEqualKey("probe")].Should().Be("2");
        dict.Contains("missing").Should().BeFalse();
        dict["missing"].Should().BeNull();
        var copied = new DictionaryEntry[2];
        dict.CopyTo(copied, 0);
        copied[0].Key.Should().BeSameAs(k1);
        var e = dict.GetEnumerator();
        e.MoveNext().Should().BeTrue();
        e.Key.Should().BeSameAs(k1);
        e.Value.Should().Be("1b");
        e.Current.Should().Be(e.Entry);
        e.Reset();
        e.MoveNext().Should().BeTrue();
        ((IEnumerable)dict).GetEnumerator().MoveNext().Should().BeTrue();
        Action remove = () => dict.Remove(k1);
        remove.Should().Throw<NotSupportedException>();
        dict.Clear();
        dict.Count.Should().Be(0);
    }

    private sealed class ValueEqualKey(string label)
    {
        public override bool Equals(object? obj) => obj is ValueEqualKey;
        public override int GetHashCode() => 42;
        public override string ToString() => label;
    }

    private sealed class GenericOnlyRefKeyDict(List<KeyValuePair<ValueEqualKey, object?>> entries)
        : IReadOnlyDictionary<ValueEqualKey, object?>
    {
        public object? this[ValueEqualKey key] => throw new NotSupportedException();
        public IEnumerable<ValueEqualKey> Keys => throw new NotSupportedException();
        public IEnumerable<object?> Values => throw new NotSupportedException();
        public int Count => entries.Count;
        public bool ContainsKey(ValueEqualKey key) => false;
        public bool TryGetValue(ValueEqualKey key, out object? value) { value = null; return false; }
        public IEnumerator<KeyValuePair<ValueEqualKey, object?>> GetEnumerator() => entries.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Not a list, but what it enumerates are not its entries.
    private sealed class EnumerableAndDictionary : IEnumerable<string>, IReadOnlyDictionary<string, int>
    {
        public int this[string key] => 1;
        public IEnumerable<string> Keys => ["k"];
        public IEnumerable<int> Values => [1];
        public int Count => 1;
        public bool ContainsKey(string key) => true;

        public bool TryGetValue(string key, out int value)
        {
            value = 1;
            return true;
        }

        public IEnumerator<string> GetEnumerator() => new List<string> { "x", "y" }.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        IEnumerator<KeyValuePair<string, int>> IEnumerable<KeyValuePair<string, int>>.GetEnumerator() =>
            new List<KeyValuePair<string, int>> { new("k", 1) }.GetEnumerator();
    }

    // A list through the generic interface only.
    private sealed class GenericListAndDictionary : IReadOnlyList<string>, IReadOnlyDictionary<string, object?>
    {
        public string this[int index] => index == 0 ? "x" : "y";
        public object this[string key] => 1;
        public IEnumerable<string> Keys => ["k"];
        public IEnumerable<object?> Values => [1];
        int IReadOnlyCollection<string>.Count => 2;
        int IReadOnlyCollection<KeyValuePair<string, object?>>.Count => 1;
        public bool ContainsKey(string key) => true;

        public bool TryGetValue(string key, out object? value)
        {
            value = 1;
            return true;
        }

        public IEnumerator<string> GetEnumerator() => new List<string> { "x", "y" }.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        IEnumerator<KeyValuePair<string, object?>> IEnumerable<KeyValuePair<string, object?>>.GetEnumerator() =>
            new List<KeyValuePair<string, object?>> { new("k", 1) }.GetEnumerator();
    }
}
