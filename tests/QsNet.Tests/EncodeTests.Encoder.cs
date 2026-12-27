using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Internal;
using QsNet.Models;
using Xunit;
using Encoder = QsNet.Internal.Encoder;

namespace QsNet.Tests;

public partial class EncodeTests
{
    #region Additional Encoder tests

    [Fact]
    public void CyclicObject_Throws_InvalidOperation()
    {
        var dict = new Dictionary<string, object?>();
        dict["self"] = dict; // cycle

        Action act = () => Qs.Encode(dict, new EncodeOptions());
        act.Should().Throw<InvalidOperationException>().WithMessage("*Cyclic object value*");
    }

    [Fact]
    public void AllowEmptyLists_Produces_EmptyBrackets()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = new List<object?>()
        };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            AllowEmptyLists = true,
            // Keep default indices list format
            Encode = false // easier assertion without percent-encoding
        });

        qs.Should().Be("a[]");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldEncodeDotsInTopLevelPrimitiveKeys(bool allowDots)
    {
        var data = new Dictionary<string, object?> { ["name.obj"] = "John" };
        var options = new EncodeOptions { EncodeDotInKeys = true, AllowDots = allowDots };

        var encoded = Qs.Encode(data, options);

        encoded.Should().Be("name%252Eobj=John");
        Qs.Decode(encoded, new DecodeOptions { AllowDots = true, DecodeDotInKeys = true })
            .Should().BeEquivalentTo(data);
        Qs.Encode(data, options.CopyWith(encodeValuesOnly: true)).Should().Be("name%2Eobj=John");
        Qs.Encode(data, options.CopyWith(encode: false)).Should().Be("name%2Eobj=John");
        Qs.Encode(new Dictionary<string, object?> { ["name.obj"] = null },
                options.CopyWith(strictNullHandling: true))
            .Should().Be("name%252Eobj");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShouldUseDotEscapedTopLevelPrefixForFunctionFilter(bool allowDots)
    {
        var options = new EncodeOptions
        {
            EncodeDotInKeys = true,
            AllowDots = allowDots,
            Filter = new FunctionFilter((prefix, value) => prefix == "name%2Eobj" ? "Jane" : value)
        };

        Qs.Encode(new Dictionary<string, object?> { ["name.obj"] = "John" }, options)
            .Should().Be("name%252Eobj=Jane");
    }

    [Fact]
    public void EncodeDotInKeys_With_AllowDots_Encodes_Child_Key_Dots()
    {
        var inner = new Dictionary<string, object?> { ["b.c"] = "x" };
        var data = new Dictionary<string, object?> { ["a"] = inner };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            AllowDots = true,
            EncodeDotInKeys = true
        });

        // When keys are percent-encoded, the "%" in "%2E" is itself encoded to "%25"
        qs.Should().Be("a.b%252Ec=x");
    }

    [Fact]
    public void ShouldNotReEncodeAncestorSeparatorsWhenAllowDotsAndEncodeDotInKeysOnDeeperNodes()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?>
            {
                ["b"] = new Dictionary<string, object?>
                {
                    ["c.d"] = "x"
                }
            }
        };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            AllowDots = true,
            EncodeDotInKeys = true
        });

        // qs 6.17.1 encodes dots in each key once; the separators between keys stay literal.
        qs.Should().Be("a.b.c%252Ed=x");
    }

    [Fact]
    public void Comma_List_With_EncodeValuesOnly_Sets_ChildEncoder_Null_Path()
    {
        var data = new Dictionary<string, object?>
        {
            ["letters"] = new[] { "a", "b" }
        };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            EncodeValuesOnly = true,
            // Supply a benign encoder to exercise the (isCommaGen && encodeValuesOnly) path
            Encoder = (v, _, _) => v?.ToString() ?? string.Empty,
            Encode = true
        });

        // Expect simple join with comma under the key
        qs.Should().Be("letters=a,b");
    }

    [Fact]
    public void IterableFilter_With_DictionaryObjectKeys_Skips_Missing_Keys()
    {
        var data = new Dictionary<string, object?> { ["x"] = 1 };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            Filter = new IterableFilter(new object?[] { "x", "y" }),
            Encode = false // easier assertion
        });

        // Only "x" exists; "y" is missing -> treated as undefined and omitted
        qs.Should().Be("x=1");
    }

    [Fact]
    public void IEnumerable_Indexing_With_IterableFilter_Uses_String_Indices_And_Skips_OutOfRange()
    {
        var data = new List<string> { "x", "y" };

        // Ask for indices "1" and "2" (string form): 1 exists -> y, 2 is OOR -> omitted
        var qs = Qs.Encode(data, new EncodeOptions
        {
            Filter = new IterableFilter(new object?[] { "1", "2" }),
            Encode = false
        });

        qs.Should().Be("1=y");
    }

    private static string[] Parts(object encoded)
    {
        if (encoded is IEnumerable en and not string)
            return [.. en.Cast<object?>().Where(p => p is string { Length: > 0 }).Select(p => p!.ToString()!)];
        return encoded is string { Length: > 0 } s ? [s] : [];
    }

    [Fact]
    public void StrictNullHandling_Returns_BareKey_When_NoCustomEncoder()
    {
        var data = new Dictionary<string, object?> { ["a"] = null };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            StrictNullHandling = true,
            Encode = false // easier to assert bare key
        });

        qs.Should().Be("a");
    }

    [Fact]
    public void StrictNullHandling_With_CustomEncoder_Encodes_KeyPrefix()
    {
        var data = new Dictionary<string, object?> { ["a"] = null };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            StrictNullHandling = true,
            EncodeValuesOnly = false,
            Encoder = (v, _, _) => v?.ToString() == "a" ? "KEY" : v?.ToString() ?? string.Empty,
            // Keep encoding enabled so our custom encoder is used
            Encode = true
        });

        // The branch should return the encoded key only, without '='
        qs.Should().Be("KEY");
    }

    [Fact]
    public void SkipNulls_Skips_Null_Values_And_Keeps_Others()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = null,
            ["b"] = "x"
        };

        var qs = Qs.Encode(data, new EncodeOptions { SkipNulls = true });
        qs.Should().Be("b=x");
    }

    [Fact]
    public void AllowDots_Nested_Object_Uses_Dots_Vs_Brackets()
    {
        var inner = new Dictionary<string, object?> { ["b"] = 1 };
        var data = new Dictionary<string, object?> { ["a"] = inner };

        var withDots = Qs.Encode(data, new EncodeOptions { AllowDots = true });
        withDots.Should().Be("a.b=1");

        var withoutDots = Qs.Encode(data, new EncodeOptions { AllowDots = false });
        withoutDots.Should().Be("a%5Bb%5D=1");
    }

    [Fact]
    public void DateTimeOffset_Normalized_In_Comma_List()
    {
        var dto = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var data = new Dictionary<string, object?> { ["d"] = new[] { dto } };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            Encode = false // to see ISO text directly
        });

        qs.Should().Be("d=2020-01-01T00:00:00.0000000+00:00");
    }

    [Fact]
    public void FunctionFilter_Can_Replace_Inner_Value()
    {
        var inner = new Dictionary<string, object?> { ["inner"] = 5 };
        var data = new Dictionary<string, object?> { ["a"] = inner };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            // Replace value when we hit the inner key prefix
            Filter = new FunctionFilter((key, value) =>
            {
                // for bracket style, this will be "a[inner]"; for dot style, "a.inner"
                if (key.EndsWith("[inner]") || key.EndsWith(".inner"))
                    return 7;
                return value;
            })
        });

        // default is bracket style since AllowDots=false by default
        qs.Should().Be("a%5Binner%5D=7");
    }

    [Fact]
    public void IDictionary_Object_Generic_FastPath_With_IterableFilter()
    {
        var obj = new Dictionary<object, object?> { ["x"] = 1 };
        var res = Encoder.Encode(
            obj,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new object?[] { "x", "y" }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("a[x]=1");
    }

    [Fact]
    public void Primitive_With_EncodeValuesOnly_Uses_RawKey_And_EncodedValue()
    {
        var res = Encoder.Encode(
            "val",
            false,
            new SideChannelFrame(),
            "k",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            (v, _, _) => v?.ToString()?.ToUpperInvariant() ?? string.Empty,
            null,
            null,
            null,
            false,
            Format.Rfc3986,
            s => s,
            true,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("k=VAL");
    }

    [Fact]
    public void ShouldPassCharsetAndFormatToCustomEncoderWhenEncodingPrimitive()
    {
        var charset = Encoding.Latin1;
        var res = Encoder.Encode(
            "val",
            false,
            new SideChannelFrame(),
            "k",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            (v, enc, fmt) => $"{v}|{enc?.CodePage}|{fmt}",
            null,
            null,
            null,
            false,
            Format.Rfc1738,
            s => s,
            false,
            charset
        );

        Parts(res).Should().Equal("k|28591|Rfc1738=val|28591|Rfc1738");
    }

    [Fact]
    public void ShouldTreatNullItemsAsEmptyStringsForCommaEncodeValuesOnlyCustomEncoder()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { null, "x" }
        };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            ListFormat = ListFormat.Comma,
            EncodeValuesOnly = true,
            Encoder = (v, _, _) => v?.ToString() ?? string.Empty
        });

        qs.Should().Be("a=,x");
    }

    [Fact]
    public void ShouldPassCharsetAndFormatToCustomEncoderForCommaEncodeValuesOnly()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = new List<object?> { "x" }
        };

        var qs = Qs.Encode(
            data,
            new EncodeOptions
            {
                ListFormat = ListFormat.Comma,
                EncodeValuesOnly = true,
                Charset = Encoding.Latin1,
                Format = Format.Rfc1738,
                Encoder = (v, enc, fmt) => $"{v}|{enc?.CodePage}|{fmt}"
            }
        );

        qs.Should().Be("a=x|28591|Rfc1738");
    }

    [Fact]
    public void ShouldUseConvertiblePathForStringIndexInNonListIEnumerable()
    {
        var en = new YieldEnumerable();
        var res = Encoder.Encode(
            en,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            new IterableFilter(new object?[] { "1" }),
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("a[1]=n");
    }

    [Fact]
    public void ShouldFallBackToUtf8WhenByteArrayCharsetThrowsArgumentException()
    {
        var res = Encoder.Encode(
            "a"u8.ToArray(),
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            null,
            false,
            Format.Rfc3986,
            s => s,
            false,
            new ThrowingArgumentGetStringEncoding()
        );

        Parts(res).Should().Equal("a=a");
    }

    [Fact]
    public void ShouldUseCustomGeneratorFallbackForSequenceChildPath()
    {
        var list = new List<object?> { "x" };

        var res = Encoder.Encode(
            list,
            false,
            new SideChannelFrame(),
            "a",
            CustomGenerator,
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            null,
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("a.<0>=x");
        return;

        string CustomGenerator(string p, string? k)
        {
            return $"{p}.<{k}>";
        }
    }

    [Fact]
    public void ShouldReuseAdjustedPathForRepeatSequenceGenerator()
    {
        var list = new List<object?> { "x", "y" };

        var res = Encoder.Encode(
            list,
            false,
            new SideChannelFrame(),
            "a",
            ListFormat.Repeat.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            null,
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("a=x", "a=y");
    }

    [Fact]
    public void ShouldUseLiteralFalseForPrimitiveBoolWithoutEncoder()
    {
        var res = Encoder.Encode(
            false,
            false,
            new SideChannelFrame(),
            "flag",
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            null,
            null,
            null,
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().Equal("flag=false");
    }

    [Fact]
    public void ShouldKeepOriginalObjectWhenTopLevelFunctionFilterReturnsNonMap()
    {
        var data = new Dictionary<string, object?> { ["a"] = "1" };

        var qs = Qs.Encode(data, new EncodeOptions
        {
            Encode = false,
            Filter = new FunctionFilter((key, value) => key.Length == 0 ? 42 : value)
        });

        qs.Should().Be("a=1");
    }

    [Fact]
    public void ShouldUseIndexDictionaryFallbackForNonCollectionEnumerable()
    {
        var qs = Qs.Encode(new YieldEnumerable(), new EncodeOptions { Encode = false });
        qs.Should().Be("0=m&1=n");
    }

    [Fact]
    public void ShouldUseUtf8AndLatin1CharsetSentinelMarkers()
    {
        var data = new Dictionary<string, object?> { ["a"] = "b" };

        Qs.Encode(
            data,
            new EncodeOptions
            {
                Encode = false,
                CharsetSentinel = true,
                Charset = Encoding.UTF8
            }
        ).Should().Be("utf8=%E2%9C%93&a=b");

        Qs.Encode(
            data,
            new EncodeOptions
            {
                Encode = false,
                CharsetSentinel = true,
                Charset = Encoding.Latin1
            }
        ).Should().Be("utf8=%26%2310003%3B&a=b");
    }

    [Fact]
    public void ShouldUseConfiguredDelimiterBeforeBodyWhenCharsetSentinelWithCustomDelimiter()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = "b",
            ["c"] = "d"
        };

        Qs.Encode(
            data,
            new EncodeOptions
            {
                Encode = false,
                CharsetSentinel = true,
                Delimiter = ";"
            }
        ).Should().Be("utf8=%E2%9C%93;a=b;c=d");
    }

    [Fact]
    public void ShouldReturnEmptyStringWhenAddQueryPrefixAndOnlySkippedPairs()
    {
        var data = new Dictionary<string, object?> { ["a"] = null };

        Qs.Encode(
            data,
            new EncodeOptions
            {
                Encode = false,
                AddQueryPrefix = true,
                SkipNulls = true
            }
        ).Should().Be("");
    }

    [Fact]
    public void ShouldReturnEmptyStringWhenAddQueryPrefixAndCharsetSentinelWithOnlySkippedPairs()
    {
        var data = new Dictionary<string, object?> { ["a"] = null };

        Qs.Encode(
            data,
            new EncodeOptions
            {
                Encode = false,
                AddQueryPrefix = true,
                CharsetSentinel = true,
                SkipNulls = true
            }
        ).Should().Be("");
    }

    [Fact]
    public void ShouldUseEmptyPrefixWhenAddQueryPrefixIsFalseAndPrefixIsNull()
    {
        var res = Encoder.Encode(
            null,
            false,
            new SideChannelFrame(),
            null,
            ListFormat.Indices.GetGenerator(),
            false,
            false,
            false,
            true,
            false,
            false,
            null,
            null,
            null,
            null,
            false,
            Format.Rfc3986,
            s => s,
            false,
            Encoding.UTF8
        );

        Parts(res).Should().BeEmpty();
    }

    [Fact]
    public void ShouldDecodeByteArraysWithConfiguredCharsetWhenEncodeIsFalse()
    {
        var utf8Bytes = "ž"u8.ToArray();
        var latin1Bytes = new byte[] { 0xE4 };

        Qs.Encode(
            new Dictionary<string, object?> { ["a"] = utf8Bytes },
            new EncodeOptions { Encode = false, Charset = Encoding.UTF8 }
        ).Should().Be("a=ž");

        Qs.Encode(
            new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?> { ["b"] = latin1Bytes }
            },
            new EncodeOptions { Encode = false, Charset = Encoding.Latin1 }
        ).Should().Be("a[b]=ä");
    }

    [Fact]
    public void ShouldDecodeCommaListByteArraysWithConfiguredCharset()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = new List<object?>
            {
                new byte[] { 0xE4 },
                new byte[] { 0xF6 }
            }
        };

        Qs.Encode(
            data,
            new EncodeOptions
            {
                Encode = false,
                Charset = Encoding.Latin1,
                ListFormat = ListFormat.Comma
            }
        ).Should().Be("a=ä,ö");
    }

    [Fact]
    public void ShouldKeepCommaScalarByteArrayAsScalar()
    {
        var data = new Dictionary<string, object?>
        {
            ["a"] = new byte[] { 0xE4, 0xF6 }
        };

        Qs.Encode(
            data,
            new EncodeOptions
            {
                Encode = false,
                Charset = Encoding.Latin1,
                ListFormat = ListFormat.Comma
            }
        ).Should().Be("a=äö");
    }

    [Fact]
    public void ShouldNotBypassDateSerializerWithFunctionFilterForScalarAndCommaList()
    {
        var date = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        DateSerializer serializer = _ => "SERIALIZED";

        Qs.Encode(
            new Dictionary<string, object?> { ["d"] = date },
            new EncodeOptions
            {
                Encode = false,
                Filter = new FunctionFilter((_, value) => value),
                DateSerializer = serializer
            }
        ).Should().Be("d=SERIALIZED");

        Qs.Encode(
            new Dictionary<string, object?> { ["d"] = new List<object?> { date } },
            new EncodeOptions
            {
                Encode = false,
                Filter = new FunctionFilter((_, value) => value),
                DateSerializer = serializer,
                ListFormat = ListFormat.Comma
            }
        ).Should().Be("d=SERIALIZED");
    }

    [Fact]
    public void ShouldEnforceEncodeDepthOnValuesAndEmptyContainers()
    {
        var atLimit = new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?>
            {
                ["b"] = new Dictionary<string, object?> { ["c"] = "d" }
            }
        };
        var tooDeep = new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?>
            {
                ["b"] = new Dictionary<string, object?>
                {
                    ["c"] = new Dictionary<string, object?> { ["d"] = "e" }
                }
            }
        };

        Qs.Encode(atLimit, new EncodeOptions { Depth = 2 }).Should().Be("a%5Bb%5D%5Bc%5D=d");
        Action nested = () => Qs.Encode(tooDeep, new EncodeOptions { Depth = 2 });
        nested.Should().Throw<InvalidOperationException>()
            .WithMessage("Input depth exceeded depth option of 2");

        Qs.Encode(new Dictionary<string, object?> { ["a"] = "b" }, new EncodeOptions { Depth = 0 })
            .Should().Be("a=b");
        Action fastPath = () => Qs.Encode(atLimit, new EncodeOptions { Encode = false, Depth = 0 });
        fastPath.Should().Throw<InvalidOperationException>()
            .WithMessage("Input depth exceeded depth option of 0");

        var nestedEmpty = new Dictionary<string, object?>
        {
            ["a"] = new Dictionary<string, object?>
            {
                ["b"] = new Dictionary<string, object?> { ["c"] = new Dictionary<string, object?>() }
            }
        };
        Action empty = () => Qs.Encode(nestedEmpty, new EncodeOptions { Depth = 1 });
        empty.Should().Throw<InvalidOperationException>()
            .WithMessage("Input depth exceeded depth option of 1");

        Action comma = () => Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new List<object?> { "b" } },
            new EncodeOptions { Depth = 0, ListFormat = ListFormat.Comma }
        );
        comma.Should().Throw<InvalidOperationException>()
            .WithMessage("Input depth exceeded depth option of 0");
    }

    [Fact]
    public void ShouldRejectOverDepthValueBeforeFiltering()
    {
        var visited = new List<string>();
        var options = new EncodeOptions
        {
            Depth = 0,
            Filter = new FunctionFilter((prefix, value) =>
            {
                visited.Add(prefix);
                return value;
            })
        };

        Action act = () => Qs.Encode(
            new Dictionary<string, object?> { ["a"] = new Dictionary<string, object?> { ["b"] = "c" } },
            options
        );

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Input depth exceeded depth option of 0");
        visited.Should().Equal("", "a");
    }

    [Fact]
    public void ShouldNotCrashWhenEncodingVeryDeepMap()
    {
        const int depth = 12000;

        var root = new Dictionary<string, object?>();
        var current = root;
        for (var i = 0; i < depth; i++)
        {
            var next = new Dictionary<string, object?>();
            current["p"] = next;
            current = next;
        }

        current["leaf"] = "x";

        string encoded = null!;
        Action act = () => encoded = Qs.Encode(root, new EncodeOptions { Encode = false });

        act.Should().NotThrow();
        encoded.Should().EndWith("=x");
    }

    [Fact]
    public void Should_SkipNullEntriesWhenFilterIterable()
    {
        Qs.Encode(
                new Dictionary<string, object?>
                {
                    ["a"] = "b",
                    ["null"] = "x",
                    ["c"] = "d"
                },
                new EncodeOptions { Filter = new IterableFilter(new object?[] { "a", null, "c" }) }
            )
            .Should()
            .Be("a=b&c=d");
    }

    [Fact]
    public void Should_HandleNullEntriesLikeQsWhenCommaEncodeValuesOnly()
    {
        var options = new EncodeOptions { ListFormat = ListFormat.Comma, EncodeValuesOnly = true };

        Qs.Encode(new Dictionary<string, object?> { ["a"] = new object?[] { null, "b" } }, options)
            .Should().Be("a=,b");

        Qs.Encode(new Dictionary<string, object?> { ["a"] = new object?[] { null } }, options)
            .Should().Be("a=");

        Qs.Encode(
                new Dictionary<string, object?> { ["a"] = new object?[] { null } },
                options.CopyWith(strictNullHandling: true)
            )
            .Should().Be("a");

        Qs.Encode(
                new Dictionary<string, object?> { ["a"] = new object?[] { null } },
                options.CopyWith(skipNulls: true)
            )
            .Should().BeEmpty();
    }

    [Fact]
    public void Should_RoundTripKeysContainingPercentEncodedBracketText()
    {
        var cases = new[]
        {
            new Dictionary<string, object?> { ["a%5Bb"] = "c" },
            new Dictionary<string, object?> { ["a%5Db"] = "c" },
            new Dictionary<string, object?> { ["a%255Bb"] = "c" },
            new Dictionary<string, object?> { ["a%255Db"] = "c" },
            new Dictionary<string, object?> { ["a"] = new Dictionary<string, object?> { ["b%5Bc"] = "d" } },
            new Dictionary<string, object?> { ["a"] = new Dictionary<string, object?> { ["b%255Bc"] = "d" } },
            new Dictionary<string, object?> { ["a%5B%255Bb"] = "c" }
        };

        foreach (var testCase in cases)
            Qs.Decode(Qs.Encode(testCase)).Should().BeEquivalentTo(testCase);
    }

    private sealed class YieldEnumerable : IEnumerable
    {
        public IEnumerator GetEnumerator()
        {
            yield return "m";
            yield return "n";
        }
    }

    private abstract class DelegatingUtf8Encoding : Encoding
    {
        public override int GetByteCount(char[] chars, int index, int count)
        {
            return UTF8.GetByteCount(chars, index, count);
        }

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            return UTF8.GetBytes(chars, charIndex, charCount, bytes, byteIndex);
        }

        public override int GetCharCount(byte[] bytes, int index, int count)
        {
            return UTF8.GetCharCount(bytes, index, count);
        }

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            return UTF8.GetChars(bytes, byteIndex, byteCount, chars, charIndex);
        }

        public override int GetMaxByteCount(int charCount)
        {
            return UTF8.GetMaxByteCount(charCount);
        }

        public override int GetMaxCharCount(int byteCount)
        {
            return UTF8.GetMaxCharCount(byteCount);
        }
    }

    private sealed class ThrowingGetStringEncoding : DelegatingUtf8Encoding
    {
        public override int GetCharCount(byte[] bytes, int index, int count)
        {
            throw new DecoderFallbackException("decode failed");
        }

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            throw new DecoderFallbackException("decode failed");
        }

        public override string GetString(byte[] bytes, int index, int count)
        {
            throw new DecoderFallbackException("decode failed");
        }
    }

    private sealed class ThrowingArgumentGetStringEncoding : DelegatingUtf8Encoding
    {
        public override string GetString(byte[] bytes, int index, int count)
        {
            throw new ArgumentException("decode failed");
        }
    }

    #endregion
}
