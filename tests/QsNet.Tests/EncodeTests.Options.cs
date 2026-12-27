using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

public partial class EncodeTests
{
    [Fact]
    public void Encode_SupportsCustomRepresentationsWhenFilterIsFunctionFilter()
    {
        var obj = new Dictionary<string, object?>
        {
            { "a", "b" },
            { "c", "d" },
            {
                "e",
                new Dictionary<string, object?>
                {
                    { "f", new DateTime(2009, 11, 10, 23, 0, 0, DateTimeKind.Utc) }
                }
            }
        };

        var calls = 0;
        var filterFunc = new FunctionFilter((prefix, value) =>
            {
                calls++;

                switch (prefix)
                {
                    case "":
                        value.Should().Be(obj);
                        return value;
                    case "c":
                        value.Should().Be("d");
                        return null; // produce "c=" (empty)
                    case "e[f]" when value is DateTime dt:
                        return new DateTimeOffset(dt).ToUnixTimeMilliseconds();
                    default:
                        return value;
                }
            }
        );

        Qs.Encode(obj, new EncodeOptions { Filter = filterFunc })
            .Should()
            .Be("a=b&c=&e%5Bf%5D=1257894000000");

        calls.Should().Be(5);
    }

    [Fact]
    public void Encode_CanDisableUriEncoding()
    {
        Qs.Encode(
                new Dictionary<string, object?> { { "a", "b" } },
                new EncodeOptions { Encode = false }
            )
            .Should()
            .Be("a=b");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", "c" } }
                    }
                },
                new EncodeOptions { Encode = false }
            )
            .Should()
            .Be("a[b]=c");

        Qs.Encode(
                new Dictionary<string, object?> { { "a", "b" }, { "c", null } },
                new EncodeOptions { Encode = false, StrictNullHandling = true }
            )
            .Should()
            .Be("a=b&c");
    }

    [Fact]
    public void Encode_CanSortTheKeys()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "c" },
                    { "z", "y" },
                    { "b", "f" }
                },
                new EncodeOptions { Sort = Sort }
            )
            .Should()
            .Be("a=c&b=f&z=y");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "c" },
                    {
                        "z",
                        new Dictionary<string, object?> { { "j", "a" }, { "i", "b" } }
                    },
                    { "b", "f" }
                },
                new EncodeOptions { Sort = Sort }
            )
            .Should()
            .Be("a=c&b=f&z%5Bi%5D=b&z%5Bj%5D=a");
        return;

        int Sort(object? a, object? b)
        {
            return string.Compare(a?.ToString(), b?.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Encode_CanSortTheKeysAtDepth3OrMoreToo()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "a" },
                    {
                        "z",
                        new Dictionary<string, object?>
                        {
                            {
                                "zj",
                                new Dictionary<string, object?>
                                {
                                    { "zjb", "zjb" },
                                    { "zja", "zja" }
                                }
                            },
                            {
                                "zi",
                                new Dictionary<string, object?>
                                {
                                    { "zib", "zib" },
                                    { "zia", "zia" }
                                }
                            }
                        }
                    },
                    { "b", "b" }
                },
                new EncodeOptions { Sort = Sort, Encode = false }
            )
            .Should()
            .Be("a=a&b=b&z[zi][zia]=zia&z[zi][zib]=zib&z[zj][zja]=zja&z[zj][zjb]=zjb");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "a" },
                    {
                        "z",
                        new Dictionary<string, object?>
                        {
                            {
                                "zj",
                                new Dictionary<string, object?>
                                {
                                    { "zjb", "zjb" },
                                    { "zja", "zja" }
                                }
                            },
                            {
                                "zi",
                                new Dictionary<string, object?>
                                {
                                    { "zib", "zib" },
                                    { "zia", "zia" }
                                }
                            }
                        }
                    },
                    { "b", "b" }
                },
                new EncodeOptions { Sort = null, Encode = false }
            )
            .Should()
            .Be("a=a&z[zj][zjb]=zjb&z[zj][zja]=zja&z[zi][zib]=zib&z[zi][zia]=zia&b=b");
        return;

        int Sort(object? a, object? b)
        {
            return string.Compare(a?.ToString(), b?.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Encode_CanEncodeWithCustomEncoding()
    {
        // Register the encoding provider for code page encodings
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        Qs.Encode(
                new Dictionary<string, object?> { { "県", "大阪府" }, { "", "" } },
                new EncodeOptions { Encoder = Encode }
            )
            .Should()
            .Be("%8c%a7=%91%e5%8d%e3%95%7b&=");
        return;

        string Encode(object? str, Encoding? encoding, Format? format)
        {
            var strValue = str?.ToString();
            if (string.IsNullOrEmpty(strValue))
                return "";
            var charset = Encoding.GetEncoding("Shift_JIS");
            var bytes = charset.GetBytes(strValue);
            var result = bytes.Select(b => $"%{b:x2}");
            return string.Join("", result);
        }
    }

    [Fact]
    public void Encode_ReceivesTheDefaultEncoderAsSecondArgument()
    {
        var obj = new Dictionary<string, object?>
        {
            { "a", 1 },
            { "b", DateTime.Now },
            { "c", true },
            {
                "d",
                new List<int> { 1 }
            }
        };

        Qs.Encode(obj, new EncodeOptions { Encoder = Encode });
        return;

        string Encode(object? str, Encoding? encoding, Format? format)
        {
            // Verify that str is one of the expected types
            return str switch
            {
                string or int or bool => "",
                _ => throw new InvalidOperationException($"Unexpected type: {str?.GetType()}")
            };
        }
    }

    [Fact]
    public void Encode_CanUseCustomEncoderForBufferMap()
    {
        var buf = new byte[] { 1 };

        Qs.Encode(
                new Dictionary<string, object?> { { "a", buf } },
                new EncodeOptions { Encoder = Encode1 }
            )
            .Should()
            .Be("a=b");

        var bufferWithText = "a b"u8.ToArray();

        Qs.Encode(
                new Dictionary<string, object?> { { "a", bufferWithText } },
                new EncodeOptions { Encoder = Encode2 }
            )
            .Should()
            .Be("a=a b");
        return;

        string Encode1(object? buffer, Encoding? encoding, Format? format)
        {
            return buffer switch
            {
                string s => s,
                byte[] bytes => new string((char)(bytes[0] + 97), 1),
                _ => buffer?.ToString() ?? ""
            };
        }

        string Encode2(object? buffer, Encoding? encoding, Format? format)
        {
            return buffer switch
            {
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                _ => buffer?.ToString() ?? ""
            };
        }
    }

    [Fact]
    public void Encode_SerializeDateOption()
    {
        var date = DateTime.Now;

        Qs.Encode(new Dictionary<string, object?> { { "a", date } })
            .Should()
            .Be($"a={Utils.Encode(date.ToString("O"))}");

        DateSerializer serializeDate = d =>
            new DateTimeOffset(d).ToUnixTimeMilliseconds().ToString();

        Qs.Encode(
                new Dictionary<string, object?> { { "a", date } },
                new EncodeOptions { DateSerializer = serializeDate }
            )
            .Should()
            .Be($"a={new DateTimeOffset(date).ToUnixTimeMilliseconds()}");

        var specificDate = new DateTime(1970, 1, 1, 0, 0, 0, 6, DateTimeKind.Utc);

        Qs.Encode(
                new Dictionary<string, object?> { { "a", specificDate } },
                new EncodeOptions { DateSerializer = CustomSerializeDate }
            )
            .Should()
            .Be("a=42");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<DateTime> { date }
                    }
                },
                new EncodeOptions { DateSerializer = serializeDate, ListFormat = ListFormat.Comma }
            )
            .Should()
            .Be($"a={new DateTimeOffset(date).ToUnixTimeMilliseconds()}");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<DateTime> { date }
                    }
                },
                new EncodeOptions { DateSerializer = serializeDate }
            )
            .Should()
            .Be($"a%5B0%5D={new DateTimeOffset(date).ToUnixTimeMilliseconds()}");
        return;

        string CustomSerializeDate(DateTime d)
        {
            return (new DateTimeOffset(d).ToUnixTimeMilliseconds() * 7).ToString();
        }
    }

    [Fact]
    public void Encode_Rfc1738Serialization()
    {
        Qs.Encode(
                new Dictionary<string, object?> { { "a", "b c" } },
                new EncodeOptions { Format = Format.Rfc1738 }
            )
            .Should()
            .Be("a=b+c");

        Qs.Encode(
                new Dictionary<string, object?> { { "a b", "c d" } },
                new EncodeOptions { Format = Format.Rfc1738 }
            )
            .Should()
            .Be("a+b=c+d");

        Qs.Encode(
                new Dictionary<string, object?> { { "a b", "a b"u8.ToArray() } },
                new EncodeOptions { Format = Format.Rfc1738 }
            )
            .Should()
            .Be("a+b=a+b");

        Qs.Encode(
                new Dictionary<string, object?> { { "foo(ref)", "bar" } },
                new EncodeOptions { Format = Format.Rfc1738 }
            )
            .Should()
            .Be("foo(ref)=bar");
    }

    [Fact]
    public void Encode_Rfc3986SpacesSerialization()
    {
        Qs.Encode(
                new Dictionary<string, object?> { { "a", "b c" } },
                new EncodeOptions { Format = Format.Rfc3986 }
            )
            .Should()
            .Be("a=b%20c");

        Qs.Encode(
                new Dictionary<string, object?> { { "a b", "c d" } },
                new EncodeOptions { Format = Format.Rfc3986 }
            )
            .Should()
            .Be("a%20b=c%20d");

        Qs.Encode(
                new Dictionary<string, object?> { { "a b", "a b"u8.ToArray() } },
                new EncodeOptions { Format = Format.Rfc3986 }
            )
            .Should()
            .Be("a%20b=a%20b");
    }

    [Fact]
    public void Encode_BackwardCompatibilityToRfc3986()
    {
        Qs.Encode(new Dictionary<string, object?> { { "a", "b c" } }).Should().Be("a=b%20c");

        Qs.Encode(new Dictionary<string, object?> { { "a b", "a b"u8.ToArray() } })
            .Should()
            .Be("a%20b=a%20b");
    }

    [Fact]
    public void Encode_EncodeValuesOnly()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "b" },
                    {
                        "c",
                        new List<object?> { "d", "e=f" }
                    },
                    {
                        "f",
                        new List<object?>
                        {
                            new List<object?> { "g" },
                            new List<object?> { "h" }
                        }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a=b&c[0]=d&c[1]=e%3Df&f[0][0]=g&f[1][0]=h");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "b" },
                    {
                        "c",
                        new List<object?> { "d", "e=f" }
                    },
                    {
                        "f",
                        new List<object?>
                        {
                            new List<object?> { "g" },
                            new List<object?> { "h" }
                        }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a=b&c[]=d&c[]=e%3Df&f[][]=g&f[][]=h");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "b" },
                    {
                        "c",
                        new List<object?> { "d", "e=f" }
                    },
                    {
                        "f",
                        new List<object?>
                        {
                            new List<object?> { "g" },
                            new List<object?> { "h" }
                        }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be("a=b&c=d&c=e%3Df&f=g&f=h");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "b" },
                    {
                        "c",
                        new List<object?> { "d", "e" }
                    },
                    {
                        "f",
                        new List<object?>
                        {
                            new List<object?> { "g" },
                            new List<object?> { "h" }
                        }
                    }
                },
                new EncodeOptions { ListFormat = ListFormat.Indices }
            )
            .Should()
            .Be("a=b&c%5B0%5D=d&c%5B1%5D=e&f%5B0%5D%5B0%5D=g&f%5B1%5D%5B0%5D=h");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "b" },
                    {
                        "c",
                        new List<object?> { "d", "e" }
                    },
                    {
                        "f",
                        new List<object?>
                        {
                            new List<object?> { "g" },
                            new List<object?> { "h" }
                        }
                    }
                },
                new EncodeOptions { ListFormat = ListFormat.Brackets }
            )
            .Should()
            .Be("a=b&c%5B%5D=d&c%5B%5D=e&f%5B%5D%5B%5D=g&f%5B%5D%5B%5D=h");

        Qs.Encode(
                new Dictionary<string, object?>
                {
                    { "a", "b" },
                    {
                        "c",
                        new List<object?> { "d", "e" }
                    },
                    {
                        "f",
                        new List<object?>
                        {
                            new List<object?> { "g" },
                            new List<object?> { "h" }
                        }
                    }
                },
                new EncodeOptions { ListFormat = ListFormat.Repeat }
            )
            .Should()
            .Be("a=b&c=d&c=e&f=g&f=h");
    }

    [Fact]
    public void Encode_EncodeValuesOnly_StrictNullHandling()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new Dictionary<string, object?> { { "b", null } }
                    }
                },
                new EncodeOptions { EncodeValuesOnly = true, StrictNullHandling = true }
            )
            .Should()
            .Be("a[b]");
    }

    [Fact]
    public void Encode_RespectsCharsetIso88591()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        Qs.Encode(
                new Dictionary<string, object?> { { "æ", "æ" } },
                new EncodeOptions { Charset = Encoding.GetEncoding("ISO-8859-1") }
            )
            .Should()
            .Be("%E6=%E6");
    }

    [Fact]
    public void Encode_EncodesUnrepresentableCharsAsNumericEntitiesInIso88591Mode()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        Qs.Encode(
                new Dictionary<string, object?> { { "a", "☺" } },
                new EncodeOptions { Charset = Encoding.GetEncoding("ISO-8859-1") }
            )
            .Should()
            .Be("a=%26%239786%3B");
    }

    [Fact]
    public void Encode_RespectsExplicitCharsetUtf8()
    {
        Qs.Encode(
                new Dictionary<string, object?> { { "a", "æ" } },
                new EncodeOptions { Charset = Encoding.UTF8 }
            )
            .Should()
            .Be("a=%C3%A6");
    }

    [Fact]
    public void Encode_CharsetSentinelOption()
    {
        Qs.Encode(
                new Dictionary<string, object?> { { "a", "æ" } },
                new EncodeOptions { CharsetSentinel = true, Charset = Encoding.UTF8 }
            )
            .Should()
            .Be("utf8=%E2%9C%93&a=%C3%A6");

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        Qs.Encode(
                new Dictionary<string, object?> { { "a", "æ" } },
                new EncodeOptions
                {
                    CharsetSentinel = true,
                    Charset = Encoding.GetEncoding("ISO-8859-1")
                }
            )
            .Should()
            .Be("utf8=%26%2310003%3B&a=%E6");
    }

    [Fact]
    public void Encode_DoesNotMutateOptionsArgument()
    {
        var options = new EncodeOptions();
        var originalOptions = new EncodeOptions();

        Qs.Encode(new Dictionary<string, object?>(), options);

        options.Should().BeEquivalentTo(originalOptions);
    }

    [Fact]
    public void Encode_StrictNullHandlingWorksWithCustomFilter()
    {
        var options = new EncodeOptions
        {
            StrictNullHandling = true,
            Filter = new FunctionFilter((_, value) => value)
        };

        Qs.Encode(new Dictionary<string, object?> { { "key", null } }, options).Should().Be("key");
    }

    [Fact]
    public void Encode_ObjectsInsideLists()
    {
        var obj = new Dictionary<string, object?>
        {
            {
                "a",
                new Dictionary<string, object?>
                {
                    {
                        "b",
                        new Dictionary<string, object?> { { "c", "d" }, { "e", "f" } }
                    }
                }
            }
        };

        var withList = new Dictionary<string, object?>
        {
            {
                "a",
                new Dictionary<string, object?>
                {
                    {
                        "b",
                        new List<object?>
                        {
                            new Dictionary<string, object?> { { "c", "d" }, { "e", "f" } }
                        }
                    }
                }
            }
        };

        Qs.Encode(obj, new EncodeOptions { Encode = false }).Should().Be("a[b][c]=d&a[b][e]=f");
        Qs.Encode(obj, new EncodeOptions { Encode = false, ListFormat = ListFormat.Brackets })
            .Should()
            .Be("a[b][c]=d&a[b][e]=f");
        Qs.Encode(obj, new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices })
            .Should()
            .Be("a[b][c]=d&a[b][e]=f");
        Qs.Encode(obj, new EncodeOptions { Encode = false, ListFormat = ListFormat.Repeat })
            .Should()
            .Be("a[b][c]=d&a[b][e]=f");
        Qs.Encode(obj, new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma })
            .Should()
            .Be("a[b][c]=d&a[b][e]=f");

        Qs.Encode(withList, new EncodeOptions { Encode = false })
            .Should()
            .Be("a[b][0][c]=d&a[b][0][e]=f");
        Qs.Encode(withList, new EncodeOptions { Encode = false, ListFormat = ListFormat.Brackets })
            .Should()
            .Be("a[b][][c]=d&a[b][][e]=f");
        Qs.Encode(withList, new EncodeOptions { Encode = false, ListFormat = ListFormat.Indices })
            .Should()
            .Be("a[b][0][c]=d&a[b][0][e]=f");
        Qs.Encode(withList, new EncodeOptions { Encode = false, ListFormat = ListFormat.Repeat })
            .Should()
            .Be("a[b][c]=d&a[b][e]=f");
    }
}
