using System.Collections.Generic;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

public partial class EncodeTests
{
    [Fact]
    public void Encode_StringifiesFalsyValues()
    {
        Qs.Encode(null).Should().Be("");
        Qs.Encode(null, new EncodeOptions { StrictNullHandling = true }).Should().Be("");
        Qs.Encode(false).Should().Be("");
        Qs.Encode(0).Should().Be("");
        Qs.Encode(new Dictionary<string, object?>()).Should().Be("");
    }

    [Fact]
    public void Encode_StringifiesIntegersWithCustomEncoder()
    {
        ValueEncoder encoder = (value, _, _) =>
        {
            var stringValue = value?.ToString() ?? "";
            return value is int ? $"{stringValue}n" : stringValue;
        };

        var options = new EncodeOptions { Encoder = encoder };
        var optionsValuesOnly = new EncodeOptions
        {
            Encoder = encoder,
            EncodeValuesOnly = true,
            ListFormat = ListFormat.Brackets
        };

        Qs.Encode(3).Should().Be("");
        Qs.Encode(new List<object?> { 3 }).Should().Be("0=3");
        Qs.Encode(new List<object?> { 3 }, options).Should().Be("0=3n");
        Qs.Encode(new Dictionary<string, object?> { { "a", 3 } }).Should().Be("a=3");
        Qs.Encode(new Dictionary<string, object?> { { "a", 3 } }, options).Should().Be("a=3n");
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { 3 }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=3");
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { 3 }
                    }
                },
                optionsValuesOnly
            )
            .Should()
            .Be("a[]=3n");
    }

    [Fact]
    public void Encode_AddsQueryPrefix1()
    {
        var options = new EncodeOptions { AddQueryPrefix = true };
        Qs.Encode(new Dictionary<string, object?> { { "a", "b" } }, options).Should().Be("?a=b");
    }

    [Fact]
    public void Encode_DoesNotAddQueryPrefixForEmptyObjects()
    {
        var options = new EncodeOptions { AddQueryPrefix = true };
        Qs.Encode(new Dictionary<string, object?>(), options).Should().Be("");
    }

    [Fact]
    public void Encode_StringifiesNestedFalsyValues()
    {
        var nested = new Dictionary<string, object?>
        {
            {
                "a",
                new Dictionary<string, object?>
                {
                    {
                        "b",
                        new Dictionary<string, object?> { { "c", null } }
                    }
                }
            }
        };

        Qs.Encode(nested).Should().Be("a%5Bb%5D%5Bc%5D=");

        Qs.Encode(nested, new EncodeOptions { StrictNullHandling = true })
            .Should()
            .Be("a%5Bb%5D%5Bc%5D");
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?>
                        {
                            {
                                "b",
                                new Dictionary<string, object?> { { "c", false } }
                            }
                        }
                    }
                }
            )
            .Should()
            .Be("a%5Bb%5D%5Bc%5D=false");
    }

    [Fact]
    public void Encode_StringifiesNestedObjects()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", "c" } }
                    }
                }
            )
            .Should()
            .Be("a%5Bb%5D=c");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?>
                        {
                            {
                                "b",
                                new Dictionary<string, object?>
                                {
                                    {
                                        "c",
                                        new Dictionary<string, object?> { { "d", "e" } }
                                    }
                                }
                            }
                        }
                    }
                }
            )
            .Should()
            .Be("a%5Bb%5D%5Bc%5D%5Bd%5D=e");
    }

    [Fact]
    public void Encode_StringifiesNestedObjectsWithDotsNotation()
    {
        var options = new EncodeOptions { AllowDots = true };

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", "c" } }
                    }
                },
                options
            )
            .Should()
            .Be("a.b=c");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?>
                        {
                            {
                                "b",
                                new Dictionary<string, object?>
                                {
                                    {
                                        "c",
                                        new Dictionary<string, object?> { { "d", "e" } }
                                    }
                                }
                            }
                        }
                    }
                },
                options
            )
            .Should()
            .Be("a.b.c.d=e");
    }

    [Fact]
    public void Encode_StringifiesArrayValues()
    {
        var data = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "b", "c", "d" }
            }
        };

        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Indices })
            .Should()
            .Be("a%5B0%5D=b&a%5B1%5D=c&a%5B2%5D=d");
        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Brackets })
            .Should()
            .Be("a%5B%5D=b&a%5B%5D=c&a%5B%5D=d");
        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma })
            .Should()
            .Be("a=b,c,d");
        Qs.Encode(data, new EncodeOptions { ListFormat = ListFormat.Comma, CommaRoundTrip = true })
            .Should()
            .Be("a=b,c,d");

        Qs.Encode(data).Should().Be("a%5B0%5D=b&a%5B1%5D=c&a%5B2%5D=d");
    }

    [Fact]
    public void Encode_OmitsNullsWhenAsked1()
    {
        var options = new EncodeOptions { SkipNulls = true };
        Qs.Encode(new Dictionary<string, object?> { { "a", "b" }, { "c", null } }, options)
            .Should()
            .Be("a=b");
    }

    [Fact]
    public void Encode_OmitsNestedNullsWhenAsked()
    {
        var options = new EncodeOptions { SkipNulls = true };
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", "c" }, { "d", null } }
                    }
                },
                options
            )
            .Should()
            .Be("a%5Bb%5D=c");
    }

    [Fact]
    public void Encode_OmitsArrayIndicesWhenAsked()
    {
        var options = new EncodeOptions { ListFormat = ListFormat.Repeat };
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<string> { "b", "c", "d" }
                    }
                },
                options
            )
            .Should()
            .Be("a=b&a=c&a=d");
    }

    [Fact]
    public void Encode_HandlesNonArrayItems()
    {
        var options = new EncodeOptions { EncodeValuesOnly = true };
        var value = new Dictionary<string, object?> { { "a", "c" } };

        Qs.Encode(value, options).Should().Be("a=c");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a=c");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a=c");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=c");
    }

    [Fact]
    public void Encode_HandlesArrayWithSingleItem()
    {
        var options = new EncodeOptions { EncodeValuesOnly = true };
        var value = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "c" }
            }
        };

        Qs.Encode(value, options).Should().Be("a[0]=c");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0]=c");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=c");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=c");
        Qs.Encode(
                value,
                new EncodeOptions
                {
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Comma,
                    CommaRoundTrip = true
                }
            )
            .Should()
            .Be("a[]=c");
    }

    [Fact]
    public void Encode_HandlesArrayWithMultipleItems()
    {
        var options = new EncodeOptions { EncodeValuesOnly = true };
        var value = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "c", "d" }
            }
        };

        Qs.Encode(value, options).Should().Be("a[0]=c&a[1]=d");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0]=c&a[1]=d");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=c&a[]=d");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=c,d");
    }

    [Fact]
    public void Encode_HandlesArrayWithMultipleItemsContainingCommas()
    {
        var value = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { "c,d", "e" }
            }
        };

        Qs.Encode(value, new EncodeOptions { ListFormat = ListFormat.Comma })
            .Should()
            .Be("a=c%2Cd,e");
        Qs.Encode(
                value,
                new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true }
            )
            .Should()
            .Be("a=c%2Cd,e");
    }

    [Fact]
    public void Encode_StringifiesNestedArrayValues()
    {
        var options = new EncodeOptions { EncodeValuesOnly = true };
        var value = new Dictionary<string, object?>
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

        Qs.Encode(value, options).Should().Be("a[b][0]=c&a[b][1]=d");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[b][0]=c&a[b][1]=d");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[b][]=c&a[b][]=d");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a[b]=c,d");
    }

    [Fact]
    public void Encode_StringifiesCommaAndEmptyArrayValues()
    {
        var value = new Dictionary<string, object?>
        {
            {
                "a",
                new List<string> { ",", "", "c,d%" }
            }
        };

        // Without encoding
        Qs.Encode(value, new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices })
            .Should()
            .Be("a[0]=,&a[1]=&a[2]=c,d%");
        Qs.Encode(value, new EncodeOptions { Encode = false, ListFormat = ListFormat.Brackets })
            .Should()
            .Be("a[]=,&a[]=&a[]=c,d%");
        Qs.Encode(value, new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma })
            .Should()
            .Be("a=,,,c,d%");
        Qs.Encode(value, new EncodeOptions { Encode = false, ListFormat = ListFormat.Repeat })
            .Should()
            .Be("a=,&a=&a=c,d%");

        // With encoding, values only
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0]=%2C&a[1]=&a[2]=c%2Cd%25");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=%2C&a[]=&a[]=c%2Cd%25");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=%2C,,c%2Cd%25");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be("a=%2C&a=&a=c%2Cd%25");

        // With encoding, keys and values
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = false, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a%5B0%5D=%2C&a%5B1%5D=&a%5B2%5D=c%2Cd%25");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = false, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a%5B%5D=%2C&a%5B%5D=&a%5B%5D=c%2Cd%25");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = false, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be("a=%2C,,c%2Cd%25");
        Qs.Encode(
                value,
                new EncodeOptions { EncodeValuesOnly = false, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be("a=%2C&a=&a=c%2Cd%25");
    }

    [Fact]
    public void Encode_StringifiesCommaAndEmptyNonArrayValues()
    {
        var value = new Dictionary<string, object?>
        {
            { "a", "," },
            { "b", "" },
            { "c", "c,d%" }
        };

        // All array formats should produce the same result for non-arrays
        Qs.Encode(value, new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices })
            .Should()
            .Be("a=,&b=&c=c,d%");
        Qs.Encode(value, new EncodeOptions { Encode = false, ListFormat = ListFormat.Brackets })
            .Should()
            .Be("a=,&b=&c=c,d%");
        Qs.Encode(value, new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma })
            .Should()
            .Be("a=,&b=&c=c,d%");
        Qs.Encode(value, new EncodeOptions { Encode = false, ListFormat = ListFormat.Repeat })
            .Should()
            .Be("a=,&b=&c=c,d%");

        Qs.Encode(value, new EncodeOptions { EncodeValuesOnly = true })
            .Should()
            .Be("a=%2C&b=&c=c%2Cd%25");
        Qs.Encode(value, new EncodeOptions { EncodeValuesOnly = false })
            .Should()
            .Be("a=%2C&b=&c=c%2Cd%25");
    }

    [Fact]
    public void Encode_StringifiesNestedArrayValuesWithDotsNotation()
    {
        var value = new Dictionary<string, object?>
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
        var options = new EncodeOptions { AllowDots = true, EncodeValuesOnly = true };

        Qs.Encode(value, options).Should().Be("a.b[0]=c&a.b[1]=d");
        Qs.Encode(
                value,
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
                value,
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
                value,
                new EncodeOptions
                {
                    AllowDots = true,
                    EncodeValuesOnly = true,
                    ListFormat = ListFormat.Comma
                }
            )
            .Should()
            .Be("a.b=c,d");
    }

    [Fact]
    public void Encode_StringifiesObjectsInsideArrays()
    {
        var value = new Dictionary<string, object?>
        {
            {
                "a",
                new List<object> { new Dictionary<string, object?> { { "b", "c" } } }
            }
        };
        var value2 = new Dictionary<string, object?>
        {
            {
                "a",
                new List<object>
                {
                    new Dictionary<string, object?>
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

        Qs.Encode(value).Should().Be("a%5B0%5D%5Bb%5D=c");
        Qs.Encode(value2).Should().Be("a%5B0%5D%5Bb%5D%5Bc%5D%5B0%5D=1");

        Qs.Encode(value, new EncodeOptions { ListFormat = ListFormat.Indices })
            .Should()
            .Be("a%5B0%5D%5Bb%5D=c");
        Qs.Encode(value2, new EncodeOptions { ListFormat = ListFormat.Indices })
            .Should()
            .Be("a%5B0%5D%5Bb%5D%5Bc%5D%5B0%5D=1");

        Qs.Encode(value, new EncodeOptions { ListFormat = ListFormat.Brackets })
            .Should()
            .Be("a%5B%5D%5Bb%5D=c");
        Qs.Encode(value2, new EncodeOptions { ListFormat = ListFormat.Brackets })
            .Should()
            .Be("a%5B%5D%5Bb%5D%5Bc%5D%5B%5D=1");
    }
}
