using System;
using System.Collections.Generic;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using QsNet.Tests.Fixtures.Data;
using Xunit;


namespace QsNet.Tests;

public partial class DecodeTest
{
    [Fact]
    public void Decode_ParsesIso88591StringIfAsked()
    {
        var expected = new Dictionary<string, object?> { ["¢"] = "½" };
        var options = new DecodeOptions { Charset = Encoding.Latin1 };

        Qs.Decode("%A2=%BD", options).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Decode_ThrowsExceptionWhenGivenUnknownCharset()
    {
        var act = () =>
        {
            var options = new DecodeOptions { Charset = Encoding.GetEncoding("foo") };
            Qs.Decode("a=b", options);
        };

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Decode_PrefersUtf8CharsetSpecifiedByUtf8SentinelToDefaultCharsetOfIso88591()
    {
        const string urlEncodedCheckmarkInUtf8 = "%E2%9C%93";
        const string urlEncodedOSlashInUtf8 = "%C3%B8";

        var options = new DecodeOptions { CharsetSentinel = true, Charset = Encoding.Latin1 };

        Qs.Decode(
                $"utf8={urlEncodedCheckmarkInUtf8}&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}",
                options
            )
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["ø"] = "ø" });
    }

    [Fact]
    public void Decode_PrefersIso88591CharsetSpecifiedByUtf8SentinelToDefaultCharsetOfUtf8()
    {
        const string urlEncodedOSlashInUtf8 = "%C3%B8";
        const string urlEncodedNumCheckmark = "%26%2310003%3B";

        var options = new DecodeOptions { CharsetSentinel = true, Charset = Encoding.UTF8 };

        Qs.Decode(
                $"utf8={urlEncodedNumCheckmark}&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}",
                options
            )
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["Ã¸"] = "Ã¸" });
    }

    [Fact]
    public void Decode_DoesNotRequireUtf8SentinelToBeDefinedBeforeParametersWhoseDecodingItAffects()
    {
        const string urlEncodedOSlashInUtf8 = "%C3%B8";
        const string urlEncodedNumCheckmark = "%26%2310003%3B";

        var options = new DecodeOptions { CharsetSentinel = true, Charset = Encoding.UTF8 };

        Qs.Decode($"a={urlEncodedOSlashInUtf8}&utf8={urlEncodedNumCheckmark}", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "Ã¸" });
    }

    [Fact]
    public void Decode_ShouldIgnoreUtf8SentinelWithUnknownValue()
    {
        const string urlEncodedOSlashInUtf8 = "%C3%B8";

        var options = new DecodeOptions { CharsetSentinel = true, Charset = Encoding.UTF8 };

        Qs.Decode($"utf8=foo&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["ø"] = "ø" });
    }

    [Fact]
    public void Decode_UsesUtf8SentinelToSwitchToUtf8WhenNoDefaultCharsetIsGiven()
    {
        const string urlEncodedCheckmarkInUtf8 = "%E2%9C%93";
        const string urlEncodedOSlashInUtf8 = "%C3%B8";

        var options = new DecodeOptions { CharsetSentinel = true };

        Qs.Decode(
                $"utf8={urlEncodedCheckmarkInUtf8}&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}",
                options
            )
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["ø"] = "ø" });
    }

    [Fact]
    public void Decode_UsesUtf8SentinelToSwitchToIso88591WhenNoDefaultCharsetIsGiven()
    {
        const string urlEncodedOSlashInUtf8 = "%C3%B8";
        const string urlEncodedNumCheckmark = "%26%2310003%3B";

        var options = new DecodeOptions { CharsetSentinel = true };

        Qs.Decode(
                $"utf8={urlEncodedNumCheckmark}&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}",
                options
            )
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["Ã¸"] = "Ã¸" });
    }

    [Fact]
    public void Decode_InterpretsNumericEntitiesInIso88591WhenInterpretNumericEntities()
    {
        const string urlEncodedNumSmiley = "%26%239786%3B";

        var options = new DecodeOptions
        {
            Charset = Encoding.Latin1,
            InterpretNumericEntities = true
        };

        Qs.Decode($"foo={urlEncodedNumSmiley}", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "☺" });
    }

    [Fact]
    public void Decode_HandlesCustomDecoderReturningNullInIso88591CharsetWhenInterpretNumericEntities()
    {
        const string urlEncodedNumSmiley = "%26%239786%3B";

        var options = new DecodeOptions
        {
            Charset = Encoding.Latin1,
            Decoder = CustomDecoder,
            InterpretNumericEntities = true
        };

        Qs.Decode($"foo=&bar={urlEncodedNumSmiley}", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = null, ["bar"] = "☺" });
        return;

        string? CustomDecoder(string? str, Encoding? charset)
        {
            return !string.IsNullOrEmpty(str) ? Utils.Decode(str, charset) : null;
        }
    }

    [Fact]
    public void Decode_DoesNotInterpretNumericEntitiesInIso88591WhenInterpretNumericEntitiesIsAbsent()
    {
        const string urlEncodedNumSmiley = "%26%239786%3B";

        var options = new DecodeOptions { Charset = Encoding.Latin1 };

        Qs.Decode($"foo={urlEncodedNumSmiley}", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "&#9786;" });
    }

    [Fact]
    public void Decode_InterpretNumericEntitiesWithCommaAndIso88591CharsetDoesNotCrash()
    {
        const string urlEncodedNumSmiley = "%26%239786%3B";

        var options = new DecodeOptions
        {
            Comma = true,
            Charset = Encoding.Latin1,
            InterpretNumericEntities = true
        };

        Qs.Decode($"b&a[]=1,{urlEncodedNumSmiley}", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["b"] = "",
                    ["a"] = new List<object?> { new List<object?> { "1", "☺" } }
                }
            );
    }

    [Fact]
    public void Decode_DoesNotInterpretNumericEntitiesWhenCharsetIsUtf8EvenWhenInterpretNumericEntities()
    {
        const string urlEncodedNumSmiley = "%26%239786%3B";

        var options = new DecodeOptions
        {
            Charset = Encoding.UTF8,
            InterpretNumericEntities = true
        };

        Qs.Decode($"foo={urlEncodedNumSmiley}", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "&#9786;" });
    }

    [Fact]
    public void Decode_DoesNotInterpretUXXXXSyntaxInIso88591Mode()
    {
        var options = new DecodeOptions { Charset = Encoding.Latin1 };

        Qs.Decode("%u263A=%u263A", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["%u263A"] = "%u263A" });
    }

    [Theory]
    [MemberData(nameof(GetEmptyTestCases))]
    public void Decode_ParsesEmptyKeys_SkipsEmptyStringKey(Dictionary<string, object?> testCase)
    {
        Qs.Decode(testCase["input"]).Should().BeEquivalentTo(testCase["noEmptyKeys"]);
    }

    public static TheoryData<Dictionary<string, object?>> GetEmptyTestCases() => [.. EmptyTestCases.Cases];

    [Fact]
    public void Decode_Duplicates_Default_Combine()
    {
        Qs.Decode("foo=bar&foo=baz")
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "bar", "baz" }
                }
            );
    }

    [Fact]
    public void ShouldParseOtherCharset()
    {
        var options = new DecodeOptions { Charset = Encoding.Latin1 };

        Qs.Decode("%A2=%BD", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["¢"] = "½" });
    }

    [Fact]
    public void ShouldParseCharsetSentinel()
    {
        const string urlEncodedCheckmarkInUtf8 = "%E2%9C%93";
        const string urlEncodedOSlashInUtf8 = "%C3%B8";
        const string urlEncodedNumCheckmark = "%26%2310003%3B";

        var optionsIso = new DecodeOptions { CharsetSentinel = true, Charset = Encoding.Latin1 };
        var optionsUtf8 = new DecodeOptions { CharsetSentinel = true, Charset = Encoding.UTF8 };
        var optionsDefault = new DecodeOptions { CharsetSentinel = true };

        Qs.Decode(
                $"utf8={urlEncodedCheckmarkInUtf8}&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}",
                optionsIso
            )
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["ø"] = "ø" });

        Qs.Decode(
                $"utf8={urlEncodedNumCheckmark}&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}",
                optionsUtf8
            )
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["Ã¸"] = "Ã¸" });

        Qs.Decode($"a={urlEncodedOSlashInUtf8}&utf8={urlEncodedNumCheckmark}", optionsUtf8)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "Ã¸" });

        Qs.Decode($"utf8=foo&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}", optionsUtf8)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["ø"] = "ø" });

        Qs.Decode(
                $"utf8={urlEncodedCheckmarkInUtf8}&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}",
                optionsDefault
            )
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["ø"] = "ø" });

        Qs.Decode(
                $"utf8={urlEncodedNumCheckmark}&{urlEncodedOSlashInUtf8}={urlEncodedOSlashInUtf8}",
                optionsDefault
            )
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["Ã¸"] = "Ã¸" });
    }

    [Fact]
    public void ShouldInterpretNumericEntities()
    {
        const string urlEncodedNumSmiley = "%26%239786%3B";

        var optionsIso = new DecodeOptions { Charset = Encoding.Latin1 };
        var optionsIsoInterpret = new DecodeOptions
        {
            Charset = Encoding.Latin1,
            InterpretNumericEntities = true
        };
        var optionsUtfInterpret = new DecodeOptions
        {
            Charset = Encoding.UTF8,
            InterpretNumericEntities = true
        };

        Qs.Decode($"foo={urlEncodedNumSmiley}", optionsIsoInterpret)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "☺" });

        Qs.Decode($"foo={urlEncodedNumSmiley}", optionsIso)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "&#9786;" });

        Qs.Decode($"foo={urlEncodedNumSmiley}", optionsUtfInterpret)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "&#9786;" });
    }

    [Fact]
    public void ShouldAllowForDecodingKeysAndValues()
    {
        var options = new DecodeOptions { Decoder = (content, _) => content?.ToLower() };

        Qs.Decode("KeY=vAlUe", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["key"] = "value" });
    }

    [Fact]
    public void ShouldHandleProofOfConcept()
    {
        var options = new DecodeOptions();

        Qs.Decode("filters[name][:eq]=John&filters[age][:ge]=18&filters[age][:le]=60", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["filters"] = new Dictionary<string, object?>
                    {
                        ["name"] = new Dictionary<string, object?> { [":eq"] = "John" },
                        ["age"] = new Dictionary<string, object?>
                        {
                            [":ge"] = "18",
                            [":le"] = "60"
                        }
                    }
                }
            );
    }

    [Fact]
    public void Decode_InterpretNumericEntities_InterpretsStringValuePath()
    {
        var opts = new DecodeOptions
        {
            Charset = Encoding.Latin1,
            InterpretNumericEntities = true
        };

        var decoded = Qs.Decode("a=%26%2397%3B", opts);

        decoded.Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "a" });
    }

    [Fact]
    public void Decode_InterpretNumericEntities_SupportsNonEnumerableDecodedValuePath()
    {
        var opts = new DecodeOptions
        {
            Charset = Encoding.Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, _, kind) =>
                kind == DecodeKind.Value ? 123 : value
        };

        var decoded = Qs.Decode("a=1", opts);

        // Non-enumerable decoded scalars are stringified before InterpretNumericEntities handling.
        decoded.Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "123" });
    }

    [Fact]
    public void Decode_InterpretNumericEntities_TurnsTrueIntoTextAndKeepsFalse()
    {
        // Like qs `value ? interpretNumericEntities(String(value)) : value`, also for each element of a list.
        // qs.parse('a=1&b=0&c[]=1&c[]=0', { charset: 'iso-8859-1', interpretNumericEntities: true,
        //   decoder: (s, d, c, t) => t === 'key' ? d(s, d, c) : s === '1' })
        //   -> { a: 'true', b: false, c: ['true', false] }
        var opts = new DecodeOptions
        {
            Charset = Encoding.Latin1,
            InterpretNumericEntities = true,
            DecoderWithKind = (value, _, kind) => kind == DecodeKind.Value ? value == "1" : value
        };

        var decoded = Qs.Decode("a=1&b=0&c[]=1&c[]=0", opts);

        decoded["a"].Should().Be("true");
        decoded["b"].Should().Be(false);
        decoded["c"].Should().BeEquivalentTo(new List<object?> { "true", false }, o => o.WithStrictOrdering());
    }

    [Fact]
    public void Decode_RepeatedKey_SpreadsALazySequenceADecoderReturns()
    {
        // A sequence of unknown length cannot be appended in place; the general combine spreads it one level like
        // a list, and past the limit makes an overflow map. QsNet-specific: Node qs does not spread a generator
        // (qs.parse('a=1&a=2&a=X', { decoder: ... gen() }) -> { a: ['1', '2', <generator>] }).
        static IEnumerable<object?> Lazy()
        {
            yield return "p";
            yield return "q";
        }

        var opts = new DecodeOptions { Decoder = (value, _) => value == "X" ? Lazy() : value };

        Qs.Decode("a=1&a=2&a=X", opts)["a"]
            .Should().BeEquivalentTo(new List<object?> { "1", "2", "p", "q" }, o => o.WithStrictOrdering());
        Qs.Decode("a=1&a=2&a=X", opts.CopyWith(listLimit: 3))["a"]
            .Should().BeEquivalentTo(
                new Dictionary<string, object?> { ["0"] = "1", ["1"] = "2", ["2"] = "p", ["3"] = "q" }
            );
    }
}
