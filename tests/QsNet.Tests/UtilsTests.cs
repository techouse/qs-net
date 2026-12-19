#pragma warning disable CS0618 // Type or member is obsolete

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using FluentAssertions;
using JetBrains.Annotations;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using QsNet.Tests.Fixtures;
using Xunit;
using Decoder = System.Text.Decoder;
using ReferenceEqualityComparer = QsNet.Internal.ReferenceEqualityComparer;

namespace QsNet.Tests;

[TestSubject(typeof(Utils))]
public class UtilsTests
{
    [Fact]
    public void Encode_EncodesVariousValuesCorrectly()
    {
        // Basic encoding
        Utils.Encode("foo+bar").Should().Be("foo%2Bbar");

        // Exceptions (characters that should not be encoded)
        Utils.Encode("foo-bar").Should().Be("foo-bar");
        Utils.Encode("foo_bar").Should().Be("foo_bar");
        Utils.Encode("foo~bar").Should().Be("foo~bar");
        Utils.Encode("foo.bar").Should().Be("foo.bar");

        // Space encoding
        Utils.Encode("foo bar").Should().Be("foo%20bar");

        // Parentheses
        Utils.Encode("foo(bar)").Should().Be("foo%28bar%29");
        Utils.Encode("foo(bar)", format: Format.Rfc1738).Should().Be("foo(bar)");

        // Enum encoding
        Utils.Encode(DummyEnum.LOREM).Should().Be("LOREM");

        // Containers are coerced like JavaScript String() first, as qs utils.encode does
        Utils.Encode(new List<int> { 1, 2 }).Should().Be("1%2C2");
        Utils.Encode(new Dictionary<string, string> { { "a", "b" } }).Should().Be("%5Bobject%20Object%5D");
        Utils.Encode(Undefined.Create()).Should().Be("");
    }

    [Fact]
    public void Encode_HugeString()
    {
        var hugeString = new string('a', 1_000_000);
        Utils.Encode(hugeString).Should().Be(hugeString);
    }

    [Fact]
    public void Encode_Utf8()
    {
        Utils.Encode("foo+bar", Encoding.UTF8).Should().Be("foo%2Bbar");
        // exceptions
        Utils.Encode("foo-bar", Encoding.UTF8).Should().Be("foo-bar");
        Utils.Encode("foo_bar", Encoding.UTF8).Should().Be("foo_bar");
        Utils.Encode("foo~bar", Encoding.UTF8).Should().Be("foo~bar");
        Utils.Encode("foo.bar", Encoding.UTF8).Should().Be("foo.bar");
        // space
        Utils.Encode("foo bar", Encoding.UTF8).Should().Be("foo%20bar");
        // parentheses
        Utils.Encode("foo(bar)", Encoding.UTF8).Should().Be("foo%28bar%29");
        Utils.Encode("foo(bar)", Encoding.UTF8, Format.Rfc1738).Should().Be("foo(bar)");
    }

    [Fact]
    public void Encode_Latin1()
    {
        var latin1 = Encoding.GetEncoding("ISO-8859-1");
        // qs 6.17.1 encodes '+' so it does not decode back to a space.
        Utils.Encode("foo+bar", latin1).Should().Be("foo%2Bbar");
        // exceptions
        Utils.Encode("foo-bar", latin1).Should().Be("foo-bar");
        Utils.Encode("foo_bar", latin1).Should().Be("foo_bar");
        Utils.Encode("foo~bar", latin1).Should().Be("foo%7Ebar");
        Utils.Encode("foo.bar", latin1).Should().Be("foo.bar");
        // space
        Utils.Encode("foo bar", latin1).Should().Be("foo%20bar");
        // parentheses
        Utils.Encode("foo(bar)", latin1).Should().Be("foo%28bar%29");
        // Latin-1 escaping ignores the format, as qs does.
        Utils.Encode("foo(bar)", latin1, Format.Rfc1738).Should().Be("foo%28bar%29");
    }

    [Fact]
    public void ShouldUseLatin1EncodePathForCustomLatin1EncodingInstances()
    {
        var strictLatin1 = Encoding.GetEncoding(
            "ISO-8859-1",
            new EncoderExceptionFallback(),
            new DecoderExceptionFallback()
        );

        // Latin1 path encodes '~' as %7E (RFC3986 exceptions differ from UTF-8 path).
        Utils.Encode("foo~bar", strictLatin1).Should().Be("foo%7Ebar");
    }

    [Fact]
    public void Encode_EmptyString()
    {
        Utils.Encode("").Should().Be("");
    }

    [Fact]
    public void Encode_ParenthesesWithDefaultFormat()
    {
        Utils.Encode("(abc)").Should().Be("%28abc%29");
    }

    [Fact]
    public void Encode_UnicodeWithIso88591Charset()
    {
        var latin1 = Encoding.GetEncoding("ISO-8859-1");
        // One numeric entity per code point, as browsers write it (qs 6.17.2).
        Utils.Encode("abc 123 💩", latin1).Should().Be("abc%20123%20%26%23128169%3B");
    }

    [Fact]
    public void Encode_UnicodeWithUtf8Charset()
    {
        Utils.Encode("abc 123 💩").Should().Be("abc%20123%20%F0%9F%92%A9");
    }

    [Fact]
    public void Encode_LongStringsEfficiently()
    {
        var longString = new string(' ', 1500);
        var expectedString = string.Concat(Enumerable.Repeat("%20", 1500));
        Utils.Encode(longString).Should().Be(expectedString);
    }

    [Fact]
    public void Encode_Parentheses()
    {
        Utils.Encode("()").Should().Be("%28%29");
        Utils.Encode("()", format: Format.Rfc1738).Should().Be("()");
    }

    [Fact]
    public void Encode_MultiByteUnicodeCharacters()
    {
        Utils.Encode("Āက豈").Should().Be("%C4%80%E1%80%80%EF%A4%80");
    }

    [Fact]
    public void Encode_SurrogatePairs()
    {
        Utils.Encode("\uD83D\uDCA9").Should().Be("%F0%9F%92%A9");
        Utils.Encode("💩").Should().Be("%F0%9F%92%A9");
    }

    [Fact]
    public void Encode_EmojiWithIso88591Charset()
    {
        var latin1 = Encoding.GetEncoding("ISO-8859-1");
        Utils.Encode("💩", latin1).Should().Be("%26%23128169%3B");
    }

    [Fact]
    public void Encode_NullValues()
    {
        Utils.Encode(null).Should().Be("");
    }

    [Fact]
    public void Encode_ByteArrays()
    {
        Utils.Encode("test"u8.ToArray()).Should().Be("test");
    }

    [Fact]
    public void Encode_CoercesContainersLikeJavaScript()
    {
        Utils.Encode(new List<int> { 1, 2, 3 }).Should().Be("1%2C2%2C3");
        Utils.Encode(new Dictionary<string, string> { { "a", "b" } }).Should().Be("%5Bobject%20Object%5D");
        Utils.Encode(Undefined.Create()).Should().Be("");
    }

    [Fact]
    public void Encode_HandlesSpecialCharacters()
    {
        Utils.Encode("~._-").Should().Be("~._-");
        Utils.Encode("!@#$%^&*()").Should().Be("%21%40%23%24%25%5E%26%2A%28%29");
    }

    [Fact]
    public void Encode_Latin1EncodesCharactersAsNumericEntitiesWhenNotRepresentable()
    {
        var latin1 = Encoding.GetEncoding("ISO-8859-1");
        var result = Utils.Encode("☺", latin1, Format.Rfc3986);
        result.Should().Be("%26%239786%3B");
    }

    [Fact]
    public void Encode_Rfc1738LeavesParenthesesUnescaped()
    {
        var result = Utils.Encode("()", Encoding.UTF8, Format.Rfc1738);
        result.Should().Be("()");
    }

    [Fact]
    public void Encode_SurrogatePairsEmojiCorrectly()
    {
        Utils.Encode("😀").Should().Be("%F0%9F%98%80");
    }

    [Fact]
    public void Encode_ByteArrayAndByteBuffer()
    {
        Utils.Encode("ä"u8.ToArray()).Should().Be("%C3%A4");
        // Note: C# doesn't have ByteBuffer equivalent, but byte[] covers the test case
        Utils.Encode("hi"u8.ToArray()).Should().Be("hi");
    }

    [Fact]
    public void Decode_DecodesUrlEncodedStrings()
    {
        Utils.Decode("foo%2Bbar").Should().Be("foo+bar");
    }

    [Fact]
    public void Decode_HandlesExceptionsCharactersThatDontNeedDecoding()
    {
        Utils.Decode("foo-bar").Should().Be("foo-bar");
        Utils.Decode("foo_bar").Should().Be("foo_bar");
        Utils.Decode("foo~bar").Should().Be("foo~bar");
        Utils.Decode("foo.bar").Should().Be("foo.bar");
    }

    [Fact]
    public void Decode_DecodesSpaces()
    {
        Utils.Decode("foo%20bar").Should().Be("foo bar");
    }

    [Fact]
    public void Decode_DecodesParentheses()
    {
        Utils.Decode("foo%28bar%29").Should().Be("foo(bar)");
    }

    [Fact]
    public void Decode_Utf8()
    {
        Utils.Decode("foo%2Bbar", Encoding.UTF8).Should().Be("foo+bar");
        // exceptions
        Utils.Decode("foo-bar", Encoding.UTF8).Should().Be("foo-bar");
        Utils.Decode("foo_bar", Encoding.UTF8).Should().Be("foo_bar");
        Utils.Decode("foo~bar", Encoding.UTF8).Should().Be("foo~bar");
        Utils.Decode("foo.bar", Encoding.UTF8).Should().Be("foo.bar");
        // space
        Utils.Decode("foo%20bar", Encoding.UTF8).Should().Be("foo bar");
        // parentheses
        Utils.Decode("foo%28bar%29", Encoding.UTF8).Should().Be("foo(bar)");
    }

    [Fact]
    public void Decode_Latin1()
    {
        var latin1 = Encoding.GetEncoding("ISO-8859-1");
        Utils.Decode("foo+bar", latin1).Should().Be("foo bar");
        // exceptions
        Utils.Decode("foo-bar", latin1).Should().Be("foo-bar");
        Utils.Decode("foo_bar", latin1).Should().Be("foo_bar");
        Utils.Decode("foo%7Ebar", latin1).Should().Be("foo~bar");
        Utils.Decode("foo.bar", latin1).Should().Be("foo.bar");
        // space
        Utils.Decode("foo%20bar", latin1).Should().Be("foo bar");
        // parentheses
        Utils.Decode("foo%28bar%29", latin1).Should().Be("foo(bar)");
    }

    [Fact]
    public void ShouldUseLatin1DecodePathForCustomLatin1EncodingInstances()
    {
        var strictLatin1 = Encoding.GetEncoding(
            "ISO-8859-1",
            new EncoderExceptionFallback(),
            new DecoderExceptionFallback()
        );

        // Latin1 branch only decodes %XX sequences and should leave %uXXXX intact.
        Utils.Decode("%u263A", strictLatin1).Should().Be("%u263A");
    }

    [Fact]
    public void Decode_DecodesUrlEncodedStringsVariousFormats()
    {
        Utils.Decode("a+b").Should().Be("a b");
        Utils.Decode("name%2Eobj").Should().Be("name.obj");
        Utils
            .Decode("name%2Eobj%2Efoo", Encoding.GetEncoding("ISO-8859-1"))
            .Should()
            .Be("name.obj.foo");
    }

    [Fact]
    public void Escape_HandlesBasicAlphanumerics()
    {
        Utils
            .Escape("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789@*_+-./")
            .Should()
            .Be("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789@*_+-./");

        Utils.Escape("abc123").Should().Be("abc123");
    }

    [Fact]
    public void Escape_HandlesAccentedCharacters()
    {
        Utils.Escape("äöü").Should().Be("%E4%F6%FC");
    }

