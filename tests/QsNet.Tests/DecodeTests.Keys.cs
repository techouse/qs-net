using System;
using System.Collections.Generic;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;
using InternalDecoder = QsNet.Internal.Decoder;


namespace QsNet.Tests;

public partial class DecodeTest
{
    [Fact]
    public void Decode_DotInKeyOfMap_AllowsDotNotationWhenDecodeDotInKeysIsTrueAndAllowDotsIsUndefined()
    {
        Qs.Decode(
                "name%252Eobj%252Esubobject.first%252Egodly%252Ename=John&name%252Eobj%252Esubobject.last=Doe",
                new DecodeOptions { DecodeDotInKeys = true }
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
    }

    [Fact]
    public void Decode_AllowsEmptyLists_InObjectValues()
    {
        Qs.Decode("foo[]&bar=baz", new DecodeOptions { AllowEmptyLists = true })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?> { ["foo"] = new List<object?>(), ["bar"] = "baz" }
            );

        Qs.Decode("foo[]&bar=baz", new DecodeOptions { AllowEmptyLists = false })
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "" },
                    ["bar"] = "baz"
                }
            );
    }

    [Fact]
    public void Decode_AllowEmptyLists_WithStrictNullHandling()
    {
        Qs.Decode(
                "testEmptyList[]",
                new DecodeOptions { StrictNullHandling = true, AllowEmptyLists = true }
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?> { ["testEmptyList"] = new List<object?>() }
            );
    }

    [Fact]
    public void Decode_ParsesSingleNestedString()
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
    public void Decode_ParsesDoubleNestedString()
    {
        Qs.Decode("a[b][c]=d")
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
    }

    [Fact]
    public void Decode_DefaultsToDepthOfFive()
    {
        Qs.Decode("a[b][c][d][e][f][g][h]=i")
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
    }

    [Fact]
    public void Decode_OnlyParsesOneLevel_WhenDepthIsOne()
    {
        Qs.Decode("a[b][c]=d", new DecodeOptions { Depth = 1 })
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

        Qs.Decode("a[b][c][d]=e", new DecodeOptions { Depth = 1 })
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
    }

    [Fact]
    public void Decode_UsesOriginalKey_WhenDepthIsZero()
    {
        Qs.Decode("a[0]=b&a[1]=c", new DecodeOptions { Depth = 0 })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a[0]"] = "b", ["a[1]"] = "c" });

        Qs.Decode("a[0][0]=b&a[0][1]=c&a[1]=d&e=2", new DecodeOptions { Depth = 0 })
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
    public void Decode_ParsesSimpleList()
    {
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
    public void Decode_StrictDepth_ThrowsExceptionForMultipleNestedListsWithStrictDepthTrue()
    {
        var options = new DecodeOptions { Depth = 3, StrictDepth = true };

        Action act = () => Qs.Decode("a[0][1][2][3][4]=b", options);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Decode_StrictDepth_ThrowsExceptionForNestedMapsAndListsWithStrictDepthTrue()
    {
        var options = new DecodeOptions { Depth = 3, StrictDepth = true };

        Action act = () => Qs.Decode("a[b][c][0][d][e]=f", options);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Decode_StrictDepth_ThrowsExceptionForDifferentTypesOfValuesWithStrictDepthTrue()
    {
        var options = new DecodeOptions { Depth = 3, StrictDepth = true };

        Action act = () => Qs.Decode("a[b][c][d][e]=true&a[b][c][d][f]=42", options);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Decode_StrictDepth_WhenDepthIs0AndStrictDepthTrue_DoNotThrow()
    {
        var options = new DecodeOptions { Depth = 0, StrictDepth = true };

        Action act = () => Qs.Decode("a[b][c][d][e]=true&a[b][c][d][f]=42", options);
        act.Should().NotThrow();
    }

    [Fact]
    public void Decode_StrictDepth_ParsesSuccessfullyWhenDepthIsWithinLimitWithStrictDepthTrue()
    {
        var options = new DecodeOptions { Depth = 1, StrictDepth = true };

        Qs.Decode("a[b]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
                }
            );
    }

    [Fact]
    public void Decode_StrictDepth_DoesNotThrowWhenDepthExceedsLimitWithStrictDepthFalse()
    {
        var options = new DecodeOptions { Depth = 1 };

        Qs.Decode("a[b][c][d][e][f][g][h][i]=j", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["b"] = new Dictionary<string, object?> { ["[c][d][e][f][g][h][i]"] = "j" }
                    }
                }
            );
    }

    [Fact]
    public void Decode_StrictDepth_ParsesSuccessfullyWhenDepthIsWithinLimitWithStrictDepthFalse()
    {
        var options = new DecodeOptions { Depth = 1 };

        Qs.Decode("a[b]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
                }
            );
    }

    [Fact]
    public void Decode_StrictDepth_DoesNotThrowWhenDepthIsExactlyAtLimitWithStrictDepthTrue()
    {
        var options = new DecodeOptions { Depth = 2, StrictDepth = true };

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
    }

    [Fact]
    public void Decode_ParameterLimit_DoesNotThrowErrorWhenWithinParameterLimit()
    {
        var options = new DecodeOptions { ParameterLimit = 5, ThrowOnLimitExceeded = true };

        Qs.Decode("a=1&b=2&c=3", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = "1",
                    ["b"] = "2",
                    ["c"] = "3"
                }
            );
    }

    #region Nested brackets

    [Fact]
    public void NestedBrackets_AreParsedCorrectly()
    {
        Qs.Decode("a[b[]]=c", new DecodeOptions())
            .Should().BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["b[]"] = "c"
                    }
                });
    }

    [Fact]
    public void ShouldDecodeEncodedBracketTextWithoutMungingLiteralPercentSequences()
    {
        Qs.Decode("a%25255Bb=c")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a%255Bb"] = "c" });

        Qs.Decode("a%25255Db=c")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a%255Db"] = "c" });

        Qs.Decode("a%5Bb%25255Bc%5D=d")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b%255Bc"] = "d" }
                });
    }

    #endregion

    #region Encoded dot behavior in keys (%2E / %2e)

    [Fact]
    public void EncodedDot_TopLevel_AllowDotsTrue_DecodeDotInKeysTrue_PlainAndEncodedDotSplit()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };

        Qs.Decode("a.b=c", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
            });

        Qs.Decode("a%2Eb=c", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
            });

        Qs.Decode("a%2eb=c", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
            });
    }

    [Fact]
    public void EncodedDot_TopLevel_AllowDotsTrue_DecodeDotInKeysFalse_EncodedDotAlsoSplits()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = false };

        Qs.Decode("a%2Eb=c", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
            });

        Qs.Decode("a%2eb=c", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
            });
    }

    [Fact]
    public void EncodedDot_AllowDotsFalse_DecodeDotInKeysTrue_IsInvalid()
    {
        var opt = new DecodeOptions { AllowDots = false, DecodeDotInKeys = true };
        Action act = () => Qs.Decode("a%2Eb=c", opt);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void EncodedDot_BracketSegment_MapsToDot_WhenDecodeDotInKeysTrue()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };

        Qs.Decode("a[%2E]=x", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["."] = "x" }
            });

        Qs.Decode("a[%2e]=x", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["."] = "x" }
            });
    }

    [Fact]
    public void EncodedDot_BracketSegment_DecodesToDot_WhenDecodeDotInKeysFalse()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = false };

        Qs.Decode("a[%2E]=x", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["."] = "x" }
            });

        Qs.Decode("a[%2e]=x", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["."] = "x" }
            });
    }

    [Fact]
    public void EncodedDot_ValueAlwaysDecodesToDot()
    {
        Qs.Decode("x=%2E")
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["x"] = "." });
    }

    [Fact]
    public void EncodedDot_TopLevel_Latin1_AllowDotsTrue_DecodeDotInKeysTrue()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true, Charset = Encoding.Latin1 };

        Qs.Decode("a%2Eb=c", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
            });

        Qs.Decode("a[%2E]=x", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["."] = "x" }
            });
    }

    [Fact]
    public void EncodedDot_TopLevel_Latin1_AllowDotsTrue_DecodeDotInKeysFalse()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = false, Charset = Encoding.Latin1 };

        Qs.Decode("a%2Eb=c", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
            });

        Qs.Decode("a[%2E]=x", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["."] = "x" }
            });
    }

    [Fact]
    public void DecodeKey_PercentDecoding_InsideBrackets()
    {
        var o1 = new DecodeOptions { AllowDots = false, DecodeDotInKeys = false };
        var o2 = new DecodeOptions { AllowDots = true, DecodeDotInKeys = false };

        // Inside brackets: percent-decoding still applies to keys
        o1.DecodeKey("a[%2Eb]", Encoding.UTF8).Should().Be("a[.b]");
        o1.DecodeKey("a[b%2Ec]", Encoding.UTF8).Should().Be("a[b.c]");

        o2.DecodeKey("a[%2Eb]", Encoding.UTF8).Should().Be("a[.b]");
        o2.DecodeKey("a[b%2Ec]", Encoding.UTF8).Should().Be("a[b.c]");
    }

    [Fact]
    public void MixedCase_EncodedBrackets_EncodedDot_AllowDotsTrue_DecodeDotInKeysTrue_Upper()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        var result = Qs.Decode("a%5Bb%5D%5Bc%5D%2Ed=x", opt);
        result.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?>
            {
                ["b"] = new Dictionary<string, object?>
                {
                    ["c"] = new Dictionary<string, object?>
                    {
                        ["d"] = "x"
                    }
                }
            }
        });
    }

    [Fact]
    public void MixedCase_EncodedBrackets_EncodedDot_AllowDotsTrue_DecodeDotInKeysTrue_Lower()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        var result = Qs.Decode("a%5bb%5d%5bc%5d%2ed=x", opt);
        result.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?>
            {
                ["b"] = new Dictionary<string, object?>
                {
                    ["c"] = new Dictionary<string, object?>
                    {
                        ["d"] = "x"
                    }
                }
            }
        });
    }

    [Fact]
    public void NestedBracketsInsideSegment_AllowDotsTrue_DecodeDotInKeysTrue()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        var result = Qs.Decode("a[b%5Bc%5D].e=x", opt);

        result.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?>
            {
                ["b[c]"] = new Dictionary<string, object?>
                {
                    ["e"] = "x"
                }
            }
        });
    }

    [Fact]
    public void MixedCase_EncodedBrackets_EncodedDot_AllowDotsFalse_DecodeDotInKeysTrue_Throws()
    {
        var opt = new DecodeOptions { AllowDots = false, DecodeDotInKeys = true };
        Action act = () => Qs.Decode("a%5Bb%5D%5Bc%5D%2Ed=x", opt);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*DecodeDotInKeys*AllowDots*")
            .WithMessage("*DecodeDotInKeys=true*AllowDots=true*");
    }

    [Fact]
    public void TopLevel_EncodedDot_AllowDotsTrue_DecodeDotInKeysTrue_Splits()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        Qs.Decode("a%2Eb=c", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = "c"
                }
            });
    }

    [Fact]
    public void TopLevel_EncodedDot_AllowDotsTrue_DecodeDotInKeysFalse_AlsoSplits()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = false };

        Qs.Decode("a%2Eb=c", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
            });
    }

    [Fact]
    public void TopLevel_EncodedDot_AllowDotsFalse_DecodeDotInKeysFalse_DoesNotSplit()
    {
        var opt = new DecodeOptions { AllowDots = false, DecodeDotInKeys = false };
        Qs.Decode("a%2Eb=c", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a.b"] = "c"
            });
    }

    [Fact]
    public void BracketThenEncodedDot_ToNextSegment_AllowDotsTrue()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        // a[b]%2Ec = x  => a[b].c = x  => { a: { b: { c: x }}}
        Qs.Decode("a[b]%2Ec=x", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new Dictionary<string, object?>
                    {
                        ["c"] = "x"
                    }
                }
            });

        // lowercase %2e
        Qs.Decode("a[b]%2ec=x", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new Dictionary<string, object?>
                    {
                        ["c"] = "x"
                    }
                }
            });
    }

    [Fact]
    public void MixedCase_EncodedBrackets_TopLevelDotThenBracket_AllowDotsTrue()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        // a%2E[b] = x  => a.[b]; qs 6.17.1 keeps a dot before '[' literally → { "a.": { b: x }}
        Qs.Decode("a%2E[b]=x", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a."] = new Dictionary<string, object?>
                {
                    ["b"] = "x"
                }
            });
    }

    [Fact]
    public void TopLevel_EncodedDot_Lowercase_AllowDotsTrue_Splits()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = false };
        Qs.Decode("a%2eb=c", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = "c" }
            });
    }

    [Fact]
    public void DotBeforeIndex_AllowDotsTrue_IndexRemainsIndex()
    {
        var opt = new DecodeOptions { AllowDots = true };
        Qs.Decode("foo[0].baz[0]=15&foo[0].bar=2", opt)
            .Should().BeEquivalentTo(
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
                });
    }

    [Fact]
    public void TrailingDot_AllowDotsTrue_Ignored()
    {
        var opt = new DecodeOptions { AllowDots = true };
        Qs.Decode("user.email.=x", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["user"] = new Dictionary<string, object?> { ["email"] = "x" }
            });
    }

    [Fact]
    public void BracketSegment_EncodedDot_MappedToDot()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        Qs.Decode("a[%2E]=x", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["."] = "x" }
            });

        Qs.Decode("a[%2e]=x", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["."] = "x" }
            });
    }

    [Fact]
    public void TopLevel_EncodedDot_BeforeBracket_Lowercase()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        Qs.Decode("a%2e[b]=x", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a."] = new Dictionary<string, object?> { ["b"] = "x" }
            });
    }

    [Fact]
    public void PlainDot_BeforeBracket_AllowDotsTrue()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        Qs.Decode("a.[b]=x", opt)
            .Should().BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a."] = new Dictionary<string, object?> { ["b"] = "x" }
            });
    }

    [Fact]
    public void DecoderWithKind_ReceivesKey_ForTopLevelAndBracketedKeys()
    {
        var calls = new List<(string? s, DecodeKind kind)>();
        var opt = new DecodeOptions
        {
            DecoderWithKind = (s, _, kind) =>
            {
                calls.Add((s, kind));
                return s;
            },
            AllowDots = true,
            DecodeDotInKeys = true
        };

        Qs.Decode("a%2Eb=c&a[b]=d", opt);

        calls.Should().Contain(x => x.kind == DecodeKind.Key && (x.s == "a%2Eb" || x.s == "a[b]"));
        calls.Should().Contain(x => x.kind == DecodeKind.Value && (x.s == "c" || x.s == "d"));
    }

    #endregion

    #region Top-level dot guardrails & depth remainder

    [Fact]
    public void LeadingDot_AllowDotsTrue_PreservesTokenAfterDot()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = false };

        Qs.Decode(".a=x", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "x" });
    }

    [Fact]
    public void DoubleDots_AllowDotsTrue_PreservesLiteralDotInParentKey()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = false };

        // "a..b" → only the second dot splits; the empty middle becomes a literal '.' in the parent key
        Qs.Decode("a..b=x", opt)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a."] = new Dictionary<string, object?> { ["b"] = "x" }
                }
            );
    }

    [Fact]
    public void DepthZero_ConvertsTopLevelDotsButKeepsTheKeyWhole()
    {
        var opt = new DecodeOptions { AllowDots = true, Depth = 0 };

        // qs 6.17.1 converts dots before applying the depth, then keeps the converted key as one segment.
        Qs.Decode("a.b=c", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a[b]"] = "c" });
    }

    [Fact]
    public void DotToBracket_Depth1_RemainderIsSingleBracketedSegment()
    {
        var opt = new DecodeOptions { AllowDots = true, Depth = 1 };

        // "a.b.c" → dot→bracket upstream → "a[b][c]" → with depth=1, remainder is one segment "[c]"
        Qs.Decode("a.b.c=x", opt)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?>
                    {
                        ["b"] = new Dictionary<string, object?> { ["[c]"] = "x" }
                    }
                }
            );
    }

    [Fact]
    public void UnterminatedBracket_DoesNotThrow_WithStrictDepthTrue_RemainderWrapped()
    {
        var opt = new DecodeOptions { Depth = 5, StrictDepth = true };

        // Do not throw on unterminated groups even with strictDepth=true; keep raw remainder as a single key segment.
        Action act = () => Qs.Decode("a[b[c]=x", opt);
        act.Should().NotThrow();

        Qs.Decode("a[b[c]=x", opt)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["[b[c]"] = "x" }
                }
            );
    }

    #endregion

    #region Split Key Segmentation Remainder Tests

    [Fact]
    public void NoRemainder_WhenWithinDepth()
    {
        var segs = InternalDecoder.SplitKeyIntoSegments("a[b][c]", false, 3, false);
        segs.Should().Equal("a", "[b]", "[c]");
    }

    [Fact]
    public void DoubleBracketRemainder_AllowDots_Depth1()
    {
        var segs = InternalDecoder.SplitKeyIntoSegments("a.b.c", true, 1, false);
        segs.Should().Equal("a", "[b]", "[[c]]");
    }

    [Fact]
    public void DoubleBracketRemainder_ForBracketInput()
    {
        var segs = InternalDecoder.SplitKeyIntoSegments("a[b][c][d]", false, 2,
            false);
        segs.Should().Equal("a", "[b]", "[c]", "[[d]]");
    }

    [Fact]
    public void StrictDepthOverflow_RaisesForWellFormed()
    {
        var act = () =>
            InternalDecoder.SplitKeyIntoSegments("a[b][c][d]", false, 1, true);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void UnterminatedGroup_DoesNotRaise_UnderStrictDepth()
    {
        var segs = InternalDecoder.SplitKeyIntoSegments("a[b[c", false, 5, true);
        segs.Should().Equal("a", "[[b[c]");
    }

    [Fact]
    public void DoubleDot_BeforeBracket_AllowDotsTrue()
    {
        var opt = new DecodeOptions { AllowDots = true };
        Qs.Decode("a..[b]=x", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["a.."] = new Dictionary<string, object?> { ["b"] = "x" }
            });
    }

    [Fact]
    public void LeadingDot_EncodedBracket_AllowDotsTrue_DecodeDotInKeysTrue()
    {
        var opt = new DecodeOptions { AllowDots = true, DecodeDotInKeys = true };
        Qs.Decode(".%5Bb%5D=x", opt)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?>
            {
                ["."] = new Dictionary<string, object?> { ["b"] = "x" }
            });
    }

    #endregion
}
