using System;
using System.Collections;
using System.Collections.Generic;
using FluentAssertions;
using QsNet.Internal;
using QsNet.Models;
using Xunit;

namespace QsNet.Tests;

public partial class UtilsTests
{
    [Fact]
    public void Merge_MapWithList()
    {
        var target = new Dictionary<string, object?> { { "0", "a" } };
        var source = new List<object?> { Undefined.Create(), "b" };
        var expected = new Dictionary<string, object?> { { "0", "a" }, { "1", "b" } };

        Utils.Merge(target, source).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TwoObjectsWithSameKeyAndDifferentValues()
    {
        var target = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?> { { "a", "a" }, { "b", "b" } },
                    new Dictionary<string, object?> { { "a", "aa" } }
                }
            }
        };
        var source = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    Undefined.Create(),
                    new Dictionary<string, object?> { { "b", "bb" } }
                }
            }
        };
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?> { { "a", "a" }, { "b", "b" } },
                    new Dictionary<string, object?> { { "a", "aa" }, { "b", "bb" } }
                }
            }
        };

        Utils.Merge(target, source).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TwoObjectsWithSameKeyAndDifferentListValues()
    {
        var target = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        {
                            "baz",
                            new List<object?> { "15" }
                        }
                    }
                }
            }
        };
        var source = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        {
                            "baz",
                            new List<object?> { Undefined.Create(), "16" }
                        }
                    }
                }
            }
        };
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        {
                            "baz",
                            new List<object?> { "15", "16" }
                        }
                    }
                }
            }
        };

        Utils.Merge(target, source).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TwoObjectsWithSameKeyAndDifferentValuesIntoList()
    {
        var target = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { new Dictionary<string, object?> { { "a", "b" } } }
            }
        };
        var source = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { new Dictionary<string, object?> { { "c", "d" } } }
            }
        };
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    new Dictionary<string, object?> { { "a", "b" }, { "c", "d" } }
                }
            }
        };

        Utils.Merge(target, source).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TrueIntoNull()
    {
        var result = Utils.Merge(null, true);
        var expected = new List<object?> { null, true };

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_NullIntoList()
    {
        var result = Utils.Merge(null, new List<object?> { 42 });
        var expected = new List<object?> { null, 42 };

        result.Should().BeEquivalentTo(expected);
        result.Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_NullIntoSet()
    {
        var result = Utils.Merge(null, new HashSet<object?> { "foo" });
        var expected = new List<object?> { null, "foo" };

        result.Should().BeEquivalentTo(expected);
        result.Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_StringIntoSet()
    {
        var result = Utils.Merge(new HashSet<object?> { "foo" }, "bar");
        var expected = new HashSet<object?> { "foo", "bar" };

        result.Should().BeEquivalentTo(expected);
        result.Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Merge_TwoObjectsWithSameKey()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?> { { "a", "b" } },
            new Dictionary<string, object?> { { "a", "c" } }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "a",
                new List<object?> { "b", "c" }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("a");
        map["a"].Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_StandaloneAndObjectIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?> { { "foo", "bar" } },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new Dictionary<string, object?> { { "first", "123" } }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    "bar",
                    new Dictionary<string, object?> { { "first", "123" } }
                }
            }
        };

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_StandaloneAndTwoObjectsIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?>
                    {
                        "bar",
                        new Dictionary<string, object?> { { "first", "123" } }
                    }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new Dictionary<string, object?> { { "second", "456" } }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?>
                {
                    { "0", "bar" },
                    {
                        "1",
                        new Dictionary<string, object?> { { "first", "123" } }
                    },
                    { "second", "456" }
                }
            }
        };

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_ObjectSandwichedByTwoStandalonesIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?>
                    {
                        "bar",
                        new Dictionary<string, object?> { { "first", "123" }, { "second", "456" } }
                    }
                }
            },
            new Dictionary<string, object?> { { "foo", "baz" } }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    "bar",
                    new Dictionary<string, object?> { { "first", "123" }, { "second", "456" } },
                    "baz"
                }
            }
        };

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public void Merge_TwoListsIntoList()
    {
        var result1 = Utils.Merge(
            new List<object?> { "foo" },
            new List<object?> { "bar", "xyzzy" }
        );
        var expected1 = new List<object?> { "foo", "bar", "xyzzy" };

        result1.Should().BeEquivalentTo(expected1);
        result1.Should().BeOfType<List<object?>>();

        var result2 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "bar", "xyzzy" }
                }
            }
        );
        var expected2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "baz", "bar", "xyzzy" }
            }
        };

        result2.Should().BeEquivalentTo(expected2);

        var map = (IDictionary<object, object?>)result2;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_TwoSetsIntoSet()
    {
        var result1 = Utils.Merge(
            new HashSet<object?> { "foo" },
            new HashSet<object?> { "bar", "xyzzy" }
        );
        var expected1 = new HashSet<object?> { "foo", "bar", "xyzzy" };

        result1.Should().BeEquivalentTo(expected1);
        result1.Should().BeOfType<HashSet<object?>>();

        var result2 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "bar", "xyzzy" }
                }
            }
        );
        var expected2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?> { "baz", "bar", "xyzzy" }
            }
        };

        result2.Should().BeEquivalentTo(expected2);

        var map = (IDictionary<object, object?>)result2;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Merge_SetIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "bar" }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "baz", "bar" }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_ListIntoSet()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "bar" }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?> { "baz", "bar" }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Merge_SetIntoListWithMultipleElements()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "baz" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "bar", "xyzzy" }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "baz", "bar", "xyzzy" }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<List<object?>>();
    }

    [Fact]
    public void Merge_ObjectIntoList()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "bar" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new Dictionary<string, object?> { { "baz", "xyzzy" } }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?> { { "0", "bar" }, { "baz", "xyzzy" } }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void Merge_ListIntoObject()
    {
        var result = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new Dictionary<string, object?> { { "bar", "baz" } }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new List<object?> { "xyzzy" }
                }
            }
        );
        var expected = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?> { { "bar", "baz" }, { "0", "xyzzy" } }
            }
        };

        result.Should().BeEquivalentTo(expected);

        var map = (IDictionary<object, object?>)result;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void Merge_SetWithUndefinedWithAnotherSet()
    {
        var undefined = Undefined.Create();

        var result1 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "bar" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { undefined, "baz" }
                }
            }
        );
        var expected1 = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?> { "bar", "baz" }
            }
        };

        result1.Should().BeEquivalentTo(expected1);

        var map1 = (IDictionary<object, object?>)result1;
        map1.Should().ContainKey("foo");
        map1["foo"].Should().BeOfType<HashSet<object?>>();

        var result2 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { undefined, "bar" }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { "baz" }
                }
            }
        );
        var expected2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?> { "bar", "baz" }
            }
        };

        result2.Should().BeEquivalentTo(expected2);

        var map2 = (IDictionary<object, object?>)result2;
        map2.Should().ContainKey("foo");
        map2["foo"].Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Merge_SetOfMapsWithAnotherSetOfMaps()
    {
        var result1 = Utils.Merge(
            new HashSet<object?> { new Dictionary<string, object?> { { "bar", "baz" } } },
            new HashSet<object?> { new Dictionary<string, object?> { { "baz", "xyzzy" } } }
        );
        var expected1 = new HashSet<object?>
        {
            new Dictionary<string, object?> { { "bar", "baz" }, { "baz", "xyzzy" } }
        };

        result1.Should().BeEquivalentTo(expected1);
        result1.Should().BeOfType<HashSet<object?>>();

        var result2 = Utils.Merge(
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { new Dictionary<string, object?> { { "bar", "baz" } } }
                }
            },
            new Dictionary<string, object?>
            {
                {
                    "foo",
                    new HashSet<object?> { new Dictionary<string, object?> { { "baz", "xyzzy" } } }
                }
            }
        );
        var expected2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new HashSet<object?>
                {
                    new Dictionary<string, object?> { { "bar", "baz" }, { "baz", "xyzzy" } }
                }
            }
        };

        result2.Should().BeEquivalentTo(expected2);

        var map = (IDictionary<object, object?>)result2;
        map.Should().ContainKey("foo");
        map["foo"].Should().BeOfType<HashSet<object?>>();
    }

    [Fact]
    public void Merge_WithPlainMap_UsesValueAsKey()
    {
        var obj = new Dictionary<object, object?> { ["0"] = "a", ["1"] = "b" };
        Utils.IsOverflow(obj).Should().BeFalse();

        var merged = Utils.Merge(obj, "c", new DecodeOptions { StrictMerge = false });
        merged.Should()
            .BeEquivalentTo(
                new Dictionary<object, object?>
                {
                    ["0"] = "a",
                    ["1"] = "b",
                    ["c"] = true
                }
            );
    }

    [Fact]
    public void ShouldSkipUndefinedTailInListOfMapsWhenParseListsIsFalse()
    {
        var result = Utils.Merge(
            new List<object?> { new Dictionary<string, object?> { ["a"] = "1" } },
            new List<object?>
            {
                new Dictionary<string, object?> { ["b"] = "2" },
                Undefined.Create()
            },
            new DecodeOptions { ParseLists = false }
        );

        // Like qs, merge ignores ParseLists and skips the hole; compaction drops holes later.
        result.Should()
            .BeEquivalentTo(
                new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["a"] = "1",
                        ["b"] = "2"
                    }
                }
            );
    }

    [Fact]
    public void ShouldIgnoreUndefinedSourceWhenTargetIsMap()
    {
        Utils.Merge(
            new Dictionary<string, object?> { ["a"] = "b" },
            Undefined.Create()
        ).Should().BeEquivalentTo(new Dictionary<string, object?> { ["a"] = "b" });
    }

    [Fact]
    public void ShouldReplaceUndefinedSlotsInListOfMapsWhenSourceHasMap()
    {
        var target = new List<object?>
        {
            Undefined.Create(),
            new Dictionary<string, object?> { ["a"] = "1" }
        };
        var source = new List<object?>
        {
            new Dictionary<string, object?> { ["b"] = "2" }
        };

        var merged = Utils.Merge(target, source);

        merged.Should().BeEquivalentTo(
            new List<object?>
            {
                new Dictionary<string, object?> { ["b"] = "2" },
                new Dictionary<string, object?> { ["a"] = "1" }
            }
        );
    }

    [Fact]
    public void Merge_WithNullValues()
    {
        Utils
            .Merge(null, new List<object?> { 42 })
            .Should()
            .BeEquivalentTo(new List<object?> { null, 42 });
        Utils.Merge(null, true).Should().BeEquivalentTo(new List<object?> { null, true });
    }

    [Fact]
    public void Merge_MapsAndArrays()
    {
        var dict1 = new Dictionary<string, object?> { { "a", "b" } };
        var dict2 = new Dictionary<string, object?> { { "a", "c" } };
        var dict3 = new Dictionary<string, object?> { { "a", dict2 } };

        Utils
            .Merge(dict1, dict2)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?> { "b", "c" }
                    }
                }
            );
        Utils
            .Merge(dict1, dict3)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    {
                        "a",
                        new List<object?>
                        {
                            "b",
                            new Dictionary<string, object?> { { "a", "c" } }
                        }
                    }
                }
            );

        var d1 = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?>
                {
                    "bar",
                    new Dictionary<string, object?> { { "first", "123" } }
                }
            }
        };
        var d2 = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?> { { "second", "456" } }
            }
        };

        var expected1 = new Dictionary<string, object?>
        {
            {
                "foo",
                new Dictionary<string, object?>
                {
                    { "0", "bar" },
                    {
                        "1",
                        new Dictionary<string, object?> { { "first", "123" } }
                    },
                    { "second", "456" }
                }
            }
        };
        Utils.Merge(d1, d2).Should().BeEquivalentTo(expected1);

        var a = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "baz" }
            }
        };
        var b = new Dictionary<string, object?>
        {
            {
                "foo",
                new List<object?> { "bar", "xyzz" }
            }
        };
        Utils
            .Merge(a, b)
            .Should()
            .BeEquivalentTo(
                new Dictionary<string, object?>
                {
                    {
                        "foo",
                        new List<object?> { "baz", "bar", "xyzz" }
                    }
                }
            );

        var x = new Dictionary<string, object?> { { "foo", "baz" } };
        Utils
            .Merge(x, "bar", new DecodeOptions { StrictMerge = false })
            .Should()
            .BeEquivalentTo(new Dictionary<string, object?> { { "foo", "baz" }, { "bar", true } });
    }

    [Fact]
    public void Merge_NullTarget_With_SelfReferencing_NonGenericMap_KeepsNullFirst()
    {
        var map = new Hashtable();
        map["self"] = map; // self-reference

        var result = Utils.Merge(null, map);

        // qs 6.17.1 keeps a null target: [null].concat(source)
        var list = result.Should().BeOfType<List<object?>>().Subject;
        list.Should().HaveCount(2);
        list[0].Should().BeNull();
        list[1].Should().BeSameAs(map);
    }

    [Fact]
    public void Merge_MaterializesNonCollectionEnumerableTarget()
    {
        static IEnumerable<object?> Sequence()
        {
            yield return "a";
            yield return 2;
        }

        Utils.Merge(Sequence(), "b").Should().BeEquivalentTo(new List<object?> { "a", 2, "b" });
    }

    private sealed class YieldingEnumerable : IEnumerable
    {
        public IEnumerator GetEnumerator()
        {
            yield return new Hashtable { ["k"] = 1 };
            yield return 2;
        }
    }

    [Fact]
    public void Merge_NullTarget_With_NonGenericMap_KeepsNullFirst()
    {
        IDictionary src = new Hashtable { ["a"] = 1, ["b"] = 2 };

        var result = Utils.Merge(null, src);

        result.Should().BeEquivalentTo(new List<object?> { null, src });
    }

    [Fact]
    public void Merge_UndefinedTarget_With_ObjectKeyedMap_Returns_Same_Instance()
    {
        var src = new Dictionary<object, object?> { ["x"] = 1 };

        // An Undefined slot is neutral, so the source is used as it is.
        var result = Utils.Merge(Undefined.Create(), src);

        ReferenceEquals(result, src).Should().BeTrue();
    }

    [Fact]
    public void Merge_ReturnsTargetWhenSourceIsUndefined()
    {
        var target = new Dictionary<string, object?> { ["a"] = "b" };
        var result = Utils.Merge(target, Undefined.Create());
        result.Should().BeSameAs(target);
    }

    [Fact]
    public void Merge_KeepsANullSourceAsAValue()
    {
        // qs 6.17.2: null, like "", 0 and false, is a value to merge, not the absence of one.
        var target = new Dictionary<string, object?> { ["a"] = "b" };

        var result = Utils.Merge(target, null);

        result.Should().BeEquivalentTo(new List<object?> { target, null });
    }

    [Fact]
    public void Merge_Qs6153_EnforcesListLimitAcrossListProducingPaths()
    {
        var options = new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true };

        Action listScalar = () => Utils.Merge(new List<object?> { "a" }, "b", options);
        Action scalarList = () => Utils.Merge("a", new List<object?> { "b", "c" }, options);
        Action listList = () => Utils.Merge(
            new List<object?> { "a" },
            new List<object?> { "b" },
            options
        );
        Action scalarMap = () => Utils.Merge(
            "a",
            new Dictionary<string, object?> { ["b"] = "c" },
            options
        );

        listScalar.Should().Throw<InvalidOperationException>();
        scalarList.Should().Throw<InvalidOperationException>();
        listList.Should().Throw<InvalidOperationException>();
        scalarMap.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Merge_Qs6153_EnforcesLimitAfterNestedListMerge()
    {
        var target = new List<object?>
        {
            new Dictionary<string, object?> { ["a"] = 1 }
        };
        var source = new List<object?>
        {
            new Dictionary<string, object?> { ["b"] = 2 },
            new Dictionary<string, object?> { ["c"] = 3 }
        };

        var merged = Utils.Merge(target, source, new DecodeOptions { ListLimit = 1 });

        Utils.IsOverflow(merged).Should().BeTrue();
        merged.Should().BeEquivalentTo(
            new Dictionary<string, object?>
            {
                ["0"] = new Dictionary<string, object?> { ["a"] = 1, ["b"] = 2 },
                ["1"] = new Dictionary<string, object?> { ["c"] = 3 }
            }
        );
    }

    [Fact]
    public void Merge_SetWithMixedItems_UnionsWithoutMergingNestedMaps()
    {
        var nested = new Dictionary<object, object?> { ["x"] = "old" };
        var target = new HashSet<object?> { nested, "other" };

        var result = Utils.Merge(target, new List<object?> { new Dictionary<object, object?> { ["y"] = "new" } });

        // Legacy set semantics: only sets of maps merge position by position.
        result.Should().BeOfType<HashSet<object?>>().Which.Should().HaveCount(3);
        nested.Should().ContainSingle().Which.Key.Should().Be("x");
    }

    [Fact]
    public void Merge_Qs6153_PreservesSetAndStrictMergeAsymmetry()
    {
        var options = new DecodeOptions { ListLimit = 1, ThrowOnLimitExceeded = true };
        var set = Utils.Merge(new HashSet<object?> { "a" }, new HashSet<object?> { "b" }, options);

        set.Should()
            .BeOfType<HashSet<object?>>()
            .Which.Should().BeEquivalentTo(new object?[] { "a", "b" });

        Action scalarThenMap = () => Utils.Merge(
            "a",
            new Dictionary<string, object?> { ["b"] = "c" },
            options
        );
        scalarThenMap.Should().Throw<InvalidOperationException>();

        // qs 6.17.1 applies the list limit to the colliding pair in both orders.
        Action mapThenScalar = () => Utils.Merge(
            new Dictionary<string, object?> { ["b"] = "c" },
            "a",
            options
        );
        mapThenScalar.Should().Throw<InvalidOperationException>();

        Utils.Merge(
                new Dictionary<string, object?> { ["b"] = "c" },
                "a",
                new DecodeOptions { ListLimit = 2, ThrowOnLimitExceeded = true }
            )
            .Should()
            .BeEquivalentTo(
                new List<object?>
                {
                    new Dictionary<string, object?> { ["b"] = "c" },
                    "a"
                }
            );
    }

    [Fact]
    public void Merge_KeepsTargetForUndefinedSourceWhenListsAreDisabled()
    {
        var undefined = Undefined.Create();
        var target = new List<object?> { undefined, "keep" };
        var options = new DecodeOptions { ParseLists = false };

        var result = Utils.Merge(target, Undefined.Create(), options);

        // A falsy source leaves the target as it is (qs `if (!source) return target`); Compact removes holes.
        result.Should().BeSameAs(target);
        Utils.Compact(new Dictionary<object, object?> { ["a"] = result })["a"]
            .Should().BeEquivalentTo(new List<object?> { "keep" });
    }

    [Fact]
    public void ShouldUnionAListItemSetWithMixedItemsUnderTheCycleGuard()
    {
        var target = new List<object?> { new HashSet<object?> { "a" } };
        var source = new List<object?> { new List<object?> { "b" } };

        var result = Utils.Merge(target, source, new DecodeOptions(), []);

        var list = result.Should().BeAssignableTo<IList<object?>>().Subject;
        list.Should().HaveCount(1);
        list[0].Should().BeAssignableTo<ISet<object?>>().Which.Should().BeEquivalentTo(["a", "b"]);
    }

    [Fact]
    public void ShouldReturnTheScalarWhenMergingIntoUndefined() =>
        Utils.Merge(Undefined.Create(), "x").Should().Be("x");
}
