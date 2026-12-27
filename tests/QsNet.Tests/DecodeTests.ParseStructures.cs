using System.Collections.Generic;
using FluentAssertions;
using QsNet.Models;
using Xunit;


namespace QsNet.Tests;

public partial class DecodeTest
{
    [Fact]
    public void ShouldHandleArraysOnTheSameKey()
    {
        var options = new DecodeOptions();

        Qs.Decode("a[]=b&a[]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[0]=b&a[1]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a=b,c", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b,c" });

        Qs.Decode("a=b&a=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );
    }

    [Fact]
    public void ShouldAllowDotNotation()
    {
        var options = new DecodeOptions();
        var optionsAllowDots = new DecodeOptions { AllowDots = true };

        Qs.Decode("a.b=c", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a.b"] = "c" });

        Qs.Decode("a.b=c", optionsAllowDots)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
                }
            );
    }

    [Fact]
    public void ShouldHandleDepthParsing()
    {
        var options = new DecodeOptions();
        var optionsDepth1 = new DecodeOptions { Depth = 1 };
        var optionsDepth0 = new DecodeOptions { Depth = 0 };

        Qs.Decode("a[b]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
                }
            );

        Qs.Decode("a[b][c]=d", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["b"] = new Dictionary<string, object?> { ["c"] = "d" }
                    }
                }
            );

        Qs.Decode("a[b][c][d][e][f][g][h]=i", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["b"] = new Dictionary<string, object?>
                        {
                            ["c"] = new Dictionary<string, object?>
                            {
                                ["d"] = new Dictionary<string, object?>
                                {
                                    ["e"] = new Dictionary<string, object?>
                                    {
                                        ["f"] = new Dictionary<string, object?>
                                        {
                                            ["[g][h]"] = "i"
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            );

        Qs.Decode("a[b][c]=d", optionsDepth1)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["b"] = new Dictionary<string, object?> { ["[c]"] = "d" }
                    }
                }
            );

        Qs.Decode("a[b][c][d]=e", optionsDepth1)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["b"] = new Dictionary<string, object?> { ["[c][d]"] = "e" }
                    }
                }
            );

        Qs.Decode("a[0]=b&a[1]=c", optionsDepth0)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a[0]"] = "b", ["a[1]"] = "c" });

        Qs.Decode("a[0][0]=b&a[0][1]=c&a[1]=d&e=2", optionsDepth0)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a[0][0]"] = "b",
                    ["a[0][1]"] = "c",
                    ["a[1]"] = "d",
                    ["e"] = "2"
                }
            );
    }

    [Fact]
    public void ShouldParseAnExplicitArray()
    {
        var options = new DecodeOptions();

        Qs.Decode("a[]=b", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "b" } });

        Qs.Decode("a[]=b&a[]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[]=b&a[]=c&a[]=d", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c", "d" }
                }
            );
    }

    [Fact]
    public void ShouldParseAMixOfSimpleAndExplicitArrays()
    {
        var options = new DecodeOptions();
        var options20 = new DecodeOptions { ListLimit = 20 };
        var options0 = new DecodeOptions { ListLimit = 0 };

        Qs.Decode("a=b&a[]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[]=b&a=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[0]=b&a=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a=b&a[0]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[1]=b&a=c", options20)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[]=b&a=c", options0)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["1"] = "c" }
                }
            );

        Qs.Decode("a=b&a[1]=c", options20)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a=b&a[]=c", options0)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["1"] = "c" }
                }
            );
    }

    [Fact]
    public void ShouldParseANestedArray()
    {
        var options = new DecodeOptions();

        Qs.Decode("a[b][]=c&a[b][]=d", options)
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

        Qs.Decode("a[>=]=25", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { [">="] = "25" }
                }
            );
    }

    [Fact]
    public void ShouldAllowSpecifyingArrayIndices()
    {
        var options = new DecodeOptions();
        var options20 = new DecodeOptions { ListLimit = 20 };
        var options0 = new DecodeOptions { ListLimit = 0 };

        Qs.Decode("a[1]=c&a[0]=b&a[2]=d", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c", "d" }
                }
            );

        Qs.Decode("a[1]=c&a[0]=b", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[1]=c", options20)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });

        Qs.Decode("a[1]=c", options0)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["1"] = "c" }
                }
            );

        Qs.Decode("a[1]=c", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });
    }

    [Fact]
    public void ShouldLimitSpecificArrayIndicesToListLimit()
    {
        var options = new DecodeOptions();
        var options20 = new DecodeOptions { ListLimit = 20 };

        Qs.Decode("a[19]=a", options20)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "a" } });

        Qs.Decode("a[20]=a", options20)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["20"] = "a" }
                }
            );

        Qs.Decode("a[19]=a", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "a" } });

        Qs.Decode("a[20]=a", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["20"] = "a" }
                }
            );
    }

    [Fact]
    public void ShouldSupportKeysThatBeginWithANumber()
    {
        var options = new DecodeOptions();

        Qs.Decode("a[12b]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["12b"] = "c" }
                }
            );
    }

    [Fact]
    public void ShouldSupportEncodedEqualSigns()
    {
        var options = new DecodeOptions();

        Qs.Decode("he%3Dllo=th%3Dere", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["he=llo"] = "th=ere" });
    }

    [Fact]
    public void ShouldHandleUrlEncodedStrings()
    {
        var options = new DecodeOptions();

        Qs.Decode("a[b%20c]=d", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b c"] = "d" }
                }
            );

        Qs.Decode("a[b]=c%20d", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c d" }
                }
            );
    }

    [Fact]
    public void ShouldAllowBracketsInTheValue()
    {
        var options = new DecodeOptions();

        Qs.Decode("pets=[\"tobi\"]", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["pets"] = "[\"tobi\"]" });

        Qs.Decode("operators=[\">=\", \"<=\"]", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["operators"] = "[\">=\", \"<=\"]" });
    }

    [Fact]
    public void ShouldAllowEmptyValues()
    {
        var options = new DecodeOptions();

        Qs.Decode("", options).Should().BeEquivalentTo(new Dictionary<string, object?>());

        Qs.Decode(null, options).Should().BeEquivalentTo(new Dictionary<string, object?>());
    }

    [Fact]
    public void ShouldTransformArraysToObjects()
    {
        var options = new DecodeOptions();

        Qs.Decode("foo[0]=bar&foo[bad]=baz", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["0"] = "bar", ["bad"] = "baz" }
                }
            );

        Qs.Decode("foo[bad]=baz&foo[0]=bar", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["bad"] = "baz", ["0"] = "bar" }
                }
            );

        Qs.Decode("foo[bad]=baz&foo[]=bar", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["bad"] = "baz", ["0"] = "bar" }
                }
            );

        Qs.Decode("foo[]=bar&foo[bad]=baz", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["0"] = "bar", ["bad"] = "baz" }
                }
            );

        Qs.Decode("foo[bad]=baz&foo[]=bar&foo[]=foo", options)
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

        Qs.Decode("foo[0][a]=a&foo[0][b]=b&foo[1][a]=aa&foo[1][b]=bb", options)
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
    public void ShouldTransformArraysToObjectsWithDotNotation()
    {
        var optionsAllowDots = new DecodeOptions { AllowDots = true };

        Qs.Decode("foo[0].baz=bar&fool.bad=baz", optionsAllowDots)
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

        Qs.Decode("foo[0].baz=bar&fool.bad.boo=baz", optionsAllowDots)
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

        Qs.Decode("foo[0][0].baz=bar&fool.bad=baz", optionsAllowDots)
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

        Qs.Decode("foo[0].baz[0]=15&foo[0].bar=2", optionsAllowDots)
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

        Qs.Decode("foo[0].baz[0]=15&foo[0].baz[1]=16&foo[0].bar=2", optionsAllowDots)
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

        Qs.Decode("foo.bad=baz&foo[0]=bar", optionsAllowDots)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["bad"] = "baz", ["0"] = "bar" }
                }
            );

        Qs.Decode("foo.bad=baz&foo[]=bar", optionsAllowDots)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["bad"] = "baz", ["0"] = "bar" }
                }
            );

        Qs.Decode("foo[]=bar&foo.bad=baz", optionsAllowDots)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?> { ["0"] = "bar", ["bad"] = "baz" }
                }
            );

        Qs.Decode("foo.bad=baz&foo[]=bar&foo[]=foo", optionsAllowDots)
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

        Qs.Decode("foo[0].a=a&foo[0].b=b&foo[1].a=aa&foo[1].b=bb", optionsAllowDots)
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
    public void ShouldCorrectlyPruneUndefinedValues()
    {
        var options = new DecodeOptions();

        Qs.Decode("a[2]=b&a[99999999]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["2"] = "b", ["99999999"] = "c" }
                }
            );
    }

    [Fact]
    public void ShouldSupportMalformedUriCharacters()
    {
        var options = new DecodeOptions();
        var optionsStrictNullHandling = new DecodeOptions { StrictNullHandling = true };

        Qs.Decode("{%:%}", optionsStrictNullHandling)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["{%:%}"] = null });

        Qs.Decode("{%:%}=", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["{%:%}"] = "" });

        Qs.Decode("foo=%:%}", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "%:%}" });
    }

    [Fact]
    public void ShouldNotProduceEmptyKeys()
    {
        var options = new DecodeOptions();

        Qs.Decode("_r=1&", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["_r"] = "1" });
    }

    [Fact]
    public void ShouldParseArraysOfObjects()
    {
        var options = new DecodeOptions();

        Qs.Decode("a[][b]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { new Dictionary<string, object?> { ["b"] = "c" } }
                }
            );

        Qs.Decode("a[0][b]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { new Dictionary<string, object?> { ["b"] = "c" } }
                }
            );
    }

    [Fact]
    public void ShouldAllowForEmptyStringsInArrays()
    {
        var options = new DecodeOptions();
        var optionsStrictNullHandling20 = new DecodeOptions
        {
            StrictNullHandling = true,
            ListLimit = 20
        };
        var optionsStrictNullHandling0 = new DecodeOptions
        {
            StrictNullHandling = true,
            ListLimit = 0
        };

        Qs.Decode("a[]=b&a[]=&a[]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "", "c" }
                }
            );

        Qs.Decode("a[0]=b&a[1]&a[2]=c&a[19]=", optionsStrictNullHandling20)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", null, "c", "" }
                }
            );

        Qs.Decode("a[]=b&a[]&a[]=c&a[]=", optionsStrictNullHandling0)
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

        Qs.Decode("a[0]=b&a[1]=&a[2]=c&a[19]", optionsStrictNullHandling20)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "", "c", null }
                }
            );

        Qs.Decode("a[]=b&a[]=&a[]=c&a[]", optionsStrictNullHandling0)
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

        Qs.Decode("a[]=&a[]=b&a[]=c", optionsStrictNullHandling0)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["0"] = "",
                        ["1"] = "b",
                        ["2"] = "c"
                    }
                }
            );
    }

    [Fact]
    public void ShouldCompactSparseArrays()
    {
        var options = new DecodeOptions { ListLimit = 20 };

        Qs.Decode("a[10]=1&a[2]=2", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "2", "1" }
                }
            );

        Qs.Decode("a[1][b][2][c]=1", options)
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

        Qs.Decode("a[1][2][3][c]=1", options)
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

        Qs.Decode("a[1][2][3][c][1]=1", options)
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
    public void ShouldParseSparseArrays()
    {
        var optionsAllowSparse = new DecodeOptions { AllowSparseLists = true };

        Qs.Decode("a[4]=1&a[1]=2", optionsAllowSparse)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { null, "2", null, null, "1" }
                }
            );

        Qs.Decode("a[1][b][2][c]=1", optionsAllowSparse)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        null,
                        new Dictionary<string, object?>
                        {
                            ["b"] = new List<object?>
                            {
                                null,
                                null,
                                new Dictionary<string, object?> { ["c"] = "1" }
                            }
                        }
                    }
                }
            );

        Qs.Decode("a[1][2][3][c]=1", optionsAllowSparse)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        null,
                        new List<object?>
                        {
                            null,
                            null,
                            new List<object?>
                            {
                                null,
                                null,
                                null,
                                new Dictionary<string, object?> { ["c"] = "1" }
                            }
                        }
                    }
                }
            );

        Qs.Decode("a[1][2][3][c][1]=1", optionsAllowSparse)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        null,
                        new List<object?>
                        {
                            null,
                            null,
                            new List<object?>
                            {
                                null,
                                null,
                                null,
                                new Dictionary<string, object?>
                                {
                                    ["c"] = new List<object?> { null, "1" }
                                }
                            }
                        }
                    }
                }
            );
    }
}
