#pragma warning disable CS0618 // Type or member is obsolete

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using QsNet.Tests.Fixtures;
using Xunit;
using Decoder = System.Text.Decoder;

namespace QsNet.Tests;

public partial class UtilsTests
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

    [Fact]
    public void Decode_Returns_Null_For_Null_Input()
    {
        Utils.Decode(null).Should().BeNull();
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
}
