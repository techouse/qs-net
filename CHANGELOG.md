## 2.0.0

Aligns `QsNet` (and integration packages `QsNet.AspNetCore`, `QsNet.Flurl`, `QsNet.Refit`, and `QsNet.RestSharp`) with Node `qs` `6.17.2`, plus two supplements that go beyond that release: caller-isolation hardening, and the input order of plain and `[]` values under one key, which follows Node `qs` `main`. This is a major release because `ListFormat.Comma` wire output and per-element custom `Encoder` invocation, numeric-entity `U+FFFD` replacement, single astral ISO-8859-1 numeric entities, falsy/overflow merge shapes, empty-result `""` handling with `AddQueryPrefix`/`CharsetSentinel`, and custom primitive `IEnumerable<T>` materialization from custom decoders change observably.

* [BREAKING] **wire change** (Decision B): with `ListFormat.Comma`, each element is now encoded on its own and the separator is a literal `,`: `["b", "c"]` is `a=b,c` instead of `a=b%2Cc`, and `["c,d", "e"]` is `a=c%2Cd,e`. It applies to every `Format`, charset, `Encode = true` and a custom `Encoder` (which now receives each element, not only with `EncodeValuesOnly`); the key is still encoded unless `EncodeValuesOnly` is set. A list of only `""` is the empty string, not `null`: `a=` (or `a%5B%5D=` with `CommaRoundTrip`), where `StrictNullHandling` used to write `a`
* [BREAKING] decode numeric entities like Node `qs` `6.17.2` (Decision A, replacing D4): with `InterpretNumericEntities` (which applies only when the effective charset is ISO-8859-1), a reference above `U+10FFFF` (any number of digits) and a lone surrogate-half reference (`&#55357;` on its own) become `U+FFFD`, while a high half directly followed by a low half still combines into one character
* [BREAKING] write one numeric entity per code point in ISO-8859-1 (`😀` is `%26%23128512%3B`, not two surrogate-half entities), and `U+FFFD` for a lone surrogate
* [BREAKING] a falsy value (`""`, `0`, `false`, `null`) that collides with an object or list is kept: `m[a]=1&m=` is `{"m":[{"a":"1"},""]}` and `a[]=x&a=` is `{"a":["x",""]}`, where the value used to be dropped
* [BREAKING] `Qs.Encode` returns `""` when no pair is written, also with `CharsetSentinel` (the sentinel alone) or `AddQueryPrefix` (a `?` alone), like Node `qs`
* [BREAKING] copy dual-interface dictionaries, `ISet<object?>` sets, and caller-defined primitive `IEnumerable<T>` implementations returned by custom decoders (supplementary post-`6.17.2` non-mutation hardening): trusted BCL primitive collections/iterators (`HashSet<int>`, `Enumerable.Range`, etc.) remain pass-through, whereas caller-defined custom primitive `IEnumerable<T>` types are eagerly materialized into `List<object?>` via non-generic `IEnumerable` (or `Dictionary<string, object?>` / `HashSet<object?>` when implementing `IDictionary` / `ISet<object?>`) so caller-owned containers are never mutated
* [BREAKING] write a `DateTimeOffset` and a `TimeOnly` in full ISO 8601 (`ToString("O")`) and a `DateOnly` as `yyyy-MM-dd`, wherever the value is and whatever the culture, as a `DateTime` already is. Unencoded, `a=01/02/2024 03:04:05 +01:00` is now `a=2024-01-02T03:04:05.1230000+01:00`, `a=03:04` is `a=03:04:05.1230000` and `a=01/02/2024` is `a=2024-01-02`; an item of a `ListFormat.Comma` list already had the `"O"` text of a `DateTimeOffset`. A custom `Encoder` is given that text, `DateSerializer` is still called for `DateTime` values only, and keys keep their text. `QsNet.Flurl`, `QsNet.Refit` and `QsNet.RestSharp` pass a `DateOnly` and a `TimeOnly` on as values instead of writing their properties (`a[Year]=2024&…`)
* [FIX] keep input order when plain and `[]` values share a key under `Duplicates.Combine` and `ParseLists = true` (upstream Node `qs` `0ca5fa89`, supplementing `6.17.2`): for example `a[]=x&a=y&a[]=z` and `a=x&a[]=y&a=z` now decode to `{"a":["x","y","z"]}` (and past `ListLimit = 1`, `{"a":{"0":"x","1":"y","2":"z"}}`), without mutating caller-owned lists or overflow maps returned by a custom decoder
* [FIX] align key and value splitting with Node `qs` `6.17.2`: a part splits on its first `=` when encoded brackets (`%5B`, `%5D`) come after it (`next=/search?filter%5Bname%5D=x` stays one value instead of becoming `next=/search?filter[name]`), and only a bracket group that opens before the first `=` lets `]=` end the key (`a[>=]=23`)
* [FIX] a `[]` key without `=` (`a[]&a[]=1`) always combines, whatever `Duplicates` is set to
* [FIX] recognize the `utf8` charset sentinels with lowercase percent escapes (`utf8=%e2%9c%93`, `utf8=%26%2310003%3b`)
* [FIX] with `DecodeDotInKeys`, keys that differ only in the hex case of a `%2e`/`%2E` escape are the same key for `Duplicates`
* [FIX] merge values past `ListLimit` like Node `qs` `6.17.2`: an array (or `[]` value) merged into a list that overflowed `ListLimit` appends after its highest index instead of nesting (`a=x&a=y&a[]=z` with `ListLimit = 1` is `{"0":"x","1":"y","2":"z"}`), an index past the limit keeps its own number when a plain value comes first (`m=x&m[20]=y` is `{"0":"x","20":"y"}`, not `21`), an oversized comma group appended to an existing value is spread into the same list, and a comma value from object input is converted past `ListLimit` like one from a string
* [FIX] with `StrictMerge`, a conflict that starts with a plain value also appends later conflicts (`a=x&a[b]=1&a[c]=2&[a]=y` is `{"0":"x","1":{"b":"1"},"2":"y","c":"2"}`), and sparse elements after a scalar are counted as elements, not holes (`a=y&a[19]=x` stays a two-element list)
* [FIX] object input: a date, byte array or other non-container value that shares a key with a bracket key stays a value and is wrapped or appended, also without `StrictMerge`
* [FIX] with `ListFormat.Comma`, a date in a nested list is written with `DateSerializer` (or ISO 8601), like a date at the top of the list, and a list that contains itself still joins as empty. A custom encoder is given a nested `List<T>` or array without dates, lazy sequences or cycles as the same instance
* [FIX] a `null` entry in an `IterableFilter` is skipped below the top level, too, instead of selecting a key named `""`
* [FIX] preserve list identity across sparse promotion via origin-backed `SparseList`, track cyclic overflow conversions back to canonical origins (preventing unbounded OOM on cyclic graphs while keeping acyclic shared DAG writes intact), widen `SparseList` logical length to `Int64`, and guard dense materialization against `Array.MaxLength`
* [PERF] decode repeated keys in linear time and indexed keys without per-key list copies (indices that arrive out of order add one sort of the list's tail when it is compacted): a key repeated `n` times (`a=1&a=2…`, `a[]=…`) appends to the list the decode already built instead of copying it for every repeat, a key such as `a[5000]` no longer allocates and walks a list of 5000 holes before it is merged, hole removal in `Compact` is a single pass, and the list-limit check skips counting while the list is shorter than the limit. 16,000 repeated keys decode in about 2 ms instead of about 400 ms, and 16,000 indexed keys in about 10 ms instead of about 500 ms; output, limits and error behaviour are unchanged
* [FIX] with `ListFormat.Comma`, a value that a `FunctionFilter` puts in place of the joined list is encoded (`a=d%26e%3Df`, not `a=d&e=f`), and a lone `null` or `""` still reaches a custom encoder
* [FIX] `Qs.Encode` writes the `?` prefix and charset sentinel only when the joined pairs are not empty, and joins an empty pair (a strict-null `""` key) like any other, like Node `qs`: `{ "": null, "b": "c" }` is `&b=c`
* [FIX] an opaque value such as a date is grouped with a map at the same list index (`a: [date]` with `a[0][b]=x` is `{ "a": [[date, { "b": "x" }]] }`), like Node `qs`
* [FIX] a typed dictionary keeps keys such as `a%252ex` and `a%252Ex` apart under `DecodeDotInKeys`; only query strings fold the hex case of `%2e`
* [FIX] a charset sentinel after the last parameter that `ParameterLimit` allows no longer chooses the charset, like Node `qs`
* [PERF] decode sparse input in proportion to what it holds: lists with holes are kept as sparse lists until the end, so indexed keys under many roots, far indices, `a[i][i]` and repeated writes into sparse lists no longer allocate per hole, and holes no longer leak into a set returned by a custom decoder
* [PERF] a key repeated with values that a custom decoder returns as typed lists or maps appends in place too, instead of copying the list for every repeat
* [FIX] `Qs.Encode` writes a dictionary that has only generic interfaces (such as `ExpandoObject`, `JsonObject`, or an own `IDictionary<TKey, TValue>` or `IReadOnlyDictionary<TKey, TValue>`) like any other dictionary wherever it is. Nested in a value it used to be dropped or written as `[key, value]` pairs, and one other than an `IDictionary<string, object?>` was written that way at the top level too
* [FIX] `QsNet.Flurl`, `QsNet.Refit` and `QsNet.RestSharp` write a dictionary that has only generic interfaces (such as `JsonObject` or an own `IReadOnlyDictionary<TKey, TValue>`) like any other dictionary, too, instead of the `Key` and `Value` of each entry, and leave keys that are not strings to `Qs.Encode` (`true=a` instead of `True=a`)
* [FIX] with `ListFormat.Comma`, a `byte[]` in a list nested in the list is written as its text in the charset, not as `System.Byte[]`
* [FIX] `IgnoreQueryPrefix = true` strips only a single leading `?` (`??a=1` decodes to `{"?a":"1"}`), like Node `qs`
* [CHORE] pin the Node `qs` comparison fixture to `6.17.2` and expand alias, cycle, scaling, and custom-decoder isolation test suites

### Migration Guide (`1.x` → `2.0.0`)

* **`ListFormat.Comma` output changes on the wire.** `a=b%2Cc` is now `a=b,c`. Consumers that split raw query values on literal commas are affected: separators are now literal, while commas inside an element remain escaped (`["c,d", "e"]` is `a=c%2Cd,e`). Do not percent-decode and then split, because that loses the distinction between separator commas and commas inside elements. In QsNet, decode with `Qs.Decode(query, new DecodeOptions { Comma = true })` so values are split before decoding; update exact-string expectations as well. To produce the old escaped separator for a legacy consumer, join the elements first and encode the result as a scalar; this cannot preserve boundaries around commas within elements.
* **Dates and times**: consumers of `DateTimeOffset`, `DateOnly` and `TimeOnly` values need to read ISO 8601 instead of `MM/dd/yyyy HH:mm:ss zzz`, `MM/dd/yyyy` and `HH:mm`, and exact-string expectations need updating. A custom `Encoder` receives a `string` for them instead of the value. To keep another text, format the value into a string before encoding it.
* **Numeric entities** (`InterpretNumericEntities`, ISO-8859-1 only): a reference above `U+10FFFF` or a lone surrogate half now becomes `U+FFFD` instead of being kept as text or throwing; surrogate-half pairs written as two entities are joined. ISO-8859-1 output writes one entity per code point.
* **Empty results**: `Qs.Encode` returns `""` when nothing is written, even with `CharsetSentinel` or `AddQueryPrefix`. Callers that appended a result to a URL should not need a change; callers that checked for a leading `?` should check for `""` first.
* **Merging**: `""`, `0`, `false` and `null` that collide with a map or list are now kept as values, and a list or map merged into a list that passed `ListLimit` appends after its highest index.
* **Order under one key**: with the default `Duplicates.Combine`, plain and `[]` values now keep the order of the input. `a=1&a[]=2&a=3` is `1, 2, 3`, where `1.7.0` (and Node `qs` `6.17.2`) returned `1, 3, 2`.
* **Custom primitive `IEnumerable<T>` implementations returned by a custom decoder**: Trusted BCL primitive collections and standard-library iterators (such as `HashSet<int>`, `SortedSet<int>`, `Queue<int>`, `Stack<int>`, `LinkedList<int>`, and `Enumerable.Range`) are still returned as-is without copying or enumeration. User-defined types that implement a primitive `IEnumerable<T>` (including dual-interface dictionaries/sets or custom lazy sequences) are now eagerly copied by `InputCopier` before merging and compaction: dictionaries become `Dictionary<string, object?>`, `ISet<object?>` sets become `HashSet<object?>`, and other custom enumerables are materialized into `List<object?>` via non-generic `IEnumerable`. If you previously depended on preserving a custom enumerable's concrete runtime type, reference identity with the caller instance, or deferred/lazy iteration after `Qs.Decode`, note that `2.0.0` copies it eagerly into a detached container—`Dictionary<string, object?>` for `IDictionary`, `HashSet<object?>` for `ISet<object?>`, and `List<object?>` for other custom enumerables (while keeping shared references to the same source instance aliased to that single detached copy within one decode call).

## 1.7.1

* [FIX] decoding stops with `InvalidOperationException` when merging repeated references to one container visits too many entries: more than 100,000, or more than ten times the size of a larger input

## 1.7.0

* [FEAT] add `Format.Whatwg` for WHATWG `application/x-www-form-urlencoded` (`URLSearchParams`, with UTF-8) output: spaces as `+`, `*` unencoded, and `~`, `(`, `)` percent-encoded
* [FIX] align decode merging with Node `qs` 6.17.1: `StrictMerge` conflict tracking across repeated object/scalar collisions, the list limit applied to two-value colliding pairs, element (not hole) counting for sparse lists, falsy merge sources keeping the target, and `null` targets kept in front of merged values (e.g. `a&a[b]=x` with `StrictNullHandling` now decodes to `[null, { b: x }]`)
* [FIX] align value parsing with Node `qs` 6.17.1: strict list-limit checks on joining only when the existing list is non-empty (a comma value that splits into more than `ListLimit` items still throws on its own), comma lists that overflow after splitting, numeric entities interpreted per comma value, decimal-only numeric entities with surrogate pairs for astral code points (Decision D4), and negative bracket indices kept as ordinary keys
* [FIX] align key parsing with Node `qs` 6.17.1: dots converted before `Depth = 0` applies, a dot before `[` kept as part of the key, and unterminated bracket groups kept as one segment
* [FIX] align encoding with Node `qs` 6.17.1: lone surrogates written as `%EF%BF%BD`, Latin-1 `+` written as `%2B` and parentheses always escaped, `EncodeDotInKeys` dots encoded once per key, `AllowEmptyLists` keys encoded unless `EncodeValuesOnly` is set, nested filter keys sorted by `Sort`, and dictionary values under `ListFormat.Comma` with `EncodeValuesOnly` encoded normally
* [FIX] merge parsed keys in JavaScript property order (array-index keys first), so colliding values such as `[0]=a&0=b` combine in the same order as Node `qs`; read each source value when it is merged, so an aliased structured value merges like it does in Node `qs`
* [FIX] coerce `ListFormat.Comma` elements like JavaScript (`true`, not `True`; maps as `[object Object]` and nested lists comma-joined, also with `EncodeValuesOnly`), pass the original elements to a custom encoder with `EncodeValuesOnly`, apply the format to strict-null keys in every mode, keep tied keys in order when `Sort` is set (stable sort), and interpret numeric entities in custom-decoded lists through their JavaScript string form
* [FIX] recognize canonical list indices only up to `9007199254740991` (`2^53 - 1`), so larger numeric input keys stay ordinary string keys; overflow and conflict indices generated past that point (such as `9007199254740992` for `a[9007199254740991]=x&a=y`) use checked 64-bit arithmetic and skip occupied keys (Decision D9)
* [FIX] copy structured `IDictionary` and key/value-pair input (and containers returned by custom decoders) before merging so caller-owned containers are never modified, stop merges of meeting cyclic values, including cyclic containers from custom decoders (Decision D6, derived from upstream commit `6b64e77`), and count structured numeric-root `X[]` list lengths for strict limits (Decision D10)
* [FIX] write `double` and `float` values like JavaScript `String(x)`: `1e20` as `100000000000000000000`, `1e21` as `1e+21`, `1e-6` as `0.000001`, `1e-7` as `1e-7`, `-0.0` as `0`, and `NaN`/`Infinity` as in JavaScript; a `float` uses its own shortest digits
* [FIX] format numbers with the invariant culture when encoding values and keys, so a culture such as `de-DE` no longer writes `0.1` as `0,1`
* [FIX] treat a typed list a custom decoder returns (`int[]`, `List<int>`) like any list: it counts towards `ListLimit` and spreads when combined, as JavaScript `[].concat` does, and one shared between keys stays shared; read every pair of a key/value-pair sequence before copying, so a container it yields more than once has its final contents everywhere
* [FIX] write a `byte[]` in a `ListFormat.Comma` list as text in the configured charset, not as `System.Byte[]`
* [FIX] recognize ISO-8859-1 by its code page on every target, so `InterpretNumericEntities` also applies to a Latin-1 `Encoding` created with custom fallbacks on `net10.0`
* [CHORE] update the comparison baseline to `qs` 6.17.1 and add 6.17.1 parity regression coverage
* [CHORE] build with the .NET 11 SDK and C# 15 (`global.json`, `LangVersion` 15 in `Directory.Build.props`); the package targets are unchanged (`net10.0` and `netstandard2.0`; `QsNet.AspNetCore` `net10.0` only)
* [CHORE] run the test suites on .NET 10 and .NET 11, and add a `net11.0` consumer smoke test
* [CHORE] use C# 15 collection expression arguments (`[with(capacity), .. items]`) where a pre-sized list was filled by a loop, and apply other Rider/ReSharper simplifications (primary constructors, `init` accessors, merged patterns, UTF-8 literals in tests)
* [CHORE] update dependencies: `System.Text.Json` 11.0.1 (`QsNet.RestSharp` on `netstandard2.0`), SourceLink 11.0.101, and the test and benchmark tooling (Microsoft.NET.Test.Sdk 18.13.0, xunit.runner.visualstudio 4.0.2, coverlet.collector 10.1.1, Refit 18.2.0, BenchmarkDotNet 0.15.8)
* [DOCS] document `qs` 6.17.1 parity, `Format.Whatwg`, and the D4/D6/D9/D10 decisions

### Upgrade notes (`1.6.x` → `1.7.0`)

- **`null` targets are kept:** a bare key followed by a nested assignment, such as `a&a[b]=x` with `StrictNullHandling = true`, now decodes to `[null, { "b": "x" }]` instead of dropping the `null`, matching Node `qs`.
- **Structured input is copied:** `Qs.Decode` no longer returns, or modifies, the dictionaries and lists passed in an `IDictionary` input. Code that relied on reference identity with the input must compare values instead.
- **Hexadecimal numeric entities:** with `InterpretNumericEntities = true`, references such as `&#x41;` now stay literal, as in Node `qs`; decimal references are unaffected.
- **Comma lists with numeric entities:** with `Comma = true`, `Charset = Latin1` and `InterpretNumericEntities = true`, each comma-split value is now interpreted separately and the result stays a list (`a=%26%2397%3B,%26%2398%3B` decodes to `["a", "b"]` instead of `"a,b"`).
- **Latin-1 encoding:** `+` is now written as `%2B`, and `(`/`)` are escaped even with `Format.Rfc1738`.
- **Comma lists of booleans:** `ListFormat.Comma` now writes `true`/`false` instead of `True`/`False`, and with `EncodeValuesOnly` a custom `Encoder` receives each original element instead of its `ToString()` text.
- **Default encoder and containers:** the default value encoder (`EncodeOptions.GetEncoder` without a custom `Encoder`) now coerces a map to `[object Object]` and joins a sequence with commas before percent-encoding, like qs `utils.encode`, instead of returning an empty string.
- **Floating-point output:** `double` and `float` values now follow JavaScript number formatting: `1E+20` becomes `100000000000000000000`, `1E+21` becomes `1e+21` (encoded `1e%2B21`), `1E-06` becomes `0.000001`, and `1E-07` becomes `1e-7`. Numbers no longer depend on the current culture.
- **`Format` switches:** add a case for `Format.Whatwg` where `Format` values are matched exhaustively.

## 1.6.0

* [FEAT] add optional `EncodeOptions.Depth` to reject encoding beyond a configured nesting depth while keeping the default unlimited, with a separate `CopyWithDepth` method preserving existing `CopyWith` source and binary compatibility
* [FIX] enforce strict `ListLimit` on comma groups under bracket-push keys (`[]=`), including nested keys
* [FIX] spread later comma-separated values across consecutive numeric keys after list overflow while preserving bracketed groups as nested elements
* [FIX] encode literal dots in top-level scalar keys when `EncodeDotInKeys` is enabled
* [FIX] release encoder traversal tracking after a depth-limit failure so reused internal side channels do not report false cycles

## 1.5.2

* [CHORE] upgrade `actions/setup-dotnet` to v6 across CI, documentation, and publishing workflows, and `actions/setup-node` to v7 in the comparison CI
* [CHORE] update test tooling to `Microsoft.NET.Test.Sdk` 18.9.0 and `xunit.runner.visualstudio` 4.0.0
* [CHORE] update `Microsoft.SourceLink.GitHub` to 10.0.400 across the package projects
* [CHORE] update Refit test dependencies to 15.2.0, add `Refit.Reflection`, and locally suppress the intentional RF006 diagnostics for `QsQuery`

## 1.5.1

* [FIX] match Node `qs` 6.15.3 cumulative list-limit enforcement across duplicate, comma, and mixed list merges, including pre-split rejection of oversized flat comma values
* [FIX] align lenient unbalanced-bracket handling and preserve multi-step cyclic dictionary identity during decoding
* [CHORE] update the comparison baseline to `qs` 6.15.3 and pnpm 11.9.0, with regression coverage for the new upstream behavior

## 1.5.0

* [DOCS] document using core `QsNet` with RestEase's `[RawQueryString]` parameter, including query-composition and double-encoding guidance, and extend the QsNet usage skill with the same integration guidance
* [CHORE] make the percent-encoding `HexTable` implementation internal instead of exposing it in the public API
* [CHORE] upgrade `actions/checkout` from v6 to v7 across CI, documentation, and publishing workflows
* [CHORE] update test dependencies to JetBrains.Annotations 2026.2.0 and Refit 11.2.0

## 1.4.4

* [FEAT] add a read-only `DecodeQsQuery` extension for `System.Uri` that decodes escaped query components from absolute and relative URIs while excluding fragments and preserving QsNet decoder options
* [CHORE] reorganize production projects under `src/` and test/comparison projects under `tests/`

## 1.4.3

* [FEAT] add optional `QsNet.RestSharp` package targeting `net10.0` / `netstandard2.0` with append-only RestSharp request helpers for qs-style nested query parameters
* [DOCS] document RestSharp installation/usage, explain why QsNet is used instead of `AddObject`, and update CI/publish flows to include the RestSharp package

## 1.4.2

* [FEAT] add optional `QsNet.Refit` package targeting `net10.0` / `netstandard2.0` with `QsQuery` wrappers for passing pre-serialized QsNet query strings through Refit query parameters
* [DOCS] document the Refit issue #1106 workaround, including `[QueryUriFormat(UriFormat.Unescaped)]`, ASP.NET Core-style indexed list keys with `AllowDots = true`, and CI/publish updates for the new package

## 1.4.1

* [FEAT] add optional `QsNet.Flurl` package targeting `net10.0` / `netstandard2.0` with Flurl URL helpers for appending or replacing qs-style query strings without double-encoding QsNet output
* [DOCS] document Flurl installation/usage, add DocFX coverage for the Flurl integration package, and update CI/publish flows to include the Flurl package

## 1.4.0

* [FEAT] add optional `QsNet.AspNetCore` package targeting `net10.0` with `Microsoft.AspNetCore.App` framework reference while keeping the core `QsNet` package framework-agnostic
* [FEAT] add ASP.NET Core-friendly `AddQueryString` helpers for `string` / `Uri` and `ToQueryMap` helpers for `HttpRequest` / `QueryString`, preserving fragments and appending QsNet output without ASP.NET Core re-encoding
* [DOCS] document ASP.NET Core installation/usage, add DocFX coverage for the integration package, centralize package versioning in `Directory.Build.props`, and update CI/publish flows to pack and publish both packages

## 1.3.4

* [FEAT] add `DecodeOptions.StrictMerge` (default `true`) to match `qs` `strictMerge`, wrapping object/scalar merge conflicts as arrays while preserving the legacy object-then-scalar merge behavior when set to `false`
* [FIX] align duplicate handling with `qs` 6.15.2 so bracket-array assignments combine under `Duplicates.First` / `Duplicates.Last` while ordinary duplicate scalar keys still honor the configured strategy
* [FIX] align `ListLimit` / `arrayLimit` semantics with `qs`: explicit numeric indices are list entries only when `index < ListLimit`, overflow indices become dictionaries or throw, and `ListLimit = 0` with `ThrowOnLimitExceeded` rejects both indexed and bracket-push arrays
* [FIX] preserve comma-split overflow values as dictionaries instead of truncating, keep bracket-array comma values as a single outer array element, and preserve `qs` overflow-combine shapes for nested comma/list overflow cases
* [FIX] use `EncodeOptions.Delimiter` after the charset sentinel instead of hardcoding `&`, and cover strict-null RFC1738 formatting, iterable filter null entries, comma/null encode behavior, and percent-encoded bracket-text round trips
* [DOCS] document `StrictMerge`, corrected `ListLimit` wording, and bracket-array duplicate behavior in README and decoding docs
* [CHORE] bump the comparison harness `qs` dependency to 6.15.2 and expand decode/encode regression coverage for the new upstream parity cases

## 1.3.3

* [FIX] align UTF-8 percent-decoding with `qs` fallback semantics by decoding valid `%XX` runs strictly and preserving malformed escapes / invalid UTF-8 components verbatim instead of partially decoding them
* [CHORE] add dedicated `WptDerivedRegressionTests` coverage with curated `wpt/url` parser and stringifier cases for malformed escapes, space encoding (`RFC3986` / `RFC1738`), percent handling, NULs, and emoji

## 1.3.2

* [FIX] speed up `Qs.Decode` by pre-scanning structured keys and adding a flat-query fast path that bypasses `ParseKeys`/`Merge` when safe, while preserving existing decode semantics
* [FIX] optimize `Decoder.ParseQueryStringValues` hot paths with low-allocation delimiter token collection, non-empty raw-key filtering during scan, and reduced per-token decode overhead
* [FIX] optimize `Utils.Decode` by short-circuiting plain strings, avoiding unnecessary `UrlDecode` work when no percent-escapes are present, and only allocating `+` replacements when needed
* [CHORE] extract structured key scan state into internal `StructuredKeyScan` with documentation and improve decode merge normalization/error surfacing
* [CHORE] add regression coverage for mixed flat/structured ordering parity and decode fast-path behavior (`+` replacement without invoking decode paths)
* [CHORE] scope framework-specific `using` directives for `netstandard2.0` compatibility cleanup across touched files

## 1.3.1

* [CHORE] improve readability and consistency in Decoder

## 1.3.0

* [CHORE] migrate primary target framework from `net8.0` to `net10.0` (retaining `netstandard2.0` for broad compatibility)

## 1.2.3

* [FIX] add a guarded deep linear-map fast path in `Encoder` when `EncodeOptions.Encode = false` for single-key dictionary chains, preserving cycle detection, date serialization, and generic fallback behavior
* [FIX] reduce encode-path allocations by making `EncodeFrame.ObjKeys`/`Values` lazy, reusing shared empty-frame results, and caching repeated key segments (`[key]` / `.key`) during traversal
* [FIX] reduce top-level encode assembly overhead by streaming `Qs.Encode` output into a single `StringBuilder` while preserving existing delimiter/query-prefix/charset-sentinel semantics
* [FIX] simplify `SideChannelFrame` to active-path reference tracking only and remove unused step-tracking state
* [FIX] align linear fast-path null handling with the generic path by applying the formatter to both key and value sides
* [CHORE] remove redundant `IndicesGenerator` special-casing in `BuildSequenceChildPath` and simplify encoder control flow
* [CHORE] expand deep-encode benchmarks with explicit no-fast-path scenarios (`FilterIdentity`, `AllowDots`) for measurable parity checks; main→head `Encode_DeepNesting` improved from `0.397 → 0.100 ms` (depth 2000), `1.169 → 0.291 ms` (depth 5000), and `4.540 → 0.936 ms` (depth 12000), with allocation reductions of ~`69%`/`69%`/`70%` respectively (`1.34 MB → 418.8 KB`, `3.26 MB → 1023.18 KB`, `7.54 MB → 2306.21 KB`), measured via BenchmarkDotNet (`dotnet run -c Release --project benchmarks/QsNet.Benchmarks -- --filter "*Encode_DeepNesting*"`, .NET 8 job + `MemoryDiagnoser`)
* [CHORE] expand and refactor tests for fast-path parity/cycles/fallback cleanup, charset-sentinel/query-prefix edge cases, SideChannelFrame semantics, benchmark guardrails, and naming/organization consistency
* [CHORE] apply repository hygiene updates (formatting/newlines, minor test cleanup, and `QsNet.Comparison` project-file formatting)

## 1.2.2

* [CHORE] optimize decode by skipping dot-in-keys normalization when "%2E" is not present in key segments

## 1.2.1

* [FIX] optimize deep encode traversal by replacing ancestor side-channel scans with O(1) active-path cycle tracking
* [FIX] reduce deep encode allocations by switching path assembly to cached segment nodes with leaf-time materialization
* [CHORE] add encode deep-nesting benchmark harness and soft performance regression guard tests

## 1.2.0

* [FIX] harden encoder/decode merge paths to iterative traversal for deep-input stack safety
* [FIX] decode `byte[]` values with selected charset when `EncodeOptions.Encode = false` (including comma list paths)
* [FIX] keep `DateSerializer` and comma temporal normalization active after `FunctionFilter` transforms
* [FIX] harden decoder empty-segment/key handling before parameter-limit counting and enforce comma list-limit behavior deterministically
* [FIX] enforce runtime `EncodeOptions`/`DecodeOptions` validation for object-initializer scenarios
* [FIX] allow `Qs.Decode(...)` for `IEnumerable<KeyValuePair<string?, object?>>` input with duplicate handling aligned to `DecodeOptions`
* [FIX] avoid false cyclic-object detection when encoding shared sibling references (ancestor cycles still rejected)
* [DOCS] document intentional edge-case divergences from JavaScript `qs` where limitation fixes are preferred

## 1.1.2

* [FIX] implement `DecodeOptions.ListLimit` handling to prevent DoS via memory exhaustion

## 1.1.1

* [CHORE] stabilize .NET 10 CI tests

## 1.1.0

* [FEAT] add `EncodeOptions.CommaCompactNulls` to drop `null` entries when encoding comma lists

## 1.0.11

* [CHORE] optimize `Decoder.ParseQueryStringValues`

## 1.0.10

* [CHORE] expanded CI with multi-target smoke tests (.NET 5–9, 10 preview), Windows .NET Framework smoke, and a compile-only .NET Core 3.1 check

## 1.0.9

* [CHORE] add logo to NuGet package

## 1.0.8

* [CHORE] standardize exception handling and improve culture-invariant string formatting

## 1.0.7

* [FIX] fix degenerate bracket and dot parsing in `Decoder` for edge cases and parity
* [CHORE] add tests for top-level dot handling, depth remainder, and unterminated bracket cases in `Decoder`
* [CHORE] add tests for `SplitKeyIntoSegments` remainder and strict depth handling
* [CHORE] add tests for double dot and encoded bracket handling in `Decoder` with dot options

## 1.0.6

* [FIX] remove unused regex for dot-to-bracket key parsing in Decoder
* [FIX] use Sentinel encoding methods for charset detection in query serialization
* [CHORE] refactor boolean serialization to use switch expression in Encoder
* [CHORE] update documentation of `EncodeOptions` and `DecodeOptions`
* [CHORE] refactor test lambdas to discard unused parameters and simplify logic
* [CHORE] refactor test data sources to use strongly-typed TheoryData and EndToEndTestCase

## 1.0.5

* [FEAT] add key-aware decoding to the query string parser

## 1.0.4

* [FIX] optimize Encoder by caching sequence materialization and reducing allocations
* [FIX] improve Encoder performance by reducing allocations and optimizing key extraction for collections and dictionaries
* [FIX] optimize dictionary traversal by replacing nested ifs with guard clauses in Utils
* [FIX] optimize Decoder by reducing allocations and improving parameter limit handling
* [FIX] optimize Utils by reducing allocations and improving collection handling
* [FIX] optimize Qs by reducing allocations and improving collection handling
* [FIX] optimize Decoder by reducing allocations and improving string handling
* [FIX] optimize Encoder by reducing allocations and improving collection handling
* [FIX] optimize SideChannelFrame by reducing allocations and improving map handling
* [FIX] optimize HexTable by generating percent-encoded strings programmatically to reduce allocations
* [FIX] optimize HexTable by using string.Create on supported frameworks to reduce allocations
* [FIX] optimize Decoder by delaying StringBuilder allocation in JoinAsCommaSeparatedStrings to reduce memory usage
* [FIX] optimize ConvertNestedDictionary by reducing type checks and improving traversal for dictionaries and lists
* [CHORE] add documentation to ConvertNestedDictionary and ReferenceEqualityComparer for improved code clarity
* [CHORE] reformat conditional and loop blocks for improved readability in Utils
* [CHORE] reformat switch statement for improved readability in Utils
* [CHORE] add unit test for ToStringKeyDeepNonRecursive to verify conversion of nested lists and dictionaries

## 1.0.3

* [CHORE] make package .NET Standard 2.0 compatible

## 1.0.2

* [FIX] change `Qs.Decode` return from `Dictionary<object, object?>` to `Dictionary<string, object?>` 
    - This change ensures that the query string decoding returns a dictionary with string keys, improving type safety and consistency in handling query parameters.

## 1.0.1

* [CHORE] Fixed CI pipeline issues in GitHub workflows
    - Added version extraction from csproj files in publish workflow
    - Fixed NuGet package push command to use specific package file instead of wildcard
    - Simplified release workflow by removing unused NAME variable
    - Added retention-days (7) to all artifact uploads to prevent storage buildup
    - Cleaned up workflow formatting and removed redundant steps

## 1.0.0

* [CHORE] Initial release of the project.
