using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

public class DecodeMergeLimitTests
{
    private const string Refusal = "Merge limit exceeded. Only *";
    private const string DefaultRefusal = "Merge limit exceeded. Only 100000 entries may be merged*";

    private static string Query(int count, Func<int, string> part) =>
        string.Join("&", Enumerable.Range(0, count).Select(part));

    private static List<object?> Items(int count) => Enumerable.Repeat<object?>("v", count).ToList();

    private static Dictionary<string, object?> SmallMap() => new() { ["k"] = "v" };

    // The decoder returns what `list` gives for the value "L", and what `map` gives for "S".
    private static DecodeOptions Decoding(
        Func<object?> list,
        Func<object?>? map = null,
        int listLimit = 20,
        bool comma = false,
        Duplicates duplicates = Duplicates.Combine,
        bool throwOnLimit = false
    ) =>
        new()
        {
            ListLimit = listLimit,
            Comma = comma,
            Duplicates = duplicates,
            ThrowOnLimitExceeded = throwOnLimit,
            DecoderWithKind = (token, _, kind) =>
                kind == DecodeKind.Value && token == "L" ? list()
                : kind == DecodeKind.Value && token == "S" ? map?.Invoke()
                : token
        };

    private static string Repeated(int count) =>
        Query(count, _ => "a=S") + "&" + Query(count, _ => "a[]=S") + "&a[x]=1";

    private static Action Decoding(object? input, DecodeOptions? options = null) => () => Qs.Decode(input, options);

    [Theory]
    [InlineData(20)]
    [InlineData(10_000_000)]
    public void ShouldStopWhenASharedMapIsMergedIntoItselfAgainAndAgain(int listLimit)
    {
        var list = Items(1);
        var map = SmallMap();

        Decoding(Repeated(30), Decoding(() => list, () => map, listLimit))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Fact]
    public void ShouldNotRaiseTheLimitForListsThatDecodeBuilds()
    {
        var list = Items(1000);
        var map = SmallMap();

        Decoding(Query(900, _ => "z=L") + "&" + Repeated(30), Decoding(() => list, () => map))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Theory]
    [InlineData("a=L", "a=L", 20)]
    [InlineData("a=L", "a=L", 10_000_000)]
    [InlineData("a=L", "a[]=L", 20)]
    [InlineData("a=L", "a[]=L", 10_000_000)]
    [InlineData("a[]=L", "a=L", 10_000_000)]
    public void ShouldStopWhenARepeatedKeyKeepsCombiningASharedList(string first, string second, int listLimit)
    {
        var list = Items(5000);
        var query = Query(500, _ => first) + "&" + Query(500, _ => second);

        Decoding(query, Decoding(() => list, listLimit: listLimit))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(10_000_000)]
    public void ShouldStopWhenASharedListIsCombinedAtManyKeys(int listLimit)
    {
        var list = Items(5000);

        Decoding(Query(500, i => $"p{i}=L&p{i}=x"), Decoding(() => list, listLimit: listLimit))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Fact]
    public void ShouldStopWhenASharedListKeepsBecomingACommaOverflowMap()
    {
        var list = Items(5000);

        Decoding(Query(1000, i => $"p{i}=L"), Decoding(() => list, comma: true))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(10_000_000)]
    public void ShouldStopWhenASharedListIsCopiedOrMergedUnderManyKeys(int listLimit)
    {
        var list = Items(2000);
        var shapes = new Func<int, (string, object?)[]>[]
        {
            i => [($"p{i}[]", list)],
            i => [($"p{i}", "x"), ($"p{i}[]", list)],
            i => [($"p{i}[]", list), ($"p{i}", "x")],
            i => [($"p{i}", list), ($"p{i}[k]", "x")],
            i => [($"p{i}[k]", "x"), ($"p{i}", list)]
        };

        foreach (var shape in shapes)
        {
            var input = new Dictionary<string, object?>();
            for (var i = 0; i < 2000; i++)
                foreach (var (key, value) in shape(i))
                    input[key] = value;

            Decoding(input, new DecodeOptions { ListLimit = listLimit })
                .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
        }
    }

