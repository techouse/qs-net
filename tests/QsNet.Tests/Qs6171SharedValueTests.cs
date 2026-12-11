using System;
using System.Collections.Generic;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Values that appear in more than one place: a typed list a custom decoder returns, and a container a key/value
///     sequence yields more than once. qs 6.17.1 works on JavaScript arrays and objects through live references, so
///     every place that holds one sees the same contents.
/// </summary>
public class Qs6171SharedValueTests
{
    private static DecodeOptions Returning(string token, object value, bool sparse = false, int listLimit = 20,
        bool throwOnLimitExceeded = false) => new()
        {
            AllowSparseLists = sparse,
            ListLimit = listLimit,
            ThrowOnLimitExceeded = throwOnLimitExceeded,
            DecoderWithKind = (raw, charset, kind) =>
                kind == DecodeKind.Value && raw == token ? value : Utils.Decode(raw, charset)
        };

    [Fact]
    public void ShouldCountATypedDecoderListTowardsTheListLimit()
    {
        // qs: [].concat([1, 2], "3") has three elements, over a limit of 2.
        var strict = () => Qs.Decode("a=X&a=3", Returning("X", new[] { 1, 2 }, listLimit: 2, throwOnLimitExceeded: true));
        strict.Should().Throw<InvalidOperationException>().WithMessage("List limit exceeded*");

        CompatJson.ToJson(Qs.Decode("a=X&a=3", Returning("X", new List<int> { 1, 2 }, listLimit: 2)))
            .Should().Be("{\"a\":{\"0\":1,\"1\":2,\"2\":\"3\"}}");
    }

    [Fact]
    public void ShouldShareATypedDecoderListBetweenKeys()
    {
        var shared = new[] { 1, 2 };

        var decoded = Qs.Decode("a=X&b=X&a[3]=x", Returning("X", shared, sparse: true));

        CompatJson.ToJson(decoded).Should().Be("{\"a\":[1,2,null,\"x\"],\"b\":[1,2,null,\"x\"]}");
        shared.Should().Equal(1, 2);
    }

    [Fact]
    public void ShouldReadAContainerASequenceYieldsTwiceWithItsFinalContents()
    {
        var shared = new List<object?> { "first" };

        var decoded = Qs.Decode(YieldTwice(shared));

        CompatJson.ToJson(decoded).Should().Be("{\"a\":[\"second\"],\"b\":[\"second\"]}");
        decoded["a"].Should().BeSameAs(decoded["b"]).And.NotBeSameAs(shared);
    }

    private static IEnumerable<KeyValuePair<string?, object?>> YieldTwice(List<object?> shared)
    {
        yield return new KeyValuePair<string?, object?>("a", shared);
        shared[0] = "second";
        yield return new KeyValuePair<string?, object?>("b", shared);
    }
}
