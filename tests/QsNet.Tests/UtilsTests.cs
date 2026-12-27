using System;
using System.Collections;
using System.Collections.Generic;
using FluentAssertions;
using JetBrains.Annotations;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

[TestSubject(typeof(Utils))]
public partial class UtilsTests
{
    [Fact]
    public void Apply_OnScalarAndList()
    {
        Utils.Apply<int>(3, x => x * 2).Should().Be(6);
        Utils
            .Apply<int>(new List<int> { 1, 2 }, x => x + 1)
            .Should()
            .BeEquivalentTo(new List<int> { 2, 3 });
    }

    [Fact]
    public void IsNonNullishPrimitive_TreatsUriAsPrimitiveHonorsSkipNullsForEmptyString()
    {
        Utils.IsNonNullishPrimitive(new Uri("https://example.com")).Should().BeTrue();
        Utils.IsNonNullishPrimitive("", true).Should().BeFalse();
    }

    [Fact]
    public void IsEmpty_EmptyCollectionsAndMaps()
    {
        Utils.IsEmpty(new Dictionary<string, object?>()).Should().BeTrue();
    }

    [Fact]
    public void IsEmpty_ReturnsTrueForNullAndUndefined_AndHandlesStrings()
    {
        Utils.IsEmpty(null).Should().BeTrue();
        Utils.IsEmpty(Undefined.Instance).Should().BeTrue();
        Utils.IsEmpty(string.Empty).Should().BeTrue();
        Utils.IsEmpty("x").Should().BeFalse();
    }

    [Fact]
    public void IsEmpty_EnumerableWithNonDisposableEnumerator_CoversHasAnyBothOutcomes()
    {
        // Enumerator does not implement IDisposable: covers the HasAny branch where cast to IDisposable is null
        Utils.IsEmpty(new NonDisposableEmptyEnumerable()).Should().BeTrue();
        Utils.IsEmpty(new NonDisposableSingleEnumerable()).Should().BeFalse();

        // Regular enumerable (List) enumerator implements IDisposable: covers the other HasAny branch
        Utils.IsEmpty(new List<int>()).Should().BeTrue();
        Utils.IsEmpty(new List<int> { 1 }).Should().BeFalse();
    }

    [Fact]
    public void Apply_DefaultBranch_WhenTypeMismatch_ReturnsOriginalValue()
    {
        // T is int, value is string => should hit the default branch and return the original string
        object input = "abc";
        var result = Utils.Apply<int>(input, x => x * 2);
        result.Should().BeSameAs(input);
    }

    [Fact]
    public void IsNonNullishPrimitive_DefaultBranch_ReturnsTrueForCustomType()
    {
        // Not string/number/bool/enum/DateTime/Uri/IEnumerable/IDictionary/Undefined/null
        // Should match the default case and return true
        Utils.IsNonNullishPrimitive(new CustomType()).Should().BeTrue();
    }

    private sealed class NonDisposableEmptyEnumerable : IEnumerable
    {
        public IEnumerator GetEnumerator()
        {
            return new NonDisposableEmptyEnumerator();
        }

        private sealed class NonDisposableEmptyEnumerator : IEnumerator
        {
            public bool MoveNext()
            {
                return false;
                // empty
            }

            public void Reset()
            {
            }

            public object Current => null!;
        }
    }

    private sealed class NonDisposableSingleEnumerable : IEnumerable
    {
        public IEnumerator GetEnumerator()
        {
            return new NonDisposableSingleEnumerator();
        }

        private sealed class NonDisposableSingleEnumerator : IEnumerator
        {
            private int _state;

            public bool MoveNext()
            {
                if (_state != 0) return false;
                _state = 1;
                return true; // one item
            }

            public void Reset()
            {
                _state = 0;
            }

            public object Current => 123; // any value
        }
    }

    private sealed class CustomType;

    public static TheoryData<object?, bool> FalsyValues =>
        new()
        {
            { 0L, true }, { 1L, false },
            { (short)0, true }, { (short)1, false },
            { (sbyte)0, true }, { (sbyte)1, false },
            { (byte)0, true }, { (byte)1, false },
            { 0u, true }, { 1u, false },
            { 0ul, true }, { 1ul, false },
            { (ushort)0, true }, { (ushort)1, false },
            { 0f, true }, { float.NaN, true }, { 0.5f, false },
            { 0d, true }, { double.NaN, true }, { 0.5d, false },
            { 0m, true }, { 0.5m, false },
            { new object(), false }
        };

    [Theory]
    [MemberData(nameof(FalsyValues))]
    public void ShouldFollowJavaScriptFalsinessForNumbers(object? value, bool expected) =>
        Utils.IsFalsy(value).Should().Be(expected);

    [Fact]
    public void ShouldJoinASelfContainingListWithAnEmptyString()
    {
        var list = new List<object?> { "a" };
        list.Add(list);

        Utils.ToJsString(list).Should().Be("a,");
    }

    [Fact]
    public void ShouldFallBackToToStringForJsAndKeyStrings()
    {
        Utils.ToJsString(new PlainValue("x")).Should().Be("x");
        Utils.ToKeyString(new PlainValue("x")).Should().Be("x");
        Utils.ToJsString(new PlainValue(null)).Should().BeEmpty();
        Utils.ToKeyString(new PlainValue(null)).Should().BeEmpty();
    }

    private sealed class PlainValue(string? text)
    {
        public override string? ToString() => text;
    }

    [Fact]
    public void ShouldLeaveShortListsAloneInStableSort()
    {
        var keys = new List<object?> { "b" };

        Utils.StableSort(keys, (_, _) => throw new InvalidOperationException("not called"));

        keys.Should().Equal("b");
    }

    [Fact]
    public void ShouldCompareBothSidesOfAContainerPairByReference()
    {
        var a = new List<object?>();
        var b = new List<object?>();

        new ContainerPair(a, b).Equals((object)new ContainerPair(a, b)).Should().BeTrue();
        new ContainerPair(a, b).Equals((object)new ContainerPair(b, a)).Should().BeFalse();
        new ContainerPair(a, b).Equals("not a pair").Should().BeFalse();
    }
}
