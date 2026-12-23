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

/// <summary>
///     The merge limit of a decode whose input holds one container in several places.
/// </summary>
public class DecodeMergeLimitTests
{
    private const string LimitError = "Merge limit exceeded.*";

    // Every "S" value decodes to the same container, as with a decoder that caches what it returns.
    private static DecodeOptions Returning(
        object? container,
        bool comma = false,
        int listLimit = 20,
        int parameterLimit = 1000,
        bool throwOnLimitExceeded = false
    ) =>
        new()
        {
            Comma = comma,
            ListLimit = listLimit,
            ParameterLimit = parameterLimit,
            ThrowOnLimitExceeded = throwOnLimitExceeded,
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value && s == "S" ? container : s
        };

    private static List<object?> Items(int count) => Enumerable.Repeat<object?>("v", count).ToList();

    private static string Query(int count, Func<int, string> pairs) =>
        string.Join("&", Enumerable.Range(0, count).Select(pairs));

    // Merges "S" into itself `count` times, and its size doubles each time.
    private static string Doubling(int count) =>
        Query(count, _ => "a=S") + "&" + Query(count, _ => "a[]=S") + "&a[x]=1";

    [Fact]
    public void ShouldAllowOneHundredThousandEntriesAndNoMore()
    {
        // Each key copies the 998 items and merges one entry: 1,000 per key.
        var items = Items(998);
        var input = Enumerable.Range(0, 100).ToDictionary(i => $"a{i}[]", _ => (object?)items);
        Qs.Decode(input).Should().HaveCount(100);

        input["b"] = "1";
        Action act = () => Qs.Decode(input);
        act.Should().Throw<InvalidOperationException>().WithMessage(
            "Merge limit exceeded. Only 100000 entries may be merged when the input holds a container in several places."
        );
    }

    [Theory]
    [InlineData("x{0}[y]=S&x{0}[y][k]=1")] // a list becomes a map
    [InlineData("x{0}[y]=S&x{0}[y][]z=1")] // a list grows past ListLimit and becomes a map
    [InlineData("x{0}[y]=S&x{0}[y]z=1")] // a value joins a list past ListLimit
    [InlineData("x{0}[y]=1&x{0}[y]z=S")] // a list joins a value
    [InlineData("x{0}[]y=S")] // a `[]` segment spreads a list
    [InlineData("x{0}=S&x{0}[]=1")] // plain and `[]` spellings fold into the shared list
    [InlineData("x{0}[]=1&x{0}=S")] // `[]` first, so the fold combines into a new list
    public void ShouldCountEachCopyOfAList(string pairs)
    {
        var items = Items(1000);
        Qs.Decode(Query(40, i => string.Format(pairs, i)), Returning(items)).Should().HaveCount(40);

        Action act = () => Qs.Decode(Query(101, i => string.Format(pairs, i)), Returning(items));
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        items.Should().HaveCount(1000);
    }

    [Fact]
    public void ShouldCountFoldingAndMergingTogether()
    {
        // 40 copies by folding and 70 by merging: each half is under the limit.
        var items = Items(1000);
        var folded = Query(40, i => $"x{i}=S&x{i}[]=1");
        var merged = Query(70, i => $"z{i}[]y=S");
        Qs.Decode(folded, Returning(items)).Should().HaveCount(40);
        Qs.Decode(merged, Returning(items)).Should().HaveCount(70);

        Action act = () => Qs.Decode(folded + "&" + merged, Returning(items));
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldCountWhatAFoldAppendsInPlace(bool throwOnLimitExceeded)
    {
        // The decoder names each `K` key as the `[]` spelling of an `a` key. Its value is then not wrapped, so the
        // fold appends the shared list to itself, which doubles it for each key. No list gets near ListLimit.
        var items = new List<object?> { "v" };
        var options = new DecodeOptions
        {
            ListLimit = int.MaxValue,
            ThrowOnLimitExceeded = throwOnLimitExceeded,
            DecoderWithKind = (s, _, kind) =>
                kind == DecodeKind.Key
                    ? s!.StartsWith('K') ? $"a{s.Substring(1)}[]" : s
                    : s == "S" ? items : s
        };
        var result = Qs.Decode(Query(16, i => $"a{i}=S&K{i}=S"), options);
        ((List<object?>)result["a15"]!).Should().HaveCount(65_536);

        Action act = () => Qs.Decode(Query(17, i => $"a{i}=S&K{i}=S"), options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        items.Should().ContainSingle();
    }

    [Fact]
    public void ShouldCountTheValuesASetUnionReads()
    {
        // Equal values: the union stays at two members however long the list is.
        var items = Items(1000);
        var set = new HashSet<object?> { "h" };
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value ? s == "S" ? items : set : s
        };
        Qs.Decode(Query(40, i => $"x{i}[y]=H&x{i}[y]z=S"), options).Should().HaveCount(40);

        Action act = () => Qs.Decode(Query(101, i => $"x{i}[y]=H&x{i}[y]z=S"), options);
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Theory]
    [InlineData("x{0}[y]=S&x{0}[y]z=1")] // a value joins a set
    [InlineData("x{0}[y]=S&x{0}[y][]z=1")] // a list joins a set
    public void ShouldCountEachCopyOfASet(string pairs)
    {
        var set = new HashSet<object?>(Enumerable.Range(0, 1000).Select(i => (object?)$"v{i}"));
        Qs.Decode(Query(40, i => string.Format(pairs, i)), Returning(set)).Should().HaveCount(40);

        Action act = () => Qs.Decode(Query(101, i => string.Format(pairs, i)), Returning(set));
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        set.Should().HaveCount(1000);
    }

    [Fact]
    public void ShouldStopWhenMergingAContainerIntoItselfPassesTheLimit()
    {
        var shared = new Dictionary<string, object?> { ["k"] = "v" };
        var options = Returning(shared);
        var a = (Dictionary<string, object?>)Qs.Decode(Doubling(12), options)["a"]!;
        var values = (Dictionary<string, object?>)((Dictionary<string, object?>)a["0"]!)["k"]!;
        values.Should().HaveCount(4096);

        // Seventeen doublings are just past the limit.
        Action act = () => Qs.Decode(Doubling(17), options);
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);

        // The caller's container is as it was, and the next decode starts from zero.
        shared.Should().ContainSingle().Which.Value.Should().Be("v");
        Qs.Decode("a=S", options)["a"].Should().BeEquivalentTo(shared);
    }

