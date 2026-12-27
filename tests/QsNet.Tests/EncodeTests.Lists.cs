using System.Collections.Generic;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

public partial class EncodeTests
{
    [Fact]
    public void Encode_OmitsNullsWhenAsked()
    {
        var dataWithNulls = new Dictionary<string, object?> { { "a", "b" }, { "c", null } };
        Qs.Encode(dataWithNulls, new EncodeOptions { SkipNulls = true }).Should().Be("a=b");

        var nestedDataWithNulls = new Dictionary<string, object?>
        {
            {
                "a",
                new Dictionary<string, object?> { { "b", "c" }, { "d", null } }
            }
        };
        Qs.Encode(nestedDataWithNulls, new EncodeOptions { SkipNulls = true })
            .Should()
            .Be("a%5Bb%5D=c");
    }

    [Fact]
    public void Encode_OmitsListIndicesWhenAsked()
    {
        var listData = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "b", "c", "d" }
            }
        };

#pragma warning disable CS0618 // Type or member is obsolete
        Qs.Encode(listData, new EncodeOptions { Indices = false }).Should().Be("a=b&a=c&a=d");
#pragma warning restore CS0618 // Type or member is obsolete
    }

    [Fact]
    public void Encode_OmitsMapKeyValuePairWhenValueIsEmptyList()
    {
        var dataWithEmptyList = new Dictionary<string, object?>
        {
            { "a", new List<string>() },
            { "b", "zz" }
        };
        Qs.Encode(dataWithEmptyList).Should().Be("b=zz");
    }

    [Fact]
    public void Encode_ShouldNotOmitMapKeyValuePairWhenValueIsEmptyListAndWhenAsked()
    {
        var dataWithEmptyList = new Dictionary<string, object?>
        {
            { "a", new List<string>() },
            { "b", "zz" }
        };

        Qs.Encode(dataWithEmptyList).Should().Be("b=zz");

        Qs.Encode(dataWithEmptyList, new EncodeOptions { AllowEmptyLists = false })
            .Should()
            .Be("b=zz");

        Qs.Encode(dataWithEmptyList, new EncodeOptions { AllowEmptyLists = true })
            .Should()
            .Be("a[]&b=zz");
    }

    [Fact]
    public void Encode_AllowEmptyListsWithStrictNullHandling()
    {
        var emptyListData = new Dictionary<string, object?>
        {
            { "testEmptyList", new List<string>() }
        };
        Qs.Encode(
                emptyListData,
                new EncodeOptions { StrictNullHandling = true, AllowEmptyLists = true }
            )
            .Should()
            .Be("testEmptyList[]");
    }

    [Fact]
    public void Encode_EncodesListValueWithOneItemVsMultipleItems_NonListItem()
    {
        var nonListData = new Dictionary<string, object?> { { "a", "c" } };

        Qs.Encode(
                nonListData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a=c");

        Qs.Encode(
                nonListData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a=c");

        Qs.Encode(
                nonListData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=c");

        Qs.Encode(nonListData, new EncodeOptions { EncodeValuesOnly = true }).Should().Be("a=c");
    }

    [Fact]
    public void Encode_EncodesListValueWithOneItemVsMultipleItems_ListWithSingleItem()
    {
        var singleItemData = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "c" }
            }
        };

        Qs.Encode(
                singleItemData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0]=c");

        Qs.Encode(
                singleItemData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=c");

        Qs.Encode(
                singleItemData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=c");

        Qs.Encode(
                singleItemData,
                new EncodeOptions
                {
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Comma,
                    CommaRoundTrip = true
                }
            )
            .Should()
            .Be("a[]=c");

        Qs.Encode(singleItemData, new EncodeOptions { EncodeValuesOnly = true })
            .Should()
            .Be("a[0]=c");
    }

    [Fact]
    public void Encode_EncodesListValueWithOneItemVsMultipleItems_ListWithMultipleItems()
    {
        var multipleItemsData = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "c", "d" }
            }
        };

        Qs.Encode(
                multipleItemsData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0]=c&a[1]=d");

        Qs.Encode(
                multipleItemsData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=c&a[]=d");

        Qs.Encode(
                multipleItemsData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=c,d");

        Qs.Encode(
                multipleItemsData,
                new EncodeOptions
                {
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Comma,
                    CommaRoundTrip = true
                }
            )
            .Should()
            .Be("a=c,d");

        Qs.Encode(multipleItemsData, new EncodeOptions { EncodeValuesOnly = true })
            .Should()
            .Be("a[0]=c&a[1]=d");
    }

    [Fact]
    public void Encode_EncodesListValueWithOneItemVsMultipleItems_ListWithMultipleItemsWithCommaInside()
    {
        var commaInsideData = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "c,d", "e" }
            }
        };

        Qs.Encode(
                commaInsideData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=c%2Cd,e");

        Qs.Encode(commaInsideData, new EncodeOptions { ListFormat = ListFormat.Comma })
            .Should()
            .Be("a=c%2Cd,e");

        Qs.Encode(
                commaInsideData,
                new EncodeOptions
                {
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Comma,
                    CommaRoundTrip = true
                }
            )
            .Should()
            .Be("a=c%2Cd,e");

        Qs.Encode(
                commaInsideData,
                new EncodeOptions { ListFormat = ListFormat.Comma, CommaRoundTrip = true }
            )
            .Should()
            .Be("a=c%2Cd,e");
    }

    [Fact]
    public void Encode_EncodesNestedListValue()
    {
        var nestedListData = new Dictionary<string, object?>
        {
            {
                "a",
                new Dictionary<string, object?>
                {
                    {
                        "b",
                        new List<string> { "c", "d" }
                    }
                }
            }
        };

        Qs.Encode(
                nestedListData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[b][0]=c&a[b][1]=d");

        Qs.Encode(
                nestedListData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[b][]=c&a[b][]=d");

        Qs.Encode(
                nestedListData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a[b]=c,d");

        Qs.Encode(nestedListData, new EncodeOptions { EncodeValuesOnly = true })
            .Should()
            .Be("a[b][0]=c&a[b][1]=d");
    }

    [Fact]
    public void Encode_EncodesCommaAndEmptyListValues()
    {
        var commaListData = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { ",", "", "c,d%" }
            }
        };

        Qs.Encode(
                commaListData,
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0]=,&a[1]=&a[2]=c,d%");

        Qs.Encode(
                commaListData,
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=,&a[]=&a[]=c,d%");

        Qs.Encode(
                commaListData,
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=,,,c,d%");

        Qs.Encode(
                commaListData,
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be("a=,&a=&a=c,d%");

        Qs.Encode(
                commaListData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Brackets
                }
            )
            .Should()
            .Be("a[]=%2C&a[]=&a[]=c%2Cd%25");

        Qs.Encode(
                commaListData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Comma
                }
            )
            .Should()
            .Be("a=%2C,,c%2Cd%25");

        Qs.Encode(
                commaListData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Repeat
                }
            )
            .Should()
            .Be("a=%2C&a=&a=c%2Cd%25");

        Qs.Encode(
                commaListData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Indices
                }
            )
            .Should()
            .Be("a[0]=%2C&a[1]=&a[2]=c%2Cd%25");

        Qs.Encode(
                commaListData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = false,
                    ListFormat = ListFormat.Brackets
                }
            )
            .Should()
            .Be("a%5B%5D=%2C&a%5B%5D=&a%5B%5D=c%2Cd%25");

        Qs.Encode(
                commaListData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = false,
                    ListFormat = ListFormat.Comma
                }
            )
            .Should()
            .Be("a=%2C,,c%2Cd%25");

        Qs.Encode(
                commaListData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = false,
                    ListFormat = ListFormat.Repeat
                }
            )
            .Should()
            .Be("a=%2C&a=&a=c%2Cd%25");

        Qs.Encode(
                commaListData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = false,
                    ListFormat = ListFormat.Indices
                }
            )
            .Should()
            .Be("a%5B0%5D=%2C&a%5B1%5D=&a%5B2%5D=c%2Cd%25");
    }

    [Fact]
    public void Encode_EncodesCommaAndEmptyNonListValues()
    {
        var commaData = new Dictionary<string, object?>
        {
            { "a", "," },
            { "b", "" },
            { "c", "c,d%" }
        };

        Qs.Encode(commaData, new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices })
            .Should()
            .Be("a=,&b=&c=c,d%");

        Qs.Encode(commaData, new EncodeOptions { Encode = false, ListFormat = ListFormat.Brackets })
            .Should()
            .Be("a=,&b=&c=c,d%");

        Qs.Encode(commaData, new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma })
            .Should()
            .Be("a=,&b=&c=c,d%");

        Qs.Encode(commaData, new EncodeOptions { Encode = false, ListFormat = ListFormat.Repeat })
            .Should()
            .Be("a=,&b=&c=c,d%");

        Qs.Encode(
                commaData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Brackets
                }
            )
            .Should()
            .Be("a=%2C&b=&c=c%2Cd%25");

        Qs.Encode(
                commaData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Comma
                }
            )
            .Should()
            .Be("a=%2C&b=&c=c%2Cd%25");

        Qs.Encode(
                commaData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Repeat
                }
            )
            .Should()
            .Be("a=%2C&b=&c=c%2Cd%25");

        Qs.Encode(
                commaData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = false,
                    ListFormat = ListFormat.Indices
                }
            )
            .Should()
            .Be("a=%2C&b=&c=c%2Cd%25");

        Qs.Encode(
                commaData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = false,
                    ListFormat = ListFormat.Brackets
                }
            )
            .Should()
            .Be("a=%2C&b=&c=c%2Cd%25");

        Qs.Encode(
                commaData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = false,
                    ListFormat = ListFormat.Comma
                }
            )
            .Should()
            .Be("a=%2C&b=&c=c%2Cd%25");

        Qs.Encode(
                commaData,
                new EncodeOptions
                {
                    Encode = true,
                    EncodeValuesOnly = false,
                    ListFormat = ListFormat.Repeat
                }
            )
            .Should()
            .Be("a=%2C&b=&c=c%2Cd%25");
    }

    [Fact]
    public void Encode_EncodesNestedListValueWithDotsNotation()
    {
        var nestedData = new Dictionary<string, object?>
        {
            {
                "a",
                new Dictionary<string, object?>
                {
                    {
                        "b",
                        new List<string> { "c", "d" }
                    }
                }
            }
        };

        Qs.Encode(
                nestedData,
                new EncodeOptions
                {
                    AllowDots = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Indices
                }
            )
            .Should()
            .Be("a.b[0]=c&a.b[1]=d");

        Qs.Encode(
                nestedData,
                new EncodeOptions
                {
                    AllowDots = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Brackets
                }
            )
            .Should()
            .Be("a.b[]=c&a.b[]=d");

        Qs.Encode(
                nestedData,
                new EncodeOptions
                {
                    AllowDots = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Comma
                }
            )
            .Should()
            .Be("a.b=c,d");

        Qs.Encode(nestedData, new EncodeOptions { AllowDots = true, EncodeValuesOnly = true })
            .Should()
            .Be("a.b[0]=c&a.b[1]=d");
    }

    [Fact]
    public void Encode_EncodesMapInsideList()
    {
        var simpleData = new Dictionary<string, object?>
        {
            {
                "a",
                new List<Dictionary<string, object?>> { new() { { "b", "c" } } }
            }
        };

        Qs.Encode(
                simpleData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0][b]=c");

        Qs.Encode(
                simpleData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be("a[b]=c");

        Qs.Encode(
                simpleData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[][b]=c");

        Qs.Encode(simpleData, new EncodeOptions { EncodeValuesOnly = true })
            .Should()
            .Be("a[0][b]=c");

        var nestedData = new Dictionary<string, object?>
        {
            {
                "a",
                new List<Dictionary<string, object?>>
                {
                    new()
                    {
                        {
                            "b",
                            new Dictionary<string, object?>
                            {
                                {
                                    "c",
                                    new List<int> { 1 }
                                }
                            }
                        }
                    }
                }
            }
        };

        Qs.Encode(
                nestedData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0][b][c][0]=1");

        Qs.Encode(
                nestedData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be("a[b][c]=1");

        Qs.Encode(
                nestedData,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[][b][c][]=1");

        Qs.Encode(nestedData, new EncodeOptions { EncodeValuesOnly = true })
            .Should()
            .Be("a[0][b][c][0]=1");
    }

    [Fact]
    public void Encode_EncodesMapInsideListWithDotsNotation()
    {
        var simpleData = new Dictionary<string, object?>
        {
            {
                "a",
                new List<Dictionary<string, object?>> { new() { { "b", "c" } } }
            }
        };

        Qs.Encode(
                simpleData,
                new EncodeOptions
                {
                    AllowDots = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Indices
                }
            )
            .Should()
            .Be("a[0].b=c");

        Qs.Encode(
                simpleData,
                new EncodeOptions
                {
                    AllowDots = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Brackets
                }
            )
            .Should()
            .Be("a[].b=c");

        Qs.Encode(simpleData, new EncodeOptions { AllowDots = true, EncodeValuesOnly = true })
            .Should()
            .Be("a[0].b=c");

        var nestedData = new Dictionary<string, object?>
        {
            {
                "a",
                new List<Dictionary<string, object?>>
                {
                    new()
                    {
                        {
                            "b",
                            new Dictionary<string, object?>
                            {
                                {
                                    "c",
                                    new List<int> { 1 }
                                }
                            }
                        }
                    }
                }
            }
        };

        Qs.Encode(
                nestedData,
                new EncodeOptions
                {
                    AllowDots = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Indices
                }
            )
            .Should()
            .Be("a[0].b.c[0]=1");

        Qs.Encode(
                nestedData,
                new EncodeOptions
                {
                    AllowDots = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Brackets
                }
            )
            .Should()
            .Be("a[].b.c[]=1");

        Qs.Encode(nestedData, new EncodeOptions { AllowDots = true, EncodeValuesOnly = true })
            .Should()
            .Be("a[0].b.c[0]=1");
    }

    [Fact]
    public void Encode_DoesNotOmitMapKeysWhenIndicesFalse()
    {
        var data = new Dictionary<string, object?>
        {
            {
                "a",
                new List<Dictionary<string, object?>> { new() { { "b", "c" } } }
            }
        };

#pragma warning disable CS0618 // Type or member is obsolete
        Qs.Encode(data, new EncodeOptions { Indices = false }).Should().Be("a%5Bb%5D=c");
#pragma warning restore CS0618 // Type or member is obsolete
    }

    [Fact]
    public void Encode_UsesIndicesNotationForListsWhenIndicesTrue()
    {
        var data = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "b", "c" }
            }
        };

#pragma warning disable CS0618 // Type or member is obsolete
        Qs.Encode(data, new EncodeOptions { Indices = true }).Should().Be("a%5B0%5D=b&a%5B1%5D=c");
#pragma warning restore CS0618 // Type or member is obsolete
    }

    [Fact]
    public void Encode_UsesIndicesNotationForListsWhenNoListFormatSpecified()
    {
        var data = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "b", "c" }
            }
        };

        Qs.Encode(data).Should().Be("a%5B0%5D=b&a%5B1%5D=c");
    }

    [Fact]
    public void Encode_UsesIndicesNotationForListsWhenListFormatIndices()
    {
        var data = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "b", "c" }
            }
        };

        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Indices })
            .Should()
            .Be("a%5B0%5D=b&a%5B1%5D=c");
    }

    [Fact]
    public void Encode_UsesRepeatNotationForListsWhenListFormatRepeat()
    {
        var data = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "b", "c" }
            }
        };

        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Repeat })
            .Should()
            .Be("a=b&a=c");
    }

    [Fact]
    public void Encode_UsesBracketsNotationForListsWhenListFormatBrackets()
    {
        var data = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "b", "c" }
            }
        };

        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Brackets })
            .Should()
            .Be("a%5B%5D=b&a%5B%5D=c");
    }

    [Fact]
    public void Encode_EncodesComplicatedMap()
    {
        var data = new Dictionary<string, object?>
        {
            {
                "a",
                new Dictionary<string, object?> { { "b", "c" }, { "d", "e" } }
            }
        };

        Qs.Encode(data).Should().Be("a%5Bb%5D=c&a%5Bd%5D=e");
    }
}
