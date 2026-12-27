using System;
using System.Collections;
using System.Collections.Generic;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;
using InternalDecoder = QsNet.Internal.Decoder;


namespace QsNet.Tests;

public partial class DecodeTest
{
    [Fact]
    public void Decode_ThrowsArgumentException_WhenParameterLimitIsNotPositive()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            Qs.Decode("a=b&c=d", new DecodeOptions { ParameterLimit = 0 })
        );
        exception.Message.Should().Contain("Parameter limit must be positive");
    }

    [Fact]
    public void Decode_StrictDepthOverflowThrows()
    {
        var options = new DecodeOptions { Depth = 1, StrictDepth = true };
        Action act = () => Qs.Decode("a[b][c]=1", options);
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("Input depth exceeded depth option of 1 and strictDepth is true");
    }

    [Fact]
    public void SplitKeyIntoSegments_StrictDepthIgnoresTrailingText()
    {
        var segments = InternalDecoder.SplitKeyIntoSegments("a[b]c", false, 1, true);

        segments.Should().Equal("a", "[b]");
    }

    [Fact]
    public void SplitKeyIntoSegments_IgnoresTrailingTextWhenNotStrict()
    {
        var segments = InternalDecoder.SplitKeyIntoSegments("a[b]c", false, 2, false);

        segments.Should().Equal("a", "[b]");
    }

    [Fact]
    public void Decode_CharacterizesUnbalancedBracketKeysLikeQs6153()
    {
        var cases = new (string Query, DecodeOptions Options, Dictionary<string, object?> Expected)[]
        {
            ("a[bc=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["[bc"] = "v" }
            }),
            ("a[=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["["] = "v" }
            }),
            ("a[b][c=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new Dictionary<string, object?> { ["[c"] = "v" }
                }
            }),
            ("a[b]c[d=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new Dictionary<string, object?> { ["[d"] = "v" }
                }
            }),
            ("filters[customtags:Env: Prod=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["filters"] = new Dictionary<string, object?> { ["[customtags:Env: Prod"] = "v" }
            }),
            ("][a=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["]"] = new Dictionary<string, object?> { ["[a"] = "v" }
            }),
            ("a][b=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["a]"] = new Dictionary<string, object?> { ["[b"] = "v" }
            }),
            ("a[b[c=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["[b[c"] = "v" }
            }),
            ("a[b[c]=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["[b[c]"] = "v" }
            }),
            ("a[b][c[d=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new Dictionary<string, object?> { ["[c[d"] = "v" }
                }
            }),
            ("[abc=v", new DecodeOptions(), new Dictionary<string, object?> { ["[abc"] = "v" }),
            ("[[]b=v", new DecodeOptions(), new Dictionary<string, object?> { ["[[]b"] = "v" }),
            ("a[b]c[d]e[f=v", new DecodeOptions { Depth = 5 }, new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new Dictionary<string, object?>
                    {
                        ["d"] = new Dictionary<string, object?> { ["[f"] = "v" }
                    }
                }
            }),
            ("a[b]c[d]e[f=v", new DecodeOptions { Depth = 1 }, new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new Dictionary<string, object?> { ["[d]e[f"] = "v" }
                }
            }),
            ("a[bc=v", new DecodeOptions { Depth = 0 }, new Dictionary<string, object?> { ["a[bc"] = "v" }),
            ("a.b[c=v", new DecodeOptions { AllowDots = true }, new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new Dictionary<string, object?> { ["[c"] = "v" }
                }
            }),
            ("a]b=v", new DecodeOptions(), new Dictionary<string, object?> { ["a]b"] = "v" }),
            ("a[b]extra=v", new DecodeOptions(), new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "v" }
            })
        };

        foreach (var (query, options, expected) in cases)
            Qs.Decode(query, options).Should().BeEquivalentTo(expected, because: query);
    }

    [Fact]
    public void Decode_CopiesHashtableValueIntoStringKeyedDictionary()
    {
        var hashtable = new Hashtable { ["inner"] = "value" };
        var result = Qs.Decode(new Dictionary<string, object?> { ["root"] = hashtable });

        result.Should().ContainKey("root");
        result["root"].Should().BeOfType<Dictionary<string, object?>>()
            .Which.Should().ContainKey("inner").WhoseValue.Should().Be("value");
        hashtable.Count.Should().Be(1);
    }

    [Fact]
    public void ShouldReturnNullForNullOrEmptyKey()
    {
        InternalDecoder.ParseKeys(null, "x", new DecodeOptions(), true).Should().BeNull();
        InternalDecoder.ParseKeys(string.Empty, "x", new DecodeOptions(), true).Should().BeNull();
    }

    [Fact]
    public void ShouldSkipEmptyKeysWhenDecodingMapInput()
    {
        var input = new Dictionary<string, object?>
        {
            [""] = "ignored",
            ["a"] = "1"
        };

        Qs.Decode(input).Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = "1" }
        );
    }

    [Fact]
    public void ShouldSkipNullKeyInEnumerableInput()
    {
        var input = new[]
        {
            new KeyValuePair<string?, object?>(null, "ignored"),
            new KeyValuePair<string?, object?>("a", "1")
        };

        Qs.Decode(input).Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["a"] = "1" }
        );
    }

    [Fact]
    public void ShouldCombineDuplicateKeysIntoList()
    {
        var input = new[]
        {
            new KeyValuePair<string?, object?>("a", "1"),
            new KeyValuePair<string?, object?>("a", "2")
        };

        var result = Qs.Decode(input, new DecodeOptions { Duplicates = Duplicates.Combine });

        result.Should().BeEquivalentTo(
            new Dictionary<string, object?>
            {
                ["a"] = new List<object?> { "1", "2" }
            }
        );
    }

    [Fact]
    public void ShouldThrowWhenDuplicateEnumerableKeysExceedListLimit()
    {
        var input = new[]
        {
            new KeyValuePair<string?, object?>("a", "1"),
            new KeyValuePair<string?, object?>("a", "2"),
            new KeyValuePair<string?, object?>("a", "3"),
            new KeyValuePair<string?, object?>("a", "4")
        };

        var options = new DecodeOptions
        {
            Duplicates = Duplicates.Combine,
            ListLimit = 3,
            ThrowOnLimitExceeded = true
        };

        Action act = () => Qs.Decode(input, options);
        act.Should().Throw<InvalidOperationException>().WithMessage("*List limit exceeded*");
    }

    [Fact]
    public void ShouldKeepFirstValueForDuplicatesWhenFirstOption()
    {
        var input = new[]
        {
            new KeyValuePair<string?, object?>("a", "1"),
            new KeyValuePair<string?, object?>("a", "2")
        };

        var result = Qs.Decode(input, new DecodeOptions { Duplicates = Duplicates.First });

        result.Should().BeEquivalentTo(
            new Dictionary<string, object?>
            {
                ["a"] = "1"
            }
        );
    }

    [Fact]
    public void ShouldUseLastValueForDuplicatesWhenLastOption()
    {
        var input = new[]
        {
            new KeyValuePair<string?, object?>("a", "1"),
            new KeyValuePair<string?, object?>("a", "2")
        };

        var result = Qs.Decode(input, new DecodeOptions { Duplicates = Duplicates.Last });

        result.Should().BeEquivalentTo(
            new Dictionary<string, object?>
            {
                ["a"] = "2"
            }
        );
    }

    [Fact]
    public void ShouldCombineValuesForNormalizedEnumerableKeyCollisions()
    {
        var input = new[]
        {
            new KeyValuePair<string?, object?>("a.b", "1"),
            new KeyValuePair<string?, object?>("a[b]", "2")
        };

        var result = Qs.Decode(input, new DecodeOptions { AllowDots = true, Duplicates = Duplicates.Combine });

        result.Should().BeEquivalentTo(
            new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new List<object?> { "1", "2" }
                }
            }
        );
    }

    [Fact]
    public void ShouldKeepFirstValueForNormalizedEnumerableKeyCollisionsWhenFirstOption()
    {
        var input = new[]
        {
            new KeyValuePair<string?, object?>("a.b", "1"),
            new KeyValuePair<string?, object?>("a[b]", "2")
        };

        var options = new DecodeOptions { AllowDots = true, Duplicates = Duplicates.First };
        var expected = Qs.Decode("a.b=1&a[b]=2", options);
        var actual = Qs.Decode(input, options);

        actual.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void ShouldUseLastValueForNormalizedEnumerableKeyCollisionsWhenLastOption()
    {
        var input = new[]
        {
            new KeyValuePair<string?, object?>("a.b", "1"),
            new KeyValuePair<string?, object?>("a[b]", "2")
        };

        var options = new DecodeOptions { AllowDots = true, Duplicates = Duplicates.Last };
        var expected = Qs.Decode("a.b=1&a[b]=2", options);
        var actual = Qs.Decode(input, options);

        actual.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void ShouldDecodePercentEncodedDotInsideBracketedEnumerableKeys()
    {
        var input = new[]
        {
            new KeyValuePair<string?, object?>("a[%2E]", "x")
        };

        var result = Qs.Decode(input, new DecodeOptions
        {
            AllowDots = true,
            DecodeDotInKeys = true
        });

        result.Should().BeEquivalentTo(
            new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["."] = "x" }
            }
        );
    }

    [Fact]
    public void EnumerableInput_DoubleDots_AllowDotsTrue_MatchesQueryStringDecode()
    {
        var enumerableInput = new[]
        {
            new KeyValuePair<string?, object?>("a..b", "x")
        };

        var expected = Qs.Decode("a..b=x", new DecodeOptions { AllowDots = true });
        var actual = Qs.Decode(enumerableInput, new DecodeOptions { AllowDots = true });

        actual.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void GenericDictionaryInput_DoubleDots_AllowDotsTrue_MatchesQueryStringDecode()
    {
        var mapInput = new Dictionary<string, object?> { ["a..b"] = "x" };

        var expected = Qs.Decode("a..b=x", new DecodeOptions { AllowDots = true });
        var actual = Qs.Decode(mapInput, new DecodeOptions { AllowDots = true });

        actual.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void ShouldMaterializeNonListEnumerableValuesWhenDecodingMapInput()
    {
        static IEnumerable DeferredValues()
        {
            yield return "x";
            yield return new Hashtable { ["nested"] = "y" };
        }

        var input = new Dictionary<string, object?>
        {
            ["set"] = new HashSet<object?> { "a", "b" },
            ["seq"] = DeferredValues()
        };

        var decoded = Qs.Decode(input);

        decoded["set"]
            .Should()
            .BeOfType<List<object?>>()
            .Which.Should().BeEquivalentTo(new object?[] { "a", "b" });
        var seq = decoded["seq"].Should().BeOfType<List<object?>>().Which;
        seq.Should().HaveCount(2);
        seq[0].Should().Be("x");
        seq[1].Should()
            .BeOfType<Dictionary<string, object?>>()
            .Which.Should().Contain(new KeyValuePair<string, object?>("nested", "y"));
    }

    [Fact]
    public void ShouldMaterializeNestedNonListEnumerableValuesWhenDecodingGenericMapInput()
    {
        static IEnumerable DeferredValues()
        {
            yield return "x";
            yield return "y";
        }

        var input = new Dictionary<string, object?>
        {
            ["outer"] = new Dictionary<string, object?>
            {
                ["seq"] = DeferredValues()
            }
        };

        var decoded = Qs.Decode(input);
        var outer = decoded["outer"].Should().BeOfType<Dictionary<string, object?>>().Which;
        outer["seq"].Should().BeOfType<List<object?>>().Which.Should().Equal("x", "y");
    }

    [Fact]
    public void ShouldUseDefaultOptionsWhenParsingQueryStringValues()
    {
        InternalDecoder.ParseQueryStringValues("a=b")
            .Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b" });
    }

    [Fact]
    public void Decode_NestedListHandling_InParseObjectMethod()
    {
        // This test targets nested list handling in the parseObject method
        // We need to create a scenario where value is a List and parentKey exists in the list

        // First, create a list with a nested list at index 0
        var list = new List<object?> { new List<object?> { "nested" } };

        // Convert to a query string
        var queryString = Qs.Encode(new Dictionary<string, object?> { ["a"] = list });

        // Now decode it back, which should exercise the code path we're targeting
        var result = Qs.Decode(queryString);

        // Verify the result
        var expected = new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { new List<object?> { "nested" } }
        };
        result.Should().BeEquivalentTo(expected);

        // Try another approach with a more complex structure
        // This creates a query string like 'a[0][0]=value'
        var result2 = Qs.Decode("a[0][0]=value", new DecodeOptions { Depth = 5 });

        // This should create a nested list structure
        var expected2 = new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { new List<object?> { "value" } }
        };
        result2.Should().BeEquivalentTo(expected2);

        // Try a more complex approach that should trigger the specific code path
        // First, create a query string that will create a list with a nested list
        const string queryString3 = "a[0][]=first&a[0][]=second";

        // Now decode it, which should create a list with a nested list
        var result3 = Qs.Decode(queryString3);

        // Verify the result
        var expected3 = new Dictionary<string, object?>
        {
            ["a"] = new List<object?>
            {
                new List<object?> { "first", "second" }
            }
        };
        result3.Should().BeEquivalentTo(expected3);

        // Now try to add to the existing list
        const string queryString4 = "a[0][2]=third";

        // Decode it with the existing result as the input
        var result4 = Qs.Decode(queryString4);

        // Verify the result
        var expected4 = new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { new List<object?> { "third" } }
        };
        result4.Should().BeEquivalentTo(expected4);
    }

    [Fact]
    public void Decode_ThrowsArgumentException_IfInputIsNotStringOrMap()
    {
        Assert.Throws<ArgumentException>(() => Qs.Decode(123));
    }

    [Fact]
    public void Decode_ParsesSimpleString()
    {
        Qs.Decode("0=foo").Should().BeEquivalentTo(new Dictionary<string, object?> { ["0"] = "foo" });

        Qs.Decode("foo=c++")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "c  " });

        Qs.Decode("a[>=]=23")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { [">="] = "23" }
                }
            );

        Qs.Decode("a[<=>]==23")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["<=>"] = "=23" }
                }
            );

        Qs.Decode("a[==]=23")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["=="] = "23" }
                }
            );

        Qs.Decode("foo", new DecodeOptions { StrictNullHandling = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = null });

        Qs.Decode("foo").Should().BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "" });

        Qs.Decode("foo=").Should().BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "" });

        Qs.Decode("foo=bar")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar" });

        Qs.Decode(" foo = bar = baz ")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { [" foo "] = " bar = baz " });

        Qs.Decode("foo=bar=baz")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar=baz" });

        Qs.Decode("foo=bar&bar=baz")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar", ["bar"] = "baz" });

        Qs.Decode("foo2=bar2&baz2=")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo2"] = "bar2", ["baz2"] = "" });

        Qs.Decode("foo=bar&baz", new DecodeOptions { StrictNullHandling = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar", ["baz"] = null });

        Qs.Decode("foo=bar&baz")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar", ["baz"] = "" });

        Qs.Decode("cht=p3&chd=t:60,40&chs=250x100&chl=Hello|World")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["cht"] = "p3",
                    ["chd"] = "t:60,40",
                    ["chs"] = "250x100",
                    ["chl"] = "Hello|World"
                }
            );
    }

    [Fact]
    public void Should_Handle_Comma_Option_False()
    {
        Qs.Decode("a[]=b&a[]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a[0]=b&a[1]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

        Qs.Decode("a=b,c")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b,c" });

        Qs.Decode("a=b&a=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );
    }

    [Fact]
    public void Should_Handle_Comma_Option_True()
    {
        var options = new DecodeOptions { Comma = true };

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
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "b", "c" }
                }
            );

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
    public void Should_Throw_When_Comma_List_Limit_Exceeded()
    {
        var options = new DecodeOptions
        {
            Comma = true,
            ThrowOnLimitExceeded = true,
            ListLimit = 3
        };

        var action = () => Qs.Decode("a=b,c,d,e,f", options);

        action
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only 3 elements allowed in a list.");
    }

    [Fact]
    public void Should_Allow_Enabling_Dot_Notation()
    {
        Qs.Decode("a.b=c")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a.b"] = "c" });

        var options = new DecodeOptions { AllowDots = true };

        Qs.Decode("a.b=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
                }
            );
    }

    [Fact]
    public void Decode_DotKeys_Correctly()
    {
        Qs.Decode(
                "name%252Eobj.first=John&name%252Eobj.last=Doe",
                new DecodeOptions { AllowDots = false, DecodeDotInKeys = false }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name%2Eobj.first"] = "John",
                    ["name%2Eobj.last"] = "Doe"
                }
            );

        Qs.Decode(
                "name.obj.first=John&name.obj.last=Doe",
                new DecodeOptions { AllowDots = true, DecodeDotInKeys = false }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name"] = new Dictionary<string, object?>
                    {
                        ["obj"] = new Dictionary<string, object?>
                        {
                            ["first"] = "John",
                            ["last"] = "Doe"
                        }
                    }
                }
            );

        Qs.Decode(
                "name%252Eobj.first=John&name%252Eobj.last=Doe",
                new DecodeOptions { AllowDots = true, DecodeDotInKeys = false }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name%2Eobj"] = new Dictionary<string, object?>
                    {
                        ["first"] = "John",
                        ["last"] = "Doe"
                    }
                }
            );

        Qs.Decode(
                "name%252Eobj.first=John&name%252Eobj.last=Doe",
                new DecodeOptions { AllowDots = true, DecodeDotInKeys = true }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name.obj"] = new Dictionary<string, object?>
                    {
                        ["first"] = "John",
                        ["last"] = "Doe"
                    }
                }
            );

        Qs.Decode(
                "name%252Eobj%252Esubobject.first%252Egodly%252Ename=John&name%252Eobj%252Esubobject.last=Doe",
                new DecodeOptions { AllowDots = false, DecodeDotInKeys = false }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name%2Eobj%2Esubobject.first%2Egodly%2Ename"] = "John",
                    ["name%2Eobj%2Esubobject.last"] = "Doe"
                }
            );

        Qs.Decode(
                "name.obj.subobject.first.godly.name=John&name.obj.subobject.last=Doe",
                new DecodeOptions { AllowDots = true, DecodeDotInKeys = false }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name"] = new Dictionary<string, object?>
                    {
                        ["obj"] = new Dictionary<string, object?>
                        {
                            ["subobject"] = new Dictionary<string, object?>
                            {
                                ["first"] = new Dictionary<string, object?>
                                {
                                    ["godly"] = new Dictionary<string, object?>
                                    {
                                        ["name"] = "John"
                                    }
                                },
                                ["last"] = "Doe"
                            }
                        }
                    }
                }
            );

        Qs.Decode(
                "name%252Eobj%252Esubobject.first%252Egodly%252Ename=John&name%252Eobj%252Esubobject.last=Doe",
                new DecodeOptions { AllowDots = true, DecodeDotInKeys = true }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name.obj.subobject"] = new Dictionary<string, object?>
                    {
                        ["first.godly.name"] = "John",
                        ["last"] = "Doe"
                    }
                }
            );

        Qs.Decode("name%252Eobj.first=John&name%252Eobj.last=Doe")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name%2Eobj.first"] = "John",
                    ["name%2Eobj.last"] = "Doe"
                }
            );

        Qs.Decode(
                "name%252Eobj.first=John&name%252Eobj.last=Doe",
                new DecodeOptions { DecodeDotInKeys = false }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name%2Eobj.first"] = "John",
                    ["name%2Eobj.last"] = "Doe"
                }
            );

        Qs.Decode(
                "name%252Eobj.first=John&name%252Eobj.last=Doe",
                new DecodeOptions { DecodeDotInKeys = true }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["name.obj"] = new Dictionary<string, object?>
                    {
                        ["first"] = "John",
                        ["last"] = "Doe"
                    }
                }
            );
    }
}
