using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using QsNet.RestSharp;
using global::RestSharp;
using Xunit;

namespace QsNet.RestSharp.Tests;

public class QsNetRestRequestExtensionsTests
{
    [Fact]
    public void AddQsQueryParameters_ShouldThrow_WhenRequestIsNull()
    {
        RestRequest request = null!;

        var act = () => request.AddQsQueryParameters(new { a = "b" });

        act.Should().Throw<ArgumentNullException>().WithParameterName("request");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldWriteDatesAndTimesAsValues()
    {
        var request = new RestRequest("products");

        request.AddQsQueryParameters(new { d = new DateOnly(2024, 1, 2), t = new TimeOnly(3, 4, 5) });

        request.Parameters.Select(p => $"{p.Name}={p.Value}")
            .Should().Equal("d=2024-01-02", "t=03%3A04%3A05.0000000");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldReturnSameRequestUnchanged_WhenValuesNull()
    {
        var request = new RestRequest("products");

        var result = request.AddQsQueryParameters(null);

        result.Should().BeSameAs(request);
        request.Parameters.Should().BeEmpty();
    }

    [Fact]
    public void AddQsQueryParameters_ShouldReturnSameRequestUnchanged_WhenEncodedOutputEmpty()
    {
        var request = new RestRequest("products");

        var result = request.AddQsQueryParameters(new Dictionary<string, object?>());

        result.Should().BeSameAs(request);
        request.Parameters.Should().BeEmpty();
    }

    [Fact]
    public void AddQsQueryParameters_ShouldAppendSimpleObject()
    {
        var request = new RestRequest("products")
            .AddQsQueryParameters(new { name = "John" });

        BuildUriString(request).Should().Be("https://api.example.com/products?name=John");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldAppendNestedObjectWithBracketNotation()
    {
        var request = new RestRequest("products")
            .AddQsQueryParameters(new { filter = new { where = new { name = "John" } } });

        var uri = BuildUriString(request);

        uri.Should().Contain("filter%5Bwhere%5D%5Bname%5D=John");
        uri.Should().NotContain("%255B");
        uri.Should().NotContain("query=");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldAppendArraysWithQsNetDefaults()
    {
        var request = new RestRequest("products")
            .AddQsQueryParameters(new { tags = (string[])["a", "b"] });

        BuildUriString(request).Should().Be("https://api.example.com/products?tags%5B0%5D=a&tags%5B1%5D=b");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldAppendListsOfComplexObjects()
    {
        var request = new RestRequest("users")
            .AddQsQueryParameters(
                new UserQuery
                {
                    Roles = [new Role { Name = "Developer", Level = 1 }],
                }
            );

        var uri = BuildUriString(request);

        uri.Should().Contain("Roles%5B0%5D%5BName%5D=Developer");
        uri.Should().Contain("Roles%5B0%5D%5BLevel%5D=1");
        uri.Should().NotContain("%255B");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldAppendDictionaryInput()
    {
        var values = new Dictionary<string, object?>
        {
            ["filter"] = new Dictionary<string, object?> { ["name"] = "John" },
        };

        var request = new RestRequest("products").AddQsQueryParameters(values);

        BuildUriString(request).Should().Be("https://api.example.com/products?filter%5Bname%5D=John");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldAppendNonGenericDictionaryInput()
    {
        var values = new Hashtable
        {
            ["filter"] = new Hashtable { ["name"] = "John" },
        };

        var request = new RestRequest("products").AddQsQueryParameters(values);

        BuildUriString(request).Should().Be("https://api.example.com/products?filter%5Bname%5D=John");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldAppendKeyValuePairSequenceInput()
    {
        var values = new List<KeyValuePair<string, object?>>
        {
            new("filter", new Dictionary<string, object?> { ["name"] = "John" }),
        };

        var request = new RestRequest("products").AddQsQueryParameters(values);

        BuildUriString(request).Should().Be("https://api.example.com/products?filter%5Bname%5D=John");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldPreserveExistingResourceQueryString()
    {
        var request = new RestRequest("products?existing=1")
            .AddQsQueryParameters(new { filter = new { name = "John" } });

        BuildUriString(request).Should().Be("https://api.example.com/products?existing=1&filter%5Bname%5D=John");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldPreserveExistingQueryParameters()
    {
        var request = new RestRequest("products")
            .AddQueryParameter("existing", "1")
            .AddQsQueryParameters(new { filter = new { name = "John" } });

        BuildUriString(request).Should().Be("https://api.example.com/products?existing=1&filter%5Bname%5D=John");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldPreserveDuplicateKeys()
    {
        var request = new RestRequest("products")
            .AddQsQueryParameters(
                new { tags = (string[])["a", "b"] },
                new EncodeOptions(ListFormat.Repeat)
            );

        BuildUriString(request).Should().Be("https://api.example.com/products?tags=a&tags=b");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldPreserveEmptyValues()
    {
        var request = new RestRequest("products")
            .AddQsQueryParameters(new Dictionary<string, object?> { ["name"] = "" });

        BuildUriString(request).Should().Be("https://api.example.com/products?name=");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldPreserveKeyOnlyPairs()
    {
        var request = new RestRequest("products")
            .AddQsQueryParameters(
                new Dictionary<string, object?> { ["name"] = null },
                new EncodeOptions { StrictNullHandling = true }
            );

        BuildUriString(request).Should().Be("https://api.example.com/products?name");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldForceNoQueryPrefix()
    {
        var request = new RestRequest("products")
            .AddQsQueryParameters(new { name = "John" }, new EncodeOptions { AddQueryPrefix = true });

        BuildUriString(request).Should().Be("https://api.example.com/products?name=John");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldThrow_WhenCustomDelimiterCannotBePreservedByRestSharp()
    {
        var request = new RestRequest("products");

        var act = () => request.AddQsQueryParameters(new { a = "b", c = "d" }, new EncodeOptions { Delimiter = ";" });

        act.Should()
            .Throw<NotSupportedException>()
            .WithMessage("*default '&' delimiter*");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldAllowCustomDelimiter_WhenEncodedOutputEmpty()
    {
        var request = new RestRequest("products");

        var result = request.AddQsQueryParameters(new Dictionary<string, object?>(), new EncodeOptions { Delimiter = ";" });

        result.Should().BeSameAs(request);
        request.Parameters.Should().BeEmpty();
    }

    [Fact]
    public void AddQsQueryParameters_ShouldThrowForCyclicDictionary()
    {
        var values = new Dictionary<string, object?>();
        values["self"] = values;

        var request = new RestRequest("products");
        var act = () => request.AddQsQueryParameters(values);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Cyclic object value*");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldAllowSharedSiblingReferences()
    {
        var shared = new { name = "John" };

        var request = new RestRequest("products")
            .AddQsQueryParameters(new { first = shared, second = shared });

        var uri = BuildUriString(request);

        uri.Should().Contain("first%5Bname%5D=John");
        uri.Should().Contain("second%5Bname%5D=John");
    }

    private static string BuildUriString(RestRequest request)
    {
        using var client = new RestClient("https://api.example.com");

        return client.BuildUriString(request);
    }

    private sealed class UserQuery
    {
        public List<Role> Roles { get; init; } = [];
    }

    private sealed class Role
    {
        public string Name { get; init; } = string.Empty;

        public int Level { get; init; }
    }

    [Theory]
    [MemberData(nameof(GenericDictionaries))]
    public void AddQsQueryParameters_ShouldWriteADictionaryWithOnlyGenericInterfacesLikeTheEncoder(object dictionary)
    {
        var nested = new Dictionary<string, object?> { ["in"] = dictionary };

        BuildUriString(new RestRequest("products").AddQsQueryParameters(dictionary)).Split('?')[1].Should().Be(Qs.Encode(dictionary));
        BuildUriString(new RestRequest("products").AddQsQueryParameters(nested)).Split('?')[1].Should().Be(Qs.Encode(nested));
        Qs.Encode(dictionary).Should().Be("1=x&2=y");
    }

    public static IEnumerable<object[]> GenericDictionaries() =>
    [
        [new OnlyReadOnly<string, string>(new() { ["1"] = "x", ["2"] = "y" })],
        [new OnlyReadOnly<int, string>(new() { [1] = "x", [2] = "y" })],
        [new OnlyReadOnly<string, object?>(new() { ["1"] = "x", ["2"] = "y" })],
        [new JsonObject { ["1"] = "x", ["2"] = "y" }]
    ];

    [Fact]
    public void AddQsQueryParameters_ShouldWriteAJsonObjectLikeTheEncoder()
    {
        var json = new JsonObject
        {
            ["n"] = 1.5,
            ["t"] = true,
            ["list"] = new JsonArray("x", 2),
            ["in"] = new JsonObject { ["d"] = "z" }
        };

        BuildUriString(new RestRequest("products").AddQsQueryParameters(json)).Split('?')[1].Should().Be(Qs.Encode(json));
        Qs.Encode(json, new EncodeOptions { Encode = false }).Should().Be("n=1.5&t=true&list[0]=x&list[1]=2&in[d]=z");
    }

    [Fact]
    public void AddQsQueryParameters_ShouldThrowForACyclicDictionaryWithOnlyGenericInterfaces()
    {
        var entries = new Dictionary<string, object?>();
        var cyclic = new OnlyReadOnly<string, object?>(entries);
        entries["self"] = cyclic;

        var act = () => BuildUriString(new RestRequest("products").AddQsQueryParameters(cyclic)).Split('?')[1];

        act.Should().Throw<InvalidOperationException>().WithMessage("Cyclic object value");
    }

    private sealed class OnlyReadOnly<TKey, TValue>(Dictionary<TKey, TValue> entries) : IReadOnlyDictionary<TKey, TValue>
        where TKey : notnull
    {
        public TValue this[TKey key] => entries[key];
        public IEnumerable<TKey> Keys => entries.Keys;
        public IEnumerable<TValue> Values => entries.Values;
        public int Count => entries.Count;
        public bool ContainsKey(TKey key) => entries.ContainsKey(key);
        public bool TryGetValue(TKey key, out TValue value) => entries.TryGetValue(key, out value!);
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => entries.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void AddQsQueryParameters_ShouldFormatNonStringAndNullKeysLikeTheEncoder()
    {
        var raw = new EncodeOptions { Encode = false };
        var boolDict = new OnlyReadOnly<bool, string>(new() { [true] = "a", [false] = "b" });
        var doubleDict = new OnlyReadOnly<double, string>(new() { [-0.0] = "z", [1e21] = "b", [0.00001] = "s" });
        var nullTextKeyDict = new OnlyReadOnly<object, string>(new() { [new NullToStringKey()] = "v", ["a"] = "1" });
        var collidingDict = new OnlyReadOnly<object, string>(new() { [1] = "int", ["1"] = "str" });
        var intDict = new OnlyReadOnly<int, string>(new() { [10] = "ten", [2] = "two" });
        var nestedNullKey = new Dictionary<string, object?>
        {
            ["in"] = new GenericOnlyNullKeyDict([new(null!, "skip"), new("a", "1")])
        };

        static string QueryOf(object value, EncodeOptions options)
        {
            var uri = BuildUriString(new RestRequest("products").AddQsQueryParameters(value, options));
            var q = uri.IndexOf('?');
            return q < 0 ? string.Empty : uri.Substring(q + 1);
        }

        foreach (var dict in new object[] { boolDict, doubleDict, collidingDict })
        {
            var nested = new Dictionary<string, object?> { ["in"] = dict };
            QueryOf(dict, raw).Should().Be(Qs.Encode(dict, raw));
            QueryOf(nested, raw).Should().Be(Qs.Encode(nested, raw));
        }

        var nestedNullTextKey = new Dictionary<string, object?> { ["in"] = nullTextKeyDict };
        QueryOf(nestedNullTextKey, raw).Should().Be(Qs.Encode(nestedNullTextKey, raw));

        var sortOpts = new EncodeOptions
        {
            Encode = false,
            Sort = (a, b) => a is int ai && b is int bi
                ? ai.CompareTo(bi)
                : string.CompareOrdinal(a?.ToString(), b?.ToString())
        };
        var nestedInt = new Dictionary<string, object?> { ["in"] = intDict };
        QueryOf(nestedInt, sortOpts).Should().Be(Qs.Encode(nestedInt, sortOpts));

        var strFilter = new EncodeOptions { Encode = false, Filter = new IterableFilter(new object[] { "in", "10" }) };
        QueryOf(nestedInt, strFilter).Should().Be(Qs.Encode(nestedInt, strFilter));

        QueryOf(nestedNullKey, raw).Should().Be(Qs.Encode(nestedNullKey, raw));

        var rootNullTextKey = new Dictionary<object, object?>
        {
            ["a"] = "1",
            [new NullToStringKey()] = "v"
        };
        var emptyNameRequest = new RestRequest("products");
        var actEmptyName = () => emptyNameRequest.AddQsQueryParameters(rootNullTextKey, raw);
        actEmptyName.Should().Throw<NotSupportedException>().WithMessage("*empty-name*");
        emptyNameRequest.Parameters.Should().BeEmpty();

        var emptyStringKeyRequest = new RestRequest("products");
        var actEmptyStringKey = () =>
            emptyStringKeyRequest.AddQsQueryParameters(new Dictionary<string, object?> { [""] = "v" }, raw);
        actEmptyStringKey.Should().Throw<NotSupportedException>().WithMessage("*empty-name*");
        emptyStringKeyRequest.Parameters.Should().BeEmpty();
    }

    [Fact]
    public void AddQsQueryParameters_ShouldPreserveReferenceDistinctValueEqualKeys()
    {
        var k1 = new ValueEqualKey("a");
        var k2 = new ValueEqualKey("b");
        var refDict = new Dictionary<ValueEqualKey, object?>(ReferenceKeyEqualityComparer.Instance)
        {
            [k1] = "1",
            [k2] = "2"
        };
        static string QueryOf(object value, EncodeOptions options)
        {
            var uri = BuildUriString(new RestRequest("products").AddQsQueryParameters(value, options));
            var q = uri.IndexOf('?');
            return q < 0 ? string.Empty : uri.Substring(q + 1);
        }

        var raw = new EncodeOptions { Encode = false };

        QueryOf(refDict, raw).Should().Be("a=1&b=2");
        QueryOf(new Dictionary<string, object?> { ["root"] = refDict }, raw)
            .Should().Be("root[a]=1&root[b]=2");

        var sorted = new EncodeOptions
        {
            Encode = false,
            Sort = (a, b) => string.CompareOrdinal(b?.ToString(), a?.ToString())
        };
        QueryOf(new Dictionary<string, object?> { ["root"] = refDict }, sorted)
            .Should().Be("root[b]=2&root[a]=1");

        var filtered = new EncodeOptions
        {
            Encode = false,
            Filter = new IterableFilter(new object[] { "root", k2 })
        };
        QueryOf(new Dictionary<string, object?> { ["root"] = refDict }, filtered)
            .Should().Be("root[b]=2");
    }

    private sealed class ValueEqualKey(string label)
    {
        public override bool Equals(object? obj) => obj is ValueEqualKey;
        public override int GetHashCode() => 42;
        public override string ToString() => label;
    }

    private sealed class ReferenceKeyEqualityComparer : IEqualityComparer<ValueEqualKey>
    {
        public static readonly ReferenceKeyEqualityComparer Instance = new();
        public bool Equals(ValueEqualKey? x, ValueEqualKey? y) => ReferenceEquals(x, y);
        public int GetHashCode(ValueEqualKey obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }

    private sealed class NullToStringKey
    {
        public override string? ToString() => null;
    }

    private sealed class GenericOnlyNullKeyDict(List<KeyValuePair<string, object?>> entries) : IDictionary<string, object?>
    {
        public object? this[string key] { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public ICollection<string> Keys => throw new NotSupportedException();
        public ICollection<object?> Values => throw new NotSupportedException();
        public int Count => entries.Count;
        public bool IsReadOnly => true;
        public void Add(string key, object? value) => throw new NotSupportedException();
        public void Add(KeyValuePair<string, object?> item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(KeyValuePair<string, object?> item) => false;
        public bool ContainsKey(string key) => false;
        public void CopyTo(KeyValuePair<string, object?>[] array, int arrayIndex) => throw new NotSupportedException();
        public bool Remove(string key) => throw new NotSupportedException();
        public bool Remove(KeyValuePair<string, object?> item) => throw new NotSupportedException();
        public bool TryGetValue(string key, out object? value) { value = null; return false; }
        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => entries.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
