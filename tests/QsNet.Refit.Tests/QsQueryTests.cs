using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using global::Refit;
using QsNet.Enums;
using QsNet.Models;
using Xunit;

namespace QsNet.Refit.Tests;

public class QsQueryTests
{
    [Fact]
    public void QsQuery_ShouldReturnEmptyValueForNull()
    {
        var query = QsQuery.From(null);

        query.Value.Should().BeEmpty();
        query.ToString().Should().BeEmpty();
    }

    [Fact]
    public void QsQuery_ShouldWriteDatesAndTimesAsValues()
    {
        var query = QsQuery.From(
            new { d = new DateOnly(2024, 1, 2), t = new TimeOnly(3, 4, 5) },
            new EncodeOptions { Encode = false });

        query.Value.Should().Be("d=2024-01-02&t=03:04:05.0000000");
    }

    [Fact]
    public void QsQuery_ShouldReturnEmptyValueForEmptyDictionary()
    {
        var query = QsQuery.From(new Dictionary<string, object?>());

        query.Value.Should().BeEmpty();
    }

    [Fact]
    public void QsQuery_ShouldMatchCoreEncodeForDictionaryInput()
    {
        var values = new Dictionary<string, object?>
        {
            ["filter"] = new Dictionary<string, object?> { ["name"] = "Alice" },
        };

        var query = QsQuery.From(values);

        query.Value.Should().Be(Qs.Encode(values));
    }

    [Fact]
    public void QsQuery_ShouldEncodeAnonymousObjectsWithNestedBracketNotation()
    {
        var query = QsQuery.From(new { filter = new { name = "Alice" } });

        query.Value.Should().Be("filter%5Bname%5D=Alice");
    }

    [Fact]
    public void QsQuery_ShouldEncodeArraysWithQsNetDefaults()
    {
        var query = QsQuery.From(new { tags = (string[])["one", "two"] });

        query.Value.Should().Be("tags%5B0%5D=one&tags%5B1%5D=two");
    }

    [Fact]
    public void QsQuery_ShouldEncodeNonGenericDictionaryInput()
    {
        var values = new Hashtable
        {
            ["filter"] = new Hashtable { ["name"] = "Alice" },
        };

        var query = QsQuery.From(values);

        query.Value.Should().Be("filter%5Bname%5D=Alice");
    }

    [Fact]
    public void QsQuery_ShouldEncodeKeyValuePairSequenceInput()
    {
        var values = new List<KeyValuePair<string, object?>>
        {
            new("filter", new Dictionary<string, object?> { ["name"] = "Alice" }),
        };

        var query = QsQuery.From(values);

        query.Value.Should().Be("filter%5Bname%5D=Alice");
    }

    [Fact]
    public void QsQuery_ShouldPassEncodeOptionsThroughAndForceNoQueryPrefix()
    {
        var query = QsQuery.From(
            new { tags = (string[])["one", "two"] },
            new EncodeOptions(ListFormat.Repeat) { AddQueryPrefix = true }
        );

        query.Value.Should().Be("tags=one&tags=two");
    }

    [Fact]
    public void QsQuery_ShouldThrowWhenCustomDelimiterCannotBePreservedByRefit()
    {
        var act = () => QsQuery.From(new { a = "b", c = "d" }, new EncodeOptions { Delimiter = ";" });

        act.Should()
            .Throw<NotSupportedException>()
            .WithMessage("*default '&' delimiter*");
    }

    [Fact]
    public void QsQuery_ShouldThrowWhenStrictNullHandlingProducesKeyOnlyPair()
    {
        var values = new Dictionary<string, object?> { ["a"] = null };

        var act = () => QsQuery.From(values, new EncodeOptions { StrictNullHandling = true });

        act.Should()
            .Throw<NotSupportedException>()
            .WithMessage("*key-only query pairs*");
    }

    [Fact]
    public void QsQuery_ShouldSupportAspNetCoreStyleIndexedListKeysWithAllowDots()
    {
        var query = QsQuery.From(
            new UserQuery
            {
                UserId = 1,
                Roles = [new Role { Name = "Developer", Level = 1 }],
            },
            new EncodeOptions { AllowDots = true }
        );

        query.Value.Should().Contain("UserId=1");
        query.Value.Should().Contain("Roles%5B0%5D.Name=Developer");
        query.Value.Should().Contain("Roles%5B0%5D.Level=1");
    }

    [Fact]
    public void QsQuery_ToString_ShouldReturnEncodedValue()
    {
        var query = new QsQuery(new { filter = new { name = "Alice" } });

        query.ToString().Should().Be(query.Value);
    }

    [Fact]
    public void QsQueryOfT_ShouldPreserveSourceAndEncodeValue()
    {
        var source = new UserQuery
        {
            UserId = 1,
            Roles = [new Role { Name = "Developer", Level = 1 }],
        };

        var query = QsQuery<UserQuery>.From(source, new EncodeOptions { AllowDots = true });

        query.Source.Should().BeSameAs(source);
        query.Value.Should().Contain("Roles%5B0%5D.Name=Developer");
        query.ToString().Should().Be(query.Value);
    }

