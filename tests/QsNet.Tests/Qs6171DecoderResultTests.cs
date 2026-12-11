using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Containers a custom decoder returns: qs 6.17.1 reads them through live references while parsing, and QsNet
///     copies them once before merging so the decoder's own objects are never updated.
/// </summary>
public class Qs6171DecoderResultTests
{
    private static readonly Encoding Latin1 = Encoding.GetEncoding("ISO-8859-1");

    [Fact]
    public void ShouldTerminateWhenCustomDecoderReturnsCyclicMaps()
    {
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, _, kind) =>
            {
                if (kind == DecodeKind.Key)
                    return value;

                var self = new Dictionary<string, object?>();
                self["self"] = self;
                return self;
            }
        };

        var decoded = Qs.Decode("a=x&a[self]=x", options);

        decoded["a"].Should().BeAssignableTo<IDictionary<string, object?>>()
            .Which.Should().ContainKey("self");
    }

    [Fact]
    public void ShouldInterpretNumericEntitiesInCustomDecodedLists()
    {
        var options = new DecodeOptions
        {
            Charset = Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, _, kind) =>
                kind == DecodeKind.Key
                    ? value
                    : new List<object?> { "&#66;", new List<object?> { "&#67;", "&#68;" } }
        };

        // Like qs, each element is interpreted through its JavaScript string form.
        CompatJson.ToJson(Qs.Decode("b=two", options)).Should().Be("{\"b\":[\"B\",\"C,D\"]}");
    }

    [Fact]
    public void ShouldInterpretEntitiesInASharedCustomDecodedListOncePerToken()
    {
        var shared = new List<object?> { "&#38;#65;" };
        var options = new DecodeOptions
        {
            Charset = Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? shared : Utils.Decode(value, charset)
        };

        CompatJson.ToJson(Qs.Decode("a=x&b=x", options)).Should().Be("{\"a\":[\"&#65;\"],\"b\":[\"&#65;\"]}");
        shared.Should().Equal("&#38;#65;");
    }

    [Fact]
    public void ShouldShowTheFinalContentsOfAListTheDecoderChangesLater()
    {
        // qs calls the decoder for every value first and keeps live references, so both keys see "two".
        var shared = new List<object?> { "one" };
        var calls = 0;
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
            {
                if (kind != DecodeKind.Value)
                    return Utils.Decode(value, charset);
                shared[0] = ++calls == 1 ? "one" : "two";
                return shared;
            }
        };

        var decoded = Qs.Decode("a=x&b=y", options);

        CompatJson.ToJson(decoded).Should().Be("{\"a\":[\"two\"],\"b\":[\"two\"]}");
        decoded["a"].Should().NotBeSameAs(shared);
        // One copier per query keeps a container the decoder returned for several values shared. (qs ends with
        // equal but distinct arrays, because compaction rebuilds them; the contents are what match.)
        decoded["a"].Should().BeSameAs(decoded["b"]);
    }

    [Fact]
    public void ShouldCombineDuplicatesWithTheCurrentContentsOfAReusedDecoderList()
    {
        // The decoder grows one list on every call. qs reads it through a live reference, so combining "a"
        // with itself sees ["x", "y"] twice, and a limit of 3 is exceeded.
        DecodeOptions Options(int limit, bool throwOnLimit)
        {
            var shared = new List<object?>();
            return new DecodeOptions
            {
                ListLimit = limit,
                ThrowOnLimitExceeded = throwOnLimit,
                DecoderWithKind = (value, charset, kind) =>
                {
                    if (kind != DecodeKind.Value)
                        return Utils.Decode(value, charset);
                    shared.Add(value);
                    return shared;
                }
            };
        }

        CompatJson.ToJson(Qs.Decode("a=x&a=y", Options(20, false)))
            .Should().Be("{\"a\":[\"x\",\"y\",\"x\",\"y\"]}");
        CompatJson.ToJson(Qs.Decode("a=x&a=y", Options(3, false)))
            .Should().Be("{\"a\":{\"0\":\"x\",\"1\":\"y\",\"2\":\"x\",\"3\":\"y\"}}");
        FluentActions.Invoking(() => Qs.Decode("a=x&a=y", Options(3, true)))
            .Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ShouldInterpretEntitiesInADecoderListAfterTheWholeCommaGroupIsDecoded()
    {
        // qs decodes every comma value before it interprets entities, so it sees the list the decoder changed.
        var inner = new List<object?> { "&#65;" };
        var options = new DecodeOptions
        {
            Comma = true,
            Charset = Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, charset, kind) =>
            {
                if (kind != DecodeKind.Value)
                    return Utils.Decode(value, charset);
                if (value == "x")
                    return inner;
                inner[0] = "&#66;";
                return "&#67;";
            }
        };

        CompatJson.ToJson(Qs.Decode("a=x,y", options)).Should().Be("{\"a\":[\"B\",\"C\"]}");
    }

    [Fact]
    public void ShouldReadADecodedSequenceOnce()
    {
        var sequence = new CountingSequence(3);
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? sequence : Utils.Decode(value, charset)
        };

        var query = string.Join("&", Enumerable.Range(0, 200).Select(i => $"k{i}=x"));
        var decoded = Qs.Decode(query, options);

        decoded.Should().HaveCount(200);
        CompatJson.ToJson(decoded["k0"]).Should().Be("[\"v\",\"v\",\"v\"]");
        sequence.Enumerations.Should().Be(1);
    }

    [Fact]
    public void ShouldKeepADecodedSetWithItsComparerAndAsOneBracketElement()
    {
        DecodeOptions Returning(object result) => new()
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? result : Utils.Decode(value, charset)
        };
        var byReference = new HashSet<object?>(System.Collections.Generic.ReferenceEqualityComparer.Instance)
        {
            new string('x', 1),
            new string('x', 1)
        };
        var ints = new HashSet<int> { 1, 2 };

        Qs.Decode("a=x", Returning(byReference))["a"]
            .Should().BeOfType<HashSet<object?>>().Which.Should().HaveCount(2);
        Qs.Decode("a=x", Returning(ints))["a"].Should().BeSameAs(ints);
        var pushed = Qs.Decode("a[]=x", Returning(new HashSet<object?> { "x", "y" }))["a"]
            .Should().BeOfType<List<object?>>().Subject;
        pushed.Should().ContainSingle().Which.Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void ShouldTreatADecodedArrayLikeAListForCommaLimitsAndEntities()
    {
        object? Returning(string? value, Encoding? charset, DecodeKind kind, object result) =>
            kind == DecodeKind.Value ? result : Utils.Decode(value, charset);
        var three = new[] { "a", "b", "c" };

        FluentActions.Invoking(() => Qs.Decode("a=x", new DecodeOptions
        {
            Comma = true,
            ListLimit = 2,
            ThrowOnLimitExceeded = true,
            DecoderWithKind = (v, c, k) => Returning(v, c, k, three)
        }))
            .Should().Throw<InvalidOperationException>();
        CompatJson.ToJson(Qs.Decode("a=x", new DecodeOptions
        {
            Comma = true,
            ListLimit = 2,
            DecoderWithKind = (v, c, k) => Returning(v, c, k, three)
        }))
            .Should().Be("{\"a\":{\"0\":\"a\",\"1\":\"b\",\"2\":\"c\"}}");
        CompatJson.ToJson(Qs.Decode("a=x", new DecodeOptions
        {
            Charset = Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (v, c, k) => Returning(v, c, k, new[] { "&#65;", "&#66;" })
        }))
            .Should().Be("{\"a\":[\"A\",\"B\"]}");
    }

    [Fact]
    public void ShouldNotUpdateAMapInsideANonGenericCollectionTheDecoderReturned()
    {
        var inner = new Dictionary<object, object?> { ["x"] = "old" };
        var queue = new System.Collections.Queue();
        queue.Enqueue(inner);
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value && value == "s" ? queue : Utils.Decode(value, charset)
        };

        var decoded = Qs.Decode("a=s&a[0][y]=new", options);

        inner.Should().Equal(new Dictionary<object, object?> { ["x"] = "old" });
        CompatJson.ToJson(decoded).Should().Be("{\"a\":[{\"x\":\"old\",\"y\":\"new\"}]}");
    }

    [Fact]
    public void ShouldNotUpdateAMapInsideACustomNonGenericSequenceTheDecoderReturned()
    {
        var inner = new Dictionary<object, object?> { ["x"] = "old" };
        var sequence = new NonGenericSequence(inner);
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value && value == "s" ? sequence : Utils.Decode(value, charset)
        };

        var decoded = Qs.Decode("a=s&a[0][y]=new", options);

        inner.Should().Equal(new Dictionary<object, object?> { ["x"] = "old" });
        CompatJson.ToJson(decoded).Should().Be("{\"a\":[{\"x\":\"old\",\"y\":\"new\"}]}");
    }

    [Fact]
    public void ShouldKeepAMapSharedBetweenAValueAndADecodedSet()
    {
        var map = new Dictionary<string, object?> { ["k"] = "v" };
        var set = new HashSet<object?> { map };
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind != DecodeKind.Value ? Utils.Decode(value, charset) : value == "x" ? map : set
        };

        var decoded = Qs.Decode("a=x&b=y", options);

        var member = decoded["b"].Should().BeOfType<HashSet<object?>>().Which.Should().ContainSingle().Subject;
        member.Should().BeSameAs(decoded["a"]);
        member.Should().BeOfType<Dictionary<string, object?>>();
        ((object)map).Should().NotBeSameAs(decoded["a"]);
    }

    [Fact]
    public void ShouldAddMapsToADecodedSetOnlyOnceTheyArePopulated()
    {
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value
                    ? new HashSet<object?>(new ContentComparer())
                    {
                        new Dictionary<string, object?> { ["id"] = "1" },
                        new Dictionary<string, object?> { ["id"] = "2" }
                    }
                    : Utils.Decode(value, charset)
        };

        var decoded = Qs.Decode("a=s", options);

        var set = decoded["a"].Should().BeOfType<HashSet<object?>>().Subject;
        set.Should().HaveCount(2);
        set.Contains(new Dictionary<string, object?> { ["id"] = "1" }).Should().BeTrue();
    }

    [Fact]
    public void ShouldNotApplyTheCommaListLimitToADecodedByteArray()
    {
        // Like Utils.IsListLike, a byte[] is one scalar value, not a list.
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = 2,
            ThrowOnLimitExceeded = true,
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? new byte[] { 1, 2, 3 } : Utils.Decode(value, charset)
        };

        // The final conversion materializes it as a list, as before; the bytes stay one value, not an overflow map.
        Qs.Decode("a=x", options)["a"].Should().BeAssignableTo<System.Collections.IList>()
            .Which.Cast<object>().Should().Equal((byte)1, (byte)2, (byte)3);
    }

    [Fact]
    public void ShouldInterpretEntitiesInADecodedByteArrayAsOneValue()
    {
        // qs applies String() to a non-array value: a byte[] joins its numbers, like a Uint8Array.
        var options = new DecodeOptions
        {
            Charset = Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? new byte[] { 1, 2, 3 } : Utils.Decode(value, charset)
        };

        Qs.Decode("a=x", options)["a"].Should().Be("1,2,3");
    }

    [Fact]
    public void ShouldPushADecodedListAsOneBracketElement()
    {
        var options = new DecodeOptions
        {
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value ? (value == "x" ? new[] { "x", "y" } : value) : Utils.Decode(value, charset)
        };

        CompatJson.ToJson(Qs.Decode("a[]=x&a[]=z", options)).Should().Be("{\"a\":[[\"x\",\"y\"],\"z\"]}");
    }

    [Fact]
    public void ShouldKeepSetSemanticsForADecodedSet()
    {
        var options = new DecodeOptions
        {
            ListLimit = 1,
            ThrowOnLimitExceeded = true,
            DecoderWithKind = (value, charset, kind) =>
                kind == DecodeKind.Value && value == "s"
                    ? new HashSet<object?> { "x" }
                    : Utils.Decode(value, charset)
        };

        var decoded = Qs.Decode("a=s&a[0]=x", options);

        decoded["a"].Should().BeAssignableTo<ISet<object?>>().Which.Should().BeEquivalentTo(new[] { "x" });
    }

    private sealed class CountingSequence(int count) : IEnumerable<object?>
    {
        public int Enumerations { get; private set; }

        public IEnumerator<object?> GetEnumerator()
        {
            Enumerations++;
            for (var i = 0; i < count; i++)
                yield return "v";
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Implements only the non-generic IEnumerable: not ICollection, not IEnumerable<T>.
    private sealed class NonGenericSequence(params object?[] items) : System.Collections.IEnumerable
    {
        public System.Collections.IEnumerator GetEnumerator() => items.GetEnumerator();
    }
}
