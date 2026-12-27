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

public partial class DecodeMergeLimitTests
{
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
}
