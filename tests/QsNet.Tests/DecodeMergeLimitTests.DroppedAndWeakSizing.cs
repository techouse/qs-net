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
