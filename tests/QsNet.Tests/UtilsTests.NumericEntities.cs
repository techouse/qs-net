using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using FluentAssertions;
using QsNet.Internal;
using Xunit;

namespace QsNet.Tests;

public partial class UtilsTests
{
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
}
