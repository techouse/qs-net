using System;
using System.Collections.Generic;
using System.Numerics;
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
    public void Encode_EncodesEmptyValue()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", "" } }).Should().Be("a=");

        Qs.Encode(
                new Dictionary<string, object?> { { "a", null } },
                new EncodeOptions { StrictNullHandling = true }
            )
            .Should()
            .Be("a");

        Qs.Encode(new Dictionary<string, object?> { { "a", "" }, { "b", "" } })
            .Should()
            .Be("a=&b=");

        Qs.Encode(
                new Dictionary<string, object?> { { "a", null }, { "b", "" } },
                new EncodeOptions { StrictNullHandling = true }
            )
            .Should()
            .Be("a&b=");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", "" } }
                    }
                }
            )
            .Should()
            .Be("a%5Bb%5D=");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", null } }
                    }
                },
                new EncodeOptions { StrictNullHandling = true }
            )
            .Should()
            .Be("a%5Bb%5D");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", null } }
                    }
                },
                new EncodeOptions { StrictNullHandling = false }
            )
            .Should()
            .Be("a%5Bb%5D=");
    }

    [Fact]
    public void Encode_EncodesEmptyListInDifferentListFormat_DefaultParameters()
    {
        var data = new Dictionary<string, object?>
        {
            { "a", new List<object?>() },
            {
                "b",
                new List<object?> { null }
            },
            { "c", "c" }
        };

        Qs.Encode(data, new EncodeOptions { Encode = false }).Should().Be("b[0]=&c=c");
    }

    [Fact]
    public void Encode_EncodesEmptyListInDifferentListFormat_UsesDifferentListFormats()
    {
        var data = new Dictionary<string, object?>
        {
            { "a", new List<object?>() },
            {
                "b",
                new List<object?> { null }
            },
            { "c", "c" }
        };

        Qs.Encode(data, new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices })
            .Should()
            .Be("b[0]=&c=c");

        Qs.Encode(data, new EncodeOptions { Encode = false, ListFormat = ListFormat.Brackets })
            .Should()
            .Be("b[]=&c=c");

        Qs.Encode(data, new EncodeOptions { Encode = false, ListFormat = ListFormat.Repeat })
            .Should()
            .Be("b=&c=c");

        Qs.Encode(data, new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma })
            .Should()
            .Be("b=&c=c");

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Encode = false,
                    ListFormat = ListFormat.Comma,
                    CommaRoundTrip = true
                }
            )
            .Should()
            .Be("b[]=&c=c");
    }

    [Fact]
    public void Encode_EncodesEmptyListInDifferentListFormat_HandlesNullValuesStrictly()
    {
        var data = new Dictionary<string, object?>
        {
            { "a", new List<object?>() },
            {
                "b",
                new List<object?> { null }
            },
            { "c", "c" }
        };

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Encode = false,
                    ListFormat = ListFormat.Brackets,
                    StrictNullHandling = true
                }
            )
            .Should()
            .Be("b[]&c=c");

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Encode = false,
                    ListFormat = ListFormat.Repeat,
                    StrictNullHandling = true
                }
            )
            .Should()
            .Be("b&c=c");

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Encode = false,
                    ListFormat = ListFormat.Comma,
                    StrictNullHandling = true
                }
            )
            .Should()
            .Be("b&c=c");

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Encode = false,
                    ListFormat = ListFormat.Comma,
                    StrictNullHandling = true,
                    CommaRoundTrip = true
                }
            )
            .Should()
            .Be("b[]&c=c");
    }

    [Fact]
    public void Encode_EncodesEmptyListInDifferentListFormat_SkipsNullValues()
    {
        var data = new Dictionary<string, object?>
        {
            { "a", new List<object?>() },
            {
                "b",
                new List<object?> { null }
            },
            { "c", "c" }
        };

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Encode = false,
                    ListFormat = ListFormat.Indices,
                    SkipNulls = true
                }
            )
            .Should()
            .Be("c=c");

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Encode = false,
                    ListFormat = ListFormat.Brackets,
                    SkipNulls = true
                }
            )
            .Should()
            .Be("c=c");

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Encode = false,
                    ListFormat = ListFormat.Repeat,
                    SkipNulls = true
                }
            )
            .Should()
            .Be("c=c");

        Qs.Encode(
                data,
                new EncodeOptions
                {
                    Encode = false,
                    ListFormat = ListFormat.Comma,
                    SkipNulls = true
                }
            )
            .Should()
            .Be("c=c");
    }

    [Fact]
    public void Encode_EncodesNullMap()
    {
        var obj = new Dictionary<string, object?> { { "a", "b" } };

        Qs.Encode(obj).Should().Be("a=b");
    }

    [Fact]
    public void Encode_ReturnsEmptyStringForInvalidInput()
    {
        Qs.Encode(null).Should().Be("");

        Qs.Encode(false).Should().Be("");

        Qs.Encode("").Should().Be("");
    }

    [Fact]
    public void Encode_EncodesMapWithNullMapAsChild()
    {
        var child = new Dictionary<string, object?> { { "b", "c" } };
        var obj = new Dictionary<string, object?> { { "a", child } };

        Qs.Encode(obj).Should().Be("a%5Bb%5D=c");
    }

    [Fact]
    public void Encode_UrlEncodesValues()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", "b c" } }).Should().Be("a=b%20c");
    }

    [Fact]
    public void Encode_EncodesDate()
    {
        var now = DateTime.Now;
        var expected = $"a={Utils.Encode(now.ToString("O"))}";

        Qs.Encode(new Dictionary<string, object?> { { "a", now } }).Should().Be(expected);
    }

    [Fact]
    public void Encode_EncodesWeirdMapFromQs()
    {
        Qs.Encode(new Dictionary<string, object?> { { "my weird field", "~q1!2\"'w$5&7/z8)?" } })
            .Should()
            .Be("my%20weird%20field=~q1%212%22%27w%245%267%2Fz8%29%3F");
    }

    [Fact]
    public void Encode_EncodesBooleanValues()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", true } }).Should().Be("a=true");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", true } }
                    }
                }
            )
            .Should()
            .Be("a%5Bb%5D=true");

        Qs.Encode(new Dictionary<string, object?> { { "b", false } }).Should().Be("b=false");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "b",
                        new Dictionary<string, object?> { { "c", false } }
                    }
                }
            )
            .Should()
            .Be("b%5Bc%5D=false");
    }

    [Fact]
    public void Encode_EncodesBufferValues()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", "test"u8.ToArray() } })
            .Should()
            .Be("a=test");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", "test"u8.ToArray() } }
                    }
                }
            )
            .Should()
            .Be("a%5Bb%5D=test");
    }

    [Fact]
    public void Encode_EncodesMapUsingAlternativeDelimiter()
    {
        Qs.Encode(
                new Dictionary<string, object?> { { "a", "b" }, { "c", "d" } },
                new EncodeOptions { Delimiter = ";" }
            )
            .Should()
            .Be("a=b;c=d");
    }

    [Fact]
    public void Encode_DoesNotCrashWhenParsingCircularReferences()
    {
        var a = new Dictionary<string, object?>();
        a["b"] = a;

        Action act1 = () =>
            Qs.Encode(new Dictionary<string, object?> { { "foo[bar]", "baz" }, { "foo[baz]", a } });
        act1.Should().Throw<InvalidOperationException>();

        var circular = new Dictionary<string, object?> { { "a", "value" } };
        circular["a"] = circular;

        Action act2 = () => Qs.Encode(circular);
        act2.Should().Throw<InvalidOperationException>();

        var arr = new List<object?> { "a" };
        Action act3 = () =>
            Qs.Encode(new Dictionary<string, object?> { { "x", arr }, { "y", arr } });
        act3.Should().NotThrow();
    }

    [Fact]
    public void ShouldNotTreatSiblingReferencesAsCyclicObjects()
    {
        var shared = new Dictionary<string, object?> { ["x"] = "1" };
        var data = new Dictionary<string, object?>
        {
            ["a"] = shared,
            ["b"] = new Dictionary<string, object?> { ["ref"] = shared }
        };

        var encoded = Qs.Encode(data, new EncodeOptions { Encode = false });
        encoded.Should().Be("a[x]=1&b[ref][x]=1");
    }

    [Fact]
    public void ShouldDetectCyclesUsingSharedSideChannelState()
    {
        var target = new Dictionary<string, object?> { ["a"] = "1" };
        var sideChannel = new SideChannelFrame();
        sideChannel.Enter(target).Should().BeTrue();
        Action act = () => Encoder.Encode(
            target,
            false,
            sideChannel,
            "root",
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
            Encoding.UTF8
        );

        act.Should().Throw<InvalidOperationException>().WithMessage("*Cyclic object value*");
        sideChannel.Exit(target);
    }

    [Fact]
    public void ShouldReleaseTrackedAncestorsAfterEncodeDepthFailure()
    {
        var target = new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
        };
        var callerContainer = new Dictionary<string, object?> { ["outside"] = "value" };
        var sideChannel = new SideChannelFrame();
        sideChannel.Enter(callerContainer).Should().BeTrue();

        Action tooDeep = () => Encoder.Encode(target, false, sideChannel, "root", depth: 1);
        tooDeep.Should().Throw<InvalidOperationException>()
            .WithMessage("Input depth exceeded depth option of 1");

        Encoder.Encode(target, false, sideChannel, "root", depth: 2)
            .Should().BeEquivalentTo(new List<object?> { "root[a][b]=c" });

        Action callerCycle = () => Encoder.Encode(callerContainer, false, sideChannel, "caller", depth: 0);
        callerCycle.Should().Throw<InvalidOperationException>().WithMessage("Cyclic object value");
        sideChannel.Exit(callerContainer);
    }

    [Fact]
    public void Encode_NonCircularDuplicatedReferencesCanStillWork()
    {
        var hourOfDay = new Dictionary<string, object?> { { "function", "hour_of_day" } };

        var p1 = new Dictionary<string, object?>
        {
            { "function", "gte" },
            {
                "arguments",
                new List<object?> { hourOfDay, 0 }
            }
        };
        var p2 = new Dictionary<string, object?>
        {
            { "function", "lte" },
            {
                "arguments",
                new List<object?> { hourOfDay, 23 }
            }
        };

        var data = new Dictionary<string, object?>
        {
            {
                "filters",
                new Dictionary<string, object?>
                {
                    {
                        "$and",
                        new List<object?> { p1, p2 }
                    }
                }
            }
        };

        Qs.Encode(
                data,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be(
                "filters[$and][0][function]=gte&filters[$and][0][arguments][0][function]=hour_of_day&filters[$and][0][arguments][1]=0&filters[$and][1][function]=lte&filters[$and][1][arguments][0][function]=hour_of_day&filters[$and][1][arguments][1]=23"
            );

        Qs.Encode(
                data,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be(
                "filters[$and][][function]=gte&filters[$and][][arguments][][function]=hour_of_day&filters[$and][][arguments][]=0&filters[$and][][function]=lte&filters[$and][][arguments][][function]=hour_of_day&filters[$and][][arguments][]=23"
            );

        Qs.Encode(
                data,
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be(
                "filters[$and][function]=gte&filters[$and][arguments][function]=hour_of_day&filters[$and][arguments]=0&filters[$and][function]=lte&filters[$and][arguments][function]=hour_of_day&filters[$and][arguments]=23"
            );
    }

    [Fact]
    public void Encode_SelectsPropertiesWhenFilterIsIterableFilter()
    {
        Qs.Encode(
                new Dictionary<string, object?> { { "a", "b" } },
                new EncodeOptions { Filter = new IterableFilter(Iterable) }
            )
            .Should()
            .Be("a=b");

        Qs.Encode(
                new Dictionary<string, object?> { { "a", 1 } },
                new EncodeOptions { Filter = new IterableFilter(Array.Empty<object>()) }
            )
            .Should()
            .Be("");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?>
                        {
                            {
                                "b",
                                new List<object?> { 1, 2, 3, 4 }
                            },
                            { "c", "d" }
                        }
                    },
                    { "c", "f" }
                },
                new EncodeOptions
                {
                    Filter = new IterableFilter(new object[] { "a", "b", 0, 2 }),
                    ListFormat = ListFormat.Indices
                }
            )
            .Should()
            .Be("a%5Bb%5D%5B0%5D=1&a%5Bb%5D%5B2%5D=3");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?>
                        {
                            {
                                "b",
                                new List<object?> { 1, 2, 3, 4 }
                            },
                            { "c", "d" }
                        }
                    },
                    { "c", "f" }
                },
                new EncodeOptions
                {
                    Filter = new IterableFilter(new object[] { "a", "b", 0, 2 }),
                    ListFormat = ListFormat.Brackets
                }
            )
            .Should()
            .Be("a%5Bb%5D%5B%5D=1&a%5Bb%5D%5B%5D=3");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?>
                        {
                            {
                                "b",
                                new List<object?> { 1, 2, 3, 4 }
                            },
                            { "c", "d" }
                        }
                    },
                    { "c", "f" }
                },
                new EncodeOptions { Filter = new IterableFilter(new object[] { "a", "b", 0, 2 }) }
            )
            .Should()
            .Be("a%5Bb%5D%5B0%5D=1&a%5Bb%5D%5B2%5D=3");
    }

    [Fact]
    public void Encode_EncodesBooleanValue()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", true } }).Should().Be("a=true");

        Qs.Encode(new Dictionary<string, object?> { { "a", false } }).Should().Be("a=false");
    }

    [Fact]
    public void Encode_EncodesNumberValue()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", 0 } }).Should().Be("a=0");

        Qs.Encode(new Dictionary<string, object?> { { "a", 1 } }).Should().Be("a=1");

        Qs.Encode(new Dictionary<string, object?> { { "a", 1.1 } }).Should().Be("a=1.1");
    }

    [Fact]
    public void Encode_EncodesBufferValue()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", "test"u8.ToArray() } })
            .Should()
            .Be("a=test");
    }

    [Fact]
    public void Encode_EncodesDateValue()
    {
        var now = DateTime.Now;
        var str = $"a={Utils.Encode(now.ToString("O"))}";
        Qs.Encode(new Dictionary<string, object?> { { "a", now } }).Should().Be(str);
    }

    [Fact]
    public void Encode_EncodesTimeSpan()
    {
        var timeSpan = new TimeSpan(1, 2, 3, 4, 5);
        var str = $"a={Utils.Encode(timeSpan.ToString())}";
        Qs.Encode(new Dictionary<string, object?> { { "a", timeSpan } }).Should().Be(str);
    }

    [Fact]
    public void Encode_EncodesBigInteger()
    {
        var bigInt = new BigInteger(1234567890123456L);
        var str = $"a={Utils.Encode(bigInt.ToString())}";
        Qs.Encode(new Dictionary<string, object?> { { "a", bigInt } }).Should().Be(str);
    }

    [Fact]
    public void Encode_EncodesListValue1()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { 1, 2, 3 }
                    }
                }
            )
            .Should()
            .Be("a%5B0%5D=1&a%5B1%5D=2&a%5B2%5D=3");
    }

    [Fact]
    public void Encode_EncodesMapValue()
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
    }

    [Fact]
    public void Encode_EncodesUri()
    {
        var uri = new Uri("https://example.com/some/path?foo=bar&baz=qux");
        Qs.Encode(
                new Dictionary<string, object?> { { "url", uri } },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("url=https%3A%2F%2Fexample.com%2Fsome%2Fpath%3Ffoo%3Dbar%26baz%3Dqux");
    }

    [Fact]
    public void ShouldSkipEmptyRelativeUriWhenSkipNullsIsTrue()
    {
        var data = new Dictionary<string, object?>
        {
            ["u"] = new Uri(string.Empty, UriKind.Relative),
            ["x"] = "1"
        };

        Qs.Encode(data, new EncodeOptions { Encode = false, SkipNulls = true }).Should().Be("x=1");
    }

    [Fact]
    public void Encode_EncodesMapWithNullMapAsChild1()
    {
        var obj = new Dictionary<string, object?>
        {
            {
                "a",
                new Dictionary<string, object?> { { "b", "c" } }
            }
        };
        Qs.Encode(obj).Should().Be("a%5Bb%5D=c");
    }

    [Fact]
    public void Encode_EncodesMapWithEnumAsChild()
    {
        var obj = new Dictionary<string, object?>
        {
            { "a", DayOfWeek.Monday },
            { "b", "foo" },
            { "c", 1 },
            { "d", 1.234 },
            { "e", true }
        };
        Qs.Encode(obj).Should().Be("a=Monday&b=foo&c=1&d=1.234&e=true");
    }

    [Fact]
    public void Encode_DoesNotEncodeUndefined()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", Undefined.Create() } }).Should().Be("");
    }

    [Fact]
    public void Encode_LjharbQs493()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "search",
                        new Dictionary<string, object?> { { "withbracket[]", "foobar" } }
                    }
                },
                new EncodeOptions { Encode = false }
            )
            .Should()
            .Be("search[withbracket[]]=foobar");
    }

    [Fact]
    public void Encode_EncodesDateTimeWithEncodeFalseAsIso()
    {
        var dateTime = new DateTime(1970, 1, 1, 0, 0, 0, 7, DateTimeKind.Utc);
        Qs.Encode(
                new Dictionary<string, object?> { { "a", dateTime } },
                new EncodeOptions { Encode = false }
            )
            .Should()
            .Be($"a={dateTime:O}");
    }

    [Fact]
    public void Encode_EncodesDateTimeWithDefaultSettings()
    {
        var dateTime = new DateTime(2020, 1, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        var expected = $"a={Utils.Encode(dateTime.ToString("O"))}";
        Qs.Encode(new Dictionary<string, object?> { { "a", dateTime } }).Should().Be(expected);
    }
}
