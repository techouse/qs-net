using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     Regressions found by the independent reviews of the qs 6.17.2 sync. Where Node has the same input, expected
///     values are what <c>qs@6.17.2</c> returns (a date has more fraction digits here), except where a test says
///     otherwise. Cases with custom decoder containers, typed dictionaries or one-shot sequences pin QsNet behaviour.
/// </summary>
public class Qs6172RemediationTests
{
    #region comma stringify

    private static string CommaWithFilter(object value, Func<string, object?, object?> filter,
        bool encodeValuesOnly = false) =>
        Qs.Encode(new Dictionary<string, object?> { ["a"] = value }, new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            Filter = new FunctionFilter(filter),
            EncodeValuesOnly = encodeValuesOnly
        });

    [Fact]
    public void ShouldEncodeAValueThatAFunctionFilterReplacedInACommaList()
    {
        CommaWithFilter(new[] { "b", "c" }, (p, v) => p == "a" && v is string ? "d&e=f" : v)
            .Should().Be("a=d%26e%3Df");
        CommaWithFilter(new[] { "x", "y" }, (_, v) => v is string ? "r&s" : v).Should().Be("a=r%26s");
        CommaWithFilter(new[] { "b", "c" },
                (p, v) => p == "a" && v is string ? new Dictionary<string, object?> { ["d"] = "e&" } : v)
            .Should().Be("a%5Bd%5D=e%26");
        CommaWithFilter(new[] { "x", "y" }, (_, v) => v).Should().Be("a=x,y");
        // With EncodeValuesOnly, Node has no encoder left for the joined value, so a replacement is written as is.
        CommaWithFilter(new[] { "x", "y" }, (_, v) => v is string ? "r&s" : v, true).Should().Be("a=r&s");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ShouldCallTheEncoderForAJoinedValueThatBecameAnEmptyString(string? item)
    {
        var encoded = Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { item } },
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                Encoder = (v, _, _) => v is "" ? "EMPTY" : v?.ToString() ?? "NULL"
            });

        encoded.Should().Be("a=EMPTY");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldPassAnUnchangedNestedListToTheEncoder(bool encodeValuesOnly)
    {
        var inner = new[] { "x", "y" };
        var encoded = Qs.Encode(new Dictionary<string, object?> { ["a"] = new object[] { inner } }, new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            EncodeValuesOnly = encodeValuesOnly,
            Encoder = (v, _, _) => ReferenceEquals(v, inner) ? "same" : v!.ToString()!
        });

        encoded.Should().Be("a=same");
    }

    [Fact]
    public void ShouldSerializeDatesInNestedCommaListsWithoutRecursion()
    {
        object? value = DateTime.UnixEpoch;
        for (var i = 0; i < 512; i++)
            value = new object?[] { value };

        var frames = 0;
        var encoded = Qs.Encode(new Dictionary<string, object?> { ["a"] = value }, new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            Encode = false,
            DateSerializer = _ =>
            {
                frames = new StackTrace().GetFrames()
                    .Count(f => f.GetMethod()?.Name.Contains("SerializeJoinedDates", StringComparison.Ordinal) == true);
                return "d";
            }
        });

        encoded.Should().Be("a=d");
        frames.Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public void ShouldEncodeADeeplyNestedCommaList()
    {
        object? value = "x";
        for (var i = 0; i < 100_000; i++)
            value = new List<object?> { value };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = value },
            new EncodeOptions { ListFormat = ListFormat.Comma }).Should().Be("a=x");
    }

    [Fact]
    public void ShouldSerializeDatesOfAOneShotNestedSequence()
    {
        var enumerations = 0;

        IEnumerable<object?> Once()
        {
            enumerations++;
            yield return DateTime.UnixEpoch;
            yield return "b";
        }

        Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { Once() } }, new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            Encode = false,
            DateSerializer = _ => "d"
        }).Should().Be("a=d,b");
        enumerations.Should().Be(1);
    }

    [Fact]
    public void ShouldSkipANullEntryInAnIterableFilterBelowTheTopLevel()
    {
        var data = new Dictionary<string, object?>
        {
            ["x"] = new Dictionary<string, object?> { [""] = "y", ["c"] = "d" }
        };

        Qs.Encode(data, new EncodeOptions { Filter = new IterableFilter(new object?[] { "x", null, "c" }), Encode = false })
            .Should().Be("x[c]=d");
    }

    #endregion

    #region empty output

    public static TheoryData<bool, bool> PrefixAndSentinel => new()
    {
        { false, false }, { true, false }, { false, true }, { true, true }
    };

    private static string Prefix(bool queryPrefix, bool sentinel) =>
        (queryPrefix ? "?" : "") + (sentinel ? "utf8=%E2%9C%93&" : "");

    [Theory]
    [MemberData(nameof(PrefixAndSentinel))]
    public void ShouldWriteNothingWhenTheJoinedPairsAreEmpty(bool queryPrefix, bool sentinel)
    {
        var options = new EncodeOptions
        {
            StrictNullHandling = true,
            AddQueryPrefix = queryPrefix,
            CharsetSentinel = sentinel
        };
        var comma = options.CopyWith(listFormat: ListFormat.Comma);

        Qs.Encode(new Dictionary<string, object?> { [""] = new List<object?> { null } }, comma).Should().BeEmpty();
        Qs.Encode(new Dictionary<string, object?> { [""] = null }, options).Should().BeEmpty();
        Qs.Encode(new Dictionary<string, object?> { ["a"] = new Dictionary<string, object?> { [""] = null } },
            options.CopyWith(encoder: (_, _, _) => "")).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(PrefixAndSentinel))]
    public void ShouldKeepAnEmptyPairWhenJoiningSeveral(bool queryPrefix, bool sentinel)
    {
        var options = new EncodeOptions
        {
            StrictNullHandling = true,
            AddQueryPrefix = queryPrefix,
            CharsetSentinel = sentinel
        };
        var prefix = Prefix(queryPrefix, sentinel);

        Qs.Encode(new Dictionary<string, object?> { [""] = null, ["b"] = "c" }, options).Should().Be(prefix + "&b=c");
        Qs.Encode(new Dictionary<string, object?> { ["b"] = "c", [""] = null }, options).Should().Be(prefix + "b=c&");
        Qs.Encode(new Dictionary<string, object?> { [""] = null, ["x"] = null }, options).Should().Be(prefix + "&x");
    }

    #endregion

    #region merge and containers

    private static readonly DateTime Epoch = DateTime.UnixEpoch;

    private static Dictionary<string, object?> Input(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    public static TheoryData<bool> Flags => [true, false];

    [Theory]
    [MemberData(nameof(Flags))]
    public void ShouldGroupAnOpaqueValueWithTheMapAtItsListIndex(bool strictMerge)
    {
        var options = new DecodeOptions { StrictMerge = strictMerge };
        var map = new Dictionary<string, object?> { ["b"] = "x" };

        void Check(Dictionary<string, object?> input, object first, object second) =>
            Qs.Decode(input, options).Should().BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { new List<object?> { first, second } }
                }, o => o.WithStrictOrdering());

        Check(Input(("a", new List<object?> { Epoch }), ("a[0][b]", "x")), Epoch, map);
        Check(Input(("a[0][b]", "x"), ("a", new List<object?> { Epoch })), map, Epoch);
        Check(Input(("a[0]", Epoch), ("a[0][b]", "x")), Epoch, map);
        Check(Input(("a[0][b]", "x"), ("a[0]", Epoch)), map, Epoch);

        var overflowed = Qs.Decode(Input(("a[0]", Epoch), ("a[0][b]", "x")),
            new DecodeOptions { StrictMerge = strictMerge, ListLimit = 1 });
        var outer = overflowed["a"].Should().BeAssignableTo<IList>().Subject;
        outer.Count.Should().Be(1);
        outer[0].Should().BeAssignableTo<IDictionary>().Which.Count.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldNotLeakHolesIntoASetFromADecoder(bool allowSparseLists)
    {
        var original = new HashSet<object?> { "z" };
        var result = Qs.Decode("a=set&a[0][2]=x", new DecodeOptions
        {
            AllowSparseLists = allowSparseLists,
            DecoderWithKind = (v, _, kind) => kind == DecodeKind.Value && v == "set" ? original : v
        });

        var set = result["a"].Should().BeAssignableTo<HashSet<object?>>().Subject;
        var member = set.Single(m => m is not string).Should().BeOfType<List<object?>>().Subject;
        member.Should().Equal(allowSparseLists ? [null, null, "x"] : new object?[] { "x" });
        original.Should().Equal("z");
    }

    [Fact]
    public void ShouldKeepTypedDictionaryKeysThatDifferOnlyInTheCaseOfADoubleEncodedDot()
    {
        var input = new Dictionary<string, object?> { ["a%252ex"] = "one", ["a%252Ex"] = "two" };

        foreach (var duplicates in new[] { Duplicates.First, Duplicates.Combine, Duplicates.Last })
            Qs.Decode(input, new DecodeOptions { DecodeDotInKeys = true, Duplicates = duplicates })
                .Should().BeEquivalentTo(input);
    }

    [Theory]
    [InlineData(1, "%e9")]
    [InlineData(2, "é")]
    public void ShouldOnlyUseACharsetSentinelInsideTheParameterLimit(int limit, string expected)
    {
        foreach (var strict in new[] { false, true })
        {
            // Unlike qs, the sentinel and empty parameters are not counted, so the strict mode does not throw here.
            var result = Qs.Decode("a=%e9&utf8=%26%2310003%3b", new DecodeOptions
            {
                CharsetSentinel = true,
                ParameterLimit = limit,
                ThrowOnLimitExceeded = strict
            });

            result["a"].Should().Be(expected);
        }
    }

    #endregion
}