    [Fact]
    public void QsQuery_ShouldThrowForCyclicDictionary()
    {
        var values = new Dictionary<string, object?>();
        values["self"] = values;

        var act = () => QsQuery.From(values);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Cyclic object value*");
    }

    [Fact]
    public void QsQuery_ShouldThrowForCyclicList()
    {
        var values = new List<object?>();
        values.Add(values);

        var act = () => QsQuery.From(values);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Cyclic object value*");
    }

    [Fact]
    public void QsQuery_ShouldThrowForCyclicObject()
    {
        var values = new CyclicValue();
        values.Self = values;

        var act = () => QsQuery.From(values);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Cyclic object value*");
    }

    [Fact]
    public void QsQuery_ShouldAllowSharedSiblingReferences()
    {
        var shared = new { name = "Alice" };

        var query = QsQuery.From(new { first = shared, second = shared });

        query.Value.Should().Contain("first%5Bname%5D=Alice");
        query.Value.Should().Contain("second%5Bname%5D=Alice");
    }

    [Fact]
    public async Task Refit_ShouldSendQueryWrapperWithoutDoubleEncoding()
    {
        var handler = new CaptureHandler();
        var api = CreateApi(handler);

        await api.Search(QsQuery.From(new { filter = new { name = "Alice" } }));

        handler.RequestUri.Should().NotBeNull();
        handler.RequestUri!.PathAndQuery.Should().Contain("filter%5Bname%5D=Alice");
        handler.RequestUri.PathAndQuery.Should().NotContain("query=");
        handler.RequestUri.PathAndQuery.Should().NotContain("%255B");
    }

    [Fact]
    public async Task Refit_ShouldPreserveRepeatedKeysWithRepeatListFormat()
    {
        var handler = new CaptureHandler();
        var api = CreateApi(handler);
        var query = QsQuery.From(
            new { tags = (string[])["one", "two"] },
            new EncodeOptions(ListFormat.Repeat)
        );

        await api.Search(query);

        handler.RequestUri.Should().NotBeNull();
        handler.RequestUri!.PathAndQuery.Should().Be("/users?tags=one&tags=two");
        handler.RequestUri.PathAndQuery.Should().NotContain("query=");
    }

    [Fact]
    public async Task Refit_ShouldPreserveRepeatedKeysWithBracketListFormat()
    {
        var handler = new CaptureHandler();
        var api = CreateApi(handler);
        var query = QsQuery.From(
            new { tags = (string[])["one", "two"] },
            new EncodeOptions(ListFormat.Brackets)
        );

        await api.Search(query);

        handler.RequestUri.Should().NotBeNull();
        handler.RequestUri!.PathAndQuery.Should().Be("/users?tags%5B%5D=one&tags%5B%5D=two");
        handler.RequestUri.PathAndQuery.Should().NotContain("query=");
        handler.RequestUri.PathAndQuery.Should().NotContain("%255B");
    }

    [Fact]
    public async Task Refit_ShouldSupportIssue1106StyleComplexListQuery()
    {
        var handler = new CaptureHandler();
        var api = CreateApi(handler);
        var query = QsQuery.From(
            new UserQuery
            {
                UserId = 1,
                Roles = [new Role { Name = "Developer", Level = 1 }],
            },
            new EncodeOptions { AllowDots = true }
        );

        await api.Search(query);

        handler.RequestUri.Should().NotBeNull();
        handler.RequestUri!.PathAndQuery.Should().Contain("UserId=1");
        handler.RequestUri.PathAndQuery.Should().Contain("Roles%5B0%5D.Name=Developer");
        handler.RequestUri.PathAndQuery.Should().Contain("Roles%5B0%5D.Level=1");
        handler.RequestUri.PathAndQuery.Should().NotContain("query=");
        handler.RequestUri.PathAndQuery.Should().NotContain("%255B");
    }

    [Fact]
    public async Task Refit_ShouldSupportGenericQueryWrapper()
    {
        var handler = new CaptureHandler();
        var api = CreateApi(handler);
        var source = new UserQuery
        {
            UserId = 1,
            Roles = [new Role { Name = "Developer", Level = 1 }],
        };

        await api.Search(QsQuery<UserQuery>.From(source, new EncodeOptions { AllowDots = true }));

        handler.RequestUri.Should().NotBeNull();
        handler.RequestUri!.PathAndQuery.Should().Contain("Roles%5B0%5D.Name=Developer");
        handler.RequestUri.PathAndQuery.Should().NotContain("query=");
        handler.RequestUri.PathAndQuery.Should().NotContain("%255B");
    }

