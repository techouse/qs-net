# QsNet

![QsNet](https://raw.githubusercontent.com/techouse/qs-net/refs/heads/main/logo_cropped.png?raw=true)

A query string encoding and decoding library for C#/.NET.

Ported from [qs](https://www.npmjs.com/package/qs) for JavaScript (aligned with `qs` v6.17.2).

[![Targets](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2Ftechouse%2Fqs-net%2Fmain%2Fsrc%2FQsNet%2FQsNet.csproj&query=string(//TargetFrameworks%7C//TargetFramework)&label=targets&logo=dotnet&color=512BD4&labelColor=222222&logoColor=white&style=flat-square)](https://www.nuget.org/packages/QsNet)
[![DocFX Docs](https://img.shields.io/badge/DocFX-docs-512BD4?logo=dotnet&logoColor=white&labelColor=222222&style=flat-square)](https://techouse.github.io/qs-net/)
[![NuGet Version](https://img.shields.io/nuget/v/QsNet)](https://www.nuget.org/packages/QsNet)
[![NuGet Downloads](https://img.shields.io/nuget/dt/QsNet)](https://www.nuget.org/packages/QsNet)
[![Test](https://github.com/techouse/qs-net/actions/workflows/test.yml/badge.svg)](https://github.com/techouse/qs-net/actions/workflows/test.yml)
[![codecov](https://codecov.io/gh/techouse/qs-net/graph/badge.svg?token=pmMJRph0Qm)](https://codecov.io/gh/techouse/qs-net)
[![Codacy Badge](https://app.codacy.com/project/badge/Grade/32d093a7035f461ab3829f3d8f11b824)](https://app.codacy.com/gh/techouse/qs-net/dashboard?utm_source=gh&utm_medium=referral&utm_content=&utm_campaign=Badge_grade)
[![GitHub](https://img.shields.io/github/license/techouse/qs-net)](LICENSE)
[![GitHub Repo stars](https://img.shields.io/github/stars/techouse/qs-net)](https://github.com/techouse/qs-net/stargazers)

---

## Highlights

- Nested dictionaries and lists: `foo[bar][baz]=qux` ⇄ `{ "foo": { "bar": { "baz": "qux" } } }`
- Multiple list formats (indices, brackets, repeat, comma)
- Dot-notation support (`a.b=c`) and `"."`-encoding toggles
- UTF-8 and Latin1 charsets, plus optional charset sentinel (`utf8=✓`)
- Custom encoders/decoders, key sorting, filtering, and strict null handling
- Supports `DateTime` serialization via a pluggable serializer
- Extensive tests (xUnit + FluentAssertions), performance-minded implementation

---

## Installation

### NuGet Package Manager

```
Install-Package QsNet
```

### .NET CLI

```bash
dotnet add package QsNet
```

### Package Reference

```xml

<PackageReference Include="QsNet" Version="<version>"/>
```

### Optional integrations

Core `QsNet` stays framework-agnostic. Install an adapter package only when you
need integration with a specific HTTP or URL library.

| Package            | Use when                                                                                                                                | Install                               |
|--------------------|-----------------------------------------------------------------------------------------------------------------------------------------|---------------------------------------|
| `QsNet.AspNetCore` | You want [ASP.NET Core](https://github.com/dotnet/aspnetcore) helpers for parsing or appending qs-style query strings.                  | `dotnet add package QsNet.AspNetCore` |
| `QsNet.Flurl`      | You build URLs with [Flurl](https://github.com/tmenier/Flurl) and want qs-style nested query parameters.                                | `dotnet add package QsNet.Flurl`      |
| `QsNet.Refit`      | You use [Refit](https://github.com/reactiveui/refit) and need to pass a QsNet-generated query string through a request interface.       | `dotnet add package QsNet.Refit`      |
| `QsNet.RestSharp`  | You use [RestSharp](https://github.com/restsharp/RestSharp) and want to add QsNet-generated nested query parameters to a `RestRequest`. | `dotnet add package QsNet.RestSharp`  |

`QsNet.Refit` does **not** depend on Refit at runtime. Install `Refit` separately in
the application or test project that declares the Refit API interface.

[RestEase](https://github.com/canton7/RestEase) does not need a dedicated QsNet
adapter. Encode with the core `QsNet` package and pass the result through
RestEase's built-in `[RawQueryString]` parameter as shown below.

---

## Requirements

- **Target frameworks (TFMs):** `net10.0`, `netstandard2.0`
- **Supported runtimes (via the target frameworks above):**

| Runtime        | Version  | CI Coverage                   | Status    |
|----------------|----------|-------------------------------|-----------|
| .NET           | 11 (STS) | Full CI                       | Supported |
| .NET           | 10 (LTS) | Full CI                       | Supported |
| .NET           | 9 (STS)  | Consumer smoke test           | Supported |
| .NET           | 8 (LTS)  | Consumer smoke test           | Supported |
| .NET           | 7        | Consumer smoke test           | Supported |
| .NET           | 6 (LTS)  | Consumer smoke test           | Supported |
| .NET           | 5        | Optional smoke (non-blocking) | EOL       |
| .NET Core      | 3.1      | Compile-only smoke            | EOL       |
| .NET Framework | 4.6.1+   | Smoke test (4.6.1, 4.8.1)     | Supported |

- **Platforms:** Windows, Linux, macOS (cross-platform, no native dependencies)
- **Building from source:** needs the .NET 11 SDK (`global.json`); the code uses C# 15 while the packages keep
  their targets: `net10.0` and `netstandard2.0`, except `QsNet.AspNetCore`, which targets `net10.0` only.

---

## Quick start

```csharp
using QsNet;

// Decode
Dictionary<string, object?> obj = Qs.Decode("foo[bar]=baz&foo[list][]=a&foo[list][]=b");
// -> { "foo": { "bar": "baz", "list": ["a", "b"] } }

// Encode
string qs = Qs.Encode(new Dictionary<string, object?> 
{ 
    ["foo"] = new Dictionary<string, object?> { ["bar"] = "baz" } 
});
// -> "foo%5Bbar%5D=baz"
```

### ASP.NET Core helpers

```csharp
using QsNet.AspNetCore;

string url = "/api/search".AddQueryString(new Dictionary<string, object?>
{
    ["filter"] = new Dictionary<string, object?> { ["name"] = "Alice" }
});
// -> "/api/search?filter%5Bname%5D=Alice"

Dictionary<string, object?> query = httpContext.Request.ToQueryMap();
```

`QsNet.AspNetCore` appends the already encoded QsNet output directly, preserving
fragments and bracket notation without re-encoding through ASP.NET Core
`QueryHelpers`. Pass dictionaries, lists or arrays: object properties are not
read, so an anonymous object or DTO adds nothing.

### Flurl helpers

```csharp
using Flurl;
using QsNet.Flurl;

var url = "https://api.example.com"
    .AppendPathSegment("products")
    .AppendQsQueryParams(new
    {
        filter = new { name = "Alice" },
        tags = new[] { "one", "two" },
    });
// -> "https://api.example.com/products?filter%5Bname%5D=Alice&tags%5B0%5D=one&tags%5B1%5D=two"
```

`QsNet.Flurl` writes QsNet's already encoded output through Flurl's `Url.Query`
instead of Flurl's normal query-parameter APIs, avoiding double-encoding of
qs-style bracket notation.

### Refit helpers

```csharp
using QsNet.Models;
using QsNet.Refit;
using Refit;

public interface IUsersApi
{
    [Get("/users")]
    [QueryUriFormat(UriFormat.Unescaped)]
    Task<List<User>> GetUsers([Query] QsQuery query);
}

await api.GetUsers(QsQuery.From(
    new
    {
        Roles = new[]
        {
            new { Name = "Developer", Level = 1 },
        },
    },
    new EncodeOptions { AllowDots = true }));
// -> "/users?Roles%5B0%5D.Name=Developer&Roles%5B0%5D.Level=1"
```

`QsNet.Refit` formalizes a wrapper workaround for complex nested query strings.
It does not change Refit's native `[Query]` object serializer for DTOs.

### RestEase without an adapter package

```csharp
using QsNet;
using QsNet.Enums;
using QsNet.Models;
using RestEase;

public interface IProductsApi
{
    [Get("products")]
    Task<Response<Product[]>> SearchAsync(
        [RawQueryString] string query,
        CancellationToken cancellationToken = default
    );
}

var query = Qs.Encode(
    new Dictionary<string, object?>
    {
        ["filter"] = new Dictionary<string, object?>
        {
            ["where"] = new Dictionary<string, object?> { ["name"] = "John" },
        },
        ["tags"] = new[] { "a", "b" },
        ["flag"] = null,
        ["empty"] = "",
    },
    new EncodeOptions
    {
        ListFormat = ListFormat.Brackets,
        StrictNullHandling = true,
    }
);

await api.SearchAsync(query, cancellationToken);
```

`[RawQueryString]` inserts QsNet's encoded query verbatim, preserving bracket
syntax, duplicate order, name-only nulls, `%20` or `+` spaces, and encoded
percent signs. Do not route the encoded result through `[Query]`, `[QueryMap]`,
or a custom query serializer; those paths encode returned names and values
again.

Pass a fragment without a leading `?` or trailing `&`. RestEase joins an
existing method query, multiple raw fragments, and normal query parameters with
`&`, so a custom QsNet delimiter is safe only when the raw QsNet fragment is
the entire query contribution. JSON and form bodies remain independent.

### RestSharp helpers

```csharp
using QsNet.RestSharp;
using RestSharp;

var request = new RestRequest("products")
    .AddQsQueryParameters(new
    {
        filter = new
        {
            where = new
            {
                name = "John",
                age = new { gte = 30 },
            },
        },
        tags = new[] { "a", "b" },
    });
// -> "/products?filter%5Bwhere%5D%5Bname%5D=John&filter%5Bwhere%5D%5Bage%5D%5Bgte%5D=30&tags%5B0%5D=a&tags%5B1%5D=b"
```

`QsNet.RestSharp` adds already encoded QsNet query pairs to RestSharp with
query encoding disabled, avoiding double-encoding of qs-style bracket notation.

---

## Usage

### Simple

```csharp
// Decode
Dictionary<string, object?> decoded = Qs.Decode("a=c");
// => { "a": "c" }

// Encode
string encoded = Qs.Encode(new Dictionary<string, object?> { ["a"] = "c" });
// => "a=c"
```

---

## Decoding

### URI queries

Use `DecodeQsQuery` to decode the escaped query component of an absolute or
relative `Uri` without pre-decoding percent escapes or including the fragment:

```csharp
var uri = new Uri(
    "https://example.com/search?filter%5Bwhere%5D%5Bname%5D=John%20Doe&tag=a&tag=b&flag&empty=#results"
);

var query = uri.DecodeQsQuery(
    new DecodeOptions { StrictNullHandling = true }
);
// => { "filter": { "where": { "name": "John Doe" } }, "tag": ["a", "b"], "flag": null, "empty": "" }
```

Here, encoded brackets reach QsNet unchanged, the fragment is ignored, the two
`tag` values use the configured duplicate handling, `flag` decodes as `null`,
and `empty=` decodes as an empty string. An absent or empty query returns an
empty dictionary.

The helper is intentionally read-only. For a new URI with no existing query,
construct the URI explicitly from default `Qs.Encode(...)` output:

```csharp
var values = new Dictionary<string, object?> { ["page"] = "2" };
var encoded = Qs.Encode(values);
var uri = new Uri($"https://api.example.com/products?{encoded}");
```

`AddQueryPrefix` is `false` by default. If you enable it, interpolate the
encoded output without adding another literal `?`, or remove the prefix first.
Do not use this pattern to merge with an arbitrary existing query: decoding and
re-encoding can change duplicate ordering, name-only keys, delimiters, list
notation, and percent spelling. `Encode = false` or a custom encoder can also
produce text unsuitable for `Uri` construction.

### Nested dictionaries

```csharp
Qs.Decode("foo[bar]=baz");
// => { "foo": { "bar": "baz" } }

Qs.Decode("a%5Bb%5D=c");
// => { "a": { "b": "c" } }

Qs.Decode("foo[bar][baz]=foobarbaz");
// => { "foo": { "bar": { "baz": "foobarbaz" } } }
```

`Qs.Decode` also accepts an `IDictionary` or key/value pairs whose values are
already structured. It copies the dictionaries and sequences it is given before
merging them, so the caller's containers are never modified; shared values and
cycles are kept within the copy.

When the input holds one list, map or set in several places, whether in such an
argument or because a custom decoder returns the same instance for several
values, `Decode` counts all entries it visits while merging, and throws
`InvalidOperationException` past 100,000, or past ten times the size of the input
if that is more (each container counts once in that size, however often it is
used), whatever `ThrowOnLimitExceeded` is set to. This does not apply when every
container, and every container inside it, is a new object. `Array.Empty<T>()`
always returns the same one.

### Depth (default: 5)

Beyond the configured depth, remaining bracket content is kept as literal text:

```csharp
Qs.Decode("a[b][c][d][e][f][g][h][i]=j");
// => { "a": { "b": { "c": { "d": { "e": { "f": { "[g][h][i]": "j" } } } } } } }
```

Override depth:

```csharp
Qs.Decode("a[b][c][d][e][f][g][h][i]=j", new DecodeOptions { Depth = 1 });
// => { "a": { "b": { "[c][d][e][f][g][h][i]": "j" } } }
```

### Parameter limit

```csharp
Qs.Decode("a=b&c=d", new DecodeOptions { ParameterLimit = 1 });
// => { "a": "b" }
```

`ParameterLimit` counts query parameters, not the values a parameter produces.
With `Comma = true`, one comma-separated parameter can contain more values than this limit.
For untrusted input, use `ThrowOnLimitExceeded = true` with `ListLimit` and bound the
request size at the transport layer.

### Ignore leading `?`

```csharp
Qs.Decode("?a=b&c=d", new DecodeOptions { IgnoreQueryPrefix = true });
// => { "a": "b", "c": "d" }
```

### Custom delimiter (string or regex)

```csharp
Qs.Decode("a=b;c=d", new DecodeOptions { Delimiter = new StringDelimiter(";") });
// => { "a": "b", "c": "d" }

Qs.Decode("a=b;c=d", new DecodeOptions { Delimiter = new RegexDelimiter("[;,]") });
// => { "a": "b", "c": "d" }
```

### Dot-notation and "decode dots in keys"

```csharp
Qs.Decode("a.b=c", new DecodeOptions { AllowDots = true });
// => { "a": { "b": "c" } }

Qs.Decode(
    "name%252Eobj.first=John&name%252Eobj.last=Doe",
    new DecodeOptions { DecodeDotInKeys = true }
);
// => { "name.obj": { "first": "John", "last": "Doe" } }
```

Dots are converted before `Depth` applies, so `Depth = 0` keeps `a.b` as the
single key `a[b]`. A dot directly before `[` stays part of the key:
`a.[b]=x` decodes to `{ "a.": { "b": "x" } }`.

### Empty lists

```csharp
Qs.Decode("foo[]&bar=baz", new DecodeOptions { AllowEmptyLists = true });
// => { "foo": [], "bar": "baz" }
```

### Duplicates

```csharp
Qs.Decode("foo=bar&foo=baz");
// => { "foo": ["bar", "baz"] }

Qs.Decode("foo=bar&foo=baz", new DecodeOptions { Duplicates = Duplicates.Combine });
// => same as above

Qs.Decode("foo=bar&foo=baz", new DecodeOptions { Duplicates = Duplicates.First });
// => { "foo": "bar" }

Qs.Decode("foo=bar&foo=baz", new DecodeOptions { Duplicates = Duplicates.Last });
// => { "foo": "baz" }
```

Bracket-array keys always combine, even when plain duplicate keys are configured
to keep only the first or last value:

```csharp
Qs.Decode("foo[]=bar&foo[]=baz", new DecodeOptions { Duplicates = Duplicates.First });
// => { "foo": ["bar", "baz"] }
```

### Strict merge

Object/primitive merge conflicts wrap into a list by default:

```csharp
Qs.Decode("a[b]=c&a=d");
// => { "a": [{ "b": "c" }, "d"] }
```

Set `StrictMerge` to `false` to preserve the legacy QsNet behavior for
object-then-primitive conflicts:

```csharp
Qs.Decode("a[b]=c&a=d", new DecodeOptions { StrictMerge = false });
// => { "a": { "b": "c", "d": true } }
```

### Charset and sentinel

```csharp
// Latin1
Qs.Decode("a=%A7", new DecodeOptions { Charset = Encoding.Latin1 });
// => { "a": "§" }

// Sentinels
Qs.Decode("utf8=%E2%9C%93&a=%C3%B8", new DecodeOptions { Charset = Encoding.Latin1, CharsetSentinel = true });
// => { "a": "ø" }

Qs.Decode("utf8=%26%2310003%3B&a=%F8", new DecodeOptions { Charset = Encoding.UTF8, CharsetSentinel = true });
// => { "a": "ø" }
```

### Interpret numeric entities (`&#1234;`)

```csharp
Qs.Decode(
    "a=%26%239786%3B",
    new DecodeOptions { Charset = Encoding.Latin1, InterpretNumericEntities = true }
);
// => { "a": "☺" }
```

As in `qs` 6.17.2, references are only interpreted when the effective charset is
ISO-8859-1 (with UTF-8 they stay literal), only decimal references are interpreted (`&#x41;` stays
literal), code points above `U+FFFF` become surrogate pairs, and each value of a
comma-split list is interpreted on its own. A reference above `U+10FFFF`, however
many digits it has, and a lone surrogate-half reference (`&#55357;` on its own)
become `U+FFFD` (Decision A); a high-half reference directly followed by a
low-half one (what older ISO-8859-1 output wrote for an astral character) still
combines into that character.

### Lists

```csharp
Qs.Decode("a[]=b&a[]=c");
// => { "a": ["b", "c"] }

Qs.Decode("a[1]=c&a[0]=b");
// => { "a": ["b", "c"] }

Qs.Decode("a[1]=b&a[15]=c");
// => { "a": ["b", "c"] }

Qs.Decode("a[]=&a[]=b");
// => { "a": ["", "b"] }
```

`ListLimit` controls when lists switch to numeric-keyed dictionaries; it is not
a hard cap on decoded values by default. Explicit numeric indices are list
entries only when `index < ListLimit`; an index at or above the limit becomes
a dictionary entry. Implicit list growth, comma lists, and duplicate-combine
paths also switch to dictionaries when they exceed the limit, preserving all
values. Set `ThrowOnLimitExceeded = true` to reject oversized lists and comma
groups (including values under `[]=`) instead. List parsing is disabled only
when `ParseLists` is false; `ParameterLimit` does not bound comma-split values.

A dictionary made by list overflow is an ordinary dictionary once `Qs.Decode` returns it. If a custom decoder hands
it to a later decode, `a=x&a=B` keeps it as one item of the list, and it counts as one item toward `ListLimit`, also
with `ThrowOnLimitExceeded`. Node `qs` remembers the overflow and appends its entries instead.

Large indices convert to a dictionary by default:

```csharp
Qs.Decode("a[100]=b");
// => { "a": { 100: "b" } }
```

Disable list parsing:

```csharp
Qs.Decode("a[]=b", new DecodeOptions { ParseLists = false });
// => { "a": { 0: "b" } }
```

Mixing notations merges into a dictionary:

```csharp
Qs.Decode("a[0]=b&a[b]=c");
// => { "a": { 0: "b", "b": "c" } }
```

Comma-separated values:

```csharp
Qs.Decode("a=b,c", new DecodeOptions { Comma = true });
// => { "a": ["b", "c"] }
```

```csharp
Qs.Decode("a[]=1,2,3", new DecodeOptions
{
    Comma = true,
    ListLimit = 3,
    ThrowOnLimitExceeded = true
});
// => { "a": [["1", "2", "3"]] }

// a[]=1,2,3,4 with the same options throws InvalidOperationException:
// "List limit exceeded. Only 3 elements allowed in a list."
```

### Primitive/scalar values

All values decode as strings by default:

```csharp
Qs.Decode("a=15&b=true&c=null");
// => { "a": "15", "b": "true", "c": "null" }
```

---

## Encoding

### Basics

```csharp
Qs.Encode(new Dictionary<string, object?> { ["a"] = "b" });
// => "a=b"

Qs.Encode(new Dictionary<string, object?> 
{ 
    ["a"] = new Dictionary<string, object?> { ["b"] = "c" } 
});
// => "a%5Bb%5D=c"
```

Disable URI encoding for readability:

```csharp
Qs.Encode(
    new Dictionary<string, object?> 
    { 
        ["a"] = new Dictionary<string, object?> { ["b"] = "c" } 
    },
    new EncodeOptions { Encode = false }
);
// => "a[b]=c"
```

Values-only encoding:

```csharp
Qs.Encode(
    new Dictionary<string, object?>
    {
        ["a"] = "b",
        ["c"] = new List<object?> { "d", "e=f" },
        ["f"] = new List<object?>
        {
            new List<object?> { "g" },
            new List<object?> { "h" },
        },
    },
    new EncodeOptions { EncodeValuesOnly = true }
);
// => "a=b&c[0]=d&c[1]=e%3Df&f[0][0]=g&f[1][0]=h"
```

Custom encoder:

```csharp
Qs.Encode(
    new Dictionary<string, object?>
    {
        ["a"] = new Dictionary<string, object?> { ["b"] = "č" },
    },
    new EncodeOptions
    {
        Encoder = (str, _, _) => str?.ToString() == "č" ? "c" : str?.ToString() ?? "",
    }
);
// => "a[b]=c"
```

### List formats

```csharp
var data = new Dictionary<string, object?> { ["a"] = new List<object?> { "b", "c" } };
var options = new EncodeOptions { Encode = false };

// default (indices)
Qs.Encode(data, options.CopyWith(listFormat: ListFormat.Indices));
// => "a[0]=b&a[1]=c"

// brackets
Qs.Encode(data, options.CopyWith(listFormat: ListFormat.Brackets));
// => "a[]=b&a[]=c"

// repeat
Qs.Encode(data, options.CopyWith(listFormat: ListFormat.Repeat));
// => "a=b&a=c"

// comma
Qs.Encode(data, options.CopyWith(listFormat: ListFormat.Comma));
// => "a=b,c"
```

**Note:** With `ListFormat.Comma`, each element is encoded on its own and joined with a literal `,` (like Node `qs`
6.17.2): `["c,d", "e"]` is `a=c%2Cd,e`, not `a=c%2Cd%2Ce`. When it is selected, you can set `EncodeOptions.CommaRoundTrip` to `true` or `false` to append
`[]` on single-item lists so they round-trip through decoding. Set `EncodeOptions.CommaCompactNulls` to `true` alongside
the comma format when you'd like to drop `null` entries instead of keeping empty slots (for example,
`["one", null, "two"]` becomes `one,two`).

A comma list is one value, so a container inside it gets no keys of its own. A nested list, set or lazy sequence is
joined into one item, and with encoding on its commas are written as `%2C`. A dictionary (`IDictionary`) inside a
comma list is written as `[object Object]`, as in Node `qs`. A set or lazy sequence that is the value of a key is
written as a list. A custom encoder is given a nested list or array without `DateTime`, `DateTimeOffset`, `DateOnly` or
`TimeOnly` values, lazy sequences or cycles as it is, and may be given a `List<object?>` copy otherwise.

### Nested dictionaries

```csharp
Qs.Encode(
    new Dictionary<string, object?>
    {
        ["a"] = new Dictionary<string, object?>
        {
            ["b"] = new Dictionary<string, object?> { ["c"] = "d", ["e"] = "f" },
        },
    },
    new EncodeOptions { Encode = false }
);
// => "a[b][c]=d&a[b][e]=f"
```

### Encoding depth (unlimited by default)

`EncodeOptions.Depth` limits how many levels below each top-level key are
serialized. The default `null` permits any nesting depth; exceeding a finite
limit throws `InvalidOperationException` rather than truncating output.

```csharp
Qs.Encode(
    new Dictionary<string, object?>
    {
        ["a"] = new Dictionary<string, object?>
        {
            ["b"] = new Dictionary<string, object?> { ["c"] = "d" }
        }
    },
    new EncodeOptions { Depth = 2 }
);
// => "a%5Bb%5D%5Bc%5D=d"

// Depth = 1 throws "Input depth exceeded depth option of 1" for this input.
```

Use `options.CopyWithDepth(depth: 2)` to change the limit while preserving other
settings. `CopyWithDepth` requires an integer limit; ordinary `CopyWith()`
calls retain the current depth and preserve existing source and binary compatibility.
To restore unlimited encoding, create an options instance with `Depth = null`.

Dot notation:

```csharp
Qs.Encode(
    new Dictionary<string, object?>
    {
        ["a"] = new Dictionary<string, object?>
        {
            ["b"] = new Dictionary<string, object?> { ["c"] = "d", ["e"] = "f" },
        },
    },
    new EncodeOptions { Encode = false, AllowDots = true }
);
// => "a.b.c=d&a.b.e=f"
```

Encode dots in keys:

```csharp
Qs.Encode(
    new Dictionary<string, object?>
    {
        ["name.obj"] = new Dictionary<string, object?>
        {
            ["first"] = "John",
            ["last"] = "Doe",
        },
    },
    new EncodeOptions { AllowDots = true, EncodeDotInKeys = true }
);
// => "name%252Eobj.first=John&name%252Eobj.last=Doe"
```

Literal dots in top-level keys are encoded even when the value is a scalar:

```csharp
Qs.Encode(
    new Dictionary<string, object?> { ["name.obj"] = "John" },
    new EncodeOptions { EncodeDotInKeys = true }
);
// => "name%252Eobj=John"
```

With `EncodeDotInKeys = true`, a function filter receives the dot-escaped
top-level prefix (for example `name%2Eobj`), matching Node `qs` 6.17. Dots are
encoded once per key, so the separators between nested keys stay literal.

Allow empty lists:

```csharp
Qs.Encode(
    new Dictionary<string, object?> { ["foo"] = new List<object?>(), ["bar"] = "baz" },
    new EncodeOptions { Encode = false, AllowEmptyLists = true }
);
// => "foo[]&bar=baz"
```

Empty strings and nulls:

```csharp
Qs.Encode(new Dictionary<string, object?> { ["a"] = "" });
// => "a="
```

Return empty string for empty containers:

```csharp
Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?>() });        // => ""
Qs.Encode(new Dictionary<string, object?> { ["a"] = new Dictionary<string, object?>() });    // => ""
Qs.Encode(new Dictionary<string, object?> { ["a"] = new List<object?> { new Dictionary<string, object?>() } }); // => ""
Qs.Encode(new Dictionary<string, object?> { ["a"] = new Dictionary<string, object?> { ["b"] = new List<object?>() } }); // => ""
Qs.Encode(new Dictionary<string, object?> { ["a"] = new Dictionary<string, object?> { ["b"] = new Dictionary<string, object?>() } }); // => ""
```

Omit `Undefined`:

```csharp
Qs.Encode(new Dictionary<string, object?> { ["a"] = null, ["b"] = Undefined.Create() });
// => "a="
```

Add query prefix:

```csharp
Qs.Encode(
    new Dictionary<string, object?> { ["a"] = "b", ["c"] = "d" },
    new EncodeOptions { AddQueryPrefix = true }
);
// => "?a=b&c=d"
```

Custom delimiter:

```csharp
Qs.Encode(
    new Dictionary<string, object?> { ["a"] = "b", ["c"] = "d" },
    new EncodeOptions { Delimiter = ";" }
);
// => "a=b;c=d"
```

### Numbers

`double` and `float` values are written like JavaScript `String(x)`, whatever the current culture: the shortest
digits that round-trip, plain notation when `1e-6 <= |x| < 1e21`, otherwise a lower-case exponent with a sign.

```csharp
Qs.Encode(
    new Dictionary<string, object?> { ["a"] = 1e20, ["b"] = 1e21, ["c"] = 1e-7, ["d"] = 2.0, ["e"] = 0.1f },
    new EncodeOptions { Encode = false }
);
// => "a=100000000000000000000&b=1e+21&c=1e-7&d=2&e=0.1"
```

`NaN`, `Infinity` and `-Infinity` are written as in JavaScript, and `-0.0` as `0`. A `float` uses its own shortest
digits (`0.1f` is `0.1`). Other numbers, such as `int`, `long` and `decimal`, use their invariant-culture text, so
a `decimal` keeps its trailing zeros (`1.50m` is `1.50`).

### Dates

By default, a `DateTime`, a `DateTimeOffset` and a `TimeOnly` are written in ISO 8601 format (`ToString("O")`), and a
`DateOnly` as `yyyy-MM-dd`, whatever the culture.

```csharp
var date = new DateTime(1970, 1, 1, 0, 0, 0, 7, DateTimeKind.Utc);

Qs.Encode(
    new Dictionary<string, object?> { ["a"] = date },
    new EncodeOptions { Encode = false }
);
// => "a=1970-01-01T00:00:00.0070000Z"

Qs.Encode(
    new Dictionary<string, object?> { ["a"] = date },
    new EncodeOptions
    {
        Encode = false,
        DateSerializer = d => ((DateTimeOffset)d).ToUnixTimeMilliseconds().ToString(),
    }
);
// => "a=7"
```

`DateSerializer` is called for `DateTime` values only, and a `null` result falls back to the `"O"` format.
`DateTimeOffset`, `DateOnly` and `TimeOnly` values are not passed to it.

Neither `DateSerializer` nor a custom `Encoder` should change the value being encoded. QsNet does not guard against
it: depending on the list format, a change can be ignored, reach the output or throw `InvalidOperationException`.

### Sorting & filtering

```csharp
// Sort keys
Qs.Encode(
    new Dictionary<string, object?>
    {
        ["a"] = "c",
        ["z"] = "y",
        ["b"] = "f",
    },
    new EncodeOptions
    {
        Encode = false,
        Sort = (a, b) => string.Compare(a?.ToString(), b?.ToString(), StringComparison.Ordinal),
    }
);
// => "a=c&b=f&z=y"

// Filter by function (drop/transform values)
var epochStart = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
var testDate = epochStart.AddMilliseconds(123);

Qs.Encode(
    new Dictionary<string, object?>
    {
        ["a"] = "b",
        ["c"] = "d",
        ["e"] = new Dictionary<string, object?>
        {
            ["f"] = testDate,
            ["g"] = new List<object?> { 2 },
        },
    },
    new EncodeOptions
    {
        Encode = false,
        Filter = new FunctionFilter(
            (prefix, value) =>
                prefix switch
                {
                    "b" => Undefined.Create(),
                    "e[f]" => (long)((DateTime)value! - epochStart).TotalMilliseconds,
                    "e[g][0]" => Convert.ToInt32(value) * 2,
                    _ => value,
                }
        ),
    }
);
// => "a=b&c=d&e[f]=123&e[g][0]=4"

// Filter by explicit list of keys/indices
Qs.Encode(
    new Dictionary<string, object?>
    {
        ["a"] = "b",
        ["c"] = "d",
        ["e"] = "f",
    },
    new EncodeOptions
    {
        Encode = false,
        Filter = new IterableFilter(new List<object> { "a", "e" }),
    }
);
// => "a=b&e=f"

Qs.Encode(
    new Dictionary<string, object?>
    {
        ["a"] = new List<object?> { "b", "c", "d" },
        ["e"] = "f",
    },
    new EncodeOptions
    {
        Encode = false,
        Filter = new IterableFilter(new List<object> { "a", 0, 2 }),
    }
);
// => "a[0]=b&a[2]=d"
```

### Null handling

```csharp
// Treat null values like empty strings by default
Qs.Encode(new Dictionary<string, object?> { ["a"] = null, ["b"] = "" });
// => "a=&b="

// Cannot distinguish between parameters with and without equal signs
Qs.Decode("a&b=");
// => { "a": "", "b": "" }

// Distinguish between null values and empty strings using strict null handling
Qs.Encode(
    new Dictionary<string, object?> { ["a"] = null, ["b"] = "" },
    new EncodeOptions { StrictNullHandling = true }
);
// => "a&b="

// Decode values without equals back to null using strict null handling
Qs.Decode("a&b=", new DecodeOptions { StrictNullHandling = true });
// => { "a": null, "b": "" }

// Completely skip rendering keys with null values using skip nulls
Qs.Encode(
    new Dictionary<string, object?> { ["a"] = "b", ["c"] = null },
    new EncodeOptions { SkipNulls = true }
);
// => "a=b"
```

### Charset handling

> **Note (Latin-1 on older TFMs):** Some frameworks (e.g., netstandard2.0) don’t expose `Encoding.Latin1` directly. Use
`Encoding.GetEncoding("iso-8859-1")`. On .NET Core / netstandard you may also need to register the code pages provider:
>
> ```csharp
> using System.Text;
>
> Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
> var latin1 = Encoding.GetEncoding("iso-8859-1");
> ```

```csharp
// Encode using Latin1 charset
Qs.Encode(
    new Dictionary<string, object?> { ["æ"] = "æ" },
    new EncodeOptions { Charset = Encoding.Latin1 }
);
// => "%E6=%E6"

// Convert characters that don't exist in Latin1 to numeric entities
Qs.Encode(
    new Dictionary<string, object?> { ["a"] = "☺" },
    new EncodeOptions { Charset = Encoding.Latin1 }
);
// => "a=%26%239786%3B"

// Announce charset using charset sentinel option with UTF-8
Qs.Encode(
    new Dictionary<string, object?> { ["a"] = "☺" },
    new EncodeOptions { CharsetSentinel = true }
);
// => "utf8=%E2%9C%93&a=%E2%98%BA"

// Announce charset using charset sentinel option with Latin1
Qs.Encode(
    new Dictionary<string, object?> { ["a"] = "æ" },
    new EncodeOptions { Charset = Encoding.Latin1, CharsetSentinel = true }
);
// => "utf8=%26%2310003%3B&a=%E6"
```

### RFC 3986 vs RFC 1738 space encoding

```csharp
Qs.Encode(new Dictionary<string, object?> { ["a"] = "b c" });
// => "a=b%20c"   (RFC 3986 default)

Qs.Encode(new Dictionary<string, object?> { ["a"] = "b c" }, new EncodeOptions { Format = Format.Rfc3986 });
// => "a=b%20c"

Qs.Encode(new Dictionary<string, object?> { ["a"] = "b c" }, new EncodeOptions { Format = Format.Rfc1738 });
// => "a=b+c"

Qs.Encode(new Dictionary<string, object?> { ["a"] = "b c*~" }, new EncodeOptions { Format = Format.Whatwg });
// => "a=b+c*%7E"
```

`Format.Whatwg` follows the WHATWG `application/x-www-form-urlencoded` serializer
used by `URLSearchParams`: spaces become `+`, `*` stays as it is, and `~`, `(`
and `)` are percent-encoded. Output matches `URLSearchParams` only with the
default UTF-8 charset; with Latin-1, QsNet (like Node `qs`) escapes characters
its own way, so `{ a: "é@/" }` becomes `a=%E9@/`.

---

## Design notes

- **Performance:** The implementation mirrors qs semantics but is optimized for C#/.NET. Deep parsing, list compaction,
  and cycle-safe compaction are implemented iteratively where it matters.
- **Safety:** Defaults (depth, parameterLimit) help mitigate abuse in user-supplied inputs; you can loosen them when you
  fully trust the source.
- **Interop:** Exposes knobs similar to qs (filters, sorters, custom encoders/decoders) to make migrations
  straightforward.

### Node `qs` v6.17.2 parity and intentional divergences

QsNet targets Node `qs` **v6.17.2**, with these deliberate differences shared with the sibling ports:

- **Safe list-index cap (`2^53 - 1`, Decision D9):** a numeric key is recognized as a canonical list index only if it
  is an ASCII decimal without leading zeros up to `9007199254740991`. Larger numeric-looking input keys stay ordinary
  string keys instead of reproducing JavaScript's precision-loss overwrites at `2^53`. Overflow and conflict indices
  generated past that point (`a[9007199254740991]=x&a=y` appends at `9007199254740992`) use checked 64-bit arithmetic
  and skip keys that are already taken. When a value is put in front of an overflow map, only those indices move up
  by one; other keys such as `01` keep their name, where Node `qs` passes every key through `parseInt` (`01` becomes
  `2`, a non-numeric key becomes `NaN`).
- **Numeric entities (Decision A):** a reference above `U+10FFFF` or a lone surrogate half decodes to `U+FFFD`, like
  Node `qs` 6.17.2; digit runs of any length are parsed with a bound, so they cannot overflow.
- **Cyclic structured input (Decision D6):** merging dictionaries that contain cycles stops at a (target, source) pair
  already being merged instead of recursing forever, matching Node `qs` 6.17.2 (upstream commit `32d0ea54`).
- **Structured `X[]` list lengths (Decision D10):** with `ThrowOnLimitExceeded = true`, a structured key such as
  `0[]` counts the length of the list (or the UTF-16 length of the string) at that index of a list value; dictionary
  `length` keys and JavaScript `Array.prototype` members are not treated as lengths.
- **`SkipNulls` and empty strings:** like the Kotlin, Dart, and Python ports, `SkipNulls = true` also omits keys
  whose value is an empty string (`{ a: "", b: 1 }` encodes as `b=1`; Node `qs` writes `a=&b=1`). This predates
  v6.17.1 and is unchanged.

These .NET-specific differences also predate v6.17.1 and are unchanged:

- **Keys named like JavaScript prototype members** (`toString`, `hasOwnProperty`, ...) are ordinary keys.
  `a[toString]=x&a[0]=y` decodes to `{ "a": { "toString": "x", "0": "y" } }`; Node `qs` drops the key unless
  `allowPrototypes` is set and returns `{ a: ["y"] }`.
- **Encoding keeps a dictionary's own key order.** `{ "1": "y", "0": "x" }` encodes as `1=y&0=x`; a JavaScript object
  lists array-index keys first, so Node `qs` writes `0=x&1=y`. Set `Sort` to choose an order.
- **`Dictionary<string, object?>` input is a key/value sequence.** Its keys are percent-decoded and keys that decode
  to the same name are combined, as for any `IEnumerable<KeyValuePair<string?, object?>>`: `{ "a": "one", "%61":
  "two" }` decodes to `{ "a": ["one", "two"] }`. Other `IDictionary` types are taken as structured input, keys
  unchanged, like a JavaScript object passed to Node `qs`.

One behaviour follows a change in Node `qs` `main` (`0ca5fa89`) that is not in `6.17.2`: plain and `[]` values under
one key keep their input order, so `a=1&a[]=2&a=3` is `1, 2, 3` where `6.17.2` returns `1, 3, 2`.

A list a custom decoder returns for several keys is compacted once for all of them: when a sparse index is merged
into it, every key sees the compacted list, where Node `qs` `6.17.2` compacted only the first place it reached and
left the hole in the others.

- **Custom decoder container ownership & custom `IEnumerable<T>` handling:** `Qs.Decode` copies caller-supplied
  dictionaries, lists, `ISet<object?>` sets, and non-trusted sequences returned by custom decoders through a single
  `InputCopier` before merging or compaction so caller containers are never mutated and shared references/cycles stay
  intact. Trusted BCL primitive collections and standard-library iterators (such as `HashSet<int>`, `SortedSet<int>`,
  `Queue<int>`, `Stack<int>`, `LinkedList<int>`, and `Enumerable.Range`) are passed through as-is; user-defined types
  implementing primitive `IEnumerable<T>` (including dual-interface dictionaries/sets or custom enumerables) are
  copied eagerly—dictionaries to `Dictionary<string, object?>`, `ISet<object?>` sets to `HashSet<object?>`, and other
  custom enumerables to `List<object?>` via non-generic `IEnumerable`.

---

## Other ports

| Port                       | Repository                                                  | Package                                                                                                                                                                                       |
|----------------------------|-------------------------------------------------------------|-----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| Dart                       | [techouse/qs](https://github.com/techouse/qs)               | [![pub.dev](https://img.shields.io/pub/v/qs_dart?logo=dart&label=pub.dev)](https://pub.dev/packages/qs_dart)                                                                                  |
| Python                     | [techouse/qs_codec](https://github.com/techouse/qs_codec)   | [![PyPI](https://img.shields.io/pypi/v/qs-codec?logo=python&label=PyPI)](https://pypi.org/project/qs-codec/)                                                                                  |
| Kotlin / JVM + Android AAR | [techouse/qs-kotlin](https://github.com/techouse/qs-kotlin) | [![Maven Central](https://img.shields.io/maven-central/v/io.github.techouse/qs-kotlin?logo=kotlin&label=Maven%20Central)](https://central.sonatype.com/artifact/io.github.techouse/qs-kotlin) |
| Swift / Objective-C        | [techouse/qs-swift](https://github.com/techouse/qs-swift)   | [![SPM](https://img.shields.io/github/v/release/techouse/qs-swift?logo=swift&label=SwiftPM)](https://swiftpackageindex.com/techouse/qs-swift)                                                 |
| Rust                       | [techouse/qs_rust](https://github.com/techouse/qs_rust)     | [![crates.io](https://img.shields.io/crates/v/qs_rust?logo=rust&label=crates.io)](https://crates.io/crates/qs_rust)                                                                           |
| Node.js (original)         | [ljharb/qs](https://github.com/ljharb/qs)                   | [![npm](https://img.shields.io/npm/v/qs?logo=javascript&label=npm)](https://www.npmjs.com/package/qs)                                                                                         |

---

Special thanks to the authors of [qs](https://www.npmjs.com/package/qs) for JavaScript:

- [Jordan Harband](https://github.com/ljharb)
- [TJ Holowaychuk](https://github.com/visionmedia/node-querystring)

---

## License

BSD 3-Clause © [techouse](https://github.com/techouse)