    [Fact]
    public void ShouldDecodeAContainerThatComesToHoldItself()
    {
        var shared = new Dictionary<string, object?> { ["k"] = "v" };

        var a = (Dictionary<string, object?>)Qs.Decode("a[]=S&a[0]=S&a=S&a[0]=S", Returning(shared))["a"]!;

        var first = (Dictionary<string, object?>)a["0"]!;
        first["0"].Should().BeSameAs(first);
    }

    [Theory]
    [InlineData("a=S,S,S&a[]=y,z&a[1]=S,S,S&a[]=S,S,S", 0, false)]
    [InlineData("a=S,S,S&a[]=y,z&a[1]=S,S,S&a[]=S,S,S", 1, false)]
    [InlineData("a[2]=S&a=S&a=S,S,S&a[]=S,S,S&a[]=y,z&a[0]=S&a[]=S,S", 0, false)]
    [InlineData("a[2]=S&a=S&a=S,S,S&a[]=S,S,S&a[]=y,z&a[0]=S&a[]=S,S", 1, false)]
    [InlineData("a=S,S&a[]=y,z&a[0]=S,S&a[]=S,S,S", 1, true)]
    public void ShouldEndForCommaListsOfOneContainer(string query, int listLimit, bool mustThrow)
    {
        var shared = new Dictionary<string, object?> { ["k"] = "v" };
        var options = Returning(shared, comma: true, listLimit: listLimit);
        // The bounded case first, so that a missing count fails here.
        Action bounded = () => Qs.Decode(Doubling(17), Returning(shared));
        bounded.Should().Throw<InvalidOperationException>().WithMessage(LimitError);

        Exception? error = null;
        try
        {
            Qs.Decode(query, options);
        }
        catch (InvalidOperationException e)
        {
            error = e;
        }

        if (mustThrow)
            error.Should().NotBeNull();
        if (error is not null)
            error.Message.Should().StartWith("Merge limit exceeded.");
        shared.Should().ContainSingle().Which.Value.Should().Be("v");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldLimitObjectInputWhateverThrowOnLimitExceededSays(bool throwOnLimitExceeded)
    {
        var shared = new Dictionary<string, object?> { ["k"] = "v" };
        var input = new Dictionary<string, object?>
        {
            ["a"] = Enumerable.Repeat<object?>(shared, 17).ToList(),
            ["a[]"] = Enumerable.Repeat<object?>(shared, 17).ToList(),
            ["a[x]"] = "1"
        };
        // No list gets near ListLimit, so only the merge limit can stop this.
        var options = new DecodeOptions
        {
            ListLimit = 1_000_000,
            ThrowOnLimitExceeded = throwOnLimitExceeded
        };

        Action act = () => Qs.Decode(input, options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        shared.Should().ContainSingle().Which.Value.Should().Be("v");
    }

    [Fact]
    public void ShouldCountAByteArrayAsOneValue()
    {
        // The byte array fills a hole beside a shared list. It is one value, however long it is.
        var items = new List<object?> { "v" };
        var input = new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?> { ["b"] = Undefined.Instance },
            ["a[b]"] = new byte[200_000],
            ["c"] = items,
            ["d"] = items
        };

        Action act = () => Qs.Decode(input);

        act.Should().NotThrow();
    }

    [Fact]
    public void ShouldLimitPairInput()
    {
        var items = Items(1000);
        var pairs = Enumerable.Range(0, 101).Select(i => new KeyValuePair<string?, object?>($"a{i}[]", items));

        Action act = () => Qs.Decode(pairs);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldRaiseTheLimitWithTheSizeOfTheInput()
    {
        const int count = 65_537;
        var shared = new Dictionary<string, object?> { ["id"] = "1" };
        var input = new Dictionary<string, object?>
        {
            ["a"] = Enumerable.Range(0, count)
                .Select(i => (object?)new Dictionary<string, object?> { ["n"] = $"{i}" })
                .ToList(),
            ["a[]"] = Enumerable.Repeat<object?>(shared, count).ToList()
        };

        var rows = (List<object?>)Qs.Decode(input, new DecodeOptions { ListLimit = count })["a"]!;

        rows.Should().HaveCount(count);
        rows[count - 1].Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["n"] = $"{count - 1}", ["id"] = "1" }
        );
    }

