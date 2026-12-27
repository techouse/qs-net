using System.Collections.Generic;
using System.Text;
using System.Web;
using FluentAssertions;
using QsNet.Models;
using Xunit;


namespace QsNet.Tests;

public partial class DecodeTest
{
    [Fact]
    public void ShouldParseJQueryParamStrings()
    {
        var options = new DecodeOptions();

        Qs.Decode(
                "filter%5B0%5D%5B%5D=int1&filter%5B0%5D%5B%5D=%3D&filter%5B0%5D%5B%5D=77&filter%5B%5D=and&filter%5B2%5D%5B%5D=int2&filter%5B2%5D%5B%5D=%3D&filter%5B2%5D%5B%5D=8",
                options
            )
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["filter"] = new List<object?>
                    {
                        new List<object?> { "int1", "=", "77" },
                        "and",
                        new List<object?> { "int2", "=", "8" }
                    }
                }
            );
    }

    [Fact]
    public void ShouldContinueParsingWhenNoParentIsFound()
    {
        var options = new DecodeOptions();
        var optionsStrictNullHandling = new DecodeOptions { StrictNullHandling = true };

        Qs.Decode("[]=&a=b", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["0"] = "", ["a"] = "b" });

        Qs.Decode("[]&a=b", optionsStrictNullHandling)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["0"] = null, ["a"] = "b" });

        Qs.Decode("[foo]=bar", optionsStrictNullHandling)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar" });
    }

    [Fact]
    public void ShouldNotErrorWhenParsingAVeryLongArray()
    {
        var options = new DecodeOptions();

        var atom = "a[]=a";
        while (atom.Length < 120 * 1024)
            atom += "&" + atom;

        var action = () => Qs.Decode(atom, options);
        action.Should().NotThrow();
    }

    [Fact]
    public void ShouldParseAStringWithAnAlternativeStringDelimiter()
    {
        var optionsSemicolon = new DecodeOptions { Delimiter = new StringDelimiter(";") };
        var optionsRegex = new DecodeOptions { Delimiter = new RegexDelimiter("[;,] *") };

        Qs.Decode("a=b;c=d", optionsSemicolon)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b", ["c"] = "d" });

        Qs.Decode("a=b; c=d", optionsRegex)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b", ["c"] = "d" });
    }

    [Fact]
    public void ShouldAllowOverridingParameterLimit()
    {
        var options1 = new DecodeOptions { ParameterLimit = 1 };
        var optionsMax = new DecodeOptions { ParameterLimit = int.MaxValue };

        Qs.Decode("a=b&c=d", options1)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b" });

        Qs.Decode("a=b&c=d", optionsMax)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b", ["c"] = "d" });
    }

    [Fact]
    public void ShouldAllowOverridingListLimit()
    {
        var optionsNegative = new DecodeOptions { ListLimit = -1 };

        Qs.Decode("a[0]=b", optionsNegative)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b" }
                }
            );

        Qs.Decode("a[-1]=b", optionsNegative)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["-1"] = "b" }
                }
            );

        Qs.Decode("a[0]=b&a[1]=c", optionsNegative)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["1"] = "c" }
                }
            );
    }

    [Fact]
    public void ShouldAllowDisablingListParsing()
    {
        var options = new DecodeOptions { ParseLists = false };

        Qs.Decode("a[0]=b&a[1]=c", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b", ["1"] = "c" }
                }
            );

        Qs.Decode("a[]=b", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["0"] = "b" }
                }
            );
    }

    [Fact]
    public void ShouldAllowForQueryStringPrefix()
    {
        var optionsIgnorePrefix = new DecodeOptions { IgnoreQueryPrefix = true };
        var optionsKeepPrefix = new DecodeOptions { IgnoreQueryPrefix = false };

        Qs.Decode("?foo=bar", optionsIgnorePrefix)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar" });

        Qs.Decode("foo=bar", optionsIgnorePrefix)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "bar" });

        Qs.Decode("?foo=bar", optionsKeepPrefix)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["?foo"] = "bar" });
    }

    [Fact]
    public void ShouldParseStringWithCommaAsArrayDivider()
    {
        var simpleOptions = new DecodeOptions();
        var commaOptions = new DecodeOptions { Comma = true };
        var commaStrictNullOptions = new DecodeOptions { Comma = true, StrictNullHandling = true };

        Qs.Decode("foo=bar,tee", commaOptions)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "bar", "tee" }
                }
            );

        Qs.Decode("foo[bar]=coffee,tee", commaOptions)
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

        Qs.Decode("foo=", commaOptions)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "" });

        Qs.Decode("foo", commaOptions)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "" });

        Qs.Decode("foo", commaStrictNullOptions)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = null });

        Qs.Decode("a[0]=c", simpleOptions)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });

        Qs.Decode("a[]=c", simpleOptions)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });

        Qs.Decode("a[]=c", commaOptions)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["a"] = new List<object?> { "c" } });

        Qs.Decode("a[0]=c&a[1]=d", simpleOptions)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "c", "d" }
                }
            );

        Qs.Decode("a[]=c&a[]=d", simpleOptions)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "c", "d" }
                }
            );

        Qs.Decode("a[]=c&a[]=d", commaOptions)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new List<object?> { "c", "d" }
                }
            );
    }

    [Fact]
    public void ShouldUseNumberDecoder()
    {
        var options = new DecodeOptions
        {
            Decoder = (value, _) => int.TryParse(value, out var intValue) ? $"[{intValue}]" : value
        };

        Qs.Decode("foo=1", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "[1]" });

        Qs.Decode("foo=1.0", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "1.0" });

        Qs.Decode("foo=0", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "[0]" });
    }

    [Fact]
    public void ShouldParseCommaDelimitedArray()
    {
        var options = new DecodeOptions { Comma = true };

        Qs.Decode("foo=a%2Cb", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["foo"] = "a,b" });

        Qs.Decode("foo=a%2C%20b,d", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "a, b", "d" }
                }
            );

        Qs.Decode("foo=a%2C%20b,c%2C%20d", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["foo"] = new List<object?> { "a, b", "c, d" }
                }
            );
    }

    [Fact]
    public void ShouldNotCrashWhenParsingDeepObjects()
    {
        var options = new DecodeOptions { Depth = 500 };

        var str = "foo";
        for (var i = 0; i < 500; i++)
            str += "[p]";

        str += "=bar";

        Dictionary<string, object?>? result = null;
        var action = () => { result = Qs.Decode(str, options); };
        action.Should().NotThrow();

        var depth = 0;
        var current = result?["foo"];
        while (current is Dictionary<string, object?> dict && dict.ContainsKey("p"))
        {
            current = dict["p"];
            depth++;
        }

        depth.Should().Be(500);
    }

    [Fact]
    public void ShouldHandleParamsStartingWithAClosingBracket()
    {
        var options = new DecodeOptions();

        Qs.Decode("]=toString", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["]"] = "toString" });

        Qs.Decode("]]=toString", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["]]"] = "toString" });

        Qs.Decode("]hello]=toString", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["]hello]"] = "toString" });
    }

    [Fact]
    public void ShouldHandleParamsStartingWithAStartingBracket()
    {
        var options = new DecodeOptions();

        Qs.Decode("[=toString", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["["] = "toString" });

        Qs.Decode("[[=toString", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["[["] = "toString" });

        Qs.Decode("[hello[=toString", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["[hello["] = "toString" });
    }

    [Fact]
    public void ShouldAddKeysToObjects()
    {
        var options = new DecodeOptions { StrictMerge = false };

        Qs.Decode("a[b]=c&a=d", options)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    ["a"] = new Dictionary<string, object?> { ["b"] = "c", ["d"] = true }
                }
            );
    }

    [Fact]
    public void ShouldDecodeMixedStructuredAndFlatLikeMapInputWhenFlatComesFirst()
    {
        var options = new DecodeOptions();
        var fromString = Qs.Decode("a=d&a[b]=c", options);
        var fromMap = Qs.Decode(
            new Dictionary<string, object?> { ["a"] = "d", ["a[b]"] = "c" },
            options
        );

        fromString.Keys.Should().Equal(fromMap.Keys);
        fromString.Should().BeEquivalentTo(fromMap);
    }

    [Fact]
    public void ShouldPreserveLeadingBracketRootCollisionSemantics()
    {
        var options = new DecodeOptions();
        var fromString = Qs.Decode("[a]=x&a=y", options);
        var fromMap = Qs.Decode(
            new Dictionary<string, object?> { ["[a]"] = "x", ["a"] = "y" },
            options
        );

        fromString.Keys.Should().Equal(fromMap.Keys);
        fromString.Should().BeEquivalentTo(fromMap);
    }

    [Fact]
    public void ShouldDecodeFlatQueriesConsistentlyWithMapInput()
    {
        var options = new DecodeOptions();
        var fromString = Qs.Decode("alpha=1&beta=2&gamma=3", options);
        var fromMap = Qs.Decode(
            new Dictionary<string, object?>
            {
                ["alpha"] = "1",
                ["beta"] = "2",
                ["gamma"] = "3"
            },
            options
        );

        fromString.Keys.Should().Equal(fromMap.Keys);
        fromString.Should().BeEquivalentTo(fromMap);
    }

    [Fact]
    public void ShouldParseWithCustomEncoding()
    {
        // Register the encoding provider for code page encodings
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        var options = new DecodeOptions
        {
            Decoder = (content, _) =>
            {
                try
                {
                    // Simulate Shift_JIS decoding (this is a simplified example)
                    return HttpUtility.UrlDecode(content ?? "", Encoding.GetEncoding("Shift_JIS"));
                }
                catch
                {
                    return content;
                }
            }
        };

        // Note: This test may need adjustment based on actual Shift_JIS encoding behavior
        Qs.Decode("%8c%a7=%91%e5%8d%e3%95%7b", options)
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { ["県"] = "大阪府" });
    }
}
