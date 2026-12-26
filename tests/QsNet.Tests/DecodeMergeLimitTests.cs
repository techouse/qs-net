using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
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

    // A list type decode does not know, without the generic interfaces.
    private sealed class UntypedList(List<object?> items) : System.Collections.IList
    {
        public int Count => items.Count;
        public bool IsFixedSize => true;
        public bool IsReadOnly => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        public object? this[int index]
        {
            get => items[index];
            set => throw new NotSupportedException();
        }

        public System.Collections.IEnumerator GetEnumerator() => items.GetEnumerator();
        public int Add(object? value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(object? value) => items.Contains(value);
        public int IndexOf(object? value) => items.IndexOf(value);
        public void Insert(int index, object? value) => throw new NotSupportedException();
        public void Remove(object? value) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
        public void CopyTo(Array array, int index) => throw new NotSupportedException();
    }

    // A list type decode does not know, which it copies to read.
    private sealed class CustomList(List<object?> items) : IReadOnlyCollection<object?>, System.Collections.IList
    {
        public int Count => items.Count;
        public bool IsFixedSize => true;
        public bool IsReadOnly => true;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        public object? this[int index]
        {
            get => items[index];
            set => throw new NotSupportedException();
        }

        public IEnumerator<object?> GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public int Add(object? value) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(object? value) => items.Contains(value);
        public int IndexOf(object? value) => items.IndexOf(value);
        public void Insert(int index, object? value) => throw new NotSupportedException();
        public void Remove(object? value) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
        public void CopyTo(Array array, int index) => throw new NotSupportedException();
    }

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
        var result = Qs.Decode(Query(15, i => $"a{i}=S&K{i}=S"), options);
        ((List<object?>)result["a14"]!).Should().HaveCount(32_768);

        // Each key copies the list once to append it to itself, so it spends twice its length.
        Action act = () => Qs.Decode(Query(16, i => $"a{i}=S&K{i}=S"), options);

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

    [Theory]
    [InlineData("comma")]
    [InlineData("repeated")]
    [InlineData("without a value")]
    public void ShouldCountTheValuesOfAQueryAsPartOfTheSize(string shape)
    {
        // The empty list occurs twice, and the query has more values of its own than any input may merge.
        var comma = shape == "comma";
        var values = comma
            ? "a=" + string.Join(",", Items(110_000))
            : Query(110_000, _ => shape == "repeated" ? "a=v" : "a");
        var options = Returning(Array.Empty<object?>(), comma, parameterLimit: int.MaxValue);
        Action act = () => Qs.Decode("x=S&y=S&" + values, options);

        act.Should().NotThrow();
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

    [Theory]
    [InlineData("p{0}=S&p{0}=x")] // combining copies the list
    [InlineData("p{0}=x&p{0}=S")]
    public void ShouldCountCombiningARepeatedKey(string pairs)
    {
        var items = Items(1000);
        Qs.Decode(Query(40, i => string.Format(pairs, i)), Returning(items)).Should().HaveCount(40);

        Action act = () => Qs.Decode(Query(101, i => string.Format(pairs, i)), Returning(items));
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        items.Should().HaveCount(1000);
    }

    [Theory]
    [InlineData(20)] // the combined list becomes a map and grows in place
    [InlineData(int.MaxValue)] // the combined list grows in place
    public void ShouldCountWhatARepeatedKeyAppends(int listLimit)
    {
        var options = Returning(Items(1000), listLimit: listLimit);
        ((System.Collections.ICollection)Qs.Decode(Query(99, _ => "a=S"), options)["a"]!).Count.Should().Be(99_000);

        Action act = () => Qs.Decode(Query(101, _ => "a=S"), options);
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldCountCombiningPairs()
    {
        var items = Items(1000);

        IEnumerable<KeyValuePair<string?, object?>> Pairs(int keys) =>
            Enumerable.Range(0, keys).SelectMany(i => new[]
            {
                new KeyValuePair<string?, object?>($"p{i}", items),
                new KeyValuePair<string?, object?>($"p{i}", "x")
            });

        Qs.Decode(Pairs(40)).Should().HaveCount(40);

        Action act = () => Qs.Decode(Pairs(101));
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldCountACommaGroupPastTheListLimit()
    {
        // Each value is a list past ListLimit, so it becomes a map with a copy of its entries.
        var options = Returning(Items(1000), comma: true);
        Qs.Decode(Query(99, i => $"p{i}=S"), options).Should().HaveCount(99);

        // The first value is read before the list is known to occur twice.
        Action act = () => Qs.Decode(Query(102, i => $"p{i}=S"), options);
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Theory]
    [InlineData("p{0}=S&p{0}=x")]
    [InlineData("a=S")]
    [InlineData("a[]=S")]
    [InlineData("p{0}[]y=S")]
    [InlineData("p{0}=S&p{0}[]=1")] // folded per key
    [InlineData("x{0}[y]=S&x{0}[y][k]=1")]
    [InlineData("x{0}[y]=1&x{0}[y]z=S")]
    public void ShouldAllowAListOfOneThousandFiftyTimes(string pairs)
    {
        var query = Query(50, i => string.Format(pairs, i));
        foreach (var comma in new[] { false, true })
        {
            foreach (var listLimit in new[] { 20, int.MaxValue })
            {
                Action act = () => Qs.Decode(query, Returning(Items(1000), comma, listLimit));
                act.Should().NotThrow();
            }
        }
    }

    [Theory]
    [InlineData("", "a=S", "&a[]=1")] // the fold rebuilds what combining `a` built
    [InlineData("a[]=1&", "a=S", "")] // and `[]` needs no copy of the list the fold built
    [InlineData("", "a[]=S", "&a=1")]
    public void ShouldCountAFoldedKeyOnce(string before, string repeated, string after)
    {
        var query = before + Query(50, _ => repeated) + after;
        foreach (var listLimit in new[] { 20, int.MaxValue })
        {
            Action act = () => Qs.Decode(query, Returning(Items(1000), listLimit: listLimit));
            act.Should().NotThrow();
        }
    }

    [Fact]
    public void ShouldCountTheValuesOfOnePairKeyOnce()
    {
        var items = Items(1000);
        var options = new DecodeOptions { ListLimit = int.MaxValue };

        IEnumerable<KeyValuePair<string?, object?>> Pairs(int count) =>
            Enumerable.Repeat(new KeyValuePair<string?, object?>("a[]", items), count);

        ((List<object?>)Qs.Decode(Pairs(50), options)["a"]!).Should().HaveCount(50_000);

        Action act = () => Qs.Decode(Pairs(101), options);
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Theory]
    [InlineData(false)] // `c` stays the split list
    [InlineData(true)] // interpreting entities replaces it with a copy
    public void ShouldSizeOnlyTheContainersTheDecoderReturned(bool entities)
    {
        // Comma splitting, `[]` wrapping, combining and entity interpretation all build lists of their own.
        var budget = new MergeBudget();
        var items = Items(3);
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = 2, // the two items of `c` are within it, the three of the others are not
            Charset = System.Text.Encoding.GetEncoding("iso-8859-1"),
            InterpretNumericEntities = entities,
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value && s == "S" ? items : s
        };

        Decoder.ParseQueryStringValues("a=S&a=S&b[]=S&c=x,y&d=x,y&d=x,y&e=S", options, budget);

        budget.Shared.Should().BeTrue();
        budget.Entries.Should().Be(3);
    }

    [Fact]
    public void ShouldSizeAndMeetAListInsideOneTheDecoderReturned()
    {
        // Interpreting entities turns the inner list into text, so nothing after the decoder sees it.
        var budget = new MergeBudget();
        var items = Items(3);
        var options = new DecodeOptions
        {
            Charset = System.Text.Encoding.GetEncoding("iso-8859-1"),
            InterpretNumericEntities = true,
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value ? new List<object?> { items } : s
        };

        Decoder.ParseQueryStringValues("a=1&b=2", options, budget);

        budget.Shared.Should().BeTrue();
        budget.Entries.Should().Be(5); // the inner list once and each outer list
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a comma decoder reads a custom list as soon as it gets it
    public void ShouldSizeALazyOrCustomListTheDecoderReturnedOnce(bool comma)
    {
        static IEnumerable<object?> Lazy()
        {
            yield return "a";
            yield return "b";
        }

        var lazy = Lazy();
        var custom = new CustomList(["c", "d", "e"]);
        var untyped = new UntypedList(["f", "g", "h", "i"]);
        var budget = new MergeBudget();
        var options = new DecodeOptions
        {
            Comma = comma,
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value ? s : s == "L" ? lazy : s == "C" ? custom : s == "U" ? untyped : s
        };

        // Each is combined, and held on its own too, where decode copies it from what it read.
        Decoder.ParseQueryStringValues("a=L&a=L&b=L&c=C&c=C&d=C&e=U&e=U", options, budget);

        budget.Entries.Should().Be(2 + 3 + 4);
    }

    [Fact]
    public void ShouldNoticeASetOfNumbersInsideCustomLists()
    {
        // Decode does not read a custom list until it copies it, so the copy is where the sets are met again.
        var numbers = new HashSet<int>(Enumerable.Range(0, 60));
        var queue = new Queue<int>(Enumerable.Range(0, 40));
        var first = new CustomList([numbers, queue]);
        var second = new CustomList([numbers, queue]);
        var budget = new MergeBudget();
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value ? s : s == "F" ? first : s == "G" ? second : s
        };

        Decoder.ParseQueryStringValues("a=F&b=G", options, budget);

        budget.Shared.Should().BeTrue();
        budget.Entries.Should().Be(2 + 2 + 60 + 40);
    }

    [Fact]
    public void ShouldCountWhatTheFoldBuildsForABracketKey()
    {
        // The `[]` values are combined while the query is read and again by the fold, which is what counts.
        var options = Returning(Items(1000), parameterLimit: 70_000);

        Action act = () => Qs.Decode(Query(60_000, _ => "a[]=S") + "&a=1", options);

        act.Should().NotThrow();
    }

    [Fact]
    public void ShouldCountACopyTheFoldTakesBeforeAListGrows()
    {
        // `b` grows the shared list in place, so the fold of `a` copies it first, each time, and then appends it.
        var options = Returning(Items(1000));

        Action act = () => Qs.Decode("b=S&b[]=1&a[]=1&" + Query(51, _ => "a=S"), options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldNotCopyForTheFoldWhatNoKeyGrows()
    {
        // `b` grows its own list in place and `x` holds a string, so the fold of `a` needs no copies of its list.
        var items = Items(1000);
        var other = Items(1);
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value ? s : s == "S" ? items : s == "T" ? other : s
        };

        Action act = () => Qs.Decode("x=1&x[]=2&b=T&b[]=1&a[]=1&" + Query(90, _ => "a=S"), options);

        act.Should().NotThrow();
    }

    [Fact]
    public void ShouldRaiseTheLimitWithThePairsAndKeysOfPairInput()
    {
        var items = Items(1000);
        var options = new DecodeOptions { ListLimit = int.MaxValue };
        var copies = Enumerable.Range(0, 150).Select(i => new KeyValuePair<string?, object?>($"b{i}[]", items));
        var repeats = Enumerable.Repeat(new KeyValuePair<string?, object?>("a", "x"), 20_000);

        Action many = () => Qs.Decode(repeats.Concat(copies), options);
        many.Should().NotThrow();

        var name = new string('k', 200);
        var longKeys = Enumerable.Range(0, 101).SelectMany(i => new[]
        {
            new KeyValuePair<string?, object?>($"{name}{i}", items),
            new KeyValuePair<string?, object?>($"{name}{i}", "x")
        });

        Action longNames = () => Qs.Decode(longKeys, options);
        longNames.Should().NotThrow();
    }

    [Fact]
    public void ShouldSizeARootThatHoldsItselfOnce()
    {
        var input = new Dictionary<string, object?> { ["a"] = "1" };
        input["self"] = input;
        var budget = new MergeBudget();

        new InputCopier(budget: budget).CopyRoot(input);

        budget.Entries.Should().Be(2); // the root is one container, however often it is copied
        budget.Shared.Should().BeTrue();
    }

    [Theory]
    [InlineData("L")] // a list
    [InlineData("C")] // a custom list, measured when it is read
    public void ShouldRaiseTheLimitWithWhatTheDecoderReturnedWhileItIsRead(string token)
    {
        // Combining 4 keys copies 200,000 entries while the query is read: under ten times the list.
        var items = Items(50_000);
        var custom = new CustomList(items);
        var options = new DecodeOptions
        {
            ListLimit = 200_000,
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value ? s : s == "L" ? items : s == "C" ? custom : s
        };

        var result = Qs.Decode(Query(4, i => $"p{i}={token}&p{i}=x"), options);

        ((List<object?>)result["p3"]!).Should().HaveCount(50_001);
    }

    [Fact]
    public void ShouldAllowForLongKeysWhileTheQueryIsRead()
    {
        // 101 keys of 200 characters make the limit 200,000, known only once they are all read.
        var name = new string('k', 200);
        var options = Returning(Items(1000));

        var result = Qs.Decode(Query(101, i => $"{name}{i}=S&{name}{i}=x"), options);

        result.Should().HaveCount(101);
    }

    [Fact]
    public void ShouldNotAllowForKeysPastTheParameterLimitWhileTheQueryIsRead()
    {
        // The limit stops the reading long before the last pair that is read.
        var items = Items(1000);
        var values = 0;
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) =>
            {
                if (kind == DecodeKind.Value)
                    values++;
                return s == "S" ? items : s;
            }
        };
        var query = Query(500, i => $"p{i}=S&p{i}=x") + "&" + Query(100_000, _ => "ignored");

        Action act = () => Qs.Decode(query, options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        values.Should().BeLessThan(300);
    }

    [Fact]
    public void ShouldCheckTheLimitOnceTheKeysAreKnown()
    {
        // Every pair repeats one long key, so the query is long but its keys are not.
        var name = new string('k', 200);

        Action act = () => Qs.Decode(Query(102, _ => $"{name}=S"), Returning(Items(1000), listLimit: int.MaxValue));

        act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded. Only 100000 entries*");
    }

    [Fact]
    public void ShouldNotRaiseTheLimitForTheListsDecodeBuilds()
    {
        // `z` combines into a list of 90,000 values, which is not input: the limit stays where it was.
        var shared = new Dictionary<string, object?> { ["k"] = "v" };
        var items = Items(1000);
        var options = new DecodeOptions
        {
            ListLimit = 1_000_000,
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value ? s : s == "S" ? shared : s == "L" ? items : s
        };

        Action act = () => Qs.Decode(Query(90, _ => "z=L") + "&" + Doubling(16), options);

        act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded. Only 100000 entries*");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldNotCountWhatInterpretingEntitiesReads(bool nested)
    {
        // Each decode returns a new outer list, so only the inner one is shared. Reading it to make the text is
        // linear, and is not merging.
        var items = Items(1000);
        var options = new DecodeOptions
        {
            Charset = System.Text.Encoding.GetEncoding("iso-8859-1"),
            InterpretNumericEntities = true,
            DecoderWithKind = (s, _, kind) =>
                kind == DecodeKind.Value && s == "S" ? nested ? new List<object?> { items } : items : s
        };

        Qs.Decode(Query(200, i => $"p{i}=S"), options).Should().HaveCount(200);
    }

    [Fact]
    public void ShouldCountSplitItemsThatABracketKeyCopies()
    {
        // 99 keys spend 1,000 each. The split list of `c[]` is copied too, and takes the total to the limit.
        var items = Items(998);
        var input = Enumerable.Range(0, 99).ToDictionary(i => $"a{i}[]", _ => (object?)items);
        var options = new DecodeOptions { Comma = true, ListLimit = 1000 };

        input["c[]"] = string.Join(",", Items(998));
        Qs.Decode(input, options).Should().HaveCount(100);

        input["c[]"] = string.Join(",", Items(999));
        Action act = () => Qs.Decode(input, options);
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldSizeCommaSplitItemsOfObjectInput()
    {
        var shared = new List<object?> { "v" };
        var input = new Dictionary<string, object?>
        {
            ["a[]"] = string.Join(",", Items(60_000)),
            ["b[]"] = string.Join(",", Items(60_000)),
            ["c"] = shared,
            ["d"] = shared
        };

        var result = Qs.Decode(input, new DecodeOptions { Comma = true, ListLimit = 200_000 });

        ((List<object?>)result["b"]!).Should().HaveCount(60_000);
    }

    [Fact]
    public void ShouldSizeASetOfNumbersTheDecoderReturned()
    {
        // Such a set is kept as it is, and each merge of it reads its members.
        var numbers = new HashSet<int>(Enumerable.Range(0, 60_000));
        var shared = new List<object?> { "v" };
        var options = new DecodeOptions
        {
            ListLimit = 200_000,
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value ? s : s == "N" ? numbers : s == "S" ? shared : s
        };

        Action act = () => Qs.Decode("a[x]=1&a=N&b[x]=1&b=N&c=S&d=S", options);

        act.Should().NotThrow();
    }

    [Fact]
    public void ShouldLimitASetOfNumbersThatOccursTwice()
    {
        var numbers = new HashSet<int>(Enumerable.Range(0, 20_000));
        var options = Returning(numbers, listLimit: 200_000);

        Action act = () => Qs.Decode(Query(11, i => $"a{i}[x]=1&a{i}=S"), options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldCountPromotingAList()
    {
        // Merging a sparse list at a far index first copies the dense list into a sparse one.
        var target = Items(1000);
        var budget = new MergeBudget { Shared = true };
        budget.Spend(MergeBudget.MaxMergedEntries - 1002);
        Dictionary<List<object?>, SparseList>? promoted = null;

        Action act = () => Utils.Merge(
            target, new SparseList(5000, "x"), new DecodeOptions { ListLimit = 10_000 }, null, ref promoted, budget);

        // One for the merge, one for its entry, and the 1,000 entries copied.
        act.Should().NotThrow();
        act = () => budget.Spend(1);
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldCountScanningAMapForItsLargestIndex()
    {
        // A map that takes the entries of an overflow map is scanned once for its largest index.
        var target = Enumerable.Range(0, 1000).ToDictionary(i => (object)$"k{i}", _ => (object?)"v");
        var source = new Dictionary<object, object?> { ["0"] = "x" };
        Utils.MarkOverflow(source, 0);
        var budget = new MergeBudget { Shared = true };
        budget.Spend(MergeBudget.MaxMergedEntries - 1003);
        Dictionary<List<object?>, SparseList>? promoted = null;

        Action act = () => Utils.Merge(target, source, new DecodeOptions(), null, ref promoted, budget);

        // One for the merge, one for its entry, and the 1,001 entries scanned.
        act.Should().NotThrow();
        act = () => budget.Spend(1);
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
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
        var returned = new Dictionary<string, object?>
        {
            ["list"] = new List<object?> { "1", "2", "3" },
            ["set"] = new HashSet<object?> { "4", "5", "6", "7" },
            ["lazy"] = Lazy()
        };
        budget.Returned(returned);

        new InputCopier(decoderResults: true, budget: budget).Copy(returned);

        budget.Shared.Should().BeFalse();
        budget.Entries.Should().Be(3 + 3 + 4 + 2);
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

    [Fact]
    public void ShouldLookThroughWhatTheDecoderReturnedOnlyWhenItComesToThat()
    {
        var budget = new MergeBudget();

        Decoder.ParseQueryStringValues("a=S&b=S", Returning(Items(3)), budget);

        budget.Entries.Should().Be(0);
        budget.Shared.Should().BeTrue();
        budget.Entries.Should().Be(3);
    }

    // What only decode reads can be read while the query is parsed, when it is copied afterwards, or both.
    [Fact]
    public void ShouldNotTakeAPlainValueInACustomListForAContainer()
    {
        // The three items are one string.
        var budget = new MergeBudget();

        Decoder.ParseQueryStringValues("a=S", Returning(new UntypedList(Items(3))), budget);

        budget.Shared.Should().BeFalse();
    }

    [Theory]
    [InlineData("list", "a=S&b=1", false)]
    [InlineData("list", "a=S&a=1", false)]
    [InlineData("list", "a=S&a=1&a[]=1", false)]
    [InlineData("list", "a=S", true)]
    [InlineData("lazy", "a=S&b=1", false)]
    [InlineData("lazy", "a=S&a=1", false)]
    [InlineData("lazy", "a=S", true)]
    [InlineData("map", "a=S&b=1", false)]
    [InlineData("map", "a=S&a=1", false)]
    [InlineData("set", "a=S&b=1", false)]
    [InlineData("set", "a=S&a=1", false)]
    [InlineData("standard list", "a=S&a=1&a[]=1", false)]
    [InlineData("standard set", "a=S&a=1", false)]
    public void ShouldSizeAndNoteOnceWhatAReturnedContainerHolds(string kind, string query, bool comma)
    {
        static IEnumerable<object?> Lazy(object? item)
        {
            yield return item;
        }

        var inner = Items(3);
        object outer = kind switch
        {
            "list" => new UntypedList([inner]),
            "lazy" => Lazy(inner),
            "map" => new SortedDictionary<string, object?> { ["k"] = inner },
            "set" => new SortedSet<object?>(Comparer<object?>.Create((_, _) => 0)) { inner },
            "standard list" => new List<object?> { inner },
            _ => new HashSet<object?> { inner }
        };
        var budget = new MergeBudget();

        Decoder.ParseQueryStringValues(query, Returning(outer, comma, listLimit: 0), budget);

        budget.Shared.Should().BeFalse();
        budget.Entries.Should().Be(1 + 3);
    }

    [Fact]
    public void ShouldCountFromWhereTheContainerWasReturnedAgain()
    {
        // It is looked through later, when the count is long past that point.
        var budget = new MergeBudget();
        var list = new List<object?>();
        budget.Returned(list);
        budget.Spend(60_000);
        budget.Returned(list);
        budget.Spend(100_000); // 100,000 are counted now

        Action act = () => budget.Spend(1);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldTakeBackOnlyWhatWasCounted()
    {
        var budget = new MergeBudget();
        budget.Spend(60_000); // before anything is held twice
        budget.Shared = true;
        budget.Spend(60_000);
        budget.Refund(0, 60_000); // was never counted
        budget.Refund(60_000, 10_000);
        budget.Spend(50_000); // 100,000 are counted now

        Action act = () => budget.Spend(1);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldTakeBackWhatWasCountedBeforeTheRepeatWasSeen()
    {
        var budget = new MergeBudget();
        var list = new List<object?>();
        budget.Returned(list);
        budget.Returned(list);
        budget.Spend(50_000);
        budget.Refund(0, 50_000);
        budget.Spend(100_000);

        Action act = () => budget.Spend(1);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldTakeBackThePartOfAStepThatCounted()
    {
        var budget = new MergeBudget();
        budget.Spend(60_000);
        budget.Shared = true;
        budget.Spend(40_000);
        budget.Refund(50_000, 30_000); // 20,000 of these came after the repeat
        budget.Spend(80_000); // 100,000 are counted now

        Action act = () => budget.Spend(1);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Theory]
    [InlineData(false)] // a list the decoder can count at once
    [InlineData(true)] // a list it copies to read
    public void ShouldCheckTheListLimitOfACommaGroupThatIsDropped(bool custom)
    {
        object group = custom ? new CustomList(Items(3)) : Items(3);
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = 2,
            ThrowOnLimitExceeded = true,
            Duplicates = Duplicates.First,
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value && s == "S" ? group : s
        };

        Action act = () => Qs.Decode("a=1&a=S", options);

        act.Should().Throw<InvalidOperationException>().WithMessage("List limit exceeded.*");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldTurnACommaGroupThatReplacesAValueIntoAMap(bool custom)
    {
        object group = custom ? new CustomList(Items(3)) : Items(3);
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = 2,
            Duplicates = Duplicates.Last,
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value && s == "S" ? group : s
        };

        var result = Qs.Decode("a=1&a=S", options);

        result["a"].Should().BeAssignableTo<System.Collections.IDictionary>();
    }

    // The list limit of 20 turns a comma group of 1,000 into a map, unless it only joins one.
    [Fact]
    public void ShouldCountACustomCommaGroupThatJoinsAnotherOnce()
    {
        var options = Returning(new CustomList(Items(1000)), comma: true);

        Action act = () => Qs.Decode(Query(95, _ => "a=S"), options);

        act.Should().NotThrow();
    }

    // Each lower index adds one value to a sparse list past the list limit, and only that value counts.
    [Theory]
    [InlineData(450)]
    [InlineData(1000)]
    public void ShouldCountAValueThatASparseListTakesAsOne(int listLimit)
    {
        var shared = new Dictionary<string, object?>();
        var input = new Dictionary<string, object?> { ["m"] = shared, ["n"] = shared, ["a[999]"] = "x", ["a"] = "y" };
        for (var i = 0; i < 990; i++)
            input[$"a[{i}]"] = "v";
        var query = "a[999]=x&a=y&" + Query(990, i => $"a[{i}]=v") + "&m=S&n=S";

        Action map = () => Qs.Decode(input, new DecodeOptions { ListLimit = listLimit });
        Action text = () => Qs.Decode(query, Returning(Items(1), listLimit: listLimit));

        map.Should().NotThrow();
        text.Should().NotThrow();
    }

    // A list that its own type enumerates, once.
    private sealed class ReadOnce : List<object?>, IEnumerable<object?>
    {
        public int Reads { get; private set; }

        IEnumerator<object?> IEnumerable<object?>.GetEnumerator()
        {
            object?[] items = Reads++ == 0 ? [.. this] : [];
            return ((IEnumerable<object?>)items).GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
            ((IEnumerable<object?>)this).GetEnumerator();
    }

    [Fact]
    public void ShouldNotReadACallersOwnCollectionToMeasureIt()
    {
        // The count passes 100,000 while the query is read, within the limit the long part gives: what the decoder
        // returned is looked through then.
        var once = new ReadOnce { "x", "y" };
        var items = Items(1000);
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) => kind != DecodeKind.Value ? s : s == "O" ? once : s == "S" ? items : s
        };
        var query = "z=O&" + new string('k', 30_000) + "&" + Query(100, i => $"p{i}=S&p{i}=x");

        var result = Qs.Decode(query, options);

        result["z"].Should().BeEquivalentTo(new object?[] { "x", "y" });
        once.Reads.Should().Be(1);
    }

    [Fact]
    public void ShouldAddNothingForAKeptSequenceThatDoesNotKnowItsLength()
    {
        var numbers = Enumerable.Range(0, 3).Select(i => i);
        var budget = new MergeBudget();

        var copy = new InputCopier(decoderResults: true, budget: budget).Copy(numbers);

        copy.Should().BeSameAs(numbers);
        budget.Entries.Should().Be(0);
    }

    [Fact]
    public void ShouldAllowForPartsWithoutAnEqualsSignWhileTheQueryIsRead()
    {
        var result = Qs.Decode(
            new string('k', 20_000) + "&" + Query(101, i => $"p{i}=S&p{i}=x"), Returning(Items(1000)));

        result.Should().HaveCount(102);
    }

    // A value that is not spread is one entry of the list or map it joins, however much it holds.
    [Theory]
    [InlineData("a=S", 20)]
    [InlineData("a=S", int.MaxValue)]
    [InlineData("a[]=S", int.MaxValue)]
    public void ShouldCountAMapThatJoinsAListAsOneEntry(string pair, int listLimit)
    {
        var map = Enumerable.Range(0, 1000).ToDictionary(i => $"k{i}", _ => (object?)"v");
        foreach (var before in new[] { "", "a=1&", "a[]=1&" })
        {
            Action act = () => Qs.Decode(before + Query(150, _ => pair), Returning(map, listLimit: listLimit));
            act.Should().NotThrow();
        }
    }

    [Fact]
    public void ShouldCountByteArraysAndSetsOfNumbersThatJoinAListAsOneEntry()
    {
        var shared = new List<object?> { "v" };
        var numbers = new SortedSet<int>(Enumerable.Range(0, 10_000));
        var pairs = new List<KeyValuePair<string?, object?>> { new("x", shared), new("y", shared) };
        for (var i = 0; i < 12; i++)
            pairs.Add(new KeyValuePair<string?, object?>("file", new byte[10_000]));

        Action bytes = () => Qs.Decode(pairs);
        bytes.Should().NotThrow();
        Action sets = () => Qs.Decode(Query(12, _ => "a=S"), Returning(numbers));
        sets.Should().NotThrow();
    }

    [Fact]
    public void ShouldNotCountACombinedListAgainForABracketSegment()
    {
        Action act = () => Qs.Decode(Query(50, _ => "a[]y=S"), Returning(Items(1000), listLimit: int.MaxValue));
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("a=S", "")]
    [InlineData("a=S", "&a[]=1")]
    public void ShouldCountACommaGroupThatJoinsAnotherOnce(string repeated, string after)
    {
        Action act = () => Qs.Decode(Query(95, _ => repeated) + after, Returning(Items(1000), comma: true));
        act.Should().NotThrow();
        act = () => Qs.Decode(Query(102, _ => repeated) + after, Returning(Items(1000), comma: true));
        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldAllowForKeysThatHoldAnEqualsSignWhileTheQueryIsRead()
    {
        var name = $"[={new string('k', 200)}]";
        var result = Qs.Decode(Query(101, i => $"p{i}{name}=S&p{i}{name}=x"), Returning(Items(1000)));
        result.Should().HaveCount(101);
    }

    [Fact]
    public void ShouldNotAllowForALongPartPastTheParameterLimit()
    {
        var list = Enumerable.Range(0, 1000).Select(i => (object?)i).ToList();
        var values = 0;
        var options = new DecodeOptions
        {
            DecoderWithKind = (token, _, kind) =>
            {
                if (kind == DecodeKind.Value)
                    values++;
                return kind == DecodeKind.Value && token == "L" ? list : token;
            }
        };
        var query = string.Join("&", Enumerable.Range(0, 500).Select(i => $"p{i}=L&p{i}=x"));

        // The last part is not read, so it is no key of the input.
        var act = () => Qs.Decode($"{query}&{new string('k', 100_000)}=v", options);

        act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded. Only 100000 *");
        values.Should().BeLessThan(300);
    }

    [Theory]
    [InlineData("utf8=%E2%9C%93")]
    [InlineData("z=1")]
    public void ShouldAllowForTheKeysAfterAPartThatTheParameterLimitLeavesOut(string skipped)
    {
        var list = Items(1000);
        // Neither the charset sentinel nor a part whose key is decoded to nothing is a parameter.
        var options = new DecodeOptions
        {
            CharsetSentinel = true,
            ListLimit = int.MaxValue,
            ParameterLimit = 102,
            DecoderWithKind = (s, _, kind) =>
                kind == DecodeKind.Key && s == "z" ? string.Empty
                : kind == DecodeKind.Value && s == "S" ? list
                : s
        };
        var key = new string('k', 20_000);

        // More is combined than 100,000 before the last key is read; its length allows for it.
        var result = Qs.Decode($"{skipped}&{Query(101, _ => "a=S")}&{key}=v", options);

        result.Should().ContainKey(key);
    }

    // "S" is a sequence of numbers, "T" a new set, and "E" one empty list.
    private static DecodeOptions Sequences(Func<IEnumerable<int>> sequence)
    {
        var empty = new List<object?>();
        return new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value ? s
                : s == "S" ? sequence()
                : s == "T" ? new HashSet<object?> { "x" }
                : s == "E" ? empty
                : s
        };
    }

    private static string Keys(int count, string first, string second) =>
        Query(count, i => $"{first}&{second}".Replace("#", $"{i}"));

    [Theory]
    [InlineData("p#=T", "[p#]=S")]
    [InlineData("p#=S", "[p#]=x")]
    [InlineData("p#=x", "[p#]=S")]
    [InlineData("p#[0]=x", "[p#]=S")]
    [InlineData("p#=S", "[p#][0]=y")]
    [InlineData("p#[k]=x", "[p#]=S")]
    [InlineData("p#=S", "[p#][k]=y")]
    public void ShouldCountASequenceAsPartOfTheSizeOnceWhereverAMergeReadsIt(string first, string second)
    {
        // Thirty new sequences of 5,000 are input, so the limit allows for reading each of them.
        var fresh = () => Qs.Decode(
            "e=E&f=E&" + Keys(30, first, second),
            Sequences(() => Enumerable.Range(0, 5000))
        );
        fresh.Should().NotThrow();

        // One sequence read for 500 keys is input once.
        var shared = Enumerable.Range(0, 1000);
        var again = () => Qs.Decode(Keys(500, first, second), Sequences(() => shared));
        again.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldReadASequenceOnceForEachMergeThatReadsIt()
    {
        var read = 0;
        var sequence = Enumerable.Range(0, 10).Select(item =>
        {
            read++;
            return item;
        });

        Qs.Decode("p=T&[p]=S&q=S&[q]=x", Sequences(() => sequence));

        read.Should().Be(20);
    }

    [Theory]
    [InlineData("p#=S", "[p#][]=x")]
    [InlineData("p#=S", "[p#]=x")]
    public void ShouldCountWhatAMergeReadsOfASetsMembersThatItHoldsOnce(string first, string second)
    {
        // A thousand equal texts, which only a set that compares references holds apart.
        var set = new HashSet<object?>(
            Enumerable.Range(0, 1000).Select(_ => (object?)new string('v', 1)),
            System.Collections.Generic.ReferenceEqualityComparer.Instance
        );

        var act = () => Qs.Decode(Keys(500, first, second), Returning(set));

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    // Every kind that combining spreads adds its entries to what is counted, so each must add them to the size of the
    // input too. Here 120,000 entries are counted and the input holds as many.
    [Theory]
    [InlineData("array")]
    [InlineData("string array")]
    [InlineData("list")]
    [InlineData("array list")]
    [InlineData("typed list")]
    [InlineData("typed array")]
    [InlineData("read-only collection")]
    [InlineData("collection")]
    [InlineData("array segment")]
    [InlineData("sorted list values")]
    [InlineData("sorted list keys")]
    [InlineData("sorted dictionary values")]
    [InlineData("dictionary values")]
    [InlineData("dictionary keys")]
    [InlineData("concurrent dictionary values")]
    [InlineData("hash set")]
    [InlineData("sorted set")]
    [InlineData("queue")]
    [InlineData("stack")]
    [InlineData("linked list")]
    [InlineData("concurrent queue")]
    [InlineData("concurrent bag")]
    [InlineData("immutable array")]
    [InlineData("immutable list")]
    [InlineData("immutable list builder")]
    [InlineData("immutable hash set")]
    [InlineData("immutable hash set builder")]
    [InlineData("immutable sorted set")]
    [InlineData("immutable sorted set builder")]
    [InlineData("ordered dictionary keys")]
    [InlineData("ordered dictionary values")]
    [InlineData("immutable queue")]
    [InlineData("immutable stack")]
    [InlineData("immutable dictionary values")]
    [InlineData("string array segment")]
    [InlineData("string immutable hash set builder")]
    [InlineData("lazy")]
    public void ShouldSizeEveryKindThatCombiningSpreads(string kind)
    {
        var options = new DecodeOptions
        {
            ListLimit = int.MaxValue,
            DecoderWithKind = (s, _, valueKind) =>
                valueKind != DecodeKind.Value || s is not ("S" or "E") ? s
                : s == "E" ? Array.Empty<object?>()
                : Spread(kind, 60_000)
        };

        var result = Qs.Decode("x=E&y=E&a=1&a=S&a=S", options);

        result["a"].Should().BeAssignableTo<List<object?>>().Which.Should().HaveCount(120_001);
    }

    // A new container of the given kind, holding `count` different entries.
    private static object Spread(string kind, int count)
    {
        var texts = Enumerable.Range(0, count).Select(i => i.ToString()).ToArray();
        var items = texts.Cast<object?>().ToArray();
        var pairs = texts.ToDictionary(text => text, text => (object?)text);
        return kind switch
        {
            "array" => items,
            "string array" => texts,
            "list" => items.ToList(),
            "array list" => new ArrayList(items),
            "typed list" => Enumerable.Range(0, count).ToList(),
            "typed array" => Enumerable.Range(0, count).ToArray(),
            "read-only collection" => new ReadOnlyCollection<object?>(items),
            "collection" => new Collection<object?>(items.ToList()),
            "array segment" => new ArraySegment<object?>(items),
            "sorted list values" => new SortedList<string, object?>(pairs).Values,
            "sorted list keys" => new SortedList<string, object?>(pairs).Keys,
            "sorted dictionary values" => new SortedDictionary<string, object?>(pairs).Values,
            "dictionary values" => pairs.Values,
            "dictionary keys" => pairs.Keys,
            "concurrent dictionary values" => new ConcurrentDictionary<string, object?>(pairs).Values,
            "hash set" => new HashSet<object?>(items),
            "sorted set" => new SortedSet<object?>(items, Comparer<object?>.Create(
                (x, y) => string.CompareOrdinal((string?)x, (string?)y))),
            "queue" => new Queue<object?>(items),
            "stack" => new Stack<object?>(items),
            "linked list" => new LinkedList<object?>(items),
            "concurrent queue" => new ConcurrentQueue<object?>(items),
            "concurrent bag" => new ConcurrentBag<object?>(items),
            "immutable array" => ImmutableArray.Create(items),
            "immutable list" => ImmutableList.Create(items),
            "immutable list builder" => ImmutableList.Create(items).ToBuilder(),
            "immutable hash set" => ImmutableHashSet.Create(items),
            "immutable hash set builder" => ImmutableHashSet.Create(items).ToBuilder(),
            "immutable sorted set" => ImmutableSortedSet.Create<string>(StringComparer.Ordinal, texts),
            "immutable sorted set builder" =>
                ImmutableSortedSet.Create<string>(StringComparer.Ordinal, texts).ToBuilder(),
            "ordered dictionary keys" => new OrderedDictionary<string, object?>(pairs).Keys,
            "ordered dictionary values" => new OrderedDictionary<string, object?>(pairs).Values,
            "immutable queue" => ImmutableQueue.Create(items),
            "immutable stack" => ImmutableStack.Create(items),
            "immutable dictionary values" => pairs.ToImmutableDictionary().Values,
            "string array segment" => new ArraySegment<string>(texts),
            "string immutable hash set builder" => ImmutableHashSet.Create(texts).ToBuilder(),
            _ => items.Select(item => item)
        };
    }

    // Decode never reads the first value, so measuring must not fail on it either.
    [Theory]
    [InlineData(true, Duplicates.Last)]
    [InlineData(false, Duplicates.Last)]
    [InlineData(true, Duplicates.First)]
    [InlineData(false, Duplicates.First)]
    public void ShouldNotFailOnADroppedValueThatCannotBeRead(bool immutable, Duplicates duplicates)
    {
        var options = new DecodeOptions
        {
            ListLimit = int.MaxValue,
            Duplicates = duplicates,
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value ? s
                : s == "D" ? immutable ? default(ImmutableArray<object?>) : default(ArraySegment<object?>)
                : s == "S" ? Items(60_000)
                : s
        };
        var dropped = duplicates == Duplicates.Last ? "a=D&a=1" : "a=1&a=D";

        var result = Qs.Decode(dropped + "&b=S&b[x]=1&c=S&c[x]=1", options);

        result["a"].Should().Be("1");
    }

    [Fact]
    public void ShouldCopyAListOnceForSeveralBracketSegments()
    {
        var shared = new Dictionary<string, object?>();
        var input = new Dictionary<string, object?>
        {
            ["a" + string.Concat(Enumerable.Repeat("[]", 12))] = Items(10_001),
            ["x"] = shared,
            ["y"] = shared
        };

        var result = Qs.Decode(input, new DecodeOptions { ListLimit = int.MaxValue, Depth = 20 });

        result.Should().ContainKey("a");
    }

    // A set with a comparer that reads the entries of a member, as the decoder may return it.
    private sealed class Contents : IEqualityComparer<object?>
    {
        public long Read;

        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

        public int GetHashCode(object? value)
        {
            if (value is not System.Collections.ICollection entries)
                return value?.GetHashCode() ?? 0;

            Read += entries.Count;
            return entries.Count;
        }
    }

    [Theory]
    [InlineData("map", "p{0}=S")]
    [InlineData("map", "p{0}=S&p{0}[0]=x")]
    [InlineData("list", "p{0}=S&p{0}[0][k]=x")]
    public void ShouldCountWhatTheComparerOfASetMayReadOfASharedMember(string kind, string shape)
    {
        object large = kind == "map"
            ? Enumerable.Range(0, 100_000).ToDictionary(i => $"k{i}", i => (object?)"v")
            : Items(100_000);
        var comparer = new Contents();
        var given = 0;
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) =>
            {
                if (kind != DecodeKind.Value || s != "S")
                    return s;

                given++;
                return new HashSet<object?>(comparer) { large };
            }
        };
        var query = Query(500, i => string.Format(shape, i));

        var act = () => Qs.Decode(query, options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        // Making each set reads the member once. Decode stops after reading it about ten times more.
        (comparer.Read - 100_000L * given).Should().BeLessThan(2_000_000);
    }

    [Fact]
    public void ShouldNotCountASharedMemberForASetThatHashesItByReference()
    {
        var large = Items(100_000);
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) =>
                kind == DecodeKind.Value && s == "S" ? new HashSet<object?> { large } : s
        };

        var act = () => Qs.Decode(Query(500, i => $"p{i}=S&p{i}[0]=x"), options);

        act.Should().NotThrow();
    }

    [Fact]
    public void ShouldNotCountWhatAComparerReadsOfMembersThatNoOtherSetHolds()
    {
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) =>
                kind == DecodeKind.Value && s == "S" ? new HashSet<object?>(new Contents()) { Items(1000) } : s
        };

        var act = () => Qs.Decode(Query(500, i => $"p{i}=S"), options);

        act.Should().NotThrow();
    }

    // Each value is a new collection of another type, and each holds the one map of the decoder.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(10_000_000)]
    public void ShouldNoticeOneMapInsideANewCollectionForEachValue(int listLimit)
    {
        var map = new Dictionary<string, object?> { ["k"] = "v" };
        Func<object>[] wraps =
        [
            () => new Collection<object?> { map },
            () => ImmutableList.Create<object?>(map),
            () => ImmutableHashSet.Create<object?>(map),
            () => new object?[] { map }.Select(item => item)
        ];

        foreach (var wrap in wraps)
        {
            var options = new DecodeOptions
            {
                ListLimit = listLimit,
                DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value && s == "S" ? wrap() : s
            };

            var act = () => Qs.Decode(Query(30, _ => "a=S") + "&" + Query(30, _ => "[a]=S"), options);

            act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(10_000_000)]
    public void ShouldNoticeOneMapThatACommaValueHoldsOften(int listLimit)
    {
        var maps = Enumerable.Repeat<object?>(new Dictionary<string, object?> { ["k"] = "v" }, 30).ToList();
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = listLimit,
            DecoderWithKind = (s, _, kind) =>
                kind == DecodeKind.Value && s == "S" ? new Collection<object?>(maps) : s
        };

        var act = () => Qs.Decode("a=S&[a]=S", options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    // A long list with holes that is merged once, next to a container the decoder returns twice.
    [Theory]
    [InlineData("a[150000]=x&a[]=y")]
    [InlineData("a[]=y&a[150000]=x")]
    public void ShouldNotCountTheHolesOfAListThatIsMergedOnce(string query)
    {
        var options = Returning(Array.Empty<object?>(), listLimit: 200_000);

        var act = () => Qs.Decode("x=S&y=S&" + query, options);

        act.Should().NotThrow();
    }

    // Trusted collections that are no IList, and a list to compare them with.
    private static readonly Dictionary<string, Func<int, object>> OtherCollections = new()
    {
        ["List<object>"] = Items,
        ["ArraySegment<object>"] = count => new ArraySegment<object?>(Items(count).ToArray()),
        ["ArraySegment<string>"] = count => new ArraySegment<string>(Texts(count)),
        ["ImmutableHashSet<string>"] = count => Texts(count).ToImmutableHashSet(),
        ["SortedList<int, string>.Values"] = count =>
            new SortedList<int, string>(Enumerable.Range(0, count).ToDictionary(i => i, i => $"v{i}")).Values
    };

    public static TheoryData<string> OtherCollectionNames => [.. OtherCollections.Keys];

    private static string[] Texts(int count) => Enumerable.Range(0, count).Select(i => $"v{i}").ToArray();

    [Theory]
    [MemberData(nameof(OtherCollectionNames))]
    public void ShouldAppendANewCollectionForEachValueInPlace(string kind)
    {
        // The empty list occurs twice, and every other container is a new one.
        var options = new DecodeOptions
        {
            ListLimit = 10_000_000,
            DecoderWithKind = (s, _, part) => part != DecodeKind.Value ? s
                : s == "E" ? Array.Empty<object?>()
                : s == "S" ? OtherCollections[kind](1000)
                : s
        };

        var result = Qs.Decode("x=E&y=E&" + Query(200, _ => "a=S"), options);

        result["a"].Should().BeOfType<List<object?>>().Which.Should().HaveCount(200_000);
    }

    [Theory]
    [MemberData(nameof(OtherCollectionNames))]
    public void ShouldCountOneCollectionThatJoinsAKeyOften(string kind)
    {
        foreach (var listLimit in new[] { 20, 10_000_000 })
        {
            var act = () => Qs.Decode(
                Query(500, _ => "a=S"),
                Returning(OtherCollections[kind](1000), listLimit: listLimit)
            );

            act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        }
    }

    [Theory]
    [MemberData(nameof(OtherCollectionNames))]
    public void ShouldKeepTheListLimitForEveryCollection(string kind)
    {
        // Three values of two items: six fit a limit of six, and not one of five.
        var fits = Qs.Decode("a=S&a=S&a=S", Returning(OtherCollections[kind](2), listLimit: 6));
        var over = Qs.Decode("a=S&a=S&a=S", Returning(OtherCollections[kind](2), listLimit: 5));

        fits["a"].Should().BeOfType<List<object?>>().Which.Should().HaveCount(6);
        over["a"].Should().BeAssignableTo<System.Collections.IDictionary>().Which.Count.Should().Be(6);
    }

    [Fact]
    public void ShouldCountWhatTheComparerOfASetMayReadOfNumbers()
    {
        foreach (var numbers in new object[]
                 {
                     new HashSet<int>(Enumerable.Range(0, 100_000)),
                     new ArraySegment<int>(new int[100_000])
                 })
        {
            var options = new DecodeOptions
            {
                DecoderWithKind = (s, _, kind) =>
                    kind == DecodeKind.Value && s == "S" ? new HashSet<object?>(new Contents()) { numbers } : s
            };

            var act = () => Qs.Decode(Query(100, i => $"p{i}=S"), options);

            act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
        }
    }

    [Fact]
    public void ShouldAllowForAnEmptySegmentWithoutAnArrayInASetWithAComparer()
    {
        var options = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value && s == "S"
                ? new HashSet<object?>(new Contents()) { default(ArraySegment<int>) }
                : s
        };

        var act = () => Qs.Decode("a=S&b=S", options);

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(Duplicates.Last)]
    [InlineData(Duplicates.First)]
    public void ShouldNotKeepTheListsThatDuplicatesDrops(Duplicates duplicates)
    {
        const int count = 50;
        var returned = new List<WeakReference>();
        var alive = 0;
        var options = new DecodeOptions
        {
            Duplicates = duplicates,
            DecoderWithKind = (token, _, kind) =>
            {
                if (kind != DecodeKind.Value)
                    return token;
                if (returned.Count == count - 1)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    alive = returned.Count(list => list.IsAlive);
                }

                var fresh = new List<object?> { new Dictionary<string, object?> { ["k"] = token } };
                returned.Add(new WeakReference(fresh));
                return fresh;
            }
        };

        Qs.Decode(Query(count, _ => "a=x"), options);

        // The one that is kept, and at most the last one dropped.
        alive.Should().BeInRange(1, 2);
    }

    [Theory]
    [InlineData(Duplicates.Last)]
    [InlineData(Duplicates.First)]
    public void ShouldStillStopWhenTheSharedListComesAfterADroppedValue(Duplicates duplicates)
    {
        var items = Items(1000);
        var options = new DecodeOptions
        {
            Duplicates = duplicates,
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value ? s : s == "S" ? items : s == "T" ? new List<object?> { s } : s
        };

        var act = () => Qs.Decode("z=T&z=T&" + Query(102, i => $"p{i}[]y=S"), options);

        act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded. Only 100000 entries*");
    }

    [Fact]
    public void ShouldMeetADroppedContainerAgainAndMeasureItOnce()
    {
        var items = Items(3);
        var budget = new MergeBudget();

        budget.Returned(items);
        budget.Dropped();
        budget.Entries.Should().Be(3);
        budget.IsSized(items).Should().BeTrue();
        budget.Size(items, 3).Should().BeFalse();
        budget.Shared.Should().BeFalse();

        budget.Returned(items);
        budget.Shared.Should().BeTrue();
        budget.Entries.Should().Be(3);
    }

    [Fact]
    public void ShouldMeetAContainerAgainThatIsDroppedAfterTheFirstLook()
    {
        var items = Items(3);
        var budget = new MergeBudget();

        budget.Returned(items);
        budget.Shared.Should().BeFalse();
        budget.Returned(items);
        budget.Dropped();

        budget.Shared.Should().BeTrue();
        budget.Entries.Should().Be(3);
    }

    [Fact]
    public void ShouldStillMeasureADroppedContainerOfAnotherTypeWhenItIsRead()
    {
        var items = new UntypedList(Items(3));
        var budget = new MergeBudget();

        budget.Returned(items);
        budget.Dropped();
        budget.Entries.Should().Be(0);
        budget.IsSized(items).Should().BeFalse();

        budget.Size(items, 3).Should().BeTrue();
        budget.Entries.Should().Be(3);
    }

    [Fact]
    public void ShouldNotMeasureTwiceWhatWasReadBeforeItWasDropped()
    {
        var items = Items(3);
        var budget = new MergeBudget();

        budget.Read(items, items);
        budget.Returned(items);
        budget.Dropped();

        budget.Entries.Should().Be(3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldAllowForAListInAnyPairOfASequence(bool first)
    {
        var items = Items(1000);
        var large = new KeyValuePair<string?, object?>("b", Items(20_000));
        var pairs = Enumerable.Repeat(new KeyValuePair<string?, object?>("a", items), 101).ToList();
        pairs.Insert(first ? 0 : pairs.Count, large);

        var act = () => Qs.Decode(pairs, new DecodeOptions { ListLimit = int.MaxValue });

        act.Should().NotThrow();
    }

    [Fact]
    public void ShouldMeetWhatTheDecoderAddsToAContainerThatWasLookedThrough()
    {
        var items = Items(1000);
        var kept = new List<object?>();
        var others = Enumerable.Range(0, 200).Select(_ => (object?)new Dictionary<string, object?> { ["z"] = "y" })
            .ToList();
        var options = new DecodeOptions
        {
            Duplicates = Duplicates.First,
            ListLimit = int.MaxValue,
            DecoderWithKind = (token, _, kind) =>
            {
                if (kind != DecodeKind.Value)
                    return token;
                switch (token)
                {
                    case "K":
                        return kept;
                    case "O":
                        return others;
                    case "M":
                        for (var i = 0; i < 200; i++)
                            kept.Add(items);
                        return token;
                    default:
                        return new List<object?> { token };
                }
            }
        };

        // The second "z" is dropped, which looks through "K" before "M" fills it.
        var act = () => Qs.Decode("p=K&z=1&z=2&b=M&[p]=O", options);

        act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded.*");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldAllowForCommaItemsInAnyPairOfASequence(bool first)
    {
        var items = Items(1000);
        List<KeyValuePair<string?, object?>> Pairs(int uses)
        {
            var pairs = Enumerable.Repeat(new KeyValuePair<string?, object?>("a", items), uses).ToList();
            pairs.Insert(first ? 0 : pairs.Count, new("c", new string(',', 29_999)));
            return pairs;
        }

        var options = new DecodeOptions { Comma = true, ListLimit = int.MaxValue };
        var allowed = () => Qs.Decode(Pairs(300), options);
        var refused = () => Qs.Decode(Pairs(320), options);

        // The size is a little more than the 31,000 items.
        allowed.Should().NotThrow();
        refused.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded.*");
    }

    [Fact]
    public void ShouldCountCommaItemsOfACombinedKeyOnlyUntilItIsKnownThatTheyAreNotSplit()
    {
        // The text is joined to a list, so it stays one entry.
        var items = Items(1000);
        var pairs = Enumerable.Repeat(new KeyValuePair<string?, object?>("a", items), 150)
            .Append(new KeyValuePair<string?, object?>("a", new string(',', 29_999)))
            .ToList();

        var act = () => Qs.Decode(pairs, new DecodeOptions { Comma = true, ListLimit = int.MaxValue });

        act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded. Only 100000 entries*");
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(10, true)]
    public void ShouldCountPairsOfASequenceAlikeInAnyOrder(int uses, bool refused)
    {
        KeyValuePair<string?, object?> Pair(string key, object? value) => new(key, value);
        var shared = Items(100_000);
        var other = Items(1);
        var repeated = Enumerable.Repeat(Pair("k", shared), uses).ToList();

        foreach (var start in new[]
                 {
                     new[] { Pair("k", shared), Pair("k", other), Pair("j", shared) },
                     new[] { Pair("j", shared), Pair("k", shared), Pair("k", other) }
                 })
        {
            var act = () => Qs.Decode(start.Concat(repeated).ToList(), new DecodeOptions { ListLimit = int.MaxValue });

            if (refused)
                act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded.*");
            else
                act.Should().NotThrow();
        }
    }

    [Fact]
    public void ShouldAllowForTheCommaItemsOfEachPairThatSharesAString()
    {
        var items = Items(1000);
        var text = new string(',', 9_999);
        var pairs = Enumerable.Repeat(new KeyValuePair<string?, object?>("a", items), 300)
            .Concat(new[] { "c", "d", "e" }.Select(key => new KeyValuePair<string?, object?>(key, text)))
            .ToList();
        var options = new DecodeOptions { Comma = true, ListLimit = int.MaxValue };

        var allowed = () => Qs.Decode(pairs, options);
        var refused = () => Qs.Decode(pairs.Take(302).ToList(), options);

        allowed.Should().NotThrow();
        refused.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded.*");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldAllowForTheCommaItemsOfEachKeyOfADictionaryThatSharesAString(bool stringKeys)
    {
        var items = Items(1000);
        var text = new string(',', 9_999);
        object Input(params string[] keys)
        {
            // Only one with string keys is also a sequence of pairs, which decode reads in another way.
            IDictionary input = stringKeys ? new Dictionary<string, object?>() : new Dictionary<object, object?>();
            for (var i = 0; i < 300; i++)
                input[$"p{i}[]"] = items;
            foreach (var key in keys)
                input[key] = text;
            return input;
        }

        var options = new DecodeOptions { Comma = true, ListLimit = int.MaxValue };
        var allowed = () => Qs.Decode(Input("c", "d", "e"), options);
        var refused = () => Qs.Decode(Input("c", "d"), options);
        // The value of an empty key is not split.
        var dropped = () => Qs.Decode(Input("c", "d", ""), options);

        allowed.Should().NotThrow();
        refused.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded.*");
        dropped.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded.*");
    }

    [Theory]
    [InlineData(true, int.MaxValue)]
    [InlineData(true, 1)]
    [InlineData(false, int.MaxValue)]
    [InlineData(false, 1)]
    public void ShouldAllowForContainersInsideACustomOneThatIsCombined(bool collection, int listLimit)
    {
        static IEnumerable<object?> Sequence(object? item)
        {
            yield return item;
        }

        var empty = Array.Empty<object?>();
        var options = new DecodeOptions
        {
            ListLimit = listLimit,
            DecoderWithKind = (value, _, kind) =>
                kind != DecodeKind.Value ? value
                : value == "E" ? empty
                : value != "L" ? value
                : collection ? new System.Collections.ObjectModel.Collection<object?> { Items(60_000) }
                : Sequence(Items(60_000))
        };

        var act = () => Qs.Decode(
            "x=E&y=E&p0=L&p0=L&p0=L&p0[0][k]=x&p1=L&p1=L&p1=L&p1[2][k]=x&p2=L&p2=L&p2=L&p2[1][k]=x",
            options
        );

        act.Should().NotThrow();
    }

    [Fact]
    public void ShouldAllowForContainersInsideACustomListThatIsLongerThanTheLimitInCommaMode()
    {
        var empty = Array.Empty<object?>();
        var options = new DecodeOptions
        {
            Comma = true,
            ListLimit = 1,
            DecoderWithKind = (value, _, kind) =>
                kind != DecodeKind.Value ? value
                : value == "E" ? empty
                : value != "L" ? value
                : new System.Collections.ObjectModel.Collection<object?> { Items(60_000), Items(60_000) }
        };

        var act = () => Qs.Decode("x=E&y=E&p0=L&p0[0][k]=x&p1=L&p1[0][k]=x", options);

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("hash set")]
    [InlineData("sorted set")]
    [InlineData("queue")]
    [InlineData("stack")]
    [InlineData("linked list")]
    [InlineData("range")]
    public void ShouldMeetATrustedPrimitiveSequenceAddedAfterContainerWasLookedThrough(string kind)
    {
        object sequence = kind switch
        {
            "hash set" => new HashSet<int>(Enumerable.Range(0, 5_000)),
            "sorted set" => new SortedSet<int>(Enumerable.Range(0, 5_000)),
            "queue" => new Queue<int>(Enumerable.Range(0, 5_000)),
            "stack" => new Stack<int>(Enumerable.Range(0, 5_000)),
            "linked list" => new LinkedList<int>(Enumerable.Range(0, 5_000)),
            _ => Enumerable.Range(0, 5_000)
        };
        var kept = new List<object?>();
        var others = Enumerable.Range(0, 200)
            .Select(_ => (object?)new Dictionary<string, object?> { ["z"] = "y" })
            .ToList();
        var options = new DecodeOptions
        {
            Duplicates = Duplicates.First,
            ListLimit = int.MaxValue,
            DecoderWithKind = (token, _, decodeKind) =>
            {
                if (decodeKind != DecodeKind.Value)
                    return token;
                switch (token)
                {
                    case "K":
                        return kept;
                    case "O":
                        return others;
                    case "M":
                        for (var i = 0; i < 200; i++)
                            kept.Add(sequence);
                        return token;
                    default:
                        return new List<object?> { token };
                }
            }
        };

        // The second "z" is dropped, which looks through "K" before "M" fills it with a trusted primitive sequence.
        var act = () => Qs.Decode("p=K&z=1&z=2&b=M&[p]=O", options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldMeetATrustedPrimitiveSequenceAddedAfterCountPassedThreshold()
    {
        var numbers = new HashSet<int>(Enumerable.Range(0, 5_000));
        var kept = new List<object?>();
        var others = Enumerable.Range(0, 300)
            .Select(_ => (object?)new Dictionary<string, object?> { ["z"] = "y" })
            .ToList();
        var options = new DecodeOptions
        {
            ListLimit = int.MaxValue,
            DecoderWithKind = (token, _, decodeKind) =>
            {
                if (decodeKind != DecodeKind.Value)
                    return token;
                return token switch
                {
                    "K" => kept,
                    "N" => Items(1_000),
                    "O" => others,
                    "M" => Fill(),
                    _ => token
                };
            }
        };

        // Combining 105 fresh 1,000-item lists crosses Spent > 100,000 and looks through "K" before "M" fills it.
        var query = "p=K&" + Query(105, _ => "a=N") + "&b=M&[p]=O";
        var act = () => Qs.Decode(query, options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);

        object Fill()
        {
            for (var i = 0; i < 300; i++)
                kept.Add(numbers);
            return "M";
        }
    }

    [Fact]
    public void ShouldCountComparerReadsOfATrustedPrimitiveSequenceAddedAfterDropped()
    {
        var numbers = new HashSet<int>(Enumerable.Range(0, 100_000));
        var sets = new List<HashSet<object?>>();
        var comparer = new Contents();
        var options = new DecodeOptions
        {
            Duplicates = Duplicates.First,
            ListLimit = int.MaxValue,
            DecoderWithKind = (token, _, decodeKind) =>
            {
                if (decodeKind != DecodeKind.Value)
                    return token;
                switch (token)
                {
                    case "S":
                        var set = new HashSet<object?>(comparer);
                        sets.Add(set);
                        return set;
                    case "M":
                        foreach (var setToFill in sets)
                            setToFill.Add(numbers);
                        return token;
                    default:
                        return new List<object?> { token };
                }
            }
        };

        // The second "z" is dropped, which looks through each empty set before "M" adds the shared HashSet<int>.
        var query = Query(200, i => $"p{i}=S") + "&z=1&z=2&b=M";
        var act = () => Qs.Decode(query, options);

        act.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldSizeACustomListWhenInterpretingNumericEntities(bool selfShared)
    {
        var latin1 = System.Text.Encoding.GetEncoding("iso-8859-1");

        if (selfShared)
        {
            var shared = new CustomList(Items(100_001));
            var options = new DecodeOptions
            {
                Charset = latin1,
                InterpretNumericEntities = true,
                ListLimit = int.MaxValue,
                DecoderWithKind = (token, _, decodeKind) =>
                    decodeKind == DecodeKind.Value && token == "L" ? shared : token
            };
            var act = () => Qs.Decode("a=L&b=L&a[w]=x", options);
            act.Should().NotThrow();
            return;
        }

        var empty = Array.Empty<object?>();
        var freshOptions = new DecodeOptions
        {
            Charset = latin1,
            InterpretNumericEntities = true,
            ListLimit = int.MaxValue,
            DecoderWithKind = (token, _, decodeKind) =>
                decodeKind != DecodeKind.Value ? token
                : token == "E" ? empty
                : token == "L" ? new CustomList(Items(60_000))
                : token
        };
        var freshAct = () => Qs.Decode("x=E&y=E&p0=L&p0[w]=x&p1=L&p1[w]=x&p2=L&p2[w]=x", freshOptions);
        freshAct.Should().NotThrow();
    }

    [Theory]
    [InlineData(Duplicates.First)]
    [InlineData(Duplicates.Last)]
    public void ShouldNotKeepCustomListsDroppedDuringNumericEntityDecoding(Duplicates duplicates)
    {
        const int count = 200;
        var latin1 = System.Text.Encoding.GetEncoding("iso-8859-1");
        var returned = new List<WeakReference>(count);
        var alive = -1;
        var options = new DecodeOptions
        {
            Duplicates = duplicates,
            Charset = latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (token, _, decodeKind) =>
            {
                if (decodeKind != DecodeKind.Value)
                    return token;
                if (token == "L")
                {
                    var fresh = new CustomList(["&#97;"]);
                    returned.Add(new WeakReference(fresh));
                    return fresh;
                }

                if (token == "CHECK")
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    alive = returned.Count(list => list.IsAlive);
                }

                return token;
            }
        };

        Qs.Decode("z=K&" + Query(count, _ => "z=L") + "&b=CHECK", options);

        returned.Should().HaveCount(count);
        alive.Should().BeInRange(0, 2);
    }

    [Fact]
    public void ShouldCountRepeatedCustomListOnlyOnceDuringNumericEntityDecoding()
    {
        var latin1 = System.Text.Encoding.GetEncoding("iso-8859-1");
        var shared = new CustomList(Items(15_000));
        var options = new DecodeOptions
        {
            Charset = latin1,
            InterpretNumericEntities = true,
            ListLimit = int.MaxValue,
            DecoderWithKind = (token, _, decodeKind) =>
                decodeKind == DecodeKind.Value && token == "L" ? shared : token
        };

        // 8 merges (~120,000 entries) fit within 10x the 15,000-entry list size;
        // 12 merges (~180,000 entries) exceed it, proving the repeated instance is not double-counted.
        var allowed = () => Qs.Decode(Query(8, i => $"p{i}=L&p{i}[w]=x"), options);
        var refused = () => Qs.Decode(Query(12, i => $"p{i}=L&p{i}[w]=x"), options);

        allowed.Should().NotThrow();
        refused.Should().Throw<InvalidOperationException>().WithMessage(LimitError);
    }

    [Fact]
    public void ShouldSizeReadWeaklyAndDeduplicateWithSizeAndDropped()
    {
        var budget = new MergeBudget();

        // Standard collections are skipped by SizeRead.
        var standard = Items(5);
        budget.SizeRead(standard, 5).Should().BeFalse();
        budget.IsSized(standard).Should().BeFalse();
        budget.Entries.Should().Be(0);

        // SizeRead sizes a custom list once, sets IsSized, and deduplicates with Size and SizeRead.
        var custom1 = new CustomList(Items(3));
        budget.SizeRead(custom1, 3).Should().BeTrue();
        budget.IsSized(custom1).Should().BeTrue();
        budget.Entries.Should().Be(3);
        budget.SizeRead(custom1, 3).Should().BeFalse();
        budget.Size(custom1, 3).Should().BeFalse();
        budget.Entries.Should().Be(3);

        // Size followed by SizeRead also deduplicates.
        var custom2 = new CustomList(Items(4));
        budget.Size(custom2, 4).Should().BeTrue();
        budget.SizeRead(custom2, 4).Should().BeFalse();
        budget.IsSized(custom2).Should().BeTrue();
        budget.Entries.Should().Be(7);

        // Returned + Dropped before SizeRead: still measures once, does not falsely trigger Shared, and detects repeat.
        var custom3 = new UntypedList(Items(2));
        budget.Returned(custom3);
        budget.Dropped();
        budget.Shared.Should().BeFalse();
        budget.IsSized(custom3).Should().BeFalse();
        budget.SizeRead(custom3, 2).Should().BeTrue();
        budget.IsSized(custom3).Should().BeTrue();
        budget.Size(custom3, 2).Should().BeFalse();
        budget.Entries.Should().Be(9);
        budget.Returned(custom3);
        budget.Shared.Should().BeTrue();

        // SizeRead before Returned + Dropped: does not falsely trigger Shared on first appearance, detects repeat.
        var freshBudget = new MergeBudget();
        var custom4 = new CustomList(Items(6));
        freshBudget.Returned(custom4);
        freshBudget.SizeRead(custom4, 6).Should().BeTrue();
        freshBudget.Dropped();
        freshBudget.Shared.Should().BeFalse();
        freshBudget.IsSized(custom4).Should().BeTrue();
        freshBudget.SizeRead(custom4, 6).Should().BeFalse();
        freshBudget.Size(custom4, 6).Should().BeFalse();
        freshBudget.Entries.Should().Be(6);
        freshBudget.Returned(custom4);
        freshBudget.Shared.Should().BeTrue();
        freshBudget.Entries.Should().Be(6);
    }

    // A user-defined IList<object?> that can back a ReadOnlyCollection<object?>.
    private sealed class CustomGenericList(List<object?> items) : IList<object?>
    {
        public object? this[int index]
        {
            get => items[index];
            set => throw new NotSupportedException();
        }

        public int Count => items.Count;
        public bool IsReadOnly => true;
        public void Add(object? item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(object? item) => items.Contains(item);
        public void CopyTo(object?[] array, int arrayIndex) => items.CopyTo(array, arrayIndex);
        public IEnumerator<object?> GetEnumerator() => items.GetEnumerator();
        public int IndexOf(object? item) => items.IndexOf(item);
        public void Insert(int index, object? item) => throw new NotSupportedException();
        public bool Remove(object? item) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void ShouldNotKeepWrappedCustomListsDroppedAfterCommaOverflowCheck()
    {
        const int count = 200;
        var latin1 = System.Text.Encoding.GetEncoding("iso-8859-1");
        var wrappers = new List<WeakReference>(count);
        var innerLists = new List<WeakReference>(count);
        var aliveWrappers = -1;
        var aliveInner = -1;
        var options = new DecodeOptions
        {
            Charset = latin1,
            InterpretNumericEntities = true,
            Comma = true,
            Duplicates = Duplicates.Last,
            ListLimit = 20,
            ParameterLimit = 500,
            DecoderWithKind = (token, _, decodeKind) =>
            {
                if (decodeKind != DecodeKind.Value)
                    return token;
                if (token == "L")
                {
                    var inner = new CustomGenericList(Items(1_000));
                    var wrapper = new ReadOnlyCollection<object?>(inner);
                    innerLists.Add(new WeakReference(inner));
                    wrappers.Add(new WeakReference(wrapper));
                    return wrapper;
                }

                if (token == "CHECK")
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    aliveWrappers = wrappers.Count(reference => reference.IsAlive);
                    aliveInner = innerLists.Count(reference => reference.IsAlive);
                }

                return token;
            }
        };

        Qs.Decode("z=K&" + Query(count, _ => "z=L") + "&b=CHECK", options);

        wrappers.Should().HaveCount(count);
        innerLists.Should().HaveCount(count);
        aliveWrappers.Should().BeInRange(0, 2);
        aliveInner.Should().BeInRange(0, 2);
    }

    [Fact]
    public void ShouldNotKeepPlainListsDroppedAfterCommaOverflowCheck()
    {
        const int count = 200;
        var returned = new List<WeakReference>(count);
        var alive = -1;
        var options = new DecodeOptions
        {
            Comma = true,
            Duplicates = Duplicates.Last,
            ListLimit = 20,
            ParameterLimit = 500,
            DecoderWithKind = (token, _, decodeKind) =>
            {
                if (decodeKind != DecodeKind.Value)
                    return token;
                if (token == "L")
                {
                    var fresh = Items(1_000);
                    returned.Add(new WeakReference(fresh));
                    return fresh;
                }

                if (token == "CHECK")
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    alive = returned.Count(reference => reference.IsAlive);
                }

                return token;
            }
        };

        Qs.Decode("z=K&" + Query(count, _ => "z=L") + "&b=CHECK", options);

        returned.Should().HaveCount(count);
        alive.Should().BeInRange(0, 2);
    }

    [Theory]
    [InlineData(Duplicates.Last, 20)]
    [InlineData(Duplicates.Last, 10_000)]
    [InlineData(Duplicates.First, 20)]
    [InlineData(Duplicates.First, 10_000)]
    public void ShouldNotKeepWrappedCustomListsDroppedInUtf8CommaMode(Duplicates duplicates, int listLimit)
    {
        const int count = 200;
        var wrappers = new List<WeakReference>(count);
        var innerLists = new List<WeakReference>(count);
        var aliveWrappers = -1;
        var aliveInner = -1;
        var options = new DecodeOptions
        {
            Comma = true,
            Duplicates = duplicates,
            ListLimit = listLimit,
            ParameterLimit = 500,
            DecoderWithKind = (token, _, decodeKind) =>
            {
                if (decodeKind != DecodeKind.Value)
                    return token;
                if (token == "L")
                {
                    var inner = new CustomGenericList(Items(1_000));
                    var wrapper = new ReadOnlyCollection<object?>(inner);
                    innerLists.Add(new WeakReference(inner));
                    wrappers.Add(new WeakReference(wrapper));
                    return wrapper;
                }

                if (token == "CHECK")
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    aliveWrappers = wrappers.Count(reference => reference.IsAlive);
                    aliveInner = innerLists.Count(reference => reference.IsAlive);
                }

                return token;
            }
        };

        Qs.Decode("z=K&" + Query(count, _ => "z=L") + "&z=END&b=CHECK", options);

        wrappers.Should().HaveCount(count);
        innerLists.Should().HaveCount(count);
        aliveWrappers.Should().BeInRange(0, 2);
        aliveInner.Should().BeInRange(0, 2);
    }
}
