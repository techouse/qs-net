using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;
using Encoder = QsNet.Internal.Encoder;

namespace QsNet.Tests;

public partial class EncodeTests
{
    [Fact]
    public void ByteArray_Is_Treated_As_Primitive_And_Encoded_With_Default_Encoder()
    {
        var data = new Dictionary<string, object?>
        {
            ["b"] = "hi"u8.ToArray()
        };

        var qs = Qs.Encode(data, new EncodeOptions());
        qs.Should().Be("b=hi");
    }

    [Fact]
    public void IDictionary_String_Generic_FastPath_Missing_Key_Omitted()
    {
        var obj = new Dictionary<string, object?> { ["x"] = 2 };
        var res = Encoder.Encode(
            obj,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new object?[] { "x", "z" }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("a[x]=2");
    }

    [Fact]
    public void IDictionary_NonGeneric_DefaultContainsPath_With_Missing()
    {
        IDictionary map = new Hashtable { ["x"] = 3 };
        var res = Encoder.Encode(
            map,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new object?[] { "x", "missing" }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("a[x]=3");
    }

    [Fact]
    public void Array_IndexOutOfRange_Omitted()
    {
        var arr = new object?[] { "v" };
        var res = Encoder.Encode(
            arr,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new object?[] { 0, 1 }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("a[0]=v");
    }

    [Fact]
    public void IList_StringIndexParsing_And_OutOfRange()
    {
        var list = new List<string> { "x", "y" };
        var res = Encoder.Encode(
            list,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new object?[] { "01", "2" }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("a[01]=y");
    }

    [Fact]
    public void ShouldIgnoreNonIntegralIndicesForArray()
    {
        var arr = new object?[] { "x", "y", "z" };
        var res = Encoder.Encode(
            arr,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new object?[] { true, 1.9d }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().BeEmpty();
    }

    [Fact]
    public void ShouldIgnoreNonIntegralIndicesForIList()
    {
        var list = new List<string> { "x", "y", "z" };
        var res = Encoder.Encode(
            list,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new object?[] { true, 1.9d }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().BeEmpty();
    }

    [Fact]
    public void IEnumerable_NonList_Indexing_With_OutOfRange()
    {
        var en = new YieldEnumerable();
        var res = Encoder.Encode(
            en,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new object?[] { 1, 5 }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("a[1]=n");
    }

    [Fact]
    public void AddQueryPrefix_IsUsed_When_No_Prefix_And_StrictNullHandling()
    {
        var res = Encoder.Encode(
            null,
            false,
            new SideChannelFrame(),
            null,
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            true,
            false,
            false,
            null,
            null,
            null,
            null,
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8,
            true
        );

        Parts(res).Should().Equal("?");
    }

    public static IEnumerable<object[]> ValidIntegralFilterKeys()
    {
        yield return [1, 1];
        yield return [1L, 1];
        yield return [(short)1, 1];
        yield return [(sbyte)1, 1];
        yield return [(byte)1, 1];
        yield return [(ushort)1, 1];
        yield return [(uint)1, 1];
        yield return [(ulong)1, 1];
        yield return ["1", 1];
    }

    public static IEnumerable<object[]> InvalidIntegralFilterKeys()
    {
        yield return [int.MaxValue + 1L];
        yield return [uint.MaxValue];
        yield return [ulong.MaxValue];
        yield return [true];
        yield return [1.9d];
        yield return ["x"];
        yield return [new object()];
        yield return [null!];
    }

    [Theory]
    [MemberData(nameof(ValidIntegralFilterKeys))]
    public void TryGetIndex_ShouldAcceptIntegralKeyTypes(object? key, int expectedIndex)
    {
        var method = typeof(Encoder).GetMethod(
            "TryGetIndex",
            BindingFlags.NonPublic | BindingFlags.Static
        );
        method.Should().NotBeNull();

        var args = new[] { key, -1 };
        var ok = (bool)method.Invoke(null, args)!;

        ok.Should().BeTrue();
        args[1].Should().Be(expectedIndex);
    }

    [Theory]
    [MemberData(nameof(InvalidIntegralFilterKeys))]
    public void TryGetIndex_ShouldRejectNonIntegralOrOutOfRangeKeys(object? key)
    {
        var method = typeof(Encoder).GetMethod(
            "TryGetIndex",
            BindingFlags.NonPublic | BindingFlags.Static
        );
        method.Should().NotBeNull();

        var args = new[] { key, 123 };
        var ok = (bool)method.Invoke(null, args)!;

        ok.Should().BeFalse();
        args[1].Should().Be(-1);
    }

    [Fact]
    public void ShouldSkipNonConvertibleKeyWhenIndexingNonListIEnumerable()
    {
        var en = new YieldEnumerable();
        var res = Encoder.Encode(
            en,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new[] { new object() }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().BeEmpty();
    }

    [Fact]
    public void ShouldFallBackToUtf8WhenByteArrayCharsetDecoderThrows()
    {
        var res = Encoder.Encode(
            "a"u8.ToArray(),
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            null,
            false,
            Format.Rfc3986,
            s => s,
            false,
            new ThrowingGetStringEncoding()
        );

        Parts(res).Should().Equal("a=a");
    }
}
