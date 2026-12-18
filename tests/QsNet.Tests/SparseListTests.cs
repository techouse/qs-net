using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using JetBrains.Annotations;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     The decoder's sparse list stands for a JavaScript array with holes: its length counts the holes, a hole
///     reads as <see cref="Undefined" />, and only the elements cost anything.
/// </summary>
[TestSubject(typeof(SparseList))]
public class SparseListTests
{
    [Fact]
    public void ShouldReadHolesAsUndefinedAndRejectPositionsOutsideTheLength()
    {
        var list = new SparseList { [0] = "a" };
        list[3L] = "d";

        list.LogicalLength.Should().Be(4);
        list.Count.Should().Be(4);
        list.ElementCount.Should().Be(2);
        list[1].Should().BeSameAs(Undefined.Instance);
        list[2L].Should().BeSameAs(Undefined.Instance);
        list[3].Should().Be("d");

        // One past the last position, and any negative position, is outside the array.
        Action atLength = () => _ = list[4L];
        Action atLengthInt = () => _ = list[4];
        Action negative = () => _ = list[-1L];
        atLength.Should().Throw<ArgumentOutOfRangeException>();
        atLengthInt.Should().Throw<ArgumentOutOfRangeException>();
        negative.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ShouldNeverWriteAHoleOverAnElementOrAtANegativePosition()
    {
        var list = new SparseList(2, "c");

        Action hole = () => list[2] = Undefined.Instance;
        Action holePastEnd = () => list[10L] = Undefined.Instance;
        Action negative = () => list[-1L] = "x";
        hole.Should().Throw<NotSupportedException>();
        holePastEnd.Should().Throw<NotSupportedException>();
        negative.Should().Throw<ArgumentOutOfRangeException>();

        // A rejected write changes neither the element nor the length.
        list[2].Should().Be("c");
        list.LogicalLength.Should().Be(3);
        list.ElementCount.Should().Be(1);
    }

    [Fact]
    public void ShouldAppendAHoleWhenAddingUndefinedLikeAJavaScriptArrayPush()
    {
        var list = new SparseList();
        list.Add("a");
        list.Add(Undefined.Instance);
        list.Add("c");
        list.Add(Undefined.Instance);

        list.LogicalLength.Should().Be(4);
        list.ElementCount.Should().Be(2);
        list.PresentLongIndices().Should().Equal(0L, 2L);
        list.ToDenseList().Should().Equal("a", Undefined.Instance, "c", Undefined.Instance);
        list.ToCompactList().Should().Equal("a", "c");

        // The trailing hole is part of the length, so what is appended after it lands past it.
        var joined = new SparseList { [0] = "x" };
        list.AppendTo(joined);
        joined.Add("z");
        joined.LogicalLength.Should().Be(6);
        joined.ToCompactList().Should().Equal("x", "a", "c", "z");
        joined.PresentLongIndices().Should().Equal(0L, 1L, 3L, 5L);
    }

    [Fact]
    public void ShouldVisitElementsInAscendingOrderWhateverTheOrderTheyWereWritten()
    {
        var list = new SparseList();
        list[10L] = "c";
        list[5L] = "b";
        list[20L] = "d";
        list[0L] = "a";
        list[5L] = "B"; // overwriting an element is not a second element

        list.PresentIndices().Should().Equal(0, 5, 10, 20);
        list.PresentLongIndices().Should().Equal(0L, 5L, 10L, 20L);
        list.ElementCount.Should().Be(4);
        list.LogicalLength.Should().Be(21);
        list.ToCompactList().Should().Equal("a", "B", "c", "d");

        // A write after sorting must be visited in order too.
        list[7L] = "x";
        list.PresentIndices().Should().Equal(0, 5, 7, 10, 20);
    }

    [Fact]
    public void ShouldKeepAnExact64BitLengthAndRefuseA32BitPositionPastInt32MaxValue()
    {
        const long far = (long)int.MaxValue + 5;
        var list = new SparseList(far, "x") { [1] = "y" };

        list.LogicalLength.Should().Be(far + 1);
        list.Count.Should().Be(int.MaxValue, "ICollection<T>.Count is clamped, never wrapped to a negative");
        list.ElementCount.Should().Be(2);
        list[far].Should().Be("x");
        list.PresentLongIndices().Should().Equal(1L, far);
        list.ToCompactList().Should().Equal("y", "x");

        // A position that does not fit an int is an error, never a silently truncated index.
        Action narrowed = () => _ = list.PresentIndices().ToList();
        narrowed.Should().Throw<OverflowException>();
        Action dense = () => list.ToDenseList();
        dense.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ShouldEnumerateCopyAndSearchWithHolesAsUndefined()
    {
        var list = new SparseList { [1] = "b" };
        list[3L] = null;

        list.Should().Equal(Undefined.Instance, "b", Undefined.Instance, null);
        // Non-generic consumers (such as a list materialized from an IEnumerable) see the holes too.
        var nonGeneric = new List<object?>();
        foreach (var item in (IEnumerable)list)
            nonGeneric.Add(item);
        nonGeneric.Should().Equal(Undefined.Instance, "b", Undefined.Instance, null);

        var copy = new object?[6];
        list.CopyTo(copy, 1);
        copy.Should().Equal(null, Undefined.Instance, "b", Undefined.Instance, null, null);

        // null is an element; a hole is not null.
        list.IndexOf("b").Should().Be(1);
        list.IndexOf(null).Should().Be(3);
        list.IndexOf(Undefined.Instance).Should().Be(0);
        list.IndexOf("missing").Should().Be(-1);
        list.Contains(null).Should().BeTrue();
        list.Contains("missing").Should().BeFalse();
    }

    [Fact]
    public void ShouldNotLetPositionsShiftOrElementsBeRemoved()
    {
        IList<object?> list = new SparseList { [0] = "a" };
        list[2] = "c";

        list.IsReadOnly.Should().BeFalse("positions can still be written");
        Action clear = () => list.Clear();
        Action insert = () => list.Insert(0, "x");
        Action remove = () => list.Remove("a");
        Action removeAt = () => list.RemoveAt(0);
        clear.Should().Throw<NotSupportedException>();
        insert.Should().Throw<NotSupportedException>();
        remove.Should().Throw<NotSupportedException>();
        removeAt.Should().Throw<NotSupportedException>();

        list.Should().Equal("a", Undefined.Instance, "c");
    }
}