    [Fact]
    public void Escape_HandlesNonAsciiOutsideLatin1()
    {
        Utils.Escape("ć").Should().Be("%u0107");
    }

    [Fact]
    public void Escape_HandlesCharactersThatAreSafe()
    {
        Utils.Escape("@*_+-./").Should().Be("@*_+-./");
    }

    [Fact]
    public void Escape_HandlesParentheses()
    {
        Utils.Escape("(").Should().Be("%28");
        Utils.Escape(")").Should().Be("%29");
    }

    [Fact]
    public void Escape_HandlesSpaceCharacter()
    {
        Utils.Escape(" ").Should().Be("%20");
    }

    [Fact]
    public void Escape_HandlesTildeAsSafe()
    {
        Utils.Escape("~").Should().Be("%7E");
    }

    [Fact]
    public void Escape_HandlesUnsafePunctuation()
    {
        Utils.Escape("!").Should().Be("%21");
        Utils.Escape(",").Should().Be("%2C");
    }

    [Fact]
    public void Escape_HandlesMixedSafeAndUnsafeCharacters()
    {
        Utils.Escape("hello world!").Should().Be("hello%20world%21");
    }

    [Fact]
    public void Escape_HandlesMultipleSpaces()
    {
        Utils.Escape("a b c").Should().Be("a%20b%20c");
    }

    [Fact]
    public void Escape_HandlesStringWithVariousPunctuation()
    {
        Utils.Escape("Hello, World!").Should().Be("Hello%2C%20World%21");
    }

    [Fact]
    public void Escape_HandlesNullCharacter()
    {
        Utils.Escape("\0").Should().Be("%00");
    }

    [Fact]
    public void Escape_HandlesEmoji()
    {
        Utils.Escape("😀").Should().Be("%uD83D%uDE00");
    }

    [Fact]
    public void Escape_HandlesRfc1738FormatWhereParenthesesAreSafe()
    {
        Utils.Escape("(", Format.Rfc1738).Should().Be("(");
        Utils.Escape(")", Format.Rfc1738).Should().Be(")");
    }

    [Fact]
    public void Escape_HandlesMixedTestWithRfc1738()
    {
        Utils.Escape("(hello)!", Format.Rfc1738).Should().Be("(hello)%21");
    }

    [Fact]
    public void Escape_HandlesHugeString()
    {
        var hugeString = string.Concat(Enumerable.Repeat("äöü", 1_000_000));
        var expected = string.Concat(Enumerable.Repeat("%E4%F6%FC", 1_000_000));
        Utils.Escape(hugeString).Should().Be(expected);
    }

    [Fact]
    public void Unescape_NoEscapes()
    {
        Utils.Unescape("abc123").Should().Be("abc123");
    }

    [Fact]
    public void Unescape_HexEscapesWithUppercaseHexDigits()
    {
        Utils.Unescape("%E4%F6%FC").Should().Be("äöü");
    }

    [Fact]
    public void Unescape_HexEscapesWithLowercaseHexDigits()
    {
        Utils.Unescape("%e4%f6%fc").Should().Be("äöü");
    }

    [Fact]
    public void Unescape_UnicodeEscape()
    {
        Utils.Unescape("%u0107").Should().Be("ć");
    }

    [Fact]
    public void Unescape_UnicodeEscapeWithLowercaseDigits()
    {
        Utils.Unescape("%u0061").Should().Be("a");
    }

    [Fact]
    public void Unescape_CharactersThatDoNotNeedEscaping()
    {
        Utils.Unescape("@*_+-./").Should().Be("@*_+-./");
    }

    [Fact]
    public void Unescape_HexEscapesForPunctuation()
    {
        Utils.Unescape("%28").Should().Be("(");
        Utils.Unescape("%29").Should().Be(")");
        Utils.Unescape("%20").Should().Be(" ");
        Utils.Unescape("%7E").Should().Be("~");
    }

    [Fact]
    public void Unescape_LongStringWithOnlySafeCharacters()
    {
        Utils
            .Unescape("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789@*_+-./")
            .Should()
            .Be("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789@*_+-./");
    }

    [Fact]
    public void Unescape_MixOfUnicodeAndHexEscapes()
    {
        Utils.Unescape("%u0041%20%42").Should().Be("A B");
    }

    [Fact]
    public void Unescape_MixOfLiteralTextAndHexEscapes()
    {
        Utils.Unescape("hello%20world").Should().Be("hello world");
    }

    [Fact]
    public void Unescape_LiteralPercentSignNotFollowedByValidEscapeRemainsUnchanged()
    {
        Utils.Unescape("100% sure").Should().Be("100% sure");
    }

    [Fact]
    public void Unescape_MixedUnicodeAndHexEscapes()
    {
        Utils.Unescape("%u0041%65").Should().Be("Ae");
    }

    [Fact]
    public void Unescape_EscapedPercentSignsThatDoNotFormValidEscapeRemainUnchanged()
    {
        Utils.Unescape("50%% off").Should().Be("50%% off");
    }

    [Fact]
    public void Unescape_ConsecutiveEscapesProducingMultipleSpaces()
    {
        Utils.Unescape("%20%u0020").Should().Be("  ");
    }

    [Fact]
    public void Unescape_InvalidEscapeSequenceShouldRemainUnchanged()
    {
        Utils.Unescape("abc%g").Should().Be("abc%g");
    }

    [Fact]
    public void Unescape_InvalidUnicodeEscapeSequenceShouldRemainUnchanged()
    {
        Utils.Unescape("%uZZZZ").Should().Be("%uZZZZ");
        Utils.Unescape("%u12").Should().Be("%u12");
        Utils.Unescape("abc%").Should().Be("abc%");
    }

    [Fact]
    public void Unescape_HugeString()
    {
        var hugeString = string.Concat(Enumerable.Repeat("%E4%F6%FC", 1_000_000));
        var expected = string.Concat(Enumerable.Repeat("äöü", 1_000_000));
        Utils.Unescape(hugeString).Should().Be(expected);
    }

    [Fact]
    public void Unescape_LeavesTrailingPercentLiteralWhenIncompleteEscape()
    {
        Utils.Unescape("%").Should().Be("%");
    }

    [Fact]
    public void Unescape_LeavesIncompleteUnicodeEscapeLiteral()
    {
        Utils.Unescape("%u12").Should().Be("%u12");
    }

    [Fact]
    public void Unescape_HandlesBadHexAfterPercent()
    {
        Utils.Unescape("%GZ").Should().Be("%GZ");
    }