    [Fact]
    public void ShouldRaiseTheLimitWithTheLengthOfTheKeys()
    {
        // 12,000 keys of seven segments merge 14 entries each, more than ten times their number.
        var options = Returning(
            new Dictionary<string, object?> { ["k"] = "v" },
            parameterLimit: 12_000
        ).CopyWith(depth: 10);

        var result = Qs.Decode(Query(12_000, i => $"a[b][c][d][e][f][{i}k]=S"), options);

        object? leaf = result["a"];
        foreach (var segment in "bcdef")
            leaf = ((Dictionary<string, object?>)leaf!)[segment.ToString()];
        ((Dictionary<string, object?>)leaf!).Should().HaveCount(12_000);
    }

    [Fact]
    public void ShouldRaiseTheLimitWithTheNumberOfPairs()
    {
        // The pairs of one key combine into a list of 110,000 before `[]` copies it.
        var shared = new List<object?> { "v" };
        var pairs = Enumerable.Repeat(new KeyValuePair<string?, object?>("a[]", "x"), 110_000)
            .Append(new KeyValuePair<string?, object?>("b", shared))
            .Append(new KeyValuePair<string?, object?>("c", shared));

        var result = Qs.Decode(pairs, new DecodeOptions { ListLimit = 200_000 });

        ((List<object?>)result["a"]!).Should().HaveCount(110_000);
    }

    [Fact]
    public void ShouldCountAFoldedListAsInput()
    {
        // The fold keeps the `[]` spelling, which comes first, so the folded list of 110,001 values is then copied.
        // One `[]` value only: each of them is wrapped in a list, which would be sized as a container.
        var options = Returning(new List<object?> { "v" }, listLimit: 200_000, parameterLimit: 200_000);
        var query = "b=S&c=S&x[y][]=3&" + Query(110_000, _ => "x[y]=2");

        var x = (Dictionary<string, object?>)Qs.Decode(query, options)["x"]!;

        ((List<object?>)x["y"]!).Should().HaveCount(110_001);
    }

    [Fact]
    public void ShouldSizeEveryCopiedContainerOfTheInput()
    {
        static IEnumerable<object?> Lazy()
        {
            yield return "a";
            yield return "b";
        }

        var budget = new MergeBudget();
        var copier = new InputCopier(decoderResults: true, budget: budget);
        copier.Copy(
            new Dictionary<string, object?>
            {
                ["list"] = new List<object?> { "1", "2", "3" },
                ["set"] = new HashSet<object?> { "4", "5", "6", "7" },
                ["lazy"] = Lazy()
            }
        );

        budget.Entries.Should().Be(3 + 3 + 4 + 2);
        budget.Shared.Should().BeFalse();
    }

    [Theory]
    [InlineData("a=S&a[]=1", Duplicates.Combine)] // the folded list is copied again with the other values
    [InlineData("a=S&a[]=S&b=S", Duplicates.Combine)]
    [InlineData("a[b]=S&c=S&c=S", Duplicates.Last)]
    public void ShouldCountNothingWhenNoContainerOccursTwice(string query, Duplicates duplicates)
    {
        var budget = new MergeBudget();
        var options = new DecodeOptions
        {
            Duplicates = duplicates,
            DecoderWithKind = (s, _, kind) =>
                kind == DecodeKind.Value && s == "S" ? new List<object?> { "v" } : s
        };

        Decoder.ParseQueryStringValues(query, options, budget);

        budget.Shared.Should().BeFalse();
    }

    [Fact]
    public void ShouldNoticeAContainerThatOccursTwice()
    {
        var budget = new MergeBudget();

        Decoder.ParseQueryStringValues("a=S&b=S", Returning(new List<object?> { "v" }), budget);

        budget.Shared.Should().BeTrue();
    }
}
