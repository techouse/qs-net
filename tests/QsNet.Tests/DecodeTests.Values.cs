using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;


namespace QsNet.Tests;

public partial class DecodeTest
{
    [Fact]
    public void Decode_ParsesMap()
    {
        var input = new Dictionary<string, object?>
        {
            ["user[name]"] = new Dictionary<string, object?> { ["pop[bob]"] = 3 },
            ["user[email]"] = null
        };

        var expected = new Dictionary<string, object?>
        {
            ["user"] = new Dictionary<string, object?>
            {
                ["name"] = new Dictionary<string, object?> { ["pop[bob]"] = 3 },
                ["email"] = null
            }
        };

        Qs.Decode(input).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Decode_ParsesStringWithCommaAsListDivider()
    {
        Qs.Decode("foo=bar,tee", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "bar", "tee" }
                }
            );

        Qs.Decode("foo[bar]=coffee,tee", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new Dictionary<string, object?>
                    {
                        ["bar"] = new List<object?> { "coffee", "tee" }
                    }
                }
            );

        Qs.Decode("foo=", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "" });

        Qs.Decode("foo", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "" });

        Qs.Decode("foo", new DecodeOptions { Comma = true, StrictNullHandling = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = null });

        Qs.Decode("a[0]=c")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });

        Qs.Decode("a[]=c")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });

        Qs.Decode("a[]=c", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });

        Qs.Decode("a[0]=c&a[1]=d")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "c", "d" }
                }
            );

        Qs.Decode("a[]=c&a[]=d")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "c", "d" }
                }
            );

        Qs.Decode("a=c,d", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "c", "d" }
                }
            );
    }

    [Fact]
    public void Decode_ParsesValuesWithCommaAsListDivider()
    {
        var input1 = new Dictionary<string, object?> { ["foo"] = "bar,tee" };
        Qs.Decode(input1, new DecodeOptions { Comma = false })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar,tee" });

        var input2 = new Dictionary<string, object?> { ["foo"] = "bar,tee" };
        Qs.Decode(input2, new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "bar", "tee" }
                }
            );
    }

    [Fact]
    public void Decode_UseNumberDecoderParsesStringThatHasOneNumberWithCommaOptionEnabled()
    {
        var options = new DecodeOptions { Comma = true, Decoder = NumberDecoder };

        Qs.Decode("foo=1", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "1" });

        Qs.Decode("foo=0", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "0" });

        Qs.Decode("foo=1", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = 1 });

        Qs.Decode("foo=0", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = 0 });

        return;

        object? NumberDecoder(string? str, Encoding? charset)
        {
            if (int.TryParse(str, out var number))
                return number;
            return Utils.Decode(str, charset);
        }
    }

    [Fact]
    public void Decode_ParsesBracketsHoldsListOfListsWhenHavingTwoPartsOfStringsWithCommaAsListDivider()
    {
        Qs.Decode("foo[]=1,2,3&foo[]=4,5,6", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new List<object?> { "1", "2", "3" },
                        new List<object?> { "4", "5", "6" }
                    }
                }
            );

        Qs.Decode("foo[]=1,2,3&foo[]=", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new List<object?> { "1", "2", "3" },
                        ""
                    }
                }
            );

        Qs.Decode("foo[]=1,2,3&foo[]=,", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new List<object?> { "1", "2", "3" },
                        new List<object?> { "", "" }
                    }
                }
            );

        Qs.Decode("foo[]=1,2,3&foo[]=a", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?>
                    {
                        new List<object?> { "1", "2", "3" },
                        "a"
                    }
                }
            );
    }

    [Fact]
    public void Decode_ParsesCommaDelimitedListWhileHavingPercentEncodedCommaTreatedAsNormalText()
    {
        Qs.Decode("foo=a%2Cb", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "a,b" });

        Qs.Decode("foo=a%2C%20b,d", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "a, b", "d" }
                }
            );

        Qs.Decode("foo=a%2C%20b,c%2C%20d", new DecodeOptions { Comma = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "a, b", "c, d" }
                }
            );
    }

    [Fact]
    public void Decode_ParsesMapInDotNotation()
    {
        var input = new Dictionary<string, object?>
        {
            ["user.name"] = new Dictionary<string, object?> { ["pop[bob]"] = 3 },
            ["user.email."] = null
        };

        var expected = new Dictionary<string, object?>
        {
            ["user"] = new Dictionary<string, object?>
            {
                ["name"] = new Dictionary<string, object?> { ["pop[bob]"] = 3 },
                ["email"] = null
            }
        };

        Qs.Decode(input, new DecodeOptions { AllowDots = true }).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Decode_ParsesMapAndNotChildValues()
    {
        var input = new Dictionary<string, object?>
        {
            ["user[name]"] = new Dictionary<string, object?>
            {
                ["pop[bob]"] = new Dictionary<string, object?> { ["test"] = 3 }
            },
            ["user[email]"] = null
        };

        var expected = new Dictionary<string, object?>
        {
            ["user"] = new Dictionary<string, object?>
            {
                ["name"] = new Dictionary<string, object?>
                {
                    ["pop[bob]"] = new Dictionary<string, object?> { ["test"] = 3 }
                },
                ["email"] = null
            }
        };

        Qs.Decode(input).Should().BeEquivalentTo(expected);
    }

    /// FIXME: This test is currently disabled because it causes a stack overflow.
    [Fact]
    public void Decode_DoesNotCrashWhenParsingCircularReferences()
    {
        var a = new Dictionary<string, object?>();
        a["b"] = a;

        Dictionary<string, object?> parsed = null!;

        var action = () =>
        {
            var input = new Dictionary<string, object?> { ["foo[bar]"] = "baz", ["foo[baz]"] = a };
            parsed = Qs.Decode(input);
        };

        action.Should().NotThrow();

        parsed.Should().ContainKey("foo");

        var fooValue = parsed["foo"].Should().BeOfType<Dictionary<string, object?>>().Subject;
        fooValue.Should().ContainKey("bar");
        fooValue.Should().ContainKey("baz");
        fooValue["bar"].Should().Be("baz");
        // Like qs 6.17.1, the input is copied: the cycle survives in the copy and the input is untouched.
        var baz = fooValue["baz"].Should().BeAssignableTo<IDictionary>().Subject;
        baz.Should().NotBeSameAs(a);
        baz["b"].Should().BeSameAs(baz);
        a.Should().ContainSingle().Which.Value.Should().BeSameAs(a);
    }

    [Fact]
    public void Decode_DoesNotCrashOrTimeOutWhenParsingDeepMaps()
    {
        const int depth = 5000;

        var str = new StringBuilder("foo");
        for (var i = 0; i < depth; i++)
            str.Append("[p]");

        str.Append("=bar");

        Dictionary<string, object?> parsed = null!;

        var action = void () =>
            parsed = Qs.Decode(str.ToString(), new DecodeOptions { Depth = depth });

        action.Should().NotThrow();

        parsed.Should().ContainKey("foo");

        var actualDepth = 0;
        var reference = parsed["foo"];
        while (reference is Dictionary<string, object?> dict && dict.ContainsKey("p"))
        {
            reference = dict["p"];
            actualDepth++;
        }

        actualDepth.Should().Be(depth);
    }

    [Fact]
    public void Decode_DoesNotCrashWhenMergingVeryDeepKeys()
    {
        const int depth = 12000;

        var path = new StringBuilder("a");
        for (var i = 0; i < depth; i++)
            path.Append("[p]");

        var deepPath = path.ToString();
        var leftKey = deepPath + "[left]=1";
        var rightKey = deepPath + "[right]=2";
        var query = leftKey + "&" + rightKey;

        Dictionary<string, object?> parsed = null!;
        Action act = () => parsed = Qs.Decode(
            query,
            new DecodeOptions { Depth = depth + 2, ParameterLimit = int.MaxValue }
        );

        act.Should().NotThrow();
        parsed.Should().ContainKey("a");

        var current = parsed["a"];
        for (var i = 0; i < depth; i++)
        {
            var level = current.Should().BeOfType<Dictionary<string, object?>>().Subject;
            current = level["p"];
        }

        var leaf = current.Should().BeOfType<Dictionary<string, object?>>().Subject;
        leaf.Should().ContainKey("left").WhoseValue.Should().Be("1");
        leaf.Should().ContainKey("right").WhoseValue.Should().Be("2");
    }

    [Fact]
    public void Decode_ParsesNullMapsCorrectly()
    {
        var a = new Dictionary<string, object?> { ["b"] = "c" };
        Qs.Decode(a).Should().BeEquivalentTo(new Dictionary<string, object?> { ["b"] = "c" });
        Qs.Decode(new Dictionary<string, object?> { ["a"] = a })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = a });
    }

    [Fact]
    public void Decode_ParsesDatesCorrectly()
    {
        var now = DateTime.Now;
        Qs.Decode(new Dictionary<string, object?> { ["a"] = now })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = now });
    }

    [Fact]
    public void Decode_ParsesRegularExpressionsCorrectly()
    {
        var re = MyRegex();
        Qs.Decode(new Dictionary<string, object?> { ["a"] = re })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = re });
    }

    [Fact]
    public void Decode_ParamsStartingWithClosingBracket()
    {
        Qs.Decode("]=toString")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["]"] = "toString" });
        Qs.Decode("]]=toString")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["]]"] = "toString" });
        Qs.Decode("]hello]=toString")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["]hello]"] = "toString" });
    }

    [Fact]
    public void Decode_ParamsStartingWithStartingBracket()
    {
        Qs.Decode("[=toString")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["["] = "toString" });
        Qs.Decode("[[=toString")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["[["] = "toString" });
        Qs.Decode("[hello[=toString")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["[hello["] = "toString" });
    }

    [Fact]
    public void Decode_AddKeysToMaps()
    {
        Qs.Decode("a[b]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
                }
            );
    }

    [Fact]
    public void Decode_CanReturnNullMaps()
    {
        var expected = new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?>()
        };
        ((Dictionary<string, object?>)expected["a"]!)["b"] = "c";
        ((Dictionary<string, object?>)expected["a"]!)["hasOwnProperty"] = "d";

        Qs.Decode("a[b]=c&a[hasOwnProperty]=d").Should().BeEquivalentTo(expected);

        Qs.Decode(null).Should().BeEquivalentTo(new Dictionary<string, object?>());

        var expectedList = new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?>()
        };
        ((Dictionary<string, object?>)expectedList["a"]!)["0"] = "b";
        ((Dictionary<string, object?>)expectedList["a"]!)["c"] = "d";

        Qs.Decode("a[]=b&a[c]=d").Should().BeEquivalentTo(expectedList);
    }

    [Fact]
    public void Decode_CanParseWithCustomEncoding()
    {
        var expected = new Dictionary<string, object?> { ["県"] = "大阪府" };

        var options = new DecodeOptions { Decoder = CustomDecoder };
        Qs.Decode("%8c%a7=%91%e5%8d%e3%95%7b", options).Should().BeEquivalentTo(expected);
        return;

        string? CustomDecoder(string? str, Encoding? charset)
        {
            return str?.Replace("%8c%a7", "県").Replace("%91%e5%8d%e3%95%7b", "大阪府");
        }
    }

    [Fact]
    public void Decode_Duplicates_Combine()
    {
        var options = new DecodeOptions { Duplicates = Duplicates.Combine };
        Qs.Decode("foo=bar&foo=baz", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "bar", "baz" }
                }
            );
    }

    [Fact]
    public void Decode_Duplicates_First()
    {
        var options = new DecodeOptions { Duplicates = Duplicates.First };
        Qs.Decode("foo=bar&foo=baz", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar" });
    }

    [Fact]
    public void Decode_Duplicates_Last()
    {
        var options = new DecodeOptions { Duplicates = Duplicates.Last };
        Qs.Decode("foo=bar&foo=baz", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "baz" });
    }

    [Fact]
    public void ShouldCombineDuplicatesWhenUsingBracketNotation()
    {
        Qs.Decode("a=1&a=2&b[]=1&b[]=2", new DecodeOptions { Duplicates = Duplicates.Last })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = "2",
                    ["b"] = new List<object?> { "1", "2" }
                });

        Qs.Decode("a=1&a=2&b[]=1&b[]=2", new DecodeOptions { Duplicates = Duplicates.First })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = "1",
                    ["b"] = new List<object?> { "1", "2" }
                });
    }

    [Fact]
    public void ShouldWrapObjectPrimitiveConflictsWhenStrictMergeIsDefault()
    {
        Qs.Decode("a[b]=c&a=d")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["b"] = "c" },
                        "d"
                    }
                });

        Qs.Decode("a=d&a[b]=c")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?>
                    {
                        "d",
                        new Dictionary<string, object?> { ["b"] = "c" }
                    }
                });
    }

    [Fact]
    public void ShouldKeepLegacyObjectThenPrimitiveMergeWhenStrictMergeIsFalse()
    {
        var options = new DecodeOptions { StrictMerge = false };

        Qs.Decode("a[b]=c&a=d", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["b"] = "c",
                        ["d"] = true
                    }
                });

        Qs.Decode("a[b]=c&a=", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
                });
    }

    [Fact]
    public void Decode_StrictDepth_ThrowsExceptionForMultipleNestedObjectsWithStrictDepthTrue()
    {
        var options = new DecodeOptions { Depth = 1, StrictDepth = true };

        Action act = () => Qs.Decode("a[b][c][d][e][f][g][h][i]=j", options);
        act.Should().Throw<InvalidOperationException>();
    }

    /// <summary>
    ///     Generic <c>Dictionary&lt;string,object?&gt;</c> with a self-reference.
    ///     If the <c>IDictionary</c> arm is placed *before* the enumerable arm
    ///     this call used to overflow the stack.
    /// </summary>
    [Fact]
    public void Decode_GenericDictionary_With_SelfReference_DoesNot_Overflow()
    {
        // Arrange – build a generic dictionary that references itself
        var obj = new Dictionary<string, object?>();
        obj["self"] = obj;

        // Act / Assert
        // Just ensuring the call returns is enough – a StackOverflowException
        // will tear down the test-runner if the switch order is wrong.
        Action act = () => Qs.Decode(obj);

        act.Should().NotThrow();
    }

    /// <summary>
    ///     Non-generic <c>Hashtable</c> must still be decoded and keys normalised.
    /// </summary>
    [Fact]
    public void Decode_NonGeneric_Hashtable_Is_Normalised()
    {
        // Arrange – a classic non-generic dictionary
        IDictionary raw = new Hashtable { ["x"] = 1, [2] = "y" };

        // Act
        var decoded = Qs.Decode(raw);

        // Assert – keys are strings and values preserved
        decoded.Should().Equal(new Dictionary<string, object?> { ["x"] = 1, ["2"] = "y" });
    }

    [Fact]
    public void ShouldFlattenIncomingCommaOverflowWhenExistingValueIsList()
    {
        var opts = new DecodeOptions
        {
            Comma = true,
            ListLimit = 3,
            ThrowOnLimitExceeded = false,
            ParseLists = true,
            Duplicates = Duplicates.Combine
        };

        // qs 6.17.2 spreads an oversized comma group appended to a list, so the result is one overflow map.
        var result = Qs.Decode("a=1,2&a=3,4,5,6", opts);

        var dict = Assert.IsType<Dictionary<string, object?>>(result);
        dict["a"].Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["0"] = "1",
            ["1"] = "2",
            ["2"] = "3",
            ["3"] = "4",
            ["4"] = "5",
            ["5"] = "6"
        });
    }

    [Fact]
    public void Decode_DecoderSetOfMaps_MergesAListOfMapsPositionByPositionAndUnitesAnythingElse()
    {
        // Legacy QsNet set semantics (no Node qs equivalent: a JavaScript Set is an opaque value there). A list of
        // maps merges into a set of maps position by position; a list holding anything else is added to the set.
        var original = new Dictionary<string, object?> { ["x"] = "1" };
        var opts = new DecodeOptions
        {
            Decoder = (value, _) => value == "S" ? new HashSet<object?> { original } : value
        };

        var maps = Qs.Decode("a=S&a[0][y]=2", opts)["a"].Should().BeOfType<HashSet<object?>>().Subject;
        maps.Should().ContainSingle().Which
            .Should().BeEquivalentTo(new Dictionary<string, object?> { ["x"] = "1", ["y"] = "2" });

        var mixed = Qs.Decode("a=S&a[0]=2", opts)["a"].Should().BeOfType<HashSet<object?>>().Subject;
        mixed.Should().HaveCount(2);
        mixed.Should().Contain("2");
        mixed.OfType<IDictionary<string, object?>>().Should().ContainSingle().Which
            .Should().BeEquivalentTo(new Dictionary<string, object?> { ["x"] = "1" });

        // The decoder's set and map are copied before merging, never updated.
        original.Should().BeEquivalentTo(new Dictionary<string, object?> { ["x"] = "1" });
    }

    [Fact]
    public void Decode_EmptyStringDelimiter_Throws()
    {
        // QsNet rejects an empty delimiter; Node qs splits every character instead
        // (qs.parse('a=b', { delimiter: '' }) -> { a: '', b: '' }).
        var act = () => Qs.Decode("a=b", new DecodeOptions { Delimiter = new StringDelimiter("") });

        act.Should().Throw<ArgumentException>().WithMessage("Delimiter must not be empty.");
    }

    [Theory]
    [InlineData(",", "a,b,,c")]
    [InlineData("&&", "a&&b&&&&c")]
    public void StringDelimiter_Split_KeepsEmptySegments(string delimiter, string input)
    {
        // Like JavaScript 'a,b,,c'.split(',') -> ['a', 'b', '', 'c'].
        new StringDelimiter(delimiter).Split(input)
            .Should().Equal("a", "b", "", "c");
    }

    [GeneratedRegex("^test$")]
    private static partial Regex MyRegex();
}
