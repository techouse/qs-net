using System.Collections.Generic;
using System.Text;
using FluentAssertions;
using QsNet.Models;
using Xunit;


namespace QsNet.Tests;

public partial class DecodeTest
{
    [Fact]
    public void Decode_ParsesExplicitList()
    {
        Qs.Decode("a[]=b")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "b" } });

        Qs.Decode("a[]=b&a[]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[]=b&a[]=c&a[]=d")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c", "d" }
                }
            );
    }

    [Fact]
    public void Decode_ParsesMixOfSimpleAndExplicitLists()
    {
        Qs.Decode("a=b&a[]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[]=b&a=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[0]=b&a=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a=b&a[0]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[1]=b&a=c", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[]=b&a=c", new DecodeOptions { ListLimit = 0 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["1"] = "c" }
                }
            );

        Qs.Decode("a[]=b&a=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a=b&a[1]=c", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a=b&a[]=c", new DecodeOptions { ListLimit = 0 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["1"] = "c" }
                }
            );

        Qs.Decode("a=b&a[]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );
    }

    [Fact]
    public void Decode_ParsesNestedList()
    {
        Qs.Decode("a[b][]=c&a[b][]=d")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["b"] = new List<object?> { "c", "d" }
                    }
                }
            );

        Qs.Decode("a[>=]=25")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { [">="] = "25" }
                }
            );
    }

    [Fact]
    public void Decode_DecodesNestedLists_WithParentKeyNotNull()
    {
        Qs.Decode("a[0][]=b")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { new List<object?> { "b" } }
                }
            );
    }

    [Fact]
    public void Decode_AllowsSpecifyingListIndices()
    {
        Qs.Decode("a[1]=c&a[0]=b&a[2]=d")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c", "d" }
                }
            );

        Qs.Decode("a[1]=c&a[0]=b")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[1]=c", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });

        Qs.Decode("a[1]=c", new DecodeOptions { ListLimit = 0 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["1"] = "c" }
                }
            );

        Qs.Decode("a[1]=c")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });

        Qs.Decode("a[0]=b&a[2]=c", new DecodeOptions { ParseLists = false })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["2"] = "c" }
                }
            );

        Qs.Decode("a[0]=b&a[2]=c", new DecodeOptions { ParseLists = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[1]=b&a[15]=c", new DecodeOptions { ParseLists = false })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["1"] = "b", ["15"] = "c" }
                }
            );

        Qs.Decode("a[1]=b&a[15]=c", new DecodeOptions { ParseLists = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );
    }

    [Fact]
    public void Decode_LimitsSpecificListIndices_ToListLimit()
    {
        Qs.Decode("a[19]=a", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "a" } });

        Qs.Decode("a[20]=a", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["20"] = "a" }
                }
            );

        Qs.Decode("a[19]=a")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "a" } });

        Qs.Decode("a[20]=a")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["20"] = "a" }
                }
            );
    }

    [Fact]
    public void ShouldUseIndexForExplicitArraysAndSizeForImplicitArrays()
    {
        Qs.Decode("a[2]=x", new DecodeOptions { ListLimit = 2 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["2"] = "x" }
                });

        Qs.Decode("a[]=1&a[]=2&a[]=3", new DecodeOptions { ListLimit = 2 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["0"] = "1",
                        ["1"] = "2",
                        ["2"] = "3"
                    }
                }
            );
    }

    [Fact]
    public void Decode_SupportsKeys_ThatBeginWithNumber()
    {
        Qs.Decode("a[12b]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["12b"] = "c" }
                }
            );
    }

    [Fact]
    public void Decode_SupportsEncodedEqualsSigns()
    {
        Qs.Decode("he%3Dllo=th%3Dere")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["he=llo"] = "th=ere" });
    }

    [Fact]
    public void Decode_IsOkWithUrlEncodedStrings()
    {
        Qs.Decode("a[b%20c]=d")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b c"] = "d" }
                }
            );

        Qs.Decode("a[b]=c%20d")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c d" }
                }
            );
    }

    [Fact]
    public void Decode_AllowsBracketsInValue()
    {
        Qs.Decode("pets=[\"tobi\"]")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["pets"] = "[\"tobi\"]" });

        Qs.Decode("operators=[\">=\", \"<=\"]")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["operators"] = "[\">=\", \"<=\"]" });
    }

    [Fact]
    public void Decode_AllowsEmptyValues()
    {
        Qs.Decode("").Should().BeEquivalentTo(new Dictionary<string, object?>());

        Qs.Decode(null).Should().BeEquivalentTo(new Dictionary<string, object?>());
    }

    [Fact]
    public void Decode_TransformsListsToMaps()
    {
        Qs.Decode("foo[0]=bar&foo[bad]=baz")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["0"] = "bar", ["bad"] = "baz" }
                }
            );

        Qs.Decode("foo[bad]=baz&foo[0]=bar")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["bad"] = "baz", ["0"] = "bar" }
                }
            );

        Qs.Decode("foo[bad]=baz&foo[]=bar")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["bad"] = "baz", ["0"] = "bar" }
                }
            );

        Qs.Decode("foo[]=bar&foo[bad]=baz")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["0"] = "bar", ["bad"] = "baz" }
                }
            );

        Qs.Decode("foo[bad]=baz&foo[]=bar&foo[]=foo")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?>
                    {
                        ["bad"] = "baz",
                        ["0"] = "bar",
                        ["1"] = "foo"
                    }
                }
            );

        Qs.Decode("foo[0][a]=a&foo[0][b]=b&foo[1][a]=aa&foo[1][b]=bb")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["a"] = "a", ["b"] = "b" },
                        new Dictionary<string, object?> { ["a"] = "aa", ["b"] = "bb" }
                    }
                }
            );
    }

    [Fact]
    public void Decode_TransformsListsToMaps_DotNotation()
    {
        Qs.Decode("foo[0].baz=bar&fool.bad=baz", new DecodeOptions { AllowDots = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["baz"] = "bar" }
                    },
                    ["fool"] = new Dictionary<string, object?> { ["bad"] = "baz" }
                }
            );

        Qs.Decode("foo[0].baz=bar&fool.bad.boo=baz", new DecodeOptions { AllowDots = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["baz"] = "bar" }
                    },
                    ["fool"] = new Dictionary<string, object?>
                    {
                        ["bad"] = new Dictionary<string, object?> { ["boo"] = "baz" }
                    }
                }
            );

        Qs.Decode("foo[0][0].baz=bar&fool.bad=baz", new DecodeOptions { AllowDots = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new List<object?> { new Dictionary<string, object?> { ["baz"] = "bar" } }
                    },
                    ["fool"] = new Dictionary<string, object?> { ["bad"] = "baz" }
                }
            );

        Qs.Decode("foo[0].baz[0]=15&foo[0].bar=2", new DecodeOptions { AllowDots = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["baz"] = new List<object?> { "15" },
                            ["bar"] = "2"
                        }
                    }
                }
            );

        Qs.Decode(
                "foo[0].baz[0]=15&foo[0].baz[1]=16&foo[0].bar=2",
                new DecodeOptions { AllowDots = true }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["baz"] = new List<object?> { "15", "16" },
                            ["bar"] = "2"
                        }
                    }
                }
            );

        Qs.Decode("foo.bad=baz&foo[0]=bar", new DecodeOptions { AllowDots = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["bad"] = "baz", ["0"] = "bar" }
                }
            );

        Qs.Decode("foo.bad=baz&foo[]=bar", new DecodeOptions { AllowDots = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["bad"] = "baz", ["0"] = "bar" }
                }
            );

        Qs.Decode("foo[]=bar&foo.bad=baz", new DecodeOptions { AllowDots = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["0"] = "bar", ["bad"] = "baz" }
                }
            );

        Qs.Decode("foo.bad=baz&foo[]=bar&foo[]=foo", new DecodeOptions { AllowDots = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?>
                    {
                        ["bad"] = "baz",
                        ["0"] = "bar",
                        ["1"] = "foo"
                    }
                }
            );

        Qs.Decode(
                "foo[0].a=a&foo[0].b=b&foo[1].a=aa&foo[1].b=bb",
                new DecodeOptions { AllowDots = true }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["a"] = "a", ["b"] = "b" },
                        new Dictionary<string, object?> { ["a"] = "aa", ["b"] = "bb" }
                    }
                }
            );
    }

    [Fact]
    public void Decode_CorrectlyPrunesUndefinedValues_WhenConvertingListToMap()
    {
        Qs.Decode("a[2]=b&a[99999999]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["2"] = "b", ["99999999"] = "c" }
                }
            );
    }

    [Fact]
    public void Decode_SupportsMalformedUriCharacters()
    {
        Qs.Decode("{%:%}", new DecodeOptions { StrictNullHandling = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["{%:%}"] = null });

        Qs.Decode("{%:%}=")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["{%:%}"] = "" });

        Qs.Decode("foo=%:%}")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "%:%}" });
    }

    [Fact]
    public void Decode_DoesNotProduceEmptyKeys()
    {
        Qs.Decode("_r=1&")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["_r"] = "1" });
    }

    [Fact]
    public void Decode_ParsesListsOfMaps()
    {
        Qs.Decode("a[][b]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { new Dictionary<string, object?> { ["b"] = "c" } }
                }
            );

        Qs.Decode("a[0][b]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { new Dictionary<string, object?> { ["b"] = "c" } }
                }
            );
    }

    [Fact]
    public void Decode_AllowsEmptyStringsInLists()
    {
        Qs.Decode("a[]=b&a[]=&a[]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "", "c" }
                }
            );

        Qs.Decode(
                "a[0]=b&a[1]&a[2]=c&a[19]=",
                new DecodeOptions { StrictNullHandling = true, ListLimit = 20 }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", null, "c", "" }
                }
            );

        Qs.Decode(
                "a[]=b&a[]&a[]=c&a[]=",
                new DecodeOptions { StrictNullHandling = true, ListLimit = 0 }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["0"] = "b",
                        ["1"] = null,
                        ["2"] = "c",
                        ["3"] = ""
                    }
                }
            );

        Qs.Decode(
                "a[0]=b&a[1]=&a[2]=c&a[19]",
                new DecodeOptions { StrictNullHandling = true, ListLimit = 20 }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "", "c", null }
                }
            );

        Qs.Decode(
                "a[]=b&a[]=&a[]=c&a[]",
                new DecodeOptions { StrictNullHandling = true, ListLimit = 0 }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["0"] = "b",
                        ["1"] = "",
                        ["2"] = "c",
                        ["3"] = null
                    }
                }
            );

        Qs.Decode("a[]=&a[]=b&a[]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "", "b", "c" }
                }
            );
    }

    [Fact]
    public void Decode_CompactsSparseLists()
    {
        Qs.Decode("a[10]=1&a[2]=2", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "2", "1" }
                }
            );

        Qs.Decode("a[1][b][2][c]=1", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["b"] = new List<object?>
                            {
                                new Dictionary<string, object?> { ["c"] = "1" }
                            }
                        }
                    }
                }
            );

        Qs.Decode("a[1][2][3][c]=1", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        new List<object?>
                        {
                            new List<object?> { new Dictionary<string, object?> { ["c"] = "1" } }
                        }
                    }
                }
            );

        Qs.Decode("a[1][2][3][c][1]=1", new DecodeOptions { ListLimit = 20 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        new List<object?>
                        {
                            new List<object?>
                            {
                                new Dictionary<string, object?>
                                {
                                    ["c"] = new List<object?> { "1" }
                                }
                            }
                        }
                    }
                }
            );
    }

    [Fact]
    public void Decode_ParsesSemiParsedStrings()
    {
        Qs.Decode("a[b]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
                }
            );

        Qs.Decode("a[b]=c&a[d]=e")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c", ["d"] = "e" }
                }
            );
    }

    [Fact]
    public void Decode_ParsesBuffersCorrectly()
    {
        var b = "test"u8.ToArray();
        var input = new Dictionary<string, object?> { ["a"] = b };

        Qs.Decode(input).Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = b });
    }

    [Fact]
    public void Decode_ParsesJqueryParamStrings()
    {
        const string encoded =
            "filter%5B0%5D%5B%5D=int1&filter%5B0%5D%5B%5D=%3D&filter%5B0%5D%5B%5D=77&filter%5B%5D=and&filter%5B2%5D%5B%5D=int2&filter%5B2%5D%5B%5D=%3D&filter%5B2%5D%5B%5D=8";
        var expected = new Dictionary<string, object?>
        {
            ["filter"] = new List<object?>
            {
                new List<object?> { "int1", "=", "77" },
                "and",
                new List<object?> { "int2", "=", "8" }
            }
        };

        Qs.Decode(encoded).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Decode_ContinuesParsingWhenNoParentIsFound()
    {
        Qs.Decode("[]=&a=b")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["0"] = "", ["a"] = "b" });

        Qs.Decode("[]&a=b", new DecodeOptions { StrictNullHandling = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["0"] = null, ["a"] = "b" });

        Qs.Decode("[foo]=bar")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar" });
    }

    [Fact]
    public void Decode_DoesNotErrorWhenParsingVeryLongList()
    {
        var str = new StringBuilder("a[]=a");
        while (Encoding.UTF8.GetBytes(str.ToString()).Length < 128 * 1024)
        {
            str.Append('&');
            str.Append(str);
        }

        var act = () => Qs.Decode(str.ToString());
        act.Should().NotThrow();
    }

    [Fact]
    public void Decode_ParsesStringWithAlternativeStringDelimiter()
    {
        Qs.Decode("a=b;c=d", new DecodeOptions { Delimiter = new StringDelimiter(";") })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b", ["c"] = "d" });
    }

    [Fact]
    public void Decode_ParsesStringWithAlternativeRegexDelimiter()
    {
        Qs.Decode("a=b; c=d", new DecodeOptions { Delimiter = new RegexDelimiter("[;,] *") })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b", ["c"] = "d" });
    }

    [Fact]
    public void Decode_AllowsOverridingParameterLimit()
    {
        Qs.Decode("a=b&c=d", new DecodeOptions { ParameterLimit = 1 })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b" });
    }

    [Fact]
    public void Decode_AllowsSettingParameterLimitToMaxValue()
    {
        Qs.Decode("a=b&c=d", new DecodeOptions { ParameterLimit = int.MaxValue })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b", ["c"] = "d" });
    }

    [Fact]
    public void Decode_AllowsOverridingListLimit()
    {
        Qs.Decode("a[0]=b", new DecodeOptions { ListLimit = -1 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b" }
                }
            );

        Qs.Decode("a[0]=b", new DecodeOptions { ListLimit = 0 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b" }
                }
            );

        Qs.Decode("a[-1]=b", new DecodeOptions { ListLimit = -1 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["-1"] = "b" }
                }
            );

        Qs.Decode("a[-1]=b", new DecodeOptions { ListLimit = 0 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["-1"] = "b" }
                }
            );

        Qs.Decode("a[0]=b&a[1]=c", new DecodeOptions { ListLimit = -1 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["1"] = "c" }
                }
            );

        Qs.Decode("a[0]=b&a[1]=c", new DecodeOptions { ListLimit = 0 })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["1"] = "c" }
                }
            );
    }

    [Fact]
    public void Decode_AllowsDisablingListParsing()
    {
        Qs.Decode("a[0]=b&a[1]=c", new DecodeOptions { ParseLists = false })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["1"] = "c" }
                }
            );

        Qs.Decode("a[]=b", new DecodeOptions { ParseLists = false })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b" }
                }
            );
    }

    [Fact]
    public void Decode_AllowsForQueryStringPrefix()
    {
        Qs.Decode("?foo=bar", new DecodeOptions { IgnoreQueryPrefix = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar" });

        Qs.Decode("foo=bar", new DecodeOptions { IgnoreQueryPrefix = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar" });

        Qs.Decode("?foo=bar", new DecodeOptions { IgnoreQueryPrefix = false })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["?foo"] = "bar" });
    }

    [Fact]
    public void Decode_IgnoreQueryPrefixStripsOnlyASingleLeadingQuestionMark()
    {
        var options = new DecodeOptions { IgnoreQueryPrefix = true };

        Qs.Decode("??a=1", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["?a"] = "1" });

        Qs.Decode("??", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["?"] = "" });

        Qs.Decode("?a=1?2", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "1?2" });

        Qs.Decode("a=1?2", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "1?2" });

        Qs.Decode("?", options)
            .Should()
            .BeEmpty();
    }
}