    [Fact]
    public void Merge_MapWithList()
    {
        var target = new Dictionary<string, object?> { { "0", "a" } };
        var source = new List<object?> { Undefined.Create(), "b" };
        var expected = new Dictionary<string, object?> { { "0", "a" }, { "1", "b" } };

        Utils.Merge(target, source).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TwoObjectsWithSameKeyAndDifferentValues()
    {
        var target = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?> { { "a", "a" }, { "b", "b" } },
                    new Dictionary<string, object?> { { "a", "aa" } }
                }
            }
        };
        var source = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    Undefined.Create(),
                    new Dictionary<string, object?> { { "b", "bb" } }
                }
            }
        };
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?> { { "a", "a" }, { "b", "b" } },
                    new Dictionary<string, object?> { { "a", "aa" }, { "b", "bb" } }
                }
            }
        };

        Utils.Merge(target, source).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TwoObjectsWithSameKeyAndDifferentListValues()
    {
        var target = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        {
                            "baz",
                            new List<object?> { "15" }
                        }
                    }
                }
            }
        };
        var source = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        {
                            "baz",
                            new List<object?> { Undefined.Create(), "16" }
                        }
                    }
                }
            }
        };
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        {
                            "baz",
                            new List<object?> { "15", "16" }
                        }
                    }
                }
            }
        };

        Utils.Merge(target, source).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TwoObjectsWithSameKeyAndDifferentValuesIntoList()
    {
        var target = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { new Dictionary<string, object?> { { "a", "b" } } }
            }
        };
        var source = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { new Dictionary<string, object?> { { "c", "d" } } }
            }
        };
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?> { { "a", "b" }, { "c", "d" } }
                }
            }
        };

        Utils.Merge(target, source).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TrueIntoNull()
    {
        var result = Utils.Merge(null, true);
        var expected = new List<object?> { null, true };

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_NullIntoList()
    {
        var result = Utils.Merge(null, new List<object?> { 42 });
        var expected = new List<object?> { null, 42 };

        result.Should().BeEquivalentTo(expected);
        result.Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_NullIntoSet()
    {
        var result = Utils.Merge(null, new HashSet<object?> { "foo" });
        var expected = new List<object?> { null, "foo" };

        result.Should().BeEquivalentTo(expected);
        result.Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_StringIntoSet()
    {
        var result = Utils.Merge(new HashSet<object?> { "foo" }, "bar");
        var expected = new HashSet<object?> { "foo", "bar" };

        result.Should().BeEquivalentTo(expected);
        result.Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Merge_TwoObjectsWithSameKey()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?> { { "a", "b" } },
            new Dictionary<string, object?> { { "a", "c" } }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "a",
                new List<object?> { "b", "c" }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("a");
        map["a"].Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_StandaloneAndObjectIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?> { { "foo", "bar" } },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new Dictionary<string, object?> { { "first", "123" } }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    "bar",
                    new Dictionary<string, object?> { { "first", "123" } }
                }
            }
        };

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_StandaloneAndTwoObjectsIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?>
                    {
                        "bar",
                        new Dictionary<string, object?> { { "first", "123" } }
                    }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new Dictionary<string, object?> { { "second", "456" } }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?>
                {
                    { "0", "bar" },
                    {
                        "1",
                        new Dictionary<string, object?> { { "first", "123" } }
                    },
                    { "second", "456" }
                }
            }
        };

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_ObjectSandwichedByTwoStandalonesIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?>
                    {
                        "bar",
                        new Dictionary<string, object?> { { "first", "123" }, { "second", "456" } }
                    }
                }
            },
            new Dictionary<string, object?> { { "foo", "baz" } }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    "bar",
                    new Dictionary<string, object?> { { "first", "123" }, { "second", "456" } },
                    "baz"
                }
            }
        };

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TwoListsIntoList()
    {
        var result1 = Utils.Merge(
            new List<object?> { "foo" },
            new List<object?> { "bar", "xyzzy" }
        );
        var expected1 = new List<object?> { "foo", "bar", "xyzzy" };

        result1.Should().BeEquivalentTo(expected1);
        result1.Should().BeOfType<List<object?>>();

        var result2 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "bar", "xyzzy" }
                }
            }
        );
        var expected2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "baz", "bar", "xyzzy" }
            }
        };

        result2.Should().BeEquivalentTo(expected2);

        var map = (IDictionary<object, object?>)result2;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_TwoSetsIntoSet()
    {
        var result1 = Utils.Merge(
            new HashSet<object?> { "foo" },
            new HashSet<object?> { "bar", "xyzzy" }
        );
        var expected1 = new HashSet<object?> { "foo", "bar", "xyzzy" };

        result1.Should().BeEquivalentTo(expected1);
        result1.Should().BeOfType<HashSet<object?>>();

        var result2 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "bar", "xyzzy" }
                }
            }
        );
        var expected2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?> { "baz", "bar", "xyzzy" }
            }
        };

        result2.Should().BeEquivalentTo(expected2);

        var map = (IDictionary<object, object?>)result2;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Merge_SetIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "bar" }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "baz", "bar" }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_ListIntoSet()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "bar" }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?> { "baz", "bar" }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Merge_SetIntoListWithMultipleElements()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "bar", "xyzzy" }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "baz", "bar", "xyzzy" }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_ObjectIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "bar" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new Dictionary<string, object?> { { "baz", "xyzzy" } }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?> { { "0", "bar" }, { "baz", "xyzzy" } }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void Merge_ListIntoObject()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new Dictionary<string, object?> { { "bar", "baz" } }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "xyzzy" }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?> { { "bar", "baz" }, { "0", "xyzzy" } }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void Merge_SetWithUndefinedWithAnotherSet()
    {
        var undefined = Undefined.Create();

        var result1 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "bar" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { undefined, "baz" }
                }
            }
        );
        var expected1 = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?> { "bar", "baz" }
            }
        };

        result1.Should().BeEquivalentTo(expected1);

        var map1 = (IDictionary<object, object?>)result1;
        map1.Should().ContainKey("foo");
        map1["foo"].Should().BeOfType<HashSet<object?>>();

        var result2 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { undefined, "bar" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "baz" }
                }
            }
        );
        var expected2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?> { "bar", "baz" }
            }
        };

        result2.Should().BeEquivalentTo(expected2);

        var map2 = (IDictionary<object, object?>)result2;
        map2.Should().ContainKey("foo");
        map2["foo"].Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Merge_SetOfMapsWithAnotherSetOfMaps()
    {
        var result1 = Utils.Merge(
            new HashSet<object?> { new Dictionary<string, object?> { { "bar", "baz" } } },
            new HashSet<object?> { new Dictionary<string, object?> { { "baz", "xyzzy" } } }
        );
        var expected1 = new HashSet<object?>
        {
            new Dictionary<string, object?> { { "bar", "baz" }, { "baz", "xyzzy" } }
        };

        result1.Should().BeEquivalentTo(expected1);
        result1.Should().BeOfType<HashSet<object?>>();

        var result2 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { new Dictionary<string, object?> { { "bar", "baz" } } }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { new Dictionary<string, object?> { { "baz", "xyzzy" } } }
                }
            }
        );
        var expected2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?>
                {
                    new Dictionary<string, object?> { { "bar", "baz" }, { "baz", "xyzzy" } }
                }
            }
        };

        result2.Should().BeEquivalentTo(expected2);

        var map = (IDictionary<object, object?>)result2;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Combine_BothLists()
    {
        var a = new List<int> { 1 };
        var b = new List<int> { 2 };
        var combined = Utils.Combine<int>(a, b);

        a.Should().BeEquivalentTo(new List<int> { 1 });
        b.Should().BeEquivalentTo(new List<int> { 2 });
        combined.Should().NotBeSameAs(a);
        combined.Should().NotBeSameAs(b);
        combined.Should().BeEquivalentTo(new List<int> { 1, 2 });
    }

    [Fact]
    public void Combine_OneListOneNonList()
    {
        const int aN = 1;
        var a = new List<int> { aN };
        const int bN = 2;
        var b = new List<int> { bN };

        var combinedAnB = Utils.Combine<int>(aN, b);
        b.Should().BeEquivalentTo(new List<int> { bN });
        combinedAnB.Should().BeEquivalentTo(new List<int> { 1, 2 });

        var combinedABn = Utils.Combine<int>(a, bN);
        a.Should().BeEquivalentTo(new List<int> { aN });
        combinedABn.Should().BeEquivalentTo(new List<int> { 1, 2 });
    }

    [Fact]
    public void Combine_NeitherIsList()
    {
        const int a = 1;
        const int b = 2;
        var combined = Utils.Combine<int>(a, b);

        combined.Should().BeEquivalentTo(new List<int> { 1, 2 });
    }

    [Fact]
    public void Combine_ListAndScalarPreservesOrder()
    {
        Utils
            .Combine<string>(new List<string> { "a" }, "b")
            .Should()
            .BeEquivalentTo(new List<string> { "a", "b" });
        Utils
            .Combine<int>(1, new List<int> { 2, 3 })
            .Should()
            .BeEquivalentTo(new List<int> { 1, 2, 3 });
    }

    [Fact]
    public void Combine_WithListLimit_UnderAndOverLimit()
    {
        var under = Utils.CombineWithLimit(
            new List<object?> { "a", "b" },
            "c",
            new DecodeOptions { ListLimit = 10 }
        );
        under.Should().BeOfType<List<object?>>();
        under.Should().BeEquivalentTo(new List<object?> { "a", "b", "c" });

        var atLimit = Utils.CombineWithLimit(
            new List<object?> { "a", "b" },
            "c",
            new DecodeOptions { ListLimit = 3 }
        );
        atLimit.Should().BeOfType<List<object?>>();
        atLimit.Should().BeEquivalentTo(new List<object?> { "a", "b", "c" });

        var over = Utils.CombineWithLimit(
            new List<object?> { "a", "b", "c" },
            "d",
            new DecodeOptions { ListLimit = 3 }
        );
        over.Should().BeOfType<Dictionary<object, object?>>();
        over.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c",
                    ["3"] = "d"
                }
            );
        Utils.IsOverflow(over).Should().BeTrue();
    }

    [Fact]
    public void Combine_WithListLimit_ZeroConvertsToMap()
    {
        var combined = Utils.CombineWithLimit(
            new List<object?>(),
            "a",
            new DecodeOptions { ListLimit = 0 }
        );
        combined.Should().BeOfType<Dictionary<object, object?>>();
        combined.Should().BeEquivalentTo(new Dictionary<object, object?> { ["0"] = "a" });
    }

    [Fact]
    public void Combine_WithNegativeListLimitConvertsToMapOrThrows()
    {
        var combined = Utils.CombineWithLimit(
            new List<object?>(),
            "a",
            new DecodeOptions { ListLimit = -1 }
        );
        combined.Should().BeEquivalentTo(new Dictionary<object, object?> { ["0"] = "a" });
        Utils.IsOverflow(combined).Should().BeTrue();

        Action act = () => Utils.CombineWithLimit(
            new List<object?>(),
            "a",
            new DecodeOptions { ListLimit = -1, ThrowOnLimitExceeded = true }
        );
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("List limit exceeded. Only -1 elements allowed in a list.");
    }

    [Fact]
    public void Combine_WithOverflowObject_AppendsAtNextIndex()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var combined = Utils.CombineWithLimit(overflow, "c", new DecodeOptions { ListLimit = 10 });
        combined.Should().BeSameAs(overflow);
        combined.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c"
                }
            );
    }

    [Fact]
    public void Combine_WithOverflowObject_SpreadsOnlyOneLevelAndTracksLastIndex()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);

        var combined = Utils.CombineWithLimit(overflow, new List<object?> { "c", "d" }, options);
        combined.Should().BeSameAs(overflow);
        Utils.CombineWithLimit(overflow, new List<object?>(), options).Should().BeSameAs(overflow);
        Utils.CombineWithLimit(overflow, new List<object?> { new List<object?> { "e", "f" } }, options);
        Utils.CombineWithLimit(overflow, "g", options);

        combined.Should().BeEquivalentTo(new Dictionary<object, object?>
        {
            ["0"] = "a",
            ["1"] = "b",
            ["2"] = "c",
            ["3"] = "d",
            ["4"] = new List<object?> { "e", "f" },
            ["5"] = "g"
        });
    }

    // Decode never hands CombineWithLimit a SparseList or a hand-built overflow map today: its callers pass parsed
    // strings, decoder results and comma lists. These tests pin the internal contract for such operands, which
    // follows qs utils.combine for JavaScript sparse arrays and overflow objects.

    [Fact]
    public void Combine_OverflowWithSparseList_OffsetsElementsAndCountsHolesTowardsTheNextIndex()
    {
        // const o = utils.combine(['a'], 'b', 1); const s = []; s[2] = 'x'; s[4] = 'y';
        // utils.combine(o, s, 1) -> 'x' at 4, 'y' at 6, next append at 7. Node also writes the holes 2, 3 and 5
        // as own keys holding undefined; QsNet leaves holes absent.
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        var sparse = new SparseList { [2] = "x", [4] = "y" };

        Utils.CombineWithLimit(overflow, sparse, options).Should().BeSameAs(overflow);
        overflow.Should().BeEquivalentTo(
            new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b", ["4"] = "x", ["6"] = "y" }
        );
        Utils.GetOverflowMaxIndex(overflow).Should().Be(6);

        // A trailing hole still counts: s = []; s[1] = 'x'; s.length = 3 puts 'x' at 3 and the next append at 5.
        var trailing = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        var withTrailingHole = new SparseList { [1] = "x" };
        withTrailingHole.Add(Undefined.Instance);
        withTrailingHole.LogicalLength.Should().Be(3);

        Utils.CombineWithLimit(trailing, withTrailingHole, options);
        Utils.CombineWithLimit(trailing, "z", options);

        trailing.Should().BeEquivalentTo(
            new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b", ["3"] = "x", ["5"] = "z" }
        );
        Utils.GetOverflowMaxIndex(trailing).Should().Be(5);
    }

    [Fact]
    public void Combine_OverflowWithOverflow_KeepsNamedKeysAndMovesGeneratedIndicesExactly()
    {
        var options = new DecodeOptions { ListLimit = 1 };

        // A named key keeps its name. Node: utils.combine(o, { 0: 'p', 1: 'q', x: 'named' (overflow) }) writes
        // 'named' at NaN (Decision D9).
        var target = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        var named = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "p" }, "q", options);
        named["x"] = "named";

        Utils.CombineWithLimit(target, named, options).Should().BeSameAs(target);
        target.Should().BeEquivalentTo(
            new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b", ["2"] = "p", ["3"] = "q", ["x"] = "named" }
        );
        Utils.GetOverflowMaxIndex(target).Should().Be(3);

        // An index appended past 2^53 - 1 moves with the rest, in exact 64-bit arithmetic. Node:
        // utils.combine(o, qs.parse('a[9007199254740991]=v&a=w').a) puts 'v' at 9007199254740992 (2 + 2^53 - 1
        // rounds to 2^53) and 'w' at 9007199254740994 (Decision D9).
        var past = Utils.MarkOverflow(
            new Dictionary<object, object?> { ["9007199254740991"] = "v" },
            Utils.MaxSafeArrayIndex
        );
        Utils.CombineWithLimit(past, "w", options);
        var front = (Dictionary<object, object?>)Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);

        Utils.CombineWithLimit(front, past, options);
        Utils.CombineWithLimit(front, "z", options);

        front.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["9007199254740993"] = "v",
                ["9007199254740994"] = "w",
                ["9007199254740995"] = "z"
            }
        );
        Utils.GetOverflowMaxIndex(front).Should().Be(9_007_199_254_740_995L);
    }

    [Fact]
    public void Combine_ListOrScalarWithSparseList_KeepsTheHolesLikeConcat()
    {
        // const s = []; s[2] = 'c';
        // utils.combine(['a'], s) -> ['a', , , 'c']; utils.combine('s', s) -> ['s', , , 'c'];
        // utils.combine(s, 's') -> [, , 'c', 's']; utils.combine('s', s, 3) -> { 0: 's', 3: 'c' } (overflow)
        var options = new DecodeOptions();
        var sparse = new SparseList { [2] = "c" };

        AssertSparse(Utils.CombineWithLimit(new List<object?> { "a" }, sparse, options), 4, (0, "a"), (3, "c"));
        AssertSparse(Utils.CombineWithLimit("s", sparse, options), 4, (0, "s"), (3, "c"));
        AssertSparse(Utils.CombineWithLimit(sparse, "s", options), 4, (2, "c"), (3, "s"));

        // Holes count towards the limit, as the length of a JavaScript array does.
        var overflow = Utils.CombineWithLimit("s", sparse, new DecodeOptions { ListLimit = 3 });
        overflow.Should().BeEquivalentTo(new Dictionary<object, object?> { ["0"] = "s", ["3"] = "c" });
        Utils.GetOverflowMaxIndex(overflow).Should().Be(3);
        sparse.LogicalLength.Should().Be(3);

        static void AssertSparse(object combined, long length, params (long Index, string Value)[] elements)
        {
            var list = combined.Should().BeOfType<SparseList>().Subject;
            list.LogicalLength.Should().Be(length);
            list.PresentLongIndices().Should().Equal(elements.Select(e => e.Index));
            foreach (var (index, value) in elements)
                list[index].Should().Be(value);
        }
    }

    [Fact]
    public void Combine_WithPlainMap_DoesNotUseOverflowBehavior()
    {
        var plain = new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b" };
        Utils.IsOverflow(plain).Should().BeFalse();

        var combined = Utils.CombineWithLimit(plain, "c", new DecodeOptions { ListLimit = 10 });
        combined.Should().BeEquivalentTo(new List<object?> { plain, "c" });
    }

    [Fact]
    public void Merge_WithOverflowObject_AppendsAtNextIndex()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge(overflow, "c");
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c"
                }
            );
        Utils.IsOverflow(merged).Should().BeTrue();
    }

    [Fact]
    public void Merge_WithPlainMap_UsesValueAsKey()
    {
        var obj = new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b" };
        Utils.IsOverflow(obj).Should().BeFalse();

        var merged = Utils.Merge(obj, "c", new DecodeOptions { StrictMerge = false });
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["c"] = true
                }
            );
    }

    [Fact]
    public void Merge_OverflowObjectIntoPrimitive_ShiftsIndices()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "b" },
            "c",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge("a", overflow);
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c"
                }
            );
        Utils.IsOverflow(merged).Should().BeTrue();
    }

    [Fact]
    public void Merge_OverflowRespectsExistingNumericKeys()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        Utils.IsOverflow(overflow).Should().BeTrue();

        var target = new Dictionary<object, object?> { ["5"] = "x" };
        var merged = Utils.Merge(target, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "c", options);
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["5"] = "x",
                    ["6"] = "c"
                }
            );
    }

    [Fact]
    public void Merge_OverflowTracksIntegerKeys()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);

        var target = new Dictionary<object, object?> { [5] = "x" };
        var merged = Utils.Merge(target, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "c", options);
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    [5] = "x",
                    ["6"] = "c"
                }
            );
    }

    [Fact]
    public void Merge_OverflowIgnoresNonCanonicalStringIndices()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);

        var target = new Dictionary<object, object?> { ["010"] = "x" };
        var merged = Utils.Merge(target, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "c", options);
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["010"] = "x",
                    ["2"] = "c"
                }
            );
    }

    [Fact]
    public void ShouldNotAdvanceOverflowMaxIndexWhenUndefinedIterableSlotsAreMerged()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge(overflow, new List<object?> { Undefined.Create(), Undefined.Create() });
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "c", options);
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["2"] = "c"
                }
            );
    }

    [Fact]
    public void ShouldPreserveNumericAndStringKeysWhenMergingNullWithMixedKeyOverflowMap()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        ((IDictionary)overflow)["meta"] = "m";

        // qs keeps the null target at index 0 and shifts the indices; other keys stay as they are (D9).
        var merged = Utils.Merge(null, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = null,
                    ["1"] = "a",
                    ["2"] = "b",
                    ["meta"] = "m"
                }
            );

        var appended = Utils.CombineWithLimit(merged, "c", new DecodeOptions { ListLimit = 10 });
        appended.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = null,
                    ["1"] = "a",
                    ["2"] = "b",
                    ["meta"] = "m",
                    ["3"] = "c"
                }
            );
    }

    [Fact]
    public void ShouldShiftNumericKeysOnlyWhenMergingScalarWithMixedKeyOverflowMap()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var overflow = Utils.CombineWithLimit(new List<object?> { "a" }, "b", options);
        ((IDictionary)overflow)["meta"] = "m";

        var merged = Utils.Merge("root", overflow);
        Utils.IsOverflow(merged).Should().BeTrue();
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "root",
                    ["1"] = "a",
                    ["2"] = "b",
                    ["meta"] = "m"
                }
            );
    }

    [Fact]
    public void ShouldUpdateOverflowMaxIndexOnlyForSupportedKeyTypes()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a", "b" },
            "c",
            new DecodeOptions { ListLimit = 2 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var marker = new object();
        var merged = Utils.Merge(
            overflow,
            new Dictionary<object, object?>
            {
                [-1] = "neg",
                [5] = "int",
                [7L] = "long",
                [long.MaxValue] = "too-big",
                ["010"] = "leading-zero",
                ["meta"] = "meta",
                [marker] = "marker"
            }
        );

        var dict = merged.Should().BeOfType<Dictionary<object, object?>>().Subject;
        dict["meta"].Should().Be("meta");
        dict[marker].Should().Be("marker");

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 20 });
        appended.Should().BeOfType<Dictionary<object, object?>>()
            .Which.Should().Contain(new KeyValuePair<object, object?>("8", "tail"));
    }

    [Fact]
    public void ShouldSkipUndefinedTailInListOfMapsWhenParseListsIsFalse()
    {
        var result = Utils.Merge(
            new List<object?> { new Dictionary<string, object?> { ["a"] = "1" } },
            new List<object?>
            {
                new Dictionary<string, object?> { ["b"] = "2" },
                Undefined.Create()
            },
            new DecodeOptions { ParseLists = false }
        );

        // Like qs, merge ignores ParseLists and skips the hole; compaction drops holes later.
        result.Should()
            .BeEquivalentTo(
                new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["a"] = "1",
                        ["b"] = "2"
                    }
                }
            );
    }

    [Fact]
    public void ShouldIgnoreUndefinedSourceWhenTargetIsMap()
    {
        Utils.Merge(
            new Dictionary<string, object?> { ["a"] = "b" },
            Undefined.Create()
        ).Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b" });
    }

    [Fact]
    public void ShouldPreserveOverflowTrackingWhenMergingNonGenericDictionaryWithScalar()
    {
        IDictionary overflow = new Hashtable
        {
            ["0"] = "a",
            ["1"] = "b"
        };
        MarkAsOverflow(overflow, 1);

        var merged = Utils.Merge(overflow, "c");

        merged.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c"
            }
        );
        Utils.IsOverflow(merged).Should().BeTrue();
    }

    [Fact]
    public void ShouldPreserveOverflowTrackingWhenMergingNonGenericDictionaryWithMap()
    {
        IDictionary overflow = new Hashtable
        {
            ["0"] = "a",
            ["1"] = "b"
        };
        MarkAsOverflow(overflow, 1);

        var merged = Utils.Merge(overflow, new Hashtable { ["meta"] = "m" });
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 10 });
        appended.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["meta"] = "m",
                ["2"] = "tail"
            }
        );
    }

    [Fact]
    public void ShouldPreserveSparseOffsetsWhenMergingOverflowMapWithIterable()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        // An array merging into an overflow map merges as an array does (qs 6.17.2): a taken index appends the
        // value after the highest one.
        var merged = Utils.Merge(overflow, new List<object?> { "c", Undefined.Create(), "d" });

        merged.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c",
                ["3"] = "d"
            }
        );
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 10 });
        appended.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c",
                ["3"] = "d",
                ["4"] = "tail"
            }
        );
    }

    [Fact]
    public void ShouldPreserveLeadingUndefinedOffsetWhenMergingOverflowMapWithIterable()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge(overflow, new List<object?> { Undefined.Create(), "c" });

        merged.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c"
            }
        );
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 10 });
        appended.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b",
                ["2"] = "c",
                ["3"] = "tail"
            }
        );
    }

    [Fact]
    public void ShouldReturnUnchangedWhenMergingOverflowMapWithUndefinedSource()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );

        var merged = Utils.Merge(overflow, Undefined.Create());

        merged.Should().BeSameAs(overflow);
        merged.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "a",
                ["1"] = "b"
            }
        );
    }

    [Fact]
    public void ShouldTrackOverflowMaxIndexWhenListTargetMergedWithOverflowSource()
    {
        var overflow = Utils.CombineWithLimit(
            new List<object?> { "a" },
            "b",
            new DecodeOptions { ListLimit = 1 }
        );
        Utils.IsOverflow(overflow).Should().BeTrue();

        var merged = Utils.Merge(new List<object?> { "x" }, overflow);
        Utils.IsOverflow(merged).Should().BeTrue();

        var appended = Utils.CombineWithLimit(merged, "tail", new DecodeOptions { ListLimit = 10 });
        appended.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "x",
                ["1"] = "a",
                ["2"] = "b",
                ["3"] = "tail"
            }
        );
    }

    [Fact]
    public void ShouldReplaceUndefinedSlotsInListOfMapsWhenSourceHasMap()
    {
        var target = new List<object?>
        {
            Undefined.Create(),
            new Dictionary<string, object?> { ["a"] = "1" }
        };
        var source = new List<object?>
        {
            new Dictionary<string, object?> { ["b"] = "2" }
        };

        var merged = Utils.Merge(target, source);

        merged.Should().BeEquivalentTo(
            new List<object?>
            {
                new Dictionary<string, object?> { ["b"] = "2" },
                new Dictionary<string, object?> { ["a"] = "1" }
            }
        );
    }

    [Fact]
    public void InterpretNumericEntities_ReturnsInputUnchangedWhenThereAreNoEntities()
    {
        Utils.InterpretNumericEntities("hello world").Should().Be("hello world");
        Utils.InterpretNumericEntities("100% sure").Should().Be("100% sure");
    }

    [Fact]
    public void InterpretNumericEntities_DecodesASingleDecimalEntity()
    {
        Utils.InterpretNumericEntities("A = &#65;").Should().Be("A = A");
        Utils.InterpretNumericEntities("&#48;&#49;&#50;").Should().Be("012");
    }

    [Fact]
    public void InterpretNumericEntities_DecodesMultipleEntitiesInASentence()
    {
        const string input = "Hello &#87;&#111;&#114;&#108;&#100;!";
        const string expected = "Hello World!";
        Utils.InterpretNumericEntities(input).Should().Be(expected);
    }

    [Fact]
    public void InterpretNumericEntities_DecodesSurrogatePairRepresentedAsTwoDecimalEntities()
    {
        // U+1F4A9 (💩) as surrogate halves: 55357 (0xD83D), 56489 (0xDCA9)
        Utils.InterpretNumericEntities("&#55357;&#56489;").Should().Be("💩");
    }

    [Fact]
    public void InterpretNumericEntities_EntitiesCanAppearAtStringBoundaries()
    {
        Utils.InterpretNumericEntities("&#65;BC").Should().Be("ABC");
        Utils.InterpretNumericEntities("ABC&#33;").Should().Be("ABC!");
        Utils.InterpretNumericEntities("&#65;").Should().Be("A");
    }

    [Fact]
    public void InterpretNumericEntities_MixesLiteralsAndEntities()
    {
        // '=' is 61
        Utils.InterpretNumericEntities("x&#61;y").Should().Be("x=y");
        Utils.InterpretNumericEntities("x=&#61;y").Should().Be("x==y");
    }

    [Fact]
    public void InterpretNumericEntities_MalformedOrUnsupportedPatternsRemainUnchanged()
    {
        // No digits
        Utils.InterpretNumericEntities("&#;").Should().Be("&#;");
        // Missing terminating semicolon
        Utils.InterpretNumericEntities("&#12").Should().Be("&#12");
        // Hex form is not interpreted, as in qs 6.17.1
        Utils.InterpretNumericEntities("&#x41;").Should().Be("&#x41;");
        // Space inside
        Utils.InterpretNumericEntities("&# 12;").Should().Be("&# 12;");
        // Negative / non-digit after '#'
        Utils.InterpretNumericEntities("&#-12;").Should().Be("&#-12;");
        // Mixed garbage
        Utils.InterpretNumericEntities("&#+;").Should().Be("&#+;");
    }

    [Fact]
    public void InterpretNumericEntities_OutOfRangeCodePointsBecomeReplacementCharacter()
    {
        // Max valid is 0x10FFFF (1114111). One above is not a code point, so it becomes U+FFFD (Decision A).
        Utils.InterpretNumericEntities("&#1114112;").Should().Be("\uFFFD");
    }

    [Fact]
    public void InterpretNumericEntities_LeavesHexEntitiesLiteral()
    {
        // qs 6.17.1 recognizes decimal references only (Decision D4).
        Utils.InterpretNumericEntities("&#x41;").Should().Be("&#x41;");
        Utils.InterpretNumericEntities("&#x6d;").Should().Be("&#x6d;");
        Utils.InterpretNumericEntities("&#X41;").Should().Be("&#X41;");
        Utils.InterpretNumericEntities("&#x10FFFF;").Should().Be("&#x10FFFF;");
    }

    [Fact]
    public void InterpretNumericEntities_AcceptsMaxValidDecimalAndReplacesBeyond()
    {
        Utils.InterpretNumericEntities("&#1114111;").Should().Be(char.ConvertFromUtf32(0x10FFFF));
        Utils.InterpretNumericEntities("&#1114112;").Should().Be("\uFFFD");
        // Bounded parsing: a huge digit run becomes U+FFFD instead of overflowing.
        Utils.InterpretNumericEntities("&#99999999999999999999;").Should().Be("\uFFFD");
    }

    [Fact]
    public void InterpretNumericEntities_AcceptsLeadingZerosAndOnlyAsciiDigits()
    {
        Utils.InterpretNumericEntities("&#0065;").Should().Be("A");
        // Arabic-Indic digits are not ASCII decimal digits.
        Utils.InterpretNumericEntities("&#\u0661\u0662;").Should().Be("&#\u0661\u0662;");
    }

    [Fact]
    public void InterpretNumericEntities_EmptyHexDigitsRemainUnchanged()
    {
        Utils.InterpretNumericEntities("&#x;").Should().Be("&#x;");
        Utils.InterpretNumericEntities("&#X;").Should().Be("&#X;");
    }

    [Fact]
    public void InterpretNumericEntities_DecodesSurrogateHalvesIntoAPair()
    {
        // U+1F4A9 as surrogate halves: 0xD83D, 0xDCA9
        Utils.InterpretNumericEntities("&#55357;&#56489;").Should().Be("💩");
        // A lone half is not a character, so it becomes U+FFFD (Decision A).
        Utils.InterpretNumericEntities("&#55357;").Should().Be("\uFFFD");
    }

    [Fact]
    public void InterpretNumericEntities_MixedDecimalAndHexEntities()
    {
        Utils.InterpretNumericEntities("A = &#x41; and &#66;").Should().Be("A = &#x41; and B");
    }

    [Fact]
    public void InterpretNumericEntities_InvalidHexEntitiesRemainUnchanged()
    {
        Utils.InterpretNumericEntities("&#xZZ;").Should().Be("&#xZZ;"); // non-hex digits
        Utils.InterpretNumericEntities("&#x1G;").Should().Be("&#x1G;"); // invalid hex digit
        Utils.InterpretNumericEntities("&#x41").Should().Be("&#x41"); // missing semicolon
    }

    [Fact]
    public void Apply_OnScalarAndList()
    {
        Utils.Apply<int>(3, x => x * 2).Should().Be(6);
        Utils
            .Apply<int>(new List<int> { 1, 2 }, x => x + 1)
            .Should()
            .BeEquivalentTo(new List<int> { 2, 3 });
    }

    [Fact]
    public void IsNonNullishPrimitive_TreatsUriAsPrimitiveHonorsSkipNullsForEmptyString()
    {
        Utils.IsNonNullishPrimitive(new Uri("https://example.com")).Should().BeTrue();
        Utils.IsNonNullishPrimitive("", true).Should().BeFalse();
    }

    [Fact]
    public void IsEmpty_EmptyCollectionsAndMaps()
    {
        Utils.IsEmpty(new Dictionary<string, object?>()).Should().BeTrue();
    }

    [Fact]
    public void ToObjectKeyedDictionary_Converts_NonGeneric_IDictionary()
    {
        // arrange
        IDictionary src = new Hashtable { ["a"] = 1, ["2"] = "b" };

        // act
        var result = Utils.ToObjectKeyedDictionary(src);

        // assert – same contents, but a different instance
        result.Should().Equal(new Dictionary<object, object?> { ["a"] = 1, ["2"] = "b" });

        // cast to object so the types match the generic constraint
        Assert.NotSame(src, result);
    }

    [Fact]
    public void ConvertDictionaryToStringKeyed_Does_Not_Copy_If_Already_StringKeyed()
    {
        var src = new Dictionary<string, object?> { ["a"] = 7 };

        var res = Utils.ConvertDictionaryToStringKeyed(src);

        res.Should().BeSameAs(src);
    }

    [Fact]
    public void Merge_WithNullValues()
    {
        Utils
            .Merge(null, new List<object?> { 42 })
            .Should()
            .BeEquivalentTo(new List<object?> { null, 42 });
        Utils.Merge(null, true).Should().BeEquivalentTo(new List<object?> { null, true });
    }

    [Fact]
    public void Merge_MapsAndArrays()
    {
        var dict1 = new Dictionary<string, object?> { { "a", "b" } };
        var dict2 = new Dictionary<string, object?> { { "a", "c" } };
        var dict3 = new Dictionary<string, object?> { { "a", dict2 } };

        Utils
            .Merge(dict1, dict2)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { "b", "c" }
                    }
                }
            );
        Utils
            .Merge(dict1, dict3)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?>
                        {
                            "b",
                            new Dictionary<string, object?> { { "a", "c" } }
                        }
                    }
                }
            );

        var d1 = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    "bar",
                    new Dictionary<string, object?> { { "first", "123" } }
                }
            }
        };
        var d2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?> { { "second", "456" } }
            }
        };

        var expected1 = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?>
                {
                    { "0", "bar" },
                    {
                        "1",
                        new Dictionary<string, object?> { { "first", "123" } }
                    },
                    { "second", "456" }
                }
            }
        };
        Utils.Merge(d1, d2).Should().BeEquivalentTo(expected1);

        var a = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "baz" }
            }
        };
        var b = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "bar", "xyzz" }
            }
        };
        Utils
            .Merge(a, b)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    {
                        "foo",
                        new List<object?> { "baz", "bar", "xyzz" }
                    }
                }
            );

        var x = new Dictionary<string, object?> { { "foo", "baz" } };
        Utils
            .Merge(x, "bar", new DecodeOptions { StrictMerge = false })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { { "foo", "baz" }, { "bar", true } });
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_Converts_Nested_Lists_And_Dicts()
    {
        // root: { "x": [ {"a":1}, [ {"b":2}, {"c":3} ], 4 ] }
        var dict1 = new Dictionary<object, object?> { ["a"] = 1 };
        var dict2 = new Dictionary<object, object?> { ["b"] = 2 };
        var dict3 = new Dictionary<object, object?> { ["c"] = 3 };

        var innerList = new List<object?> { dict2, dict3 };
        var topList = new List<object?> { dict1, innerList, 4 };

        var root = new Dictionary<object, object?> { ["x"] = topList };

        var result = Utils.ToStringKeyDeepNonRecursive(root);

        result.Should().ContainKey("x");
        var outTopList = result["x"] as List<object?>;
        outTopList.Should().NotBeNull();

        var outDict1 = outTopList[0] as Dictionary<string, object?>;
        outDict1.Should().NotBeNull();
        outDict1["a"].Should().Be(1);

        var outInnerList = outTopList[1] as List<object?>;
        outInnerList.Should().NotBeNull();

        var outDict2 = outInnerList[0] as Dictionary<string, object?>;
        var outDict3 = outInnerList[1] as Dictionary<string, object?>;
        outDict2.Should().NotBeNull();
        outDict3.Should().NotBeNull();
        outDict2["b"].Should().Be(2);
        outDict3["c"].Should().Be(3);

        outTopList[2].Should().Be(4);
    }

    [Fact]
    public void EnsureAstralCharactersAtSegmentLimitMinus1OrSegmentLimitEncodeAs4ByteSequences()
    {
        var segField = typeof(Utils).GetField("SegmentLimit",
            BindingFlags.NonPublic | BindingFlags.Static);
        var segmentLimit = segField is null
            ? 1024 // fallback to current default to avoid breaking if refactoring hides the field
            : (int)(segField.IsLiteral ? segField.GetRawConstantValue()! : segField.GetValue(null)!);
        // Ensure astral characters at SegmentLimit-1/SegmentLimit encode as 4-byte sequences
        var s = new string('a', segmentLimit - 1) + "\U0001F600" + "b";
        var encoded = Utils.Encode(s, Encoding.UTF8, Format.Rfc3986);
        Assert.Contains("%F0%9F%98%80", encoded);
    }

    [Fact]
    public void EnsureAstralCharactersAtSegmentLimitEncodeAs4ByteSequences()
    {
        var segField = typeof(Utils).GetField("SegmentLimit",
            BindingFlags.NonPublic | BindingFlags.Static);
        var segmentLimit = segField is null
            ? 1024
            : (int)(segField.IsLiteral ? segField.GetRawConstantValue()! : segField.GetValue(null)!);
        // Astral character starts exactly at the chunk boundary (index == SegmentLimit)
        var s = new string('a', segmentLimit) + "\U0001F600" + "b";
        var encoded = Utils.Encode(s, Encoding.UTF8, Format.Rfc3986);
        Assert.Contains("%F0%9F%98%80", encoded);
    }

    #region To Dictionary tests

    #endregion

    #region Branch tests

    [Fact]
    public void IsEmpty_ReturnsTrueForNullAndUndefined_AndHandlesStrings()
    {
        Utils.IsEmpty(null).Should().BeTrue();
        Utils.IsEmpty(Undefined.Instance).Should().BeTrue();
        Utils.IsEmpty(string.Empty).Should().BeTrue();
        Utils.IsEmpty("x").Should().BeFalse();
    }

    [Fact]
    public void IsEmpty_EnumerableWithNonDisposableEnumerator_CoversHasAnyBothOutcomes()
    {
        // Enumerator does not implement IDisposable: covers the HasAny branch where cast to IDisposable is null
        Utils.IsEmpty(new NonDisposableEmptyEnumerable()).Should().BeTrue();
        Utils.IsEmpty(new NonDisposableSingleEnumerable()).Should().BeFalse();

        // Regular enumerable (List) enumerator implements IDisposable: covers the other HasAny branch
        Utils.IsEmpty(new List<int>()).Should().BeTrue();
        Utils.IsEmpty(new List<int> { 1 }).Should().BeFalse();
    }

    [Fact]
    public void Apply_DefaultBranch_WhenTypeMismatch_ReturnsOriginalValue()
    {
        // T is int, value is string => should hit the default branch and return the original string
        object input = "abc";
        var result = Utils.Apply<int>(input, x => x * 2);
        result.Should().BeSameAs(input);
    }

    [Fact]
    public void IsNonNullishPrimitive_DefaultBranch_ReturnsTrueForCustomType()
    {
        // Not string/number/bool/enum/DateTime/Uri/IEnumerable/IDictionary/Undefined/null
        // Should match the default case and return true
        Utils.IsNonNullishPrimitive(new CustomType()).Should().BeTrue();
    }

    private sealed class NonDisposableEmptyEnumerable : IEnumerable
    {
        public IEnumerator GetEnumerator()
        {
            return new NonDisposableEmptyEnumerator();
        }

        private sealed class NonDisposableEmptyEnumerator : IEnumerator
        {
            public bool MoveNext()
            {
                return false;
                // empty
            }

            public void Reset()
            {
            }

            public object Current => null!;
        }
    }

    private sealed class NonDisposableSingleEnumerable : IEnumerable
    {
        public IEnumerator GetEnumerator()
        {
            return new NonDisposableSingleEnumerator();
        }

        private sealed class NonDisposableSingleEnumerator : IEnumerator
        {
            private int _state;

            public bool MoveNext()
            {
                if (_state != 0) return false;
                _state = 1;
                return true; // one item
            }

            public void Reset()
            {
                _state = 0;
            }

            public object Current => 123; // any value
        }
    }

    private sealed class CustomType;

    #endregion

    #region Compact tests

    [Fact]
    public void Compact_Removes_Undefined_From_ObjectKeyed_Dictionary()
    {
        var root = new Dictionary<object, object?>
        {
            ["a"] = Undefined.Instance,
            ["b"] = 1
        };

        var res = Utils.Compact(root);

        res.Should().ContainKey("b").And.NotContainKey("a");
        res["b"].Should().Be(1);
    }

    [Fact]
    public void Compact_Walks_Mixed_StringKeyed_And_ObjectKeyed_Maps()
    {
        var innerStringMap = new Dictionary<string, object?>
        {
            ["x"] = Undefined.Instance,
            ["y"] = 2
        };
        var root = new Dictionary<object, object?>
        {
            ["m"] = innerStringMap,
            ["k"] = 5
        };

        var res = Utils.Compact(root);

        // inner undefined key removed
        ((Dictionary<string, object?>)res["m"]!).Should().NotContainKey("x");
        ((Dictionary<string, object?>)res["m"]!)["y"].Should().Be(2);
        res["k"].Should().Be(5);
    }

    [Fact]
    public void Compact_Converts_NonGeneric_IDictionary_Inside_Dictionary_And_List()
    {
        // Two distinct non-generic maps to ensure both conversion branches execute
        IDictionary nonGenericForMap = new Hashtable
        {
            ["drop"] = Undefined.Instance,
            ["keep"] = 10
        };
        IDictionary nonGenericForList = new Hashtable
        {
            ["drop"] = Undefined.Instance,
            ["keep"] = 20
        };

        var list = new List<object?>
        {
            Undefined.Instance,
            nonGenericForList
        };

        var root = new Dictionary<object, object?>
        {
            ["list"] = list,
            ["map"] = nonGenericForMap
        };

        // allowSparseLists: false -> first Undefined removed from list
        var compacted = Utils.Compact(root);

        // map was converted to object-keyed dictionary and undefined removed
        var convertedMap = (Dictionary<object, object?>)compacted["map"]!;
        convertedMap.Should().NotContainKey("drop");
        convertedMap["keep"].Should().Be(10);

        var compactedList = (List<object?>)compacted["list"]!;
        compactedList.Should().HaveCount(1);
        var convertedInList = (Dictionary<object, object?>)compactedList[0]!;
        convertedInList.Should().ContainKey("keep").And.NotContainKey("drop");
        convertedInList["keep"].Should().Be(20);

        // Now with allowSparseLists: true -> Undefined becomes null slot
        var nonGeneric2 = new Hashtable { ["drop"] = Undefined.Instance, ["keep"] = 1 };
        var list2 = new List<object?> { Undefined.Instance, nonGeneric2 };
        var root2 = new Dictionary<object, object?> { ["list"] = list2 };
        var compacted2 = Utils.Compact(root2, true);
        var list2Result = (List<object?>)compacted2["list"]!;
        list2Result.Should().HaveCount(2);
        list2Result[0].Should().BeNull(); // sparse preserved as null
        var converted2 = (Dictionary<object, object?>)list2Result[1]!;
        converted2.Should().ContainKey("keep").And.NotContainKey("drop");
    }

    [Fact]
    public void Compact_ReusesConvertedInstanceForSharedNonGenericDictionaryReferences()
    {
        IDictionary shared = new Hashtable
        {
            ["drop"] = Undefined.Instance,
            ["keep"] = 7
        };
        var list = new List<object?> { shared };
        var root = new Dictionary<object, object?>
        {
            ["map"] = shared,
            ["list"] = list
        };

        var compacted = Utils.Compact(root);

        var mapConverted = compacted["map"].Should().BeOfType<Dictionary<object, object?>>().Subject;
        var listConverted = ((List<object?>)compacted["list"]!)[0]
            .Should().BeOfType<Dictionary<object, object?>>().Subject;

        mapConverted.Should().BeSameAs(listConverted);
        mapConverted.Should().ContainKey("keep").WhoseValue.Should().Be(7);
        mapConverted.Should().NotContainKey("drop");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Compact_MaterializesAnOriginBackedSparseListIntoItsOriginWhereverItIsReached(bool allowSparseLists)
    {
        // A sparse list promoted from a dense list keeps that list as its origin; compaction must rewrite the
        // origin in place and put it everywhere the sparse list is reached, so aliases stay one list.
        var origin = new List<object?> { "stale" };
        var nested = new Dictionary<object, object?> { ["drop"] = Undefined.Instance, ["keep"] = 1 };
        var sparse = new SparseList(origin) { [0] = nested };
        sparse[4L] = "e";
        var holder = new List<object?> { sparse };
        var root = new Dictionary<object, object?> { ["a"] = sparse, ["b"] = holder };

        var compacted = Utils.Compact(root, allowSparseLists);

        compacted["a"].Should().BeSameAs(origin);
        holder[0].Should().BeSameAs(origin);
        compacted["b"].Should().BeSameAs(holder);
        if (allowSparseLists)
            origin.Should().Equal(new object?[] { nested, null, null, null, "e" });
        else
            origin.Should().Equal(new object?[] { nested, "e" });

        // The origin's own contents are walked too.
        nested.Should().ContainKey("keep").And.NotContainKey("drop");
    }

    [Fact]
    public void Compact_ReusesConvertedMap_ForRepeatedNonGenericMapValuesInObjectDictionary()
    {
        IDictionary shared = new Hashtable { ["x"] = 1 };
        var root = new Dictionary<object, object?>
        {
            ["a"] = shared,
            ["b"] = shared
        };

        var compacted = Utils.Compact(root);

        var first = compacted["a"].Should().BeOfType<Dictionary<object, object?>>().Which;
        var second = compacted["b"].Should().BeOfType<Dictionary<object, object?>>().Which;
        second.Should().BeSameAs(first);
    }

    [Fact]
    public void Compact_ReusesConvertedMap_ForRepeatedNonGenericMapValuesInStringDictionary()
    {
        IDictionary shared = new Hashtable { ["x"] = 1 };
        var inner = new Dictionary<string, object?>
        {
            ["a"] = shared,
            ["b"] = shared
        };
        var root = new Dictionary<object, object?> { ["inner"] = inner };

        var compacted = Utils.Compact(root);
        var compactedInner = compacted["inner"].Should().BeOfType<Dictionary<string, object?>>().Which;

        compactedInner["a"].Should().BeOfType<Dictionary<object, object?>>();
        compactedInner["b"].Should().BeSameAs(compactedInner["a"]);
    }

    [Fact]
    public void Compact_Respects_Visited_Set_To_Avoid_Cycles()
    {
        var a = new Dictionary<object, object?>();
        var b = new Dictionary<object, object?>();
        a["b"] = b;
        b["a"] = a;
        a["u"] = Undefined.Instance;
        b["u"] = Undefined.Instance;

        var res = Utils.Compact(a);

        // Undefined keys removed
        res.Should().NotContainKey("u");
        var bRes = (Dictionary<object, object?>)res["b"]!;
        bRes.Should().NotContainKey("u");
        // cycle preserved without infinite recursion
        ((Dictionary<object, object?>)bRes["a"]!).Should().BeSameAs(res);
    }

    #endregion

    #region Deep Conversion Identity tests

    [Fact]
    public void ToStringKeyDeepNonRecursive_Handles_Cycle_And_Preserves_Identity()
    {
        // root -> child (IDictionary) -> back to root
        IDictionary root = new Hashtable();
        IDictionary child = new Hashtable();
        root["child"] = child;
        child["parent"] = root;

        var result = Utils.ToStringKeyDeepNonRecursive(root);

        result.Should().ContainKey("child");
        var childOut = result["child"] as Dictionary<string, object?>;
        childOut.Should().NotBeNull();
        // The child's "parent" should reference the top result dictionary
        ReferenceEquals(childOut["parent"], result).Should().BeTrue();
    }

    #endregion

    #region Normalize tests

    [Fact]
    public void Merge_NullTarget_With_SelfReferencing_NonGenericMap_KeepsNullFirst()
    {
        var map = new Hashtable();
        map["self"] = map; // self-reference

        var result = Utils.Merge(null, map);

        // qs 6.17.1 keeps a null target: [null].concat(source)
        var list = result.Should().BeOfType<List<object?>>().Subject;
        list.Should().HaveCount(2);
        list[0].Should().BeNull();
        list[1].Should().BeSameAs(map);
    }

    [Fact]
    public void Merge_MaterializesNonCollectionEnumerableTarget()
    {
        static IEnumerable<object?> Sequence()
        {
            yield return "a";
            yield return 2;
        }

        Utils.Merge(Sequence(), "b").Should().BeEquivalentTo(new List<object?> { "a", 2, "b" });
    }

    [Fact]
    public void CombineWithLimit_Throws_WhenOverflowAppendExceedsListLimit()
    {
        IDictionary overflow = new Dictionary<object, object?> { ["0"] = "a" };
        MarkAsOverflow(overflow, 0);

        Action act = () => Utils.CombineWithLimit(
            overflow,
            "b",
            new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true }
        );

        act.Should().Throw<InvalidOperationException>().WithMessage("List limit exceeded*");
    }

    [Fact]
    public void CombineWithLimit_OverflowThrowMessage_UsesPluralSuffix_WhenLimitIsNotOne()
    {
        IDictionary overflow = new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b" };
        MarkAsOverflow(overflow, 1);

        Action act = () => Utils.CombineWithLimit(
            overflow,
            "c",
            new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true }
        );

        act.Should().Throw<InvalidOperationException>().WithMessage("*2 elements*");
    }

    [Fact]
    public void CombineWithLimit_OverflowMap_DoesNotThrow_WhenThrowOptionDisabled()
    {
        IDictionary overflow = new Dictionary<object, object?> { ["0"] = "a" };
        MarkAsOverflow(overflow, 0);

        var result = Utils.CombineWithLimit(
            overflow,
            "b",
            new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = false }
        );

        var map = result.Should().BeAssignableTo<IDictionary>().Subject;
        map["1"].Should().Be("b");
    }

    [Fact]
    public void CombineWithLimit_NonOverflowOverLimit_ReturnsOverflowMap_WhenThrowOptionDisabled()
    {
        var result = Utils.CombineWithLimit(
            "a",
            "b",
            new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = false }
        );

        var map = result.Should().BeAssignableTo<IDictionary>().Subject;
        map["0"].Should().Be("a");
        map["1"].Should().Be("b");
    }

    [Fact]
    public void CombineWithLimit_NonOverflowThrowMessage_UsesPluralSuffix_WhenLimitIsNotOne()
    {
        Action act = () => Utils.CombineWithLimit(
            new List<object?> { "a", "b" },
            "c",
            new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true }
        );

        act.Should().Throw<InvalidOperationException>().WithMessage("*2 elements*");
    }

    [Fact]
    public void CombineWithLimit_NonOverflowThrowMessage_UsesSingularSuffix_WhenLimitIsOne()
    {
        Action act = () => Utils.CombineWithLimit(
            "a",
            "b",
            new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true }
        );

        act.Should().Throw<InvalidOperationException>().WithMessage("*1 element*");
    }

    private sealed class YieldingEnumerable : IEnumerable
    {
        public IEnumerator GetEnumerator()
        {
            yield return new Hashtable { ["k"] = 1 };
            yield return 2;
        }
    }

    #endregion

    #region Normalize and Decode Null tests

    [Fact]
    public void Merge_NullTarget_With_NonGenericMap_KeepsNullFirst()
    {
        IDictionary src = new Hashtable { ["a"] = 1, ["b"] = 2 };

        var result = Utils.Merge(null, src);

        result.Should().BeEquivalentTo(new List<object?> { null, src });
    }

    [Fact]
    public void Merge_UndefinedTarget_With_ObjectKeyedMap_Returns_Same_Instance()
    {
        var src = new Dictionary<object, object?> { ["x"] = 1 };

        // An Undefined slot is neutral, so the source is used as it is.
        var result = Utils.Merge(Undefined.Create(), src);

        ReferenceEquals(result, src).Should().BeTrue();
    }

    [Fact]
    public void Decode_Returns_Null_For_Null_Input()
    {
        Utils.Decode(null).Should().BeNull();
    }

    #endregion

    #region String Key Preservation tests

    [Fact]
    public void ToStringKeyDeepNonRecursive_Preserves_StringKeyed_Child_Map_Identity()
    {
        var child = new Dictionary<string, object?> { ["a"] = 1 };
        IDictionary root = new Hashtable { ["child"] = child };

        var result = Utils.ToStringKeyDeepNonRecursive(root);

        result.Should().ContainKey("child");
        ReferenceEquals(result["child"], child).Should().BeTrue();
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_Preserves_StringKeyed_Map_Inside_List()
    {
        var child = new Dictionary<string, object?> { ["a"] = 1 };
        IList list = new ArrayList { child };
        IDictionary root = new Hashtable { ["lst"] = list };

        var result = Utils.ToStringKeyDeepNonRecursive(root);
        var outList = result["lst"] as List<object?>;
        outList.Should().NotBeNull();
        ReferenceEquals(outList[0], child).Should().BeTrue();
    }

    [Fact]
    public void ConvertDictionaryToStringKeyed_Converts_NonGeneric_Keys_To_Strings()
    {
        IDictionary src = new Hashtable
        {
            [1] = "x",
            ["y"] = 2
        };

        var res = Utils.ConvertDictionaryToStringKeyed(src);
        res.Should().Equal(new Dictionary<string, object?> { ["1"] = "x", ["y"] = 2 });
    }

    [Fact]
    public void Merge_ReturnsTargetWhenSourceIsUndefined()
    {
        var target = new Dictionary<string, object?> { ["a"] = "b" };
        var result = Utils.Merge(target, Undefined.Create());
        result.Should().BeSameAs(target);
    }

    [Fact]
    public void Merge_KeepsANullSourceAsAValue()
    {
        // qs 6.17.2: null, like "", 0 and false, is a value to merge, not the absence of one.
        var target = new Dictionary<string, object?> { ["a"] = "b" };

        var result = Utils.Merge(target, null);

        result.Should().BeEquivalentTo(new List<object?> { target, null });
    }

    [Fact]
    public void Merge_Qs6153_EnforcesListLimitAcrossListProducingPaths()
    {
        var options = new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true };

        Action listScalar = () => Utils.Merge(new List<object?> { "a" }, "b", options);
        Action scalarList = () => Utils.Merge("a", new List<object?> { "b", "c" }, options);
        Action listList = () => Utils.Merge(
            new List<object?> { "a" },
            new List<object?> { "b" },
            options
        );
        Action scalarMap = () => Utils.Merge(
            "a",
            new Dictionary<string, object?> { ["b"] = "c" },
            options
        );

        listScalar.Should().Throw<InvalidOperationException>();
        scalarList.Should().Throw<InvalidOperationException>();
        listList.Should().Throw<InvalidOperationException>();
        scalarMap.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Merge_Qs6153_ConvertsOverLimitListsToOverflowMaps()
    {
        var options = new DecodeOptions { ListLimit = 1 };
        var cases = new (object? Target, object? Source)[]
        {
            (new List<object?> { "a" }, "b"),
            ("a", new List<object?> { "b", "c" }),
            (new List<object?> { "a" }, new List<object?> { "b" })
        };

        foreach (var (target, source) in cases)
        {
            var merged = Utils.Merge(target, source, options);

            Utils.IsOverflow(merged).Should().BeTrue();
            merged.Should().BeAssignableTo<IDictionary>();
        }
    }

    [Fact]
    public void Merge_Qs6153_EnforcesLimitAfterNestedListMerge()
    {
        var target = new List<object?>
        {
            new Dictionary<string, object?> { ["a"] = 1 }
        };
        var source = new List<object?>
        {
            new Dictionary<string, object?> { ["b"] = 2 },
            new Dictionary<string, object?> { ["c"] = 3 }
        };

        var merged = Utils.Merge(target, source, new DecodeOptions { ListLimit = 1 });

        Utils.IsOverflow(merged).Should().BeTrue();
        merged.Should().BeEquivalentTo(
            new Dictionary<string, object?>
            {
                ["0"] = new Dictionary<string, object?> { ["a"] = 1, ["b"] = 2 },
                ["1"] = new Dictionary<string, object?> { ["c"] = 3 }
            }
        );
    }

    [Fact]
    public void Merge_SetWithMixedItems_UnionsWithoutMergingNestedMaps()
    {
        var nested = new Dictionary<object, object?> { ["x"] = "old" };
        var target = new HashSet<object?> { nested, "other" };

        var result = Utils.Merge(target, new List<object?> { new Dictionary<object, object?> { ["y"] = "new" } });

        // Legacy set semantics: only sets of maps merge position by position.
        result.Should().BeOfType<HashSet<object?>>().Which.Should().HaveCount(3);
        nested.Should().ContainSingle().Which.Key.Should().Be("x");
    }

    [Fact]
    public void Merge_OverflowIntoOverflow_KeepsGeneratedIndexProvenance()
    {
        // Decision D9: indices generated past 2^53 - 1 must still shift, in order, after further merges.
        const long max = Utils.MaxSafeArrayIndex;
        string Key(long index) => index.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var source = new Dictionary<object, object?> { [Key(max)] = "src" };
        Utils.MarkOverflow(source, max);
        var sourceWithGenerated = Utils.Merge(source, "generated");

        var target = new Dictionary<object, object?> { ["0"] = "first" };
        Utils.MarkOverflow(target, 0);
        var merged = Utils.Merge(target, sourceWithGenerated);
        var appended = Utils.Merge(merged, "extra");
        var shifted = Utils.Merge("scalar", appended);

        shifted.Should().BeEquivalentTo(
            new Dictionary<object, object?>
            {
                ["0"] = "scalar",
                ["1"] = "first",
                [Key(max + 1)] = "src",
                [Key(max + 2)] = "generated",
                [Key(max + 3)] = "extra"
            }
        );
    }

    [Fact]
    public void Merge_Qs6153_StrictOverflowDoesNotMutateDecodeInputList()
    {
        // Utils.Merge updates its target in place, like qs; Qs.Decode copies structured input first.
        // "a[0]" parses within the limit, so the limit is exceeded only while merging into the list.
        var target = new List<object?> { "a" };
        var input = new Dictionary<string, object?> { ["a"] = target, ["a[0]"] = "b" };

        Action act = () => Qs.Decode(input, new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true });

        act.Should().Throw<InvalidOperationException>();
        target.Should().Equal("a");
    }

    [Fact]
    public void Merge_Qs6153_PreservesSetAndStrictMergeAsymmetry()
    {
        var options = new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true };
        var set = Utils.Merge(new HashSet<object?> { "a" }, new HashSet<object?> { "b" }, options);

        set.Should()
            .BeOfType<HashSet<object?>>()
            .Which.Should().BeEquivalentTo(new object?[] { "a", "b" });

        Action scalarThenMap = () => Utils.Merge(
            "a",
            new Dictionary<string, object?> { ["b"] = "c" },
            options
        );
        scalarThenMap.Should().Throw<InvalidOperationException>();

        // qs 6.17.1 applies the list limit to the colliding pair in both orders.
        Action mapThenScalar = () => Utils.Merge(
            new Dictionary<string, object?> { ["b"] = "c" },
            "a",
            options
        );
        mapThenScalar.Should().Throw<InvalidOperationException>();

        Utils.Merge(
                new Dictionary<string, object?> { ["b"] = "c" },
                "a",
                new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true }
            )
            .Should()
            .BeEquivalentTo(
                new List<object?>
                {
                    new Dictionary<string, object?> { ["b"] = "c" },
                    "a"
                }
            );
    }

    [Fact]
    public void Merge_KeepsTargetForUndefinedSourceWhenListsAreDisabled()
    {
        var undefined = Undefined.Create();
        var target = new List<object?> { undefined, "keep" };
        var options = new DecodeOptions { ParseLists = false };

        var result = Utils.Merge(target, Undefined.Create(), options);

        // A falsy source leaves the target as it is (qs `if (!source) return target`); Compact removes holes.
        result.Should().BeSameAs(target);
        Utils.Compact(new Dictionary<object, object?> { ["a"] = result })["a"]
            .Should().BeEquivalentTo(new List<object?> { "keep" });
    }

    [Fact]
    public void Encode_UnpairedSurrogateBecomesReplacementCharacter()
    {
        // qs 6.17.1 writes U+FFFD for a lone surrogate instead of an invalid UTF-8 sequence.
        Utils.Encode("\uD83D").Should().Be("%EF%BF%BD");
        Utils.Encode("a\uDCA9b").Should().Be("a%EF%BF%BDb");
    }

    [Theory]
    [InlineData(1023)]
    [InlineData(2047)]
    public void Encode_Qs6153_PreservesSurrogatePairsAcrossChunkBoundaries(int prefixLength)
    {
        var input = new string('a', prefixLength) + "😀";

        Utils.Encode(input).Should().Be(new string('a', prefixLength) + "%F0%9F%98%80");
    }

    [Fact]
    public void Compact_ConvertsNestedNonGenericDictionariesInsideStringMaps()
    {
        var inner = new Hashtable { ["x"] = 1 };
        var stringKeyed = new Dictionary<string, object?> { ["inner"] = inner, ["skip"] = Undefined.Create() };
        var root = new Dictionary<object, object?> { ["root"] = stringKeyed };

        var compacted = Utils.Compact(root);

        compacted.Should().ContainKey("root");
        var converted = compacted["root"].Should().BeOfType<Dictionary<string, object?>>().Which;
        converted.Should().NotContainKey("skip");
        converted["inner"].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void Decode_InvalidPercentEncodingFallsBackToOriginal()
    {
        const string original = "%E0%A4";
        var strictEncoding = Encoding.GetEncoding(
            "utf-8",
            new EncoderExceptionFallback(),
            new DecoderExceptionFallback()
        );

        Utils.Decode(original, strictEncoding).Should().Be(original);
    }

    [Fact]
    public void InterpretNumericEntities_InvalidDigitsLeaveSequenceUntouched()
    {
        const string input = "&#xyz;";
        Utils.InterpretNumericEntities(input).Should().Be(input);
    }

    [Fact]
    public void InterpretNumericEntities_OverflowDigitsBecomeReplacementCharacter()
    {
        const string input = "&#99999999999999;";
        Utils.InterpretNumericEntities(input).Should().Be("\uFFFD");
    }

    private sealed class ThrowingEncoding : Encoding
    {
        public override string EncodingName => "ThrowingEncoding";

        public override int GetByteCount(char[] chars, int index, int count)
        {
            throw new NotSupportedException();
        }

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            throw new NotSupportedException();
        }

        public override int GetCharCount(byte[] bytes, int index, int count)
        {
            throw new InvalidOperationException();
        }

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            throw new InvalidOperationException();
        }

        public override int GetMaxByteCount(int charCount)
        {
            return charCount * 2;
        }

        public override int GetMaxCharCount(int byteCount)
        {
            return byteCount;
        }

        public override Decoder GetDecoder()
        {
            return new ThrowingDecoder();
        }

        public override byte[] GetPreamble()
        {
            return [];
        }

        private sealed class ThrowingDecoder : Decoder
        {
            public override int GetCharCount(byte[] bytes, int index, int count)
            {
                throw new InvalidOperationException("decoder failure");
            }

            public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
            {
                throw new InvalidOperationException("decoder failure");
            }
        }
    }

    private sealed class TrackingThrowingEncoding : Encoding
    {
        public bool WasDecodePathUsed { get; private set; }

        public override string EncodingName => "TrackingThrowingEncoding";

        public override int GetByteCount(char[] chars, int index, int count)
        {
            throw new NotSupportedException();
        }

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            throw new NotSupportedException();
        }

        public override int GetCharCount(byte[] bytes, int index, int count)
        {
            WasDecodePathUsed = true;
            throw new InvalidOperationException();
        }

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            WasDecodePathUsed = true;
            throw new InvalidOperationException();
        }

        public override int GetMaxByteCount(int charCount)
        {
            return charCount * 2;
        }

        public override int GetMaxCharCount(int byteCount)
        {
            return byteCount;
        }

        public override Decoder GetDecoder()
        {
            return new TrackingThrowingDecoder(this);
        }

        public override byte[] GetPreamble()
        {
            return [];
        }

        private sealed class TrackingThrowingDecoder(TrackingThrowingEncoding owner) : Decoder
        {
            public override int GetCharCount(byte[] bytes, int index, int count)
            {
                owner.WasDecodePathUsed = true;
                throw new InvalidOperationException("decoder failure");
            }

            public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
            {
                owner.WasDecodePathUsed = true;
                throw new InvalidOperationException("decoder failure");
            }
        }
    }

    [Fact]
    public void Decode_ReturnsOriginalWhenUrlDecodeThrows()
    {
        const string encoded = "%41";
        Utils.Decode(encoded, new ThrowingEncoding()).Should().Be(encoded);
    }

    [Fact]
    public void ShouldReturnOriginalWhenNoEscapesAndDecoderWouldThrow()
    {
        const string plain = "alpha-beta.gamma_123";
        Utils.Decode(plain, new ThrowingEncoding()).Should().Be(plain);
    }

    [Fact]
    public void ShouldReplacePlusWithoutInvokingUrlDecodeWhenNoPercent()
    {
        var trackingEncoding = new TrackingThrowingEncoding();
        Utils.Decode("a+b+c", trackingEncoding).Should().Be("a b c");
        trackingEncoding.WasDecodePathUsed.Should().BeFalse();
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_ThrowsForNonDictionaryRoot()
    {
        Action act = () => Utils.ToStringKeyDeepNonRecursive(new object());
        act.Should().Throw<ArgumentException>().WithMessage("*Root must be an IDictionary*");
    }

    [Fact]
    public void Compact_VisitsStringKeyedDictionaries()
    {
        var child = new Dictionary<string, object?> { ["value"] = 1 };
        var root = new Dictionary<object, object?> { ["child"] = child };

        var result = Utils.Compact(root);

        result.Should().ContainKey("child");
        result["child"].Should().BeOfType<Dictionary<string, object?>>().Which.Should().ContainKey("value");
    }

    [Fact]
    public void Compact_ConvertsNestedNonGenericDictionaryWithinStringDictionary()
    {
        var inner = new Hashtable { ["x"] = 1 };
        var map = new Dictionary<string, object?> { ["inner"] = inner };
        var root = new Dictionary<object, object?> { ["outer"] = map };

        var compacted = Utils.Compact(root);

        var converted = compacted["outer"].Should().BeOfType<Dictionary<string, object?>>().Which;
        converted["inner"].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void Compact_TrimsUndefinedAcrossMixedStructures()
    {
        var nestedObjectDict = new Dictionary<object, object?>();
        var nestedStringDict = new Dictionary<string, object?> { ["keep"] = "value" };
        var nestedList = new List<object?> { "item" };
        var oddMap = new Hashtable { ["k"] = "v" };

        var stringDict = new Dictionary<string, object?>
        {
            ["undef"] = Undefined.Create(),
            ["objectDict"] = nestedObjectDict,
            ["stringDict"] = nestedStringDict,
            ["list"] = nestedList,
            ["odd"] = oddMap
        };

        var list = new List<object?>
        {
            Undefined.Create(),
            nestedObjectDict,
            nestedStringDict,
            nestedList,
            new Hashtable { ["z"] = "w" }
        };

        var root = new Dictionary<object, object?>
        {
            ["map"] = stringDict,
            ["list"] = list
        };

        var compacted = Utils.Compact(root);

        var compactedDict = compacted["map"].Should().BeOfType<Dictionary<string, object?>>().Which;
        compactedDict.Should().NotContainKey("undef");
        compactedDict["objectDict"].Should().BeOfType<Dictionary<object, object?>>().Which.Should().BeEmpty();
        compactedDict["stringDict"].Should().BeSameAs(nestedStringDict);
        compactedDict["list"].Should().BeSameAs(nestedList);
        compactedDict["odd"].Should().BeOfType<Dictionary<object, object?>>();

        var compactedList = compacted["list"].Should().BeOfType<List<object?>>().Which;
        compactedList.Should().HaveCount(4);
        compactedList[0].Should().BeSameAs(nestedObjectDict);
        compactedList[1].Should().BeSameAs(nestedStringDict);
        compactedList[2].Should().BeSameAs(nestedList);
        compactedList[3].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void ShouldWalkNestedObjectStringAndListValuesForCompactStringDictionary()
    {
        var nestedObj = new Dictionary<object, object?> { ["x"] = 1 };
        var nestedStr = new Dictionary<string, object?> { ["y"] = 2 };
        var nestedList = new List<object?> { new Dictionary<string, object?> { ["z"] = 3 } };

        var root = new Dictionary<object, object?>
        {
            ["map"] = new Dictionary<string, object?>
            {
                ["obj"] = nestedObj,
                ["str"] = nestedStr,
                ["list"] = nestedList
            }
        };

        var compacted = Utils.Compact(root);
        var map = compacted["map"].Should().BeOfType<Dictionary<string, object?>>().Which;

        map["obj"].Should().BeSameAs(nestedObj);
        map["str"].Should().BeSameAs(nestedStr);
        map["list"].Should().BeSameAs(nestedList);
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_ReusesVisitedNodesInLists()
    {
        IDictionary shared = new Hashtable { ["v"] = 1 };
        IList list = new ArrayList { shared, shared };
        IDictionary root = new Hashtable { ["list"] = list };

        var result = Utils.ToStringKeyDeepNonRecursive(root);
        var convertedList = result["list"].Should().BeOfType<List<object?>>().Which;
        convertedList[0].Should().BeSameAs(convertedList[1]);
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_ReusesListsReferencedMultipleTimes()
    {
        IList shared = new ArrayList { 1 };
        IDictionary root = new Hashtable { ["a"] = shared, ["b"] = shared };

        var result = Utils.ToStringKeyDeepNonRecursive(root);
        var first = result["a"].Should().BeOfType<List<object?>>().Which;
        var second = result["b"].Should().BeOfType<List<object?>>().Which;
        second.Should().BeSameAs(first);
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_SupportsSelfReferentialLists()
    {
        var inner = new ArrayList();
        inner.Add(inner);
        IDictionary root = new Hashtable { ["loop"] = inner };

        var result = Utils.ToStringKeyDeepNonRecursive(root);
        var convertedList = result["loop"].Should().BeOfType<List<object?>>().Which;
        convertedList[0].Should().BeSameAs(convertedList);
    }

    public static TheoryData<object?, bool> FalsyValues =>
        new()
        {
            { 0L, true }, { 1L, false },
            { (short)0, true }, { (short)1, false },
            { (sbyte)0, true }, { (sbyte)1, false },
            { (byte)0, true }, { (byte)1, false },
            { 0u, true }, { 1u, false },
            { 0ul, true }, { 1ul, false },
            { (ushort)0, true }, { (ushort)1, false },
            { 0f, true }, { float.NaN, true }, { 0.5f, false },
            { 0d, true }, { double.NaN, true }, { 0.5d, false },
            { 0m, true }, { 0.5m, false },
            { new object(), false }
        };

    [Theory]
    [MemberData(nameof(FalsyValues))]
    public void ShouldFollowJavaScriptFalsinessForNumbers(object? value, bool expected) =>
        Utils.IsFalsy(value).Should().Be(expected);

    [Fact]
    public void ShouldJoinASelfContainingListWithAnEmptyString()
    {
        var list = new List<object?> { "a" };
        list.Add(list);

        Utils.ToJsString(list).Should().Be("a,");
    }

    [Fact]
    public void ShouldFallBackToToStringForJsAndKeyStrings()
    {
        Utils.ToJsString(new PlainValue("x")).Should().Be("x");
        Utils.ToKeyString(new PlainValue("x")).Should().Be("x");
        Utils.ToJsString(new PlainValue(null)).Should().BeEmpty();
        Utils.ToKeyString(new PlainValue(null)).Should().BeEmpty();
    }

    private sealed class PlainValue(string? text)
    {
        public override string? ToString() => text;
    }

    [Fact]
    public void ShouldLeaveShortListsAloneInStableSort()
    {
        var keys = new List<object?> { "b" };

        Utils.StableSort(keys, (_, _) => throw new InvalidOperationException("not called"));

        keys.Should().Equal("b");
    }

    [Fact]
    public void ShouldCompareBothSidesOfAContainerPairByReference()
    {
        var a = new List<object?>();
        var b = new List<object?>();

        new ContainerPair(a, b).Equals((object)new ContainerPair(a, b)).Should().BeTrue();
        new ContainerPair(a, b).Equals((object)new ContainerPair(b, a)).Should().BeFalse();
        new ContainerPair(a, b).Equals("not a pair").Should().BeFalse();
    }

    [Fact]
    public void ShouldUnionAListItemSetWithMixedItemsUnderTheCycleGuard()
    {
        var target = new List<object?> { new HashSet<object?> { "a" } };
        var source = new List<object?> { new List<object?> { "b" } };

        var result = Utils.Merge(target, source, new DecodeOptions(), []);

        var list = result.Should().BeAssignableTo<IList<object?>>().Subject;
        list.Should().HaveCount(1);
        list[0].Should().BeAssignableTo<ISet<object?>>().Which.Should().BeEquivalentTo(["a", "b"]);
    }

    [Fact]
    public void ShouldSkipKeysThatStayInPlaceWhenShiftingOverflowIntoAScalar()
    {
        // Decision D9: "9007199254740992" is a plain key, so the shifted canonical index moves past it.
        // The source holds index 0, so it is an appended list and shifts by one (qs 6.17.2).
        var source = new Dictionary<object, object?>
        {
            ["0"] = "w",
            ["9007199254740991"] = "x",
            ["9007199254740992"] = "y"
        };
        Utils.MarkOverflow(source, Utils.MaxSafeArrayIndex);

        var result = Utils.Merge("z", source);

        var map = result.Should().BeAssignableTo<IDictionary<object, object?>>().Subject;
        map.Should().Equal(new Dictionary<object, object?>
        {
            ["0"] = "z",
            ["1"] = "w",
            ["9007199254740993"] = "x",
            ["9007199254740992"] = "y"
        });
        Utils.IsOverflow(map).Should().BeTrue();
    }

    [Fact]
    public void ShouldReturnTheScalarWhenMergingIntoUndefined() =>
        Utils.Merge(Undefined.Create(), "x").Should().Be("x");

    [Fact]
    public void ShouldKeepEncounterOrderWhenMixedKeysShareAShiftIndex()
    {
        var source = new Dictionary<object, object?> { ["0"] = "w", [8] = "a", ["8"] = "b" };
        Utils.MarkOverflow(source, 8);

        var result = Utils.Merge("z", source);

        result.Should().BeAssignableTo<IDictionary<object, object?>>().Which.Should().Equal(
            new Dictionary<object, object?> { ["0"] = "z", ["1"] = "w", ["9"] = "a", ["10"] = "b" }
        );
    }

    [Fact]
    public void ShouldKeepTheIndicesOfAnOverflowSourceWithoutIndexZeroWhenAScalarComesFirst()
    {
        // qs 6.17.2: a source without 0 (like `a[20]` past the limit) is not an appended list, so nothing shifts.
        var source = new Dictionary<object, object?> { ["8"] = "a" };
        Utils.MarkOverflow(source, 8);

        var result = Utils.Merge("z", source);

        result.Should().BeAssignableTo<IDictionary<object, object?>>().Which.Should().Equal(
            new Dictionary<object, object?> { ["0"] = "z", ["8"] = "a" }
        );
        Utils.GetOverflowMaxIndex(result!).Should().Be(8);
    }

    private static void MarkAsOverflow(IDictionary map, int maxIndex) => Utils.MarkOverflow(map, maxIndex);

    #endregion
}
