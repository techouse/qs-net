using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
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
    public class LinearMapFastPath
    {
        [Fact]
        public void ShouldPreserveDeepChainOutputWhenEncodeIsFalse_LinearMapFastPath()
        {
            const int depth = 128;
            var encoded = EncodeWithOptions(BuildDeepChain(depth), new EncodeOptions { Encode = false });
            encoded.Should().Be(BuildExpectedDeepChain(depth));
        }

        [Fact]
        public void ShouldApplyDateSerializerAtLeaf_LinearMapFastPath()
        {
            var payload = new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc)
                }
            };

            var encoded = EncodeWithOptions(
                payload,
                new EncodeOptions
                {
                    Encode = false,
                    DateSerializer = _ => "SERIALIZED"
                }
            );

            encoded.Should().Be("a[b]=SERIALIZED");
        }

        [Fact]
        public void ShouldEncodeBooleanLeafWhenEncodeIsFalse_LinearMapFastPath()
        {
            var payload = new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["b"] = true
                }
            };

            var encoded = EncodeWithOptions(payload, new EncodeOptions { Encode = false });
            encoded.Should().Be("a[b]=true");
        }

        [Fact]
        public void ShouldCleanupSideChannelWhenFastPathFallsBackAfterMalformedSingleEntryMap_LinearMapFastPath()
        {
            var malformed = new CountOneEmptyEnumerableDictionary();
            var sideChannel = new SideChannelFrame();

            var encoded = EncodeWithOptions(malformed, sideChannel);

            encoded.Should().BeOfType<List<object?>>();
            ((List<object?>)encoded).Should().BeEmpty();

            sideChannel.Enter(malformed).Should().BeTrue();
            sideChannel.Exit(malformed);
        }

        [Fact]
        public void ShouldThrowOnCycle_LinearMapFastPath()
        {
            var root = new Dictionary<string, object?>();
            var child = new Dictionary<string, object?>();
            root["a"] = child;
            child["a"] = root;

            Action act = () => EncodeWithOptions(root, new EncodeOptions { Encode = false });
            act.Should().Throw<InvalidOperationException>().WithMessage("*Cyclic object value*");
        }

        [Fact]
        public void ShouldBeBypassedWhenAllowDotsIsTrue_LinearMapFastPath()
        {
            const int depth = 128;
            var payload = BuildDeepChain(depth);
            var encoded = EncodeWithOptions(payload, new EncodeOptions { Encode = false, AllowDots = true });

            encoded.Should().Be(BuildExpectedDeepChain(depth, sep: ".a"));
        }

        [Fact]
        public void ShouldBeBypassedWhenFilterIsProvided_LinearMapFastPath()
        {
            const int depth = 128;
            var payload = BuildDeepChain(depth);

            var encoded = EncodeWithOptions(
                payload,
                new EncodeOptions
                {
                    Encode = false,
                    Filter = new FunctionFilter((key, value) =>
                        key.EndsWith("[leaf]", StringComparison.Ordinal) ? "y" : value)
                }
            );

            encoded.Should().Be(BuildExpectedDeepChain(depth, value: "y"));
        }

        [Fact]
        public void ShouldFallbackAndCleanupSideChannelAfterPartialLinearTraversal_LinearMapFastPath()
        {
            var branch = new Dictionary<string, object?>
            {
                ["b"] = 1,
                ["c"] = 2
            };
            var payload = new Dictionary<string, object?> { ["a"] = branch };
            var sideChannel = new SideChannelFrame();

            List<string?> EncodeWithSharedSideChannel()
            {
                var encoded = EncodeWithOptions(payload, sideChannel);
                return [.. ((List<object?>)encoded).Select(x => x?.ToString())];
            }

            var first = EncodeWithSharedSideChannel();
            first.Should().HaveCount(2);
            first.Should().Contain("[a][b]=1");
            first.Should().Contain("[a][c]=2");

            var second = EncodeWithSharedSideChannel();
            second.Should().HaveCount(2);
            second.Should().Contain("[a][b]=1");
            second.Should().Contain("[a][c]=2");

            sideChannel.Enter(payload).Should().BeTrue();
            sideChannel.Exit(payload);
            sideChannel.Enter(branch).Should().BeTrue();
            sideChannel.Exit(branch);
        }

        [Fact]
        public void ShouldPreserveOutputWhenFastPathBypassed_DeepRepeatedKeyChainWithAllowDots()
        {
            const int depth = 128;
            var encoded = EncodeWithOptions(
                BuildDeepChain(depth),
                new EncodeOptions
                {
                    Encode = false,
                    AllowDots = true
                }
            );

            encoded.Should().Be(BuildExpectedDeepChain(depth, sep: ".a"));
        }

        [Fact]
        public void ShouldPreserveOutputWhenFastPathBypassed_DeepRepeatedKeyChainWithIdentityFilter()
        {
            const int depth = 128;
            var encoded = EncodeWithOptions(
                BuildDeepChain(depth),
                new EncodeOptions
                {
                    Encode = false,
                    Filter = new FunctionFilter((_, value) => value)
                }
            );

            encoded.Should().Be(BuildExpectedDeepChain(depth));
        }

        [Fact]
        public void ShouldReturnListResultForContainerRoot_DirectEncoderCall_LinearMapFastPath()
        {
            var encoded = EncodeWithOptions(BuildDeepChain(1), new SideChannelFrame(), "root");

            encoded.Should().BeOfType<List<object?>>();
            ((List<object?>)encoded).Should().Equal("root[a][leaf]=x");
        }

        [Fact]
        public void ShouldApplyFormatterToNullValue_DirectEncoderCall_LinearMapFastPath()
        {
            var payload = new Dictionary<string, object?>
            {
                ["a"] = new Dictionary<string, object?>
                {
                    ["leaf"] = null
                }
            };

            var encoded = EncodeWithOptions(payload, new SideChannelFrame(), "root", s => $"<{s}>");

            encoded.Should().BeOfType<List<object?>>();
            ((List<object?>)encoded).Should().Equal("<root[a][leaf]>=<>");
        }

        private static Dictionary<string, object?> BuildDeepChain(int depth)
        {
            Dictionary<string, object?> current = new() { ["leaf"] = "x" };
            for (var i = 0; i < depth; i++)
                current = new Dictionary<string, object?> { ["a"] = current };

            return current;
        }

        private static string BuildExpectedDeepChain(
            int depth,
            string leaf = "leaf",
            string sep = "[a]",
            string value = "x"
        )
        {
            var expected = new StringBuilder("a");
            for (var i = 0; i < depth - 1; i++)
                expected.Append(sep);

            if (string.Equals(sep, ".a", StringComparison.Ordinal))
                expected.Append('.').Append(leaf).Append('=').Append(value);
            else
                expected.Append('[').Append(leaf).Append("]=").Append(value);

            return expected.ToString();
        }

        private static string EncodeWithOptions(object payload, EncodeOptions opts)
        {
            return Qs.Encode(payload, opts);
        }

        private static object EncodeWithOptions(
            object payload,
            SideChannelFrame sideChannel,
            string prefix = "",
            Formatter? formatter = null
        )
        {
            return Encoder.Encode(
                payload,
                false,
                sideChannel,
                prefix,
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
                formatter ?? (s => s),
                false,
                Encoding.UTF8
            );
        }

        private sealed class CountOneEmptyEnumerableDictionary : IDictionary
        {
            public object SyncRoot => this;
            public bool IsSynchronized => false;
            public bool IsFixedSize => true;
            public bool IsReadOnly => true;
            public int Count => 1;
            public ICollection Keys => Array.Empty<object>();
            public ICollection Values => Array.Empty<object>();

            public object? this[object key]
            {
                get => null;
                set => throw new NotSupportedException();
            }

            public void Add(object key, object? value)
            {
                throw new NotSupportedException();
            }

            public void Clear()
            {
                throw new NotSupportedException();
            }

            public bool Contains(object key)
            {
                return false;
            }

            public void CopyTo(Array array, int index)
            {
                ArgumentNullException.ThrowIfNull(array);
            }

            public IDictionaryEnumerator GetEnumerator()
            {
                return new EmptyDictionaryEnumerator();
            }

            public void Remove(object key)
            {
                throw new NotSupportedException();
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }

            private sealed class EmptyDictionaryEnumerator : IDictionaryEnumerator
            {
                public DictionaryEntry Entry => throw new InvalidOperationException();
                public object Key => throw new InvalidOperationException();
                public object? Value => throw new InvalidOperationException();
                public object Current => throw new InvalidOperationException();

                public bool MoveNext()
                {
                    return false;
                }

                public void Reset()
                {
                }
            }
        }
    }

    [PerfFact]
    [Trait("Category", "Performance")]
    public void ShouldKeepDeepEncodingGrowthAndAllocationsWithinSoftGuardrails()
    {
        var options = new EncodeOptions { Encode = false };
        var depths = new[] { 2000, 5000, 12000 };
        var samples = new Dictionary<int, (double Seconds, long AllocBytes)>(depths.Length);

        foreach (var depth in depths)
        {
            var payload = BuildNested(depth);
            _ = Qs.Encode(payload, options); // Warmup.

            var times = new double[3];
            var allocs = new long[3];

            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                var before = GC.GetAllocatedBytesForCurrentThread();
                var sw = Stopwatch.StartNew();
                _ = Qs.Encode(payload, options);
                sw.Stop();
                var after = GC.GetAllocatedBytesForCurrentThread();

                times[i] = sw.Elapsed.TotalSeconds;
                allocs[i] = after - before;
            }

            Array.Sort(times);
            Array.Sort(allocs);
            samples[depth] = (times[1], allocs[1]);
        }

        // Timing ratios are intentionally not asserted because they are noisy across machines/loads.
        // Allocation at 12k depth is the stable soft guardrail for catching major regressions.
        samples[12000].AllocBytes.Should().BeLessThan(250L * 1024 * 1024);
        return;

        static Dictionary<string, object?> BuildNested(int depth)
        {
            Dictionary<string, object?> current = new() { ["leaf"] = "x" };
            for (var i = 0; i < depth; i++)
                current = new Dictionary<string, object?> { ["a"] = current };

            return current;
        }
    }

    [Fact]
    public void Should_FormatRfc1738BareKeyWhenStrictNullHandling()
    {
        Qs.Encode(
                new Dictionary<string, object?> { ["a b"] = null },
                new EncodeOptions { StrictNullHandling = true, Format = Format.Rfc1738 }
            )
            .Should()
            .Be("a+b");
    }
}
