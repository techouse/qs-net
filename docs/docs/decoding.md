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
- When the input holds one container in more than one place, such as a list a custom decoder returns for several values,
  decoding counts all entries it reads, copies and scans while merging, and throws `InvalidOperationException` past
  100,000, or past ten times the size of a larger input. The size is the length of the top-level keys plus the entries of
  each container the caller or the decoder gave, counted once, plus each value of a query string, or the items that comma
  values of object or pair input split into. `ThrowOnLimitExceeded` does not change this. It does not apply when every
  container, and every container inside it, is a new object. `Array.Empty<T>()` always returns the same one.
  A container counts with the entries it has when decoding first measures it, a sequence that is no collection only
  once a merge reads it, and until a query string is parsed each key is taken to be no longer than it is in the query,
  and the values further on in it are not counted yet.
  So decoding can stop below ten times the size when a custom decoder returns another large container later in the
  query, adds to a container it has returned, or returns a key that is empty or longer
  than it was given.
- Comma-list limit behavior is deterministic:
  - `ThrowOnLimitExceeded = true` throws on overflow.
  - `ThrowOnLimitExceeded = false` preserves every value in a numeric-keyed overflow dictionary.
- Behavior matches Node `qs` v6.17.1. Canonical list indices stop at `2^53 - 1`; larger numeric keys stay ordinary
  string keys (Decision D9).
- Structured input (`IDictionary` or key/value pairs) is copied before merging, so the caller's dictionaries and lists
  are never modified, and merging cyclic values terminates (Decision D6).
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

### Interpret numeric entities (`&#1234;`)

```csharp
Qs.Decode(
    "a=%26%239786%3B",
    new DecodeOptions { Charset = Encoding.Latin1, InterpretNumericEntities = true }
);
// => { "a": "☺" }
```

Only decimal references are interpreted (`&#x41;` stays literal), code points above `U+FFFF` become surrogate pairs,
each value of a comma-split list is interpreted on its own, and a reference above `U+10FFFF` stays literal.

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
