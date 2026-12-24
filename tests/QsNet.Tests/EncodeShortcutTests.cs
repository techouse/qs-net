using System;
using System.Collections;
using System.Collections.Generic;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     The boundaries of the date walk the comma format skips for a list of strings.
/// </summary>
public class EncodeShortcutTests
{
    private static readonly EncodeOptions Comma = new()
    {
        ListFormat = ListFormat.Comma,
        DateSerializer = _ => "date",
        Encode = false
    };

    private static readonly DateTime Day = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static TheoryData<object> TextLists => new()
    {
        new List<object?> { "x", null, "y" },
        new object?[] { "x", null, "y" },
        new List<string?> { "x", null, "y" },
        new[] { "x", null, "y" }
    };

    public static TheoryData<object> ListsHoldingADate => new()
    {
        new List<object?> { "x", Day },
        new object?[] { "x", Day },
        new List<object?> { Day, "x" },
        new object?[] { Day, "x" },
        new List<object?> { "x", new List<object?> { Day } },
        new object?[] { "x", new[] { Day } },
        new Relabelled { "x" }
    };

    [Theory]
    [MemberData(nameof(TextLists))]
    public void ShouldJoinAListOfStrings(object list)
    {
        Encode(list).Should().Be("a=x,,y");
    }

    [Theory]
    [MemberData(nameof(ListsHoldingADate))]
    public void ShouldSerializeADateTheListHolds(object list)
    {
        Encode(list).Should().Contain("date");
    }

    private static string Encode(object list) => Qs.Encode(new Dictionary<string, object?> { ["a"] = list }, Comma);

    // Stores a string and enumerates a date.
    private sealed class Relabelled : List<object?>, IEnumerable<object?>
    {
        IEnumerator<object?> IEnumerable<object?>.GetEnumerator()
        {
            yield return Day;
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            yield return Day;
        }
    }
}
