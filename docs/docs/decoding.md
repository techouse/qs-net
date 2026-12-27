## Decoding

### URI queries

Use `DecodeQsQuery` to decode the escaped query component of an absolute or
relative `Uri` without pre-decoding percent escapes or including the fragment:

```csharp
var uri = new Uri(
    "https://example.com/search?" +
    "filter%5Bwhere%5D%5Bname%5D=John%20Doe&" +
    "tag=a&tag=b&flag&empty=#results"
);

var query = uri.DecodeQsQuery(
    new DecodeOptions { StrictNullHandling = true }
);
```

Encoded brackets reach QsNet unchanged, the fragment is ignored, duplicate
keys use the configured duplicate handling, and strict null handling preserves
the difference between `flag` and `empty=`. Absolute and relative URIs are
supported; an absent or empty query returns an empty dictionary.

The helper does not mutate or round-trip the URI. For writes, prefer explicit
construction from `Qs.Encode(...)` output or one of the host-specific adapter
packages. Decoding and re-encoding an arbitrary existing query can change
duplicate ordering, name-only keys, delimiters, list notation, and percent
spelling.

### Nested dictionaries

```csharp
Qs.Decode("foo[bar]=baz");
// => { "foo": { "bar": "baz" } }

Qs.Decode("a%5Bb%5D=c");
// => { "a": { "b": "c" } }

Qs.Decode("foo[bar][baz]=foobarbaz");
// => { "foo": { "bar": { "baz": "foobarbaz" } } }
```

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

### Compatibility notes

- Deep decode/merge handling is iterative (stack-safe) to avoid recursion overflows on very deep inputs.
- Empty query segments and empty keys are ignored before `ParameterLimit` accounting.
- Comma-list limit behavior is deterministic:
  - `ThrowOnLimitExceeded = true` throws on overflow.
  - `ThrowOnLimitExceeded = false` preserves every value in a numeric-keyed overflow dictionary.
- Behavior matches Node `qs` v6.17.2, with one later change from Node `qs` `main` (`0ca5fa89`): eligible plain and `[]`
  values under one key keep their input order when no other child path (such as `a[b]=w`) is mixed in, so
  `a=1&a[]=2&a=3` is `1, 2, 3` where `6.17.2` returns `1, 3, 2`.
- Canonical list indices stop at `2^53 - 1`; larger numeric keys stay ordinary string keys (Decision D9).
- Structured input (`IDictionary` or key/value pairs) is copied before merging, so the caller's dictionaries and lists
  are never modified, and merging cyclic values terminates (Decision D6).
- One list, map or set can be in several places of the input: a custom decoder may return the same instance for
  several values, and structured input may refer to one more than once. Decoding then counts all entries it visits
  while merging, and stops with `InvalidOperationException` past 100,000, or past ten times the size of the input if
  that is more. It throws whatever `ThrowOnLimitExceeded` is set to, as there is no shorter result to return. A query
  string without a custom decoder is not affected, and neither is input whose every container, and every container
  inside it, is a new object. `Array.Empty<T>()` always returns the same one.
  - Counted are the entries each merge walks, the entries of each list or map that merging copies or scans, and what
    is copied or appended while a repeated key is combined, `a` is folded with `a[]`, or a comma group past the list
    limit is turned into a map. A value that joins a list as one element, such as a map or a `byte[]`, counts as one
    entry, however much it holds. For a set with its own comparer, the entries of each container in it are counted too,
    as the comparer may read them.
  - The size of the input is the length of its top-level keys, plus the entries of each list, map or set that the
    caller or the decoder gave, counted once however often it is used, plus each value of a query string, or the items
    that comma values of object or pair input split into.
  - A container counts with the entries it has when decoding first measures it, a sequence that is no collection only
    once a merge reads it, and until a query string is parsed each key is taken to be no longer than it is in the query,
    and the values further on in it are not counted yet.
    So decoding can stop below ten times the size when a custom decoder returns another large container later in the
    query, adds to a container it has returned, or returns a key that is empty or longer
    than it was given.
- Dots are converted before `Depth` applies (`Depth = 0` turns `a.b` into the single key `a[b]`), and a dot directly
  before `[` stays part of the key (`a.[b]` decodes to `{ "a.": { "b": ... } }`).
- Some JavaScript `qs` edge-case limitations are intentionally fixed rather than mirrored.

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

The sentinel is looked for in the raw query string, before anything is decoded (dictionary input is not searched). Only
the first parameter that starts with `utf8=` is looked at, and it is left out of the result. It chooses the charset if
its value is one of the two sentinels, unless `ParameterLimit` parameters come before it. That count is taken from the
raw string too: an empty key does not count, but a parameter that a custom `Decoder` later drops still does.

### Interpret numeric entities (`&#1234;`)

```csharp
Qs.Decode(
    "a=%26%239786%3B",
    new DecodeOptions { Charset = Encoding.Latin1, InterpretNumericEntities = true }
);
// => { "a": "☺" }
```

References are only interpreted when the effective charset is ISO-8859-1 (set directly or detected by `CharsetSentinel`);
with UTF-8 they stay literal. Only decimal references are interpreted (`&#x41;` stays literal), code points above
`U+FFFF` become surrogate pairs, each value of a comma-split list is interpreted on its own, and a reference above
`U+10FFFF` or a lone surrogate half becomes `U+FFFD` (Decision A).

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

`ListLimit` is the maximum element count for lists. Explicit numeric indices are
list entries only when `index < ListLimit`; an index at or above the limit
becomes a dictionary entry by default, or throws when `ThrowOnLimitExceeded` is
true. Implicit list growth, comma lists, and duplicate-combine paths use the same
element count before overflow conversion or exception. Overflow conversion
preserves every value in a numeric-keyed dictionary. List parsing is disabled
only when `ParseLists` is false; top-level parameter count does not change it.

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

### Primitive/scalar values

All values decode as strings by default:

```csharp
Qs.Decode("a=15&b=true&c=null");
// => { "a": "15", "b": "true", "c": "null" }
```

---