    [Theory]
    [InlineData("lists")]
    [InlineData("sets")]
    [InlineData("maps")]
    public void ShouldStopWhenNestedContainersThatRepeatAreMergedTwice(string kind)
    {
        object level = kind == "maps" ? SmallMap() : kind == "sets" ? new HashSet<object?> { "v" } : Items(1);
        for (var i = 0; i < 20; i++)
            level = kind switch
            {
                "lists" => new List<object?> { level, level },
                "maps" => new Dictionary<string, object?> { ["x"] = level, ["y"] = level },
                _ => new HashSet<object?> { new List<object?> { level }, new List<object?> { level } }
            };

        var input = new Dictionary<string, object?> { ["a[]"] = level, ["a[0]"] = level, ["a[0][0]"] = level };

        Decoding(input).Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Theory]
    [InlineData("p{0}[]", "p{0}[5]")]
    [InlineData("p{0}[]", "p{0}[k]")]
    [InlineData("p{0}", "p{0}[]")]
    [InlineData("p{0}[]", "p{0}")]
    public void ShouldStopWhenALongSharedListIsMergedAtThousandsOfKeys(string first, string second)
    {
        var list = Items(100_000);
        var input = new Dictionary<string, object?>();
        for (var i = 0; i < 5000; i++)
        {
            input[string.Format(first, i)] = list;
            input[string.Format(second, i)] = "x";
        }

        Decoding(input, new DecodeOptions { ListLimit = 20_000 })
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldStopWhenPairsOfOneKeyKeepYieldingTheSameList()
    {
        var list = Items(2000);
        var pairs = Enumerable.Range(0, 1000).Select(_ => new KeyValuePair<string?, object?>("a", list)).ToList();

        Decoding(pairs, new DecodeOptions { ListLimit = 10_000_000 })
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldStopWhateverTheThrowOnLimitOptionSays(bool throwOnLimit)
    {
        var list = Items(5000);
        var options = Decoding(() => list, listLimit: 10_000_000, throwOnLimit: throwOnLimit);

        Decoding(Query(100, _ => "a=L"), options)
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Theory]
    [InlineData("p{0}=S&p{0}[]=1")]
    [InlineData("p{0}[y]=S&[p{0}][y]=1")]
    public void ShouldStopWhenASharedSetIsCopiedAtManyKeys(string shape)
    {
        var set = new HashSet<object?>(Enumerable.Range(0, 5000).Select(i => (object?)i.ToString()));

        Decoding(Query(100, i => string.Format(shape, i)), Decoding(() => null, () => set))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Theory]
    [InlineData("set")]
    [InlineData("lazy")]
    [InlineData("array")]
    public void ShouldCountSequencesOfPrimitiveValuesThatAreSharedToo(string kind)
    {
        object sequence = kind switch
        {
            "set" => new HashSet<int>(Enumerable.Range(0, 5000)),
            "lazy" => Enumerable.Range(0, 5000),
            _ => Enumerable.Range(0, 5000).ToArray()
        };

        // Each key merges a map into the sequence, which reads all of it.
        Decoding(Query(100, i => $"p{i}[y]=L&p{i}[y]z=1"), Decoding(() => sequence))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldFindAContainerHeldTwiceInsideCollectionsOfAnotherType()
    {
        var inner = Items(5000);

        // A new collection for every value, so only what it holds is met twice.
        Decoding(Query(100, i => $"p{i}=S&p{i}[0][k]=x"),
                Decoding(() => null, () => new Collection<object?> { inner }, 1_000_000))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Theory]
    [InlineData("list", "p{0}=S&p{0}[0][k]=x")]
    [InlineData("array", "p{0}=S&p{0}[0][k]=x")]
    [InlineData("map", "p{0}=S&p{0}[w][k]=x")]
    public void ShouldFindAContainerHeldTwiceInsideStandardCollections(string kind, string shape)
    {
        var inner = Items(5000);

        // A new collection for every value, so only what it holds is met twice.
        Func<object> wrap = () => kind switch
        {
            "list" => new List<object?> { inner },
            "array" => new object?[] { inner },
            _ => new Dictionary<string, object?> { ["w"] = inner }
        };

        Decoding(Query(100, i => string.Format(shape, i)), Decoding(() => null, wrap, 1_000_000))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldAllowTenTimesTheSizeOfALargeInput()
    {
        var list = Items(50_000);

        // 150,000 entries are combined here, under ten times the 50,000 of the list.
        var result = Qs.Decode("a=L&a=L&a=L", Decoding(() => list, listLimit: 10_000_000));

        result["a"].Should().BeOfType<List<object?>>().Which.Should().HaveCount(150_000);
    }

    [Fact]
    public void ShouldCountTheLengthOfTheKeysAsPartOfTheSize()
    {
        var list = Items(5000);
        var key = new string('k', 30_000);
        var options = Decoding(() => list, listLimit: 1_000_000);

        // 200,000 entries are combined before the long key is read.
        Qs.Decode(Query(40, _ => "a=L") + "&" + key + "=1", options).Should().HaveCount(2);

        var pairs = Enumerable.Range(0, 40).Select(_ => new KeyValuePair<string?, object?>("a", list))
            .Append(new KeyValuePair<string?, object?>(key, "1"))
            .ToList();
        Qs.Decode(pairs, new DecodeOptions { ListLimit = 1_000_000 }).Should().HaveCount(2);
    }

    [Fact]
    public void ShouldCountCommaItemsOfObjectInputAsPartOfTheSize()
    {
        var list = Items(5000);
        var input = new Dictionary<string, object?> { ["c"] = string.Join(",", Items(30_000)) };
        for (var i = 0; i < 40; i++)
            input[$"p{i}[]"] = list;

        Qs.Decode(input, new DecodeOptions { Comma = true, ListLimit = 1_000_000 }).Should().HaveCount(41);
    }

    [Theory]
    [InlineData("a=L", false, 20)]
    [InlineData("a=L", false, 10_000_000)]
    [InlineData("a=L", true, 10_000_000)]
    [InlineData("a[]=L", false, 20)]
    [InlineData("p{0}=L", false, 20)]
    [InlineData("p{0}=L&p{0}=x", false, 20)]
    [InlineData("p{0}=L&p{0}=x", true, 20)]
    [InlineData("p{0}[]y=L", false, 20)]
    [InlineData("p{0}=L&p{0}[]=1", false, 20)]
    [InlineData("x{0}[y]=L&x{0}[y][k]=1", false, 20)]
    [InlineData("x{0}[y]=1&x{0}[y]z=L", true, 20)]
    [InlineData("x{0}[y]=L&x{0}[y]z=1", false, 10_000_000)]
    public void ShouldAllowASharedListOfOneThousandFiftyTimes(string shape, bool comma, int listLimit)
    {
        var list = Items(1000);

        Decoding(Query(50, i => string.Format(shape, i)), Decoding(() => list, listLimit: listLimit, comma: comma))
            .Should().NotThrow();
    }

    [Fact]
    public void ShouldAllowManyOrdinaryKeysWithOneSharedSmallMap()
    {
        var map = SmallMap();

        var result = Qs.Decode(Query(2000, i => $"k{i}[x]=v") + "&s=S&t=S",
            new DecodeOptions
            {
                ParameterLimit = 3000,
                DecoderWithKind = (token, _, _) => token == "S" ? map : token
            });

        result.Should().HaveCount(2002);
    }

    [Fact]
    public void ShouldNotCountAnythingWhenEveryContainerIsNew()
    {
        // Well past 100,000 entries are copied here, none of them because of a container held twice.
        var result = Qs.Decode(Query(150, _ => "a=L"), Decoding(() => Items(1000), listLimit: 10_000_000));

        result["a"].Should().BeOfType<List<object?>>().Which.Should().HaveCount(150_000);
    }

    [Theory]
    [InlineData("sparse,plain,lower", 450)]
    [InlineData("sparse,plain,lower", 1000)]
    [InlineData("sparse,plain,lower", 10_000)]
    [InlineData("sparse,lower,plain", 1000)]
    [InlineData("plain,sparse,lower", 1000)]
    [InlineData("plain,sparse,lower", 10_000)]
    public void ShouldNotCountTheHolesOfListsBuiltFromIndexKeys(string order, int listLimit)
    {
        var pairs = order.Split(',')
            .SelectMany(step => step == "sparse" ? [("a[999]", "x")]
                : step == "plain" ? [("a", "y")]
                : Enumerable.Range(0, 990).Select(i => ($"a[{i}]", "v")).ToArray())
            .ToList();
        var empty = new Dictionary<string, object?>();
        var input = new Dictionary<string, object?> { ["m"] = empty, ["n"] = empty };
        foreach (var (key, value) in pairs)
            input[key] = value;
        Decoding(input, new DecodeOptions { ListLimit = listLimit }).Should().NotThrow();

        var list = new List<object?> { "v" };
        var options = Decoding(() => list, listLimit: listLimit);
        options = options.CopyWith(parameterLimit: 2000);
        var query = string.Join("&", pairs.Select(pair => $"{pair.Item1}={pair.Item2}")) + "&m=L&n=L";
        Decoding(query, options).Should().NotThrow();
    }

    [Theory]
    [InlineData("a=S", "a=S", 20)]
    [InlineData("a[]=S", "a[]=S", 20)]
    [InlineData("a=1", "a=S", 20)]
    [InlineData("a[]=1", "a[]=S", int.MaxValue)]
    [InlineData("a=1", "a[]=S", 20)]
    [InlineData("a[]=1", "a=S", int.MaxValue)]
    public void ShouldCountASharedMapThatJoinsAListAsOneEntry(string first, string rest, int listLimit)
    {
        var map = Enumerable.Range(0, 1000).ToDictionary(i => $"k{i}", _ => (object?)"v");
        var query = first + "&" + Query(150, _ => rest);

        Decoding(query, Decoding(() => null, () => map, listLimit)).Should().NotThrow();
    }

    [Fact]
    public void ShouldCountAByteArrayThatJoinsAListAsOneEntry()
    {
        var shared = new List<object?> { "v" };
        var pairs = new List<KeyValuePair<string?, object?>> { new("x", shared), new("y", shared) };
        for (var i = 0; i < 12; i++)
            pairs.Add(new KeyValuePair<string?, object?>("file", new byte[10_000]));

        Decoding(pairs).Should().NotThrow();
    }

    [Theory]
    [InlineData("a[]y")]
    [InlineData("a[][]y")]
    public void ShouldNotCountAgainTheCopyOfAListThatCombiningBuilt(string key)
    {
        var list = Items(1000);

        var result = Qs.Decode(Query(60, _ => key + "=L"), Decoding(() => list, listLimit: int.MaxValue));

        result.Should().ContainKey("a");
    }

    [Fact]
    public void ShouldStopAShortWayPastOneHundredCommaValuesOfASharedList()
    {
        var list = Items(1000);
        var options = Decoding(() => list, comma: true);

        Decoding(Query(95, _ => "a=L"), options).Should().NotThrow();
        Decoding(Query(102, _ => "a=L"), options)
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Fact]
    public void ShouldAllowForKeysThatHoldAnEqualsSignInsideBrackets()
    {
        var list = Items(1000);
        var key = $"[={new string('k', 200)}]";

        // More is combined than 100,000 before the keys are known; their length allows for it.
        Decoding(Query(101, i => $"p{i}{key}=L&p{i}{key}=x"), Decoding(() => list)).Should().NotThrow();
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
            DecoderWithKind = (token, _, kind) =>
                kind == DecodeKind.Key && token == "z" ? string.Empty
                : kind == DecodeKind.Value && token == "L" ? list
                : token
        };
        var key = new string('k', 20_000);

        // More is combined than 100,000 before the last key is read; its length allows for it.
        var result = Qs.Decode($"{skipped}&{Query(101, _ => "a=L")}&{key}=v", options);

        result.Should().ContainKey(key);
    }

    [Fact]
    public void ShouldCountASequenceThatABracketSegmentKeepsAsOneElement()
    {
        var queue = new Queue<int>(Enumerable.Range(0, 1000));

        // The queue is not spread into the list, so none of its entries is read.
        Decoding(Query(500, i => $"p{i}[]x=L"), Decoding(() => queue)).Should().NotThrow();
    }

    [Fact]
    public void ShouldNotAllowForMoreKeysThanTheParameterLimitLetsThrough()
    {
        var list = Items(1000);
        var values = 0;
        var options = new DecodeOptions
        {
            DecoderWithKind = (token, _, kind) =>
            {
                if (kind == DecodeKind.Value)
                    values++;
                return token == "L" ? list : token;
            }
        };
        var query = Query(500, i => $"p{i}=L&p{i}=x") + "&" + Query(100_000, _ => "ignored");

        // The reading stops long before the last parameter that is read.
        Decoding(query, options).Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
        values.Should().BeLessThan(300);
    }

    private static IEnumerable<int> Zeros(int count)
    {
        for (var i = 0; i < count; i++)
            yield return 0;
    }

    // "S" is a sequence of numbers, "T" a new set, and "E" one empty list.
    private static DecodeOptions Sequences(Func<IEnumerable<int>> sequence)
    {
        var empty = new List<object?>();
        return new DecodeOptions
        {
            DecoderWithKind = (token, _, kind) =>
                kind != DecodeKind.Value ? token
                : token == "S" ? sequence()
                : token == "T" ? new HashSet<object?> { "x" }
                : token == "E" ? empty
                : token
        };
    }

    private static string Keys(int count, string first, string second) =>
        Query(count, i => $"{first}&{second}".Replace("#", $"{i}"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldCountWhatASetUnionReadsOfASequenceThatDoesNotSayItsLength(bool iterator)
    {
        var sequence = iterator ? Zeros(1000) : Enumerable.Repeat(0, 1000);

        // Each union reads 1,000 entries and holds two.
        Decoding(Keys(500, "p#=T", "[p#]=S"), Sequences(() => sequence))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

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
        Decoding("e=E&f=E&" + Keys(30, first, second), Sequences(() => Enumerable.Range(0, 5000)))
            .Should().NotThrow();

        // One sequence read for 500 keys is input once.
        var shared = Enumerable.Range(0, 1000);
        Decoding(Keys(500, first, second), Sequences(() => shared))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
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

    [Fact]
    public void ShouldCountWhatASetUnionReadsOfMembersThatItHoldsOnce()
    {
        // A thousand equal texts, which only a set that compares references holds apart.
        var set = new HashSet<object?>(
            Enumerable.Range(0, 1000).Select(_ => (object?)new string('v', 1)),
            System.Collections.Generic.ReferenceEqualityComparer.Instance
        );

        Decoding(Keys(500, "p#=L", "[p#][]=x"), Decoding(() => set))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Fact]
    public void ShouldCountFromTheFirstTimeAContainerIsMetAgain()
    {
        var map = SmallMap();
        var options = Decoding(() => Items(1000), () => map, 10_000_000);

        // 150,000 entries are combined before the map is returned for the first time.
        var result = Qs.Decode(Query(150, _ => "a=L") + "&s=S&t=S&t[z]=1", options);

        result.Should().HaveCount(3);
    }

    [Fact]
    public void ShouldCountTheEntriesOfNestedContainersAsPartOfTheSize()
    {
        var inner = Items(50_000);
        var options = Decoding(() => new Dictionary<string, object?> { ["w"] = inner }, listLimit: 1_000_000);

        // Each key turns the list into a map, which reads all 50,000 of its entries.
        Decoding(Query(5, i => $"p{i}=L&p{i}[w][k]=x"), options).Should().NotThrow();
        Decoding(Query(30, i => $"p{i}=L&p{i}[w][k]=x"), options)
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldCountWhatACollectionOfAnotherTypeHoldsAsPartOfTheSize()
    {
        var inner = Items(50_000);
        var options = Decoding(() => new Collection<object?> { inner }, listLimit: 1_000_000);

        Decoding(Query(5, i => $"p{i}=L&p{i}[0][k]=x"), options).Should().NotThrow();
        Decoding(Query(30, i => $"p{i}=L&p{i}[0][k]=x"), options)
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldFindASetOfPrimitiveValuesHeldTwiceInsideCollectionsOfAnotherType()
    {
        var set = new HashSet<int>(Enumerable.Range(0, 5000));

        Decoding(Query(100, i => $"p{i}=L&p{i}[0][k]=x"),
                Decoding(() => new Collection<object?> { set }, listLimit: 1_000_000))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldUseTheCountOfACollectionOfAnotherTypeAsItsSize()
    {
        var list = new Collection<object?>(Items(50_000));

        // 150,000 entries are combined while the query is read.
        var result = Qs.Decode("a=L&a=L&a=L", Decoding(() => list, listLimit: 10_000_000));

        result["a"].Should().BeOfType<List<object?>>().Which.Should().HaveCount(150_000);
    }

    [Fact]
    public void ShouldCountThePairsAsPartOfTheSize()
    {
        var list = Items(6000);
        var pairs = Enumerable.Range(0, 30).Select(_ => new KeyValuePair<string?, object?>("a", list))
            .Concat(Enumerable.Range(0, 20_000).Select(_ => new KeyValuePair<string?, object?>("e", "")))
            .ToList();

        Decoding(pairs).Should().NotThrow();
    }

    [Theory]
    // A value into a list, which is scanned for its limit and copied into a map.
    [InlineData("[p{0}]", "x")]
    // A map into a list, which is copied into a map first.
    [InlineData("[p{0}][k]", "x")]
    public void ShouldStopWhenEachKeyReadsAllOfASharedList(string second, string value)
    {
        var list = Items(2000);
        var input = new Dictionary<string, object?>();
        for (var i = 0; i < 100; i++)
        {
            input[$"p{i}"] = list;
            input[string.Format(second, i)] = value;
        }

        Decoding(input).Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldStopWhenASharedListKeepsGrowingPastTheListLimit()
    {
        var list = Items(2000);

        Decoding(Query(100, i => $"p{i}=L&p{i}[0]=x"), Decoding(() => list))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldStopWhenASharedListJoinsAValueAtManyKeys()
    {
        var list = Items(2000);
        var input = new Dictionary<string, object?>();
        for (var i = 0; i < 100; i++)
        {
            input[$"p{i}"] = "x";
            input[$"[p{i}]"] = list;
        }

        Decoding(input).Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldCountTheShiftedEntriesOfAnOverflowMapThatJoinsAValue()
    {
        var list = Items(600);

        // 60,000 entries go into the overflow maps and as many are shifted past the value they join.
        Decoding(Query(100, i => $"p{i}=x&[p{i}]=L"), Decoding(() => list, comma: true))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldCountTheSearchForTheLargestIndexOfAMap()
    {
        var list = Items(600);

        // Each key copies the list into a map and then searches the map, 600 entries each time.
        Decoding(Query(100, i => $"p{i}=L&p{i}[100]=x"), Decoding(() => list))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldNotEnumerateACollectionOfAnotherTypeToMeasureIt()
    {
        var map = SmallMap();
        var alone = new ReadOnce(3000);
        var beside = new ReadOnce(3000);
        // Past 100,000 counted entries, so what the decoder returned has been looked through.
        var query = "o=S&" + Query(150, _ => "a=L");

        Qs.Decode(query, Decoding(() => Items(1000), () => alone, 10_000_000));
        var shared = 0;
        var result = Qs.Decode(query + "&s=S&t=S",
            Decoding(() => Items(1000), () => shared++ == 0 ? beside : map, 10_000_000));

        beside.Enumerations.Should().Be(alone.Enumerations);
        result["o"].Should().BeOfType<List<object?>>().Which.Should().HaveCount(3000);
    }

    // A sequence of another type that gives its items once.
    private sealed class ReadOnce(int count) : IEnumerable<object?>
    {
        public int Enumerations { get; private set; }

        public IEnumerator<object?> GetEnumerator() =>
            (Enumerations++ == 0 ? Items(count) : []).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Theory]
    // Each of these lists has 999 holes before its one element.
    [InlineData("p{0}[][999]", null)]
    [InlineData("p{0}[999]", "[p{0}]")]
    public void ShouldNotCountHolesWhereAListIsCopiedOrGetsAValue(string key, string? second)
    {
        var empty = new Dictionary<string, object?>();
        var input = new Dictionary<string, object?> { ["m"] = empty, ["n"] = empty };
        for (var i = 0; i < 200; i++)
        {
            input[string.Format(key, i)] = "x";
            if (second is not null)
                input[string.Format(second, i)] = "y";
        }

        Decoding(input, new DecodeOptions { ListLimit = 1000 }).Should().NotThrow();
    }

    [Fact]
    public void ShouldStopWhenASharedSetOfMapsIsMergedAtManyKeys()
    {
        var set = new HashSet<object?>(Enumerable.Range(0, 600).Select(_ => (object?)SmallMap()));

        // Each key copies the set into a list and builds a set from it again.
        Decoding(Query(100, i => $"p{i}=L&p{i}[0][k]=x"), Decoding(() => set))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldCountTheEntriesOfObjectInputAsPartOfTheSize()
    {
        var list = Items(5000);
        var input = new Dictionary<string, object?> { ["big"] = Items(20_000) };
        for (var i = 0; i < 30; i++)
            input[$"p{i}[]"] = list;

        Decoding(input).Should().NotThrow();
    }

    [Fact]
    public void ShouldCountTheEntriesOfASequenceThatDoesNotSayItsLength()
    {
        var list = Items(2000);
        var sequence = new ReadOnce(30_000);
        var options = Decoding(() => list, () => sequence, 1_000_000);

        // 200,000 entries are read after the sequence has been copied.
        Decoding("o=S&" + Query(100, i => $"p{i}=L&p{i}[w][k]=x"), options).Should().NotThrow();
    }

    public static TheoryData<string, Duplicates, bool, int, bool> RepeatedKeys()
    {
        var data = new TheoryData<string, Duplicates, bool, int, bool>();
        foreach (var query in new[]
                 {
                     "a=L&a=L&a=L&a=x&a=L", "a=x&a=L&a=L&a=y", "a[]=L&a[]=L&a[]=x", "a=L&a=L&a[k]=1&a=L",
                     "a=x,y&a=x&a=L&a=L", "a=S&a=L&a=L&a=S", "b=L&b=L&a=L&a=x&a=x", "a=L&b=L&a=x&b=x&a=x"
                 })
            foreach (var duplicates in new[] { Duplicates.Combine, Duplicates.First, Duplicates.Last })
                foreach (var comma in new[] { false, true })
                    foreach (var listLimit in new[] { 0, 1, 3, 7, 20, 1000 })
                        foreach (var throwOnLimit in new[] { false, true })
                            data.Add(query, duplicates, comma, listLimit, throwOnLimit);
        return data;
    }

    // One instance starts the counting and new ones never do. The results are the same.
    [Theory]
    [MemberData(nameof(RepeatedKeys))]
    public void ShouldGiveTheSameResultWithASharedListAsWithNewOnes(
        string query,
        Duplicates duplicates,
        bool comma,
        int listLimit,
        bool throwOnLimit
    )
    {
        var list = new List<object?> { "1", "2", "3" };
        var map = SmallMap();

        var shared = Outcome(query, Decoding(() => list, () => map, listLimit, comma, duplicates, throwOnLimit));
        var fresh = Outcome(query, Decoding(
            () => new List<object?> { "1", "2", "3" }, SmallMap, listLimit, comma, duplicates, throwOnLimit));

        shared.Should().Be(fresh);
        list.Should().Equal("1", "2", "3");
        map.Should().ContainSingle();
    }

    [Fact]
    public void ShouldLeaveTheCallerContainersAsTheyWere()
    {
        var list = new List<object?> { "1", "2" };
        var input = new List<KeyValuePair<string?, object?>>
        {
            new("a", list), new("a", list), new("a", list), new("b", list), new("b", "x")
        };

        var result = Qs.Decode(input);

        list.Should().Equal("1", "2");
        result["a"].Should().BeEquivalentTo(new[] { "1", "2", "1", "2", "1", "2" }, o => o.WithStrictOrdering());
        result["b"].Should().BeEquivalentTo(new[] { "1", "2", "x" }, o => o.WithStrictOrdering());
    }

    private static string Outcome(string query, DecodeOptions options)
    {
        try
        {
            var text = new StringBuilder();
            Write(text, Qs.Decode(query, options));
            return text.ToString();
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }
    }

    private static void Write(StringBuilder text, object? value)
    {
        switch (value)
        {
            case IDictionary map:
                text.Append('{');
                foreach (DictionaryEntry entry in map)
                {
                    text.Append(entry.Key).Append(':');
                    Write(text, entry.Value);
                }

                text.Append('}');
                break;
            case IEnumerable items and not string:
                text.Append('[');
                foreach (var item in items)
                    Write(text, item);
                text.Append(']');
                break;
            default:
                text.Append('"').Append(value ?? "null").Append("\",");
                break;
        }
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

    // One sequence alone holds all that is counted, so it must be measured wherever it stands among the values.
    [Theory]
    [InlineData("lazy", "a=S&a=1")]
    [InlineData("lazy", "a=1&a=S")]
    [InlineData("lazy", "a=1&a=1&a=S")]
    [InlineData("collection", "a=S&a=1")]
    [InlineData("collection", "a=1&a=S")]
    [InlineData("collection", "a=1&a=1&a=S")]
    public void ShouldSizeASequenceWhereverItStandsAmongTheValues(string kind, string values)
    {
        var options = new DecodeOptions
        {
            ListLimit = int.MaxValue,
            DecoderWithKind = (s, _, valueKind) =>
                valueKind != DecodeKind.Value || s is not ("S" or "E") ? s
                : s == "E" ? Array.Empty<object?>()
                : Spread(kind, 120_000)
        };

        var result = Qs.Decode("x=E&y=E&" + values, options);

        result.Should().ContainKey("a");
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

    // Entries that decode reads from a container it cannot measure beforehand are part of the size where it reads them.
    [Theory]
    [InlineData("set of numbers")]
    [InlineData("comma list")]
    [InlineData("numeric entities")]
    public void ShouldSizeWhatDecodeReadsFromACollectionOfAnotherType(string read)
    {
        var options = new DecodeOptions
        {
            ListLimit = read == "comma list" ? 20 : int.MaxValue,
            Comma = read == "comma list",
            Charset = read == "numeric entities" ? Encoding.Latin1 : Encoding.UTF8,
            InterpretNumericEntities = read == "numeric entities",
            DecoderWithKind = (s, _, kind) =>
                kind != DecodeKind.Value || s is not ("L" or "E") ? s
                : s == "E" ? Array.Empty<object?>()
                : read == "set of numbers" ? new SortedSet<int>(Enumerable.Range(0, 60_000))
                : new ArrayList(Items(60_000))
        };
        var part = read == "comma list" ? "p{0}=L" : "p{0}=L&p{0}[w]=x";

        var result = Qs.Decode("x=E&y=E&" + Query(3, i => string.Format(part, i)), options);

        result.Should().ContainKey("p2");
    }

    [Fact]
    public void ShouldSizeARepeatedCollectionOfAnotherTypeOnce()
    {
        var list = new Collection<object?>(Items(1000));

        Decoding(Query(150, i => $"p{i}=L&p{i}=x"), Decoding(() => list))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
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

    // Each value is a new collection, so only the numbers it holds are met twice, after the values were combined.
    [Theory]
    [InlineData("collection")]
    [InlineData("immutable list")]
    [InlineData("array list")]
    [InlineData("lazy")]
    public void ShouldFindASetOfPrimitiveValuesHeldTwiceAfterItsCollectionsWereCombined(string kind)
    {
        var set = new HashSet<int>(Enumerable.Range(0, 5000));
        Func<object> wrap = () => kind switch
        {
            "collection" => new Collection<object?> { set },
            "immutable list" => ImmutableList.Create<object?>(set),
            "array list" => new ArrayList { set },
            _ => new object?[] { set }.Select(item => item)
        };

        Decoding(Query(100, i => $"p{i}=L&p{i}=L&p{i}[0][k]=x"), Decoding(wrap))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    // An empty list occurs twice, and a list of index keys stays within its limit.
    [Theory]
    [InlineData("a[899]=x&a=y", "a[{0}]=v", true)]
    [InlineData("a[899]=x&a[]=y", "a[0][k{0}]=v", false)]
    public void ShouldNotCountTheSearchForTheHolesOfAListOfIndexKeys(string first, string rest, bool descending)
    {
        var indices = Enumerable.Range(1, 898);
        if (descending)
            indices = indices.Reverse();
        var query = "x=L&y=L&" + first + "&" + string.Join("&", indices.Select(i => string.Format(rest, i)));

        Decoding(query, Decoding(() => Array.Empty<object?>(), listLimit: 900)).Should().NotThrow();
    }

    [Theory]
    [InlineData("comma")]
    [InlineData("repeated")]
    [InlineData("without a value")]
    public void ShouldCountTheValuesOfAQueryAsPartOfTheSize(string shape)
    {
        var comma = shape == "comma";
        var values = comma
            ? "a=" + string.Join(",", Items(110_000))
            : Query(110_000, _ => shape == "repeated" ? "a=v" : "a");
        var options = Decoding(() => Array.Empty<object?>(), comma: comma).CopyWith(parameterLimit: int.MaxValue);

        Decoding("x=L&y=L&" + values, options).Should().NotThrow();
    }

    [Fact]
    public void ShouldStopPastTenTimesTheSizeOfALargeInput()
    {
        var list = Items(20_000);
        var options = Decoding(() => list, listLimit: int.MaxValue);

        // Ten uses combine 200,000 entries, and eleven 220,000.
        Decoding(Query(10, _ => "a=L"), options).Should().NotThrow();
        Decoding(Query(11, _ => "a=L"), options)
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Fact]
    public void ShouldNotTakeOneContainerForARepeatedOneHoweverOftenTheLimitIsChecked()
    {
        // Every key copies the set, which passes 100,000 entries many times over, and nothing occurs twice.
        var options = Decoding(
            () => new HashSet<object?>(Enumerable.Range(0, 900).Select(i => (object?)$"s{i}")), listLimit: 1000);

        Decoding("a=L&" + Query(500, i => $"a[{i}]=v{i}"), options).Should().NotThrow();
    }

    [Fact]
    public void ShouldCountTheCopyOfASharedSetOfNumbersThatGetsAValue()
    {
        var set = new HashSet<int>(Enumerable.Range(0, 5000));

        Decoding(Query(100, i => $"p{i}=L&[p{i}]=x"), Decoding(() => set, listLimit: 1_000_000))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    // A set with a comparer that reads the entries of a member, as the decoder may return it.
    private sealed class Contents : IEqualityComparer<object?>
    {
        public long Read;

        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

        public int GetHashCode(object? value)
        {
            if (value is not ICollection entries)
                return value?.GetHashCode() ?? 0;

            Read += entries.Count;
            return entries.Count;
        }
    }

    [Theory]
    [InlineData("map", "p{0}=L")]
    [InlineData("map", "p{0}=L&p{0}[0]=x")]
    [InlineData("list", "p{0}=L&p{0}[0][k]=x")]
    public void ShouldCountWhatTheComparerOfASetMayReadOfASharedMember(string kind, string shape)
    {
        object large = kind == "map"
            ? Enumerable.Range(0, 100_000).ToDictionary(i => $"k{i}", i => (object?)"v")
            : Items(100_000);
        var comparer = new Contents();
        var given = 0;
        var options = Decoding(() =>
        {
            var set = new HashSet<object?>(comparer) { large };
            given++;
            return set;
        });

        Decoding(Query(500, i => string.Format(shape, i)), options)
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);

        // Making each set reads the member once. Decode stops after reading it about ten times more.
        (comparer.Read - 100_000L * given).Should().BeLessThan(2_000_000);
    }

    [Fact]
    public void ShouldCountWhatTheComparerOfASetMayReadOfASharedSetOfNumbers()
    {
        var large = new HashSet<int>(Enumerable.Range(0, 100_000));
        var comparer = new Contents();

        // A HashSet of numbers says its count only with its type.
        Decoding(Query(500, i => $"p{i}=L"), Decoding(() => new HashSet<object?>(comparer) { large }))
            .Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShouldNotCountASharedMemberForASetThatHashesItByReference(bool reference)
    {
        var large = Items(100_000);
        var comparer = reference ? System.Collections.Generic.ReferenceEqualityComparer.Instance : null;
        var options = Decoding(() => new HashSet<object?>(comparer) { large });

        Decoding(Query(500, i => $"p{i}=L&p{i}[0]=x"), options).Should().NotThrow();
    }

    // The one list of the decoder grows by index keys after the sets that hold it have been filled.
    [Fact]
    public void ShouldCountWhatTheComparerOfASetReadsWhenTheResultIsBuilt()
    {
        var shared = new List<object?> { "v" };
        var comparer = new Contents();
        var options = Decoding(
            () => new HashSet<object?>(comparer) { shared }, () => shared, listLimit: 1000);
        var query = Query(200, i => $"p{i}=L") + "&a=S&" + Query(700, i => $"a[{i + 1}]=v");

        Decoding(query, options).Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Fact]
    public void ShouldNotCountWhatAComparerReadsOfMembersThatNoOtherSetHolds()
    {
        var options = Decoding(() => new HashSet<object?>(new Contents()) { Items(1000) });

        Decoding(Query(500, i => $"p{i}=L"), options).Should().NotThrow();
    }

    // Each value is a new collection of another type, and each holds the one map of the decoder.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(10_000_000)]
    public void ShouldNoticeOneMapInsideANewCollectionForEachValue(int listLimit)
    {
        var map = SmallMap();
        Func<object>[] wraps =
        [
            () => new Collection<object?> { map },
            () => ImmutableList.Create<object?>(map),
            () => ImmutableHashSet.Create<object?>(map),
            () => new object?[] { map }.Select(item => item)
        ];

        foreach (var wrap in wraps)
            Decoding(Query(30, _ => "a=L") + "&" + Query(30, _ => "[a]=L"), Decoding(wrap, listLimit: listLimit))
                .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(10_000_000)]
    public void ShouldNoticeOneMapThatACommaValueHoldsOften(int listLimit)
    {
        var maps = Enumerable.Repeat<object?>(SmallMap(), 30).ToList();
        var options = Decoding(() => new Collection<object?>(maps), listLimit: listLimit, comma: true);

        Decoding("a=L&[a]=L", options).Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    // Every level of the deep value is merged with a list that has holes, which the merge writes into that level.
    [Fact]
    public void ShouldCountTheHolesOfASourceThatAMergeWalksAgain()
    {
        var shared = new List<object?> { new List<object?>() };
        object deep = "z";
        for (var i = 0; i < 2000; i++)
            deep = new List<object?> { 0, new List<object?> { deep } };

        var input = new Dictionary<string, object?>
        {
            ["a"] = shared,
            ["a[1][999]"] = "x",
            ["a[1][0]"] = shared,
            ["c"] = deep,
            ["[c]"] = shared
        };

        Decoding(input, new DecodeOptions { ListLimit = 1000 })
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Theory]
    [InlineData("a[150000]=x&a[]=y")]
    [InlineData("a[]=y&a[150000]=x")]
    public void ShouldNotCountTheHolesOfASourceThatIsWalkedOnce(string query)
    {
        var empty = Array.Empty<object?>();

        Decoding("x=L&y=L&" + query, Decoding(() => empty, listLimit: 200_000)).Should().NotThrow();
    }

    // One list gets holes from an index key and is then copied by each of the other keys.
    [Theory]
    [InlineData("p{0}[]", false)]
    [InlineData("[p{0}]", true)]
    public void ShouldCountTheHolesOfASharedListThatIsCopiedAgain(string key, bool afterAValue)
    {
        var shared = Items(1);
        var input = new Dictionary<string, object?> { ["a"] = shared, ["a[998]"] = "x" };
        for (var i = 0; i < 200; i++)
        {
            if (afterAValue)
                input[$"p{i}"] = "y";
            input[string.Format(key, i)] = shared;
        }

        Decoding(input, new DecodeOptions { ListLimit = 1000 })
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Fact]
    public void ShouldNotCountTheHolesOfASourceThatJoinsAValueOnce()
    {
        var empty = Array.Empty<object?>();

        Decoding("x=L&y=L&a=y&a[150000]=x", Decoding(() => empty, listLimit: 200_000)).Should().NotThrow();
    }

    [Fact]
    public void ShouldNotKeepAListWithHolesAliveAfterItWasWalked()
    {
        var budget = new MergeBudget();
        var list = Walk(budget);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        list.IsAlive.Should().BeFalse();
        GC.KeepAlive(budget);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Walk(MergeBudget budget)
        {
            var source = new List<object?> { Undefined.Instance, "x" };
            budget.Holes(source, 1);
            return new WeakReference(source);
        }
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

        Decoding("z=S&z=S&" + Query(102, i => $"p{i}[]y=L"), Decoding(() => items, SmallMap, duplicates: duplicates))
            .Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
    }

    [Fact]
    public void ShouldMeetADroppedContainerAgainAndMeasureItOnce()
    {
        var items = Items(3);
        var budget = new MergeBudget();

        budget.Returned(items);
        budget.Dropped();
        budget.Entries.Should().Be(3);
        budget.MayCount.Should().BeTrue();

        budget.Returned(items);
        budget.Dropped();
        budget.Entries.Should().Be(3);
        budget.Spend(100_000);
        var act = () => budget.Spend(1);
        act.Should().Throw<InvalidOperationException>().WithMessage(DefaultRefusal);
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

    [Fact]
    public void ShouldNotReadThePairsAfterOneThatIsPastTheListLimit()
    {
        var read = false;
        IEnumerable<object?> Later()
        {
            read = true;
            yield return "x";
        }

        var pairs = new List<KeyValuePair<string?, object?>>
        {
            new("a", Items(2)),
            new("a", Items(2)),
            new("b", Later())
        };

        var act = () => Qs.Decode(pairs, new DecodeOptions { ListLimit = 3, ThrowOnLimitExceeded = true });

        act.Should().Throw<InvalidOperationException>().WithMessage("List limit exceeded.*");
        read.Should().BeFalse();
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
}
