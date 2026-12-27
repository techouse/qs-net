using System;
using System.Collections.Generic;
using System.Globalization;
using FluentAssertions;
using QsNet.Enums;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

/// <summary>
///     <see cref="DateTimeOffset" />, <see cref="DateOnly" /> and <see cref="TimeOnly" /> values are written in
///     ISO 8601 wherever they are, like <see cref="DateTime" /> values.
/// </summary>
public class EncodeDateAndTimeTests
{
    public static TheoryData<object, string> Values =>
        new()
        {
            {
                new DateTimeOffset(2024, 1, 2, 3, 4, 5, 123, TimeSpan.FromHours(1)),
                "2024-01-02T03:04:05.1230000+01:00"
            },
            { new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero), "2024-01-02T03:04:05.0000000+00:00" },
            { new DateOnly(2024, 1, 2), "2024-01-02" },
            { new TimeOnly(3, 4, 5, 123), "03:04:05.1230000" },
            { new TimeOnly(3, 4), "03:04:00.0000000" }
        };

    private static Dictionary<string, object?> Map(string key, object? value) => new() { [key] = value };

    [Theory]
    [MemberData(nameof(Values))]
    public void ShouldWriteAValueInIso8601(object value, string text)
    {
        var plain = new EncodeOptions { Encode = false };

        Qs.Encode(Map("a", value), plain).Should().Be($"a={text}");
        Qs.Encode(Map("a", Map("b", value)), plain).Should().Be($"a[b]={text}");
        Qs.Encode(Map("a", Map("b", new List<object?> { value })), plain).Should().Be($"a[b][0]={text}");
        Qs.Encode(new List<object?> { value }, plain).Should().Be($"0={text}");
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void ShouldWriteAListItemInIso8601(object value, string text)
    {
        Encode(ListFormat.Indices).Should().Be($"a[0]={text}&a[1][0]={text}");
        Encode(ListFormat.Brackets).Should().Be($"a[]={text}&a[][]={text}");
        Encode(ListFormat.Repeat).Should().Be($"a={text}&a={text}");
        Encode(ListFormat.Comma).Should().Be($"a={text},{text}");
        return;

        string Encode(ListFormat format) =>
            Qs.Encode(
                Map("a", new List<object?> { value, new List<object?> { value } }),
                new EncodeOptions { Encode = false, ListFormat = format }
            );
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void ShouldEncodeTheIsoTextLikeAnyOtherText(object value, string text)
    {
        var encoded = text.Replace(":", "%3A").Replace("+", "%2B");

        foreach (var format in new[] { ListFormat.Indices, ListFormat.Comma })
            foreach (var valuesOnly in new[] { false, true })
            {
                var options = new EncodeOptions { ListFormat = format, EncodeValuesOnly = valuesOnly };

                Qs.Encode(Map("a", value), options).Should().Be($"a={encoded}");
                Qs.Encode(Map("a", new List<object?> { value }), options)
                    .Should()
                    .Be(Qs.Encode(Map("a", new List<object?> { text }), options));
                Qs.Encode(Map("a", new List<object?> { "x", new List<object?> { value } }), options)
                    .Should()
                    .Be(Qs.Encode(Map("a", new List<object?> { "x", new List<object?> { text } }), options));
            }
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void ShouldWriteAValueInIso8601FromATypedListASetAndAFilter(object value, string text)
    {
        var comma = new EncodeOptions { Encode = false, ListFormat = ListFormat.Comma };
        var typed = Array.CreateInstance(value.GetType(), 1);
        typed.SetValue(value, 0);

        Qs.Encode(Map("a", typed), comma).Should().Be($"a={text}");
        Qs.Encode(Map("a", new List<object?> { typed }), comma).Should().Be($"a={text}");
        Qs.Encode(Map("a", new HashSet<object?> { value }), comma).Should().Be($"a={text}");
        Qs.Encode(
                Map("a", "replaced"),
                new EncodeOptions
                {
                    Encode = false,
                    Filter = new FunctionFilter((prefix, v) => prefix == "a" ? value : v)
                }
            )
            .Should()
            .Be($"a={text}");
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    public void ShouldNotDependOnTheCulture(string name)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
            var data = Map(
                "a",
                new List<object?>
                {
                    new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(-5)),
                    new DateOnly(2024, 1, 2),
                    new TimeOnly(15, 4, 5)
                }
            );

            foreach (var format in new[] { ListFormat.Repeat, ListFormat.Comma })
                Qs.Encode(data, new EncodeOptions { Encode = false, ListFormat = format })
                    .Replace("&a=", ",")
                    .Should()
                    .Be("a=2024-01-02T03:04:05.0000000-05:00,2024-01-02,15:04:05.0000000");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(ListFormat.Indices)]
    [InlineData(ListFormat.Comma)]
    public void ShouldPassOnlyADateTimeToTheDateSerializer(ListFormat format)
    {
        var passed = new List<DateTime>();
        var date = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var options = new EncodeOptions
        {
            Encode = false,
            ListFormat = format,
            DateSerializer = d =>
            {
                passed.Add(d);
                return "date";
            }
        };

        var encoded = Qs.Encode(
            Map(
                "a",
                new List<object?>
                {
                    new DateTimeOffset(date),
                    new DateOnly(2024, 1, 2),
                    new TimeOnly(3, 4),
                    new List<object?> { new DateOnly(2024, 1, 3), date }
                }
            ),
            options
        );

        passed.Should().Equal(date);
        encoded.Should().Contain("2024-01-02T03:04:05.0000000+00:00").And.Contain("2024-01-03").And.Contain("date");
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void ShouldGiveACustomEncoderTheIsoText(object value, string text)
    {
        foreach (var format in new[] { ListFormat.Indices, ListFormat.Comma })
        {
            var seen = new List<object?>();
            var options = new EncodeOptions
            {
                ListFormat = format,
                EncodeValuesOnly = true,
                Encoder = (v, _, _) =>
                {
                    seen.Add(v);
                    return v?.ToString() ?? "";
                }
            };

            Qs.Encode(Map("a", new List<object?> { value }), options);

            seen.Should().Contain(text).And.NotContain(value);
        }
    }

    [Fact]
    public void ShouldKeepTheTextOfAKey()
    {
        var data = new Dictionary<object, object?>
        {
            [new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(1))] = 1,
            [new DateOnly(2024, 1, 2)] = 2,
            [new TimeOnly(3, 4)] = 3
        };

        Qs.Encode(data, new EncodeOptions { Encode = false })
            .Should()
            .Be("01/02/2024 03:04:05 +01:00=1&01/02/2024=2&03:04=3");
    }
}
