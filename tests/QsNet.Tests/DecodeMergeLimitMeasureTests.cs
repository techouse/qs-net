using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     How the merge limit finds repeats, measures the input and counts, late as well as at once.
/// </summary>
public class DecodeMergeLimitMeasureTests
{
    private static List<object?> Items(int count) => Enumerable.Repeat<object?>("v", count).ToList();

    [Fact]
    public void ShouldMeetAContainerThatCameBackAfterTheFirstLook()
    {
        var items = Items(3);
        var budget = new MergeBudget();

        budget.Returned(items);
        budget.Shared.Should().BeFalse();
        budget.Returned(items);

        budget.Shared.Should().BeTrue();
        budget.Entries.Should().Be(3);
    }

    [Fact]
    public void ShouldMeasureOnlyPastTheFixedLimit()
    {
        var budget = new MergeBudget();
        budget.Returned(Items(3));

        budget.Spend(MergeBudget.MaxMergedEntries);
        budget.Entries.Should().Be(0);

        budget.Spend(1);
        budget.Entries.Should().Be(3);
    }

    [Fact]
    public void ShouldSizeAMapThatACustomContainerHolds()
    {
        var budget = new MergeBudget();
        budget.Held(new Dictionary<string, object?> { ["x"] = "1", ["y"] = "2" });

        budget.Shared.Should().BeFalse();
        budget.Entries.Should().Be(2);
    }

    [Fact]
    public void ShouldNotTakeBackWhatWasCountedBeforeTheRepeat()
    {
        var items = Items(1);
        var budget = new MergeBudget();
        budget.Spend(50_000);
        budget.Refund(0, 20_000);
        budget.Returned(items);
        budget.Returned(items);

        budget.Spend(MergeBudget.MaxMergedEntries);
        Action act = () => budget.Spend(1);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ShouldTakeBackEntriesOnceWhenAnEarlierRepeatIsFound()
    {
        var items = Items(1);
        var budget = new MergeBudget();
        budget.Returned(items);
        budget.Returned(items);
        budget.Spend(50_000);
        // The copier meets a repeat first; looking through the notes then finds the one at 0.
        budget.Shared = true;
        budget.Spend(10_000);
        budget.Refund(40_000, 20_000);

        budget.Spend(60_000);
        Action act = () => budget.Spend(1);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ShouldCountWhatATypedListAdds()
    {
        var numbers = Enumerable.Range(0, 5000).ToList();
        var options = new DecodeOptions
        {
            ListLimit = int.MaxValue,
            DecoderWithKind = (s, _, kind) => kind == DecodeKind.Value && s == "S" ? numbers : s
        };

        Action act = () => Qs.Decode(string.Join("&", Enumerable.Repeat("a=S", 100)), options);

        act.Should().Throw<InvalidOperationException>().WithMessage("Merge limit exceeded.*");
    }
}