    private static IQueryApi CreateApi(CaptureHandler handler)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.example.com"),
        };

        return RestService.For<IQueryApi>(client);
    }

    public interface IQueryApi
    {
#pragma warning disable RF006 // QsQuery intentionally uses Refit.Reflection for dictionary query-map interop.
        [Get("/users")]
        [QueryUriFormat(UriFormat.Unescaped)]
        Task<HttpResponseMessage> Search([Query] QsQuery query);

        [Get("/users")]
        [QueryUriFormat(UriFormat.Unescaped)]
        Task<HttpResponseMessage> Search([Query] QsQuery<UserQuery> query);
#pragma warning restore RF006
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            RequestUri = request.RequestUri;

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request }
            );
        }
    }

    public sealed class UserQuery
    {
        public int? UserId { get; init; }

        public List<Role> Roles { get; init; } = [];
    }

    public sealed class Role
    {
        public string Name { get; init; } = string.Empty;

        public int? Level { get; init; }
    }

    private sealed class CyclicValue
    {
        public CyclicValue? Self { get; set; }
    }

    [Theory]
    [MemberData(nameof(GenericDictionaries))]
    public void QsQuery_ShouldWriteADictionaryWithOnlyGenericInterfacesLikeTheEncoder(object dictionary)
    {
        var nested = new Dictionary<string, object?> { ["in"] = dictionary };

        QsQuery.From(dictionary).Value.Should().Be(Qs.Encode(dictionary));
        QsQuery.From(nested).Value.Should().Be(Qs.Encode(nested));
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
    public void QsQuery_ShouldWriteAJsonObjectLikeTheEncoder()
    {
        var json = new JsonObject
        {
            ["n"] = 1.5,
            ["t"] = true,
            ["list"] = new JsonArray("x", 2),
            ["in"] = new JsonObject { ["d"] = "z" }
        };

        QsQuery.From(json).Value.Should().Be(Qs.Encode(json));
        Qs.Encode(json, new EncodeOptions { Encode = false }).Should().Be("n=1.5&t=true&list[0]=x&list[1]=2&in[d]=z");
    }

    [Fact]
    public void QsQuery_ShouldThrowForACyclicDictionaryWithOnlyGenericInterfaces()
    {
        var entries = new Dictionary<string, object?>();
        var cyclic = new OnlyReadOnly<string, object?>(entries);
        entries["self"] = cyclic;

        var act = () => QsQuery.From(cyclic).Value;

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
    public void QsQuery_ShouldFormatNonStringAndNullKeysLikeTheEncoder()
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

        foreach (var dict in new object[] { boolDict, doubleDict, nullTextKeyDict, collidingDict })
        {
            var nested = new Dictionary<string, object?> { ["in"] = dict };
            QsQuery.From(dict, raw).Value.Should().Be(Qs.Encode(dict, raw));
            QsQuery.From(nested, raw).Value.Should().Be(Qs.Encode(nested, raw));
        }

        var sortOpts = new EncodeOptions
        {
            Encode = false,
            Sort = (a, b) => a is int ai && b is int bi
                ? ai.CompareTo(bi)
                : string.CompareOrdinal(a?.ToString(), b?.ToString())
        };
        var nestedInt = new Dictionary<string, object?> { ["in"] = intDict };
        QsQuery.From(nestedInt, sortOpts).Value.Should().Be(Qs.Encode(nestedInt, sortOpts));

        var strFilter = new EncodeOptions { Encode = false, Filter = new IterableFilter(new object[] { "in", "10" }) };
        QsQuery.From(nestedInt, strFilter).Value.Should().Be(Qs.Encode(nestedInt, strFilter));

        QsQuery.From(nestedNullKey, raw).Value.Should().Be(Qs.Encode(nestedNullKey, raw));
    }

    [Fact]
    public void QsQuery_ShouldPreserveReferenceDistinctValueEqualKeys()
    {
        var k1 = new ValueEqualKey("a");
        var k2 = new ValueEqualKey("b");
        var refDict = new Dictionary<ValueEqualKey, object?>(ReferenceKeyEqualityComparer.Instance)
        {
            [k1] = "1",
            [k2] = "2"
        };
        var raw = new EncodeOptions { Encode = false };

        QsQuery.From(refDict, raw).Value.Should().Be("a=1&b=2");
        QsQuery.From(new Dictionary<string, object?> { ["root"] = refDict }, raw).Value
            .Should().Be("root[a]=1&root[b]=2");

        var sorted = new EncodeOptions
        {
            Encode = false,
            Sort = (a, b) => string.CompareOrdinal(b?.ToString(), a?.ToString())
        };
        QsQuery.From(new Dictionary<string, object?> { ["root"] = refDict }, sorted).Value
            .Should().Be("root[b]=2&root[a]=1");

        var filtered = new EncodeOptions
        {
            Encode = false,
            Filter = new IterableFilter(new object[] { "root", k2 })
        };
        QsQuery.From(new Dictionary<string, object?> { ["root"] = refDict }, filtered).Value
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
