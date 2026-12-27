using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;
using Decoder = QsNet.Internal.Decoder;

namespace QsNet.Tests;

public class DecodeMergeLimitGapTests
{
    private static List<object?> Items(int count) => Enumerable.Repeat<object?>("v", count).ToList();

    private static string Query(int count, Func<int, string> pairs) =>
        string.Join("&", Enumerable.Range(0, count).Select(pairs));

    [Fact]
    public void ShouldNotRaiseTheLimitForCommasThatDecodeDoesNotSplit()
    {
        var items = Items(1000);
        var text = new string(',', 60_000);
        var input = Enumerable.Range(0, 101).ToDictionary(i => $"a{i}[]", _ => (object?)items);
        input["z"] = text;
        Action map = () => Qs.Decode(input);
        map.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded. Only 100000 entries*");

        // The decoder returns this text after the value was split.
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = int.MaxValue,
            DecoderWithKind = (s, _, kind) => kind != DecodeKind.Value ? s : s == "S" ? items : s == "T" ? text : s
        };
        Action query = () => Qs.Decode("z=T&" + Query(102, i => $"p{i}[]y=S"), options);
        query.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded. Only 100000 entries*");
    }

    [Fact]
    public void ShouldTakeBackOnlyWhatTheFoldedKeyCounted()
    {
        // `p` spends 60,000 before `a` is folded and `q` 45,000 after it.
        var items = Items(1000);
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value && s == "S" ? items : s
        };
        var query = Query(60, i => $"p{i}=S&p{i}=x") + "&a=S&a=S&a[]=1&" + Query(45, i => $"q{i}[]y=S");
        Action act = () => Qs.Decode(query, options);
        act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded.*");
    }

    [Fact]
    public void ShouldCopyAListThatALaterKeyGrowsBeforeFoldingIt()
    {
        var items = Items(1);
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value && s == "S" ? items : s
        };
        var result = Qs.Decode("c=1&c[]=2&b=S&b[]=1&a[]=1&a=S", options);
        result["a"].Should().BeEquivalentTo(new object?[] { "1", "v" }, o => o.WithStrictOrdering());
        result["b"].Should().BeEquivalentTo(new object?[] { "v", "1" }, o => o.WithStrictOrdering());
    }

    [Theory]
    [InlineData("map")]
    [InlineData("set")]
    [InlineData("list of a map")]
    public void ShouldMeetWhatAMapOrSetTheDecoderReturnedHolds(string kind)
    {
        // Interpreting entities turns the container into text, so nothing after the decoder sees what it holds.
        var items = Items(3);
        var map = new Dictionary<string, object?> { ["a"] = "1", ["b"] = "2", ["c"] = "3" };
        var budget = new MergeBudget();
        var options = new DecodeOptions
        {
            Charset = System.Text.Encoding.GetEncoding("iso-8859-1"),
            InterpretNumericEntities = true,
            DecoderWithKind = (s, _, k) =>
                k != DecodeKind.Value ? s
                : kind == "map" ? new Dictionary<string, object?> { ["k"] = items }
                : kind == "set" ? new HashSet<object?> { items }
                : new List<object?> { map }
        };

        Decoder.ParseQueryStringValues("a=1&b=2", options, budget);

        budget.Shared.Should().BeTrue();
        budget.Entries.Should().Be(3 + 2);
    }

    [Fact]
    public void ShouldNotCountTheHolesOfASparseList()
    {
        MergeBudget.SizeOf(new SparseList(90_000, "x")).Should().Be(1);
    }

    [Fact]
    public void ShouldAllowTenTimesTheSizeOfTheInput()
    {
        // The input is 20,000 entries, and its keys 1 character: 200,010 may be merged.
        var budget = new MergeBudget { Shared = true, Entries = 20_000, KeyLength = 1 };
        budget.Spend(200_010);
        Action act = () => budget.Spend(1);
        act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded. Only 200010 entries*");
    }
}
