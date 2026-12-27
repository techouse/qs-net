using System;
using System.Collections.Generic;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using QsNet.Tests.Fixtures.Data;
using Xunit;

namespace QsNet.Tests;

public partial class EncodeTests
{
    [Fact]
    public void Encode_EncodesListsWithNulls()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { null, "2", null, null, "1" }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0]=&a[1]=2&a[2]=&a[3]=&a[4]=1");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { null, "2", null, null, "1" }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=&a[]=2&a[]=&a[]=&a[]=1");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { null, "2", null, null, "1" }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be("a=&a=2&a=&a=&a=1");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?>
                        {
                            null,
                            new Dictionary<string, object?>
                            {
                                {
                                    "b",
                                    new List<object?>
                                    {
                                        null,
                                        null,
                                        new Dictionary<string, object?> { { "c", "1" } }
                                    }
                                }
                            }
                        }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0]=&a[1][b][0]=&a[1][b][1]=&a[1][b][2][c]=1");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?>
                        {
                            null,
                            new Dictionary<string, object?>
                            {
                                {
                                    "b",
                                    new List<object?>
                                    {
                                        null,
                                        null,
                                        new Dictionary<string, object?> { { "c", "1" } }
                                    }
                                }
                            }
                        }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=&a[][b][]=&a[][b][]=&a[][b][][c]=1");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?>
                        {
                            null,
                            new List<object?>
                            {
                                null,
                                new List<object?>
                                {
                                    null,
                                    null,
                                    new Dictionary<string, object?> { { "c", "1" } }
                                }
                            }
                        }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a[0]=&a[1][0]=&a[1][1][0]=&a[1][1][1]=&a[1][1][2][c]=1");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?>
                        {
                            null,
                            new List<object?>
                            {
                                null,
                                new List<object?>
                                {
                                    null,
                                    null,
                                    new Dictionary<string, object?> { { "c", "1" } }
                                }
                            }
                        }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a[]=&a[][]=&a[][][]=&a[][][]=&a[][][][c]=1");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?>
                        {
                            null,
                            new List<object?>
                            {
                                null,
                                new List<object?>
                                {
                                    null,
                                    null,
                                    new Dictionary<string, object?> { { "c", "1" } }
                                }
                            }
                        }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be("a=&a=&a=&a=&a[c]=1");
    }

    [Fact]
    public void Encode_EncodesUrl()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "url", "https://example.com?foo=bar&baz=qux" }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("url=https%3A%2F%2Fexample.com%3Ffoo%3Dbar%26baz%3Dqux");

        var uri = new Uri("https://example.com/some/path?foo=bar&baz=qux");
        Qs.Encode(
                new Dictionary<string, object?> { { "url", uri } },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("url=https%3A%2F%2Fexample.com%2Fsome%2Fpath%3Ffoo%3Dbar%26baz%3Dqux");
    }

    [Fact]
    public void Encode_EncodesSpatieMap()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "filters",
                        new Dictionary<string, object?>
                        {
                            {
                                "$or",
                                new List<object?>
                                {
                                    new Dictionary<string, object?>
                                    {
                                        {
                                            "date",
                                            new Dictionary<string, object?>
                                            {
                                                { "$eq", "2020-01-01" }
                                            }
                                        }
                                    },
                                    new Dictionary<string, object?>
                                    {
                                        {
                                            "date",
                                            new Dictionary<string, object?>
                                            {
                                                { "$eq", "2020-01-02" }
                                            }
                                        }
                                    }
                                }
                            },
                            {
                                "author",
                                new Dictionary<string, object?>
                                {
                                    {
                                        "name",
                                        new Dictionary<string, object?> { { "$eq", "John doe" } }
                                    }
                                }
                            }
                        }
                    }
                },
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be(
                "filters[$or][][date][$eq]=2020-01-01&filters[$or][][date][$eq]=2020-01-02&filters[author][name][$eq]=John doe"
            );

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "filters",
                        new Dictionary<string, object?>
                        {
                            {
                                "$or",
                                new List<object?>
                                {
                                    new Dictionary<string, object?>
                                    {
                                        {
                                            "date",
                                            new Dictionary<string, object?>
                                            {
                                                { "$eq", "2020-01-01" }
                                            }
                                        }
                                    },
                                    new Dictionary<string, object?>
                                    {
                                        {
                                            "date",
                                            new Dictionary<string, object?>
                                            {
                                                { "$eq", "2020-01-02" }
                                            }
                                        }
                                    }
                                }
                            },
                            {
                                "author",
                                new Dictionary<string, object?>
                                {
                                    {
                                        "name",
                                        new Dictionary<string, object?> { { "$eq", "John doe" } }
                                    }
                                }
                            }
                        }
                    }
                },
                new EncodeOptions { ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be(
                "filters%5B%24or%5D%5B%5D%5Bdate%5D%5B%24eq%5D=2020-01-01&filters%5B%24or%5D%5B%5D%5Bdate%5D%5B%24eq%5D=2020-01-02&filters%5Bauthor%5D%5Bname%5D%5B%24eq%5D=John%20doe"
            );
    }

    [Theory]
    [MemberData(nameof(GetEmptyTestCases))]
    public void Encode_MapWithEmptyStringKey(Dictionary<string, object?> testCase)
    {
        var withEmptyKeys = (Dictionary<string, object?>)testCase["withEmptyKeys"]!;
        var stringifyOutput = (Dictionary<string, object?>)testCase["stringifyOutput"]!;

        Qs.Encode(
                withEmptyKeys,
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be((string)stringifyOutput["indices"]!);

        Qs.Encode(
                withEmptyKeys,
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be((string)stringifyOutput["brackets"]!);

        Qs.Encode(
                withEmptyKeys,
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be((string)stringifyOutput["repeat"]!);
    }

    public static TheoryData<Dictionary<string, object?>> GetEmptyTestCases() => [.. EmptyTestCases.Cases];

    [Fact]
    public void Encode_EncodesEmptyKeysWithIndices()
    {
        // Test with empty string keys using various formats
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "",
                        new Dictionary<string, object?>
                        {
                            {
                                "",
                                new List<object?> { 2, 3 }
                            }
                        }
                    }
                },
                new EncodeOptions { Encode = false }
            )
            .Should()
            .Be("[][0]=2&[][1]=3");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "",
                        new Dictionary<string, object?>
                        {
                            {
                                "",
                                new List<object?> { 2, 3 }
                            },
                            { "a", 2 }
                        }
                    }
                },
                new EncodeOptions { Encode = false }
            )
            .Should()
            .Be("[][0]=2&[][1]=3&[a]=2");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "",
                        new Dictionary<string, object?>
                        {
                            {
                                "",
                                new List<object?> { 2, 3 }
                            }
                        }
                    }
                },
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("[][0]=2&[][1]=3");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "",
                        new Dictionary<string, object?>
                        {
                            {
                                "",
                                new List<object?> { 2, 3 }
                            },
                            { "a", 2 }
                        }
                    }
                },
                new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("[][0]=2&[][1]=3&[a]=2");
    }

    [Fact]
    public void Encode_EncodesNonStringKeys()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "b" },
                    { "false", new Dictionary<string, object?>() }
                },
                new EncodeOptions
                {
                    Filter = new IterableFilter(new List<object?> { "a", false, null }),
                    AllowDots = true,
                    EncodeDotInKeys = true
                }
            )
            .Should()
            .Be("a=b");
    }

    [Fact]
    public void Encode_EncodesNullValue()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", null } }).Should().Be("a=");
    }

    [Fact]
    public void Encode_CommaListStringifiesDateTimeElementsBeforeJoin()
    {
        var a = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var b = new DateTime(2021, 2, 3, 4, 5, 6, DateTimeKind.Utc);

        var opts = new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma };

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { a, b }
                    }
                },
                opts
            )
            .Should()
            .Be($"a={a:O},{b:O}");
    }

    [Fact]
    public void Encode_CommaListEncodesCommaWhenEncodeTrue()
    {
        var a = DateTime.Parse("2020-01-02T03:04:05Z").ToUniversalTime();
        var b = DateTime.Parse("2021-02-03T04:05:06Z").ToUniversalTime();

        var opts = new EncodeOptions { ListFormat = ListFormat.Comma };
        // qs 6.17.2 encodes each element and joins them with a literal comma.
        var expected = $"a={Utils.Encode($"{a:O}")},{Utils.Encode($"{b:O}")}";

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { a, b }
                    }
                },
                opts
            )
            .Should()
            .Be(expected);
    }

    [Fact]
    public void Encode_SingleItemCommaListNoArrayBracketsByDefault()
    {
        var only = DateTime.Parse("2020-01-02T03:04:05Z").ToUniversalTime();
        var opts = new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma };

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { only }
                    }
                },
                opts
            )
            .Should()
            .Be($"a={only:O}");
    }

    [Fact]
    public void Encode_SingleItemCommaListAddsArrayBracketsWhenCommaRoundTripTrue()
    {
        var only = DateTime.Parse("2020-01-02T03:04:05Z").ToUniversalTime();
        var opts = new EncodeOptions
        {
            Encode = false,
            ListFormat = ListFormat.Comma,
            CommaRoundTrip = true
        };

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { only }
                    }
                },
                opts
            )
            .Should()
            .Be($"a[]={only:O}");
    }

    [Fact]
    public void Encode_IndexedListWithDateTimes()
    {
        var a = DateTime.Parse("2020-01-02T03:04:05Z").ToUniversalTime();
        var b = DateTime.Parse("2021-02-03T04:05:06Z").ToUniversalTime();

        // Default listFormat is INDICES
        var expected =
            $"a%5B0%5D={Utils.Encode(a.ToString("O"))}&a%5B1%5D={Utils.Encode(b.ToString("O"))}";

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { a, b }
                    }
                }
            )
            .Should()
            .Be(expected);
    }

    [Fact]
    public void Encode_ThrowsOnSelfReferentialMap()
    {
        var a = new Dictionary<string, object?>();
        a["self"] = a;

        var act = () => Qs.Encode(new Dictionary<string, object?> { { "a", a } });
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Encode_ThrowsOnSelfReferentialList()
    {
        var l = new List<object?>();
        l.Add(l);

        var act = () => Qs.Encode(new Dictionary<string, object?> { { "l", l } });
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Encode_CommaListWithMultipleElementsReturnsSingleScalarPair()
    {
        var result = Qs.Encode(
            new Dictionary<string, object?>
            {
                {
                    "a",
                    new List<object?> { "x", "y" }
                }
            },
            new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma }
        );

        result.Should().Be("a=x,y");
    }

    [Fact]
    public void Encode_CommaListWithSingleElementAndRoundTripAddsArrayBrackets()
    {
        var only = DateTime.Parse("2020-01-02T03:04:05Z").ToUniversalTime();

        var result = Qs.Encode(
            new Dictionary<string, object?>
            {
                {
                    "a",
                    new List<object?> { only }
                }
            },
            new EncodeOptions
            {
                Encode = false,
                ListFormat = ListFormat.Comma,
                CommaRoundTrip = true
            }
        );

        result.Should().Be($"a[]={only:O}");
    }

    [Fact]
    public void Encode_CommaListWithSingleElementAndRoundTripDisabledOmitsArrayBrackets()
    {
        const string only = "v";

        var result = Qs.Encode(
            new Dictionary<string, object?>
            {
                {
                    "a",
                    new List<object?> { only }
                }
            },
            new EncodeOptions
            {
                Encode = false,
                ListFormat = ListFormat.Comma,
                CommaRoundTrip = false
            }
        );

        result.Should().Be("a=v");
    }

    [Fact]
    public void Encode_StringifiesQuerystringObject()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", "b" } }).Should().Be("a=b");
        Qs.Encode(new Dictionary<string, object?> { { "a", 1 } }).Should().Be("a=1");
        Qs.Encode(new Dictionary<string, object?> { { "a", 1 }, { "b", 2 } })
            .Should()
            .Be("a=1&b=2");
        Qs.Encode(new Dictionary<string, object?> { { "a", "A_Z" } }).Should().Be("a=A_Z");
        Qs.Encode(new Dictionary<string, object?> { { "a", "€" } }).Should().Be("a=%E2%82%AC");
        Qs.Encode(new Dictionary<string, object?> { { "a", "\uE000" } }).Should().Be("a=%EE%80%80");
        Qs.Encode(new Dictionary<string, object?> { { "a", "א" } }).Should().Be("a=%D7%90");
        Qs.Encode(new Dictionary<string, object?> { { "a", "\uD801\uDC37" } })
            .Should()
            .Be("a=%F0%90%90%B7");
    }
}
