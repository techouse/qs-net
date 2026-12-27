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
    public void ToObjectKeyedDictionary_Converts_NonGeneric_IDictionary()
    {
        // arrange
        IDictionary src = new Hashtable { ["a"] = 1, ["2"] = "b" };

        // act
        var result = Utils.ToObjectKeyedDictionary(src);

        // assert – same contents, but a different instance
        result.Should().Equal(new Dictionary<object, object?> { ["a"] = 1, ["2"] = "b" });

        // cast to object so the types match the generic constraint
        Assert.NotSame(src, result);
    }

    [Fact]
    public void ConvertDictionaryToStringKeyed_Does_Not_Copy_If_Already_StringKeyed()
    {
        var src = new Dictionary<string, object?> { ["a"] = 7 };

        var res = Utils.ConvertDictionaryToStringKeyed(src);

        res.Should().BeSameAs(src);
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_Converts_Nested_Lists_And_Dicts()
    {
        // root: { "x": [ {"a":1}, [ {"b":2}, {"c":3} ], 4 ] }
        var dict1 = new Dictionary<object, object?> { ["a"] = 1 };
        var dict2 = new Dictionary<object, object?> { ["b"] = 2 };
        var dict3 = new Dictionary<object, object?> { ["c"] = 3 };

        var innerList = new List<object?> { dict2, dict3 };
        var topList = new List<object?> { dict1, innerList, 4 };

        var root = new Dictionary<object, object?> { ["x"] = topList };

        var result = Utils.ToStringKeyDeepNonRecursive(root);

        result.Should().ContainKey("x");
        var outTopList = result["x"] as List<object?>;
        outTopList.Should().NotBeNull();

        var outDict1 = outTopList[0] as Dictionary<string, object?>;
        outDict1.Should().NotBeNull();
        outDict1["a"].Should().Be(1);

        var outInnerList = outTopList[1] as List<object?>;
        outInnerList.Should().NotBeNull();

        var outDict2 = outInnerList[0] as Dictionary<string, object?>;
        var outDict3 = outInnerList[1] as Dictionary<string, object?>;
        outDict2.Should().NotBeNull();
        outDict3.Should().NotBeNull();
        outDict2["b"].Should().Be(2);
        outDict3["c"].Should().Be(3);

        outTopList[2].Should().Be(4);
    }

    [Fact]
    public void Compact_Removes_Undefined_From_ObjectKeyed_Dictionary()
    {
        var root = new Dictionary<object, object?>
        {
            ["a"] = Undefined.Instance,
            ["b"] = 1
        };

        var res = Utils.Compact(root);

        res.Should().ContainKey("b").And.NotContainKey("a");
        res["b"].Should().Be(1);
    }

    [Fact]
    public void Compact_Walks_Mixed_StringKeyed_And_ObjectKeyed_Maps()
    {
        var innerStringMap = new Dictionary<string, object?>
        {
            ["x"] = Undefined.Instance,
            ["y"] = 2
        };
        var root = new Dictionary<object, object?>
        {
            ["m"] = innerStringMap,
            ["k"] = 5
        };

        var res = Utils.Compact(root);

        // inner undefined key removed
        ((Dictionary<string, object?>)res["m"]!).Should().NotContainKey("x");
        ((Dictionary<string, object?>)res["m"]!)["y"].Should().Be(2);
        res["k"].Should().Be(5);
    }

    [Fact]
    public void Compact_Converts_NonGeneric_IDictionary_Inside_Dictionary_And_List()
    {
        // Two distinct non-generic maps to ensure both conversion branches execute
        IDictionary nonGenericForMap = new Hashtable
        {
            ["drop"] = Undefined.Instance,
            ["keep"] = 10
        };
        IDictionary nonGenericForList = new Hashtable
        {
            ["drop"] = Undefined.Instance,
            ["keep"] = 20
        };

        var list = new List<object?>
        {
            Undefined.Instance,
            nonGenericForList
        };

        var root = new Dictionary<object, object?>
        {
            ["list"] = list,
            ["map"] = nonGenericForMap
        };

        // allowSparseLists: false -> first Undefined removed from list
        var compacted = Utils.Compact(root);

        // map was converted to object-keyed dictionary and undefined removed
        var convertedMap = (Dictionary<object, object?>)compacted["map"]!;
        convertedMap.Should().NotContainKey("drop");
        convertedMap["keep"].Should().Be(10);

        var compactedList = (List<object?>)compacted["list"]!;
        compactedList.Should().HaveCount(1);
        var convertedInList = (Dictionary<object, object?>)compactedList[0]!;
        convertedInList.Should().ContainKey("keep").And.NotContainKey("drop");
        convertedInList["keep"].Should().Be(20);

        // Now with allowSparseLists: true -> Undefined becomes null slot
        var nonGeneric2 = new Hashtable { ["drop"] = Undefined.Instance, ["keep"] = 1 };
        var list2 = new List<object?> { Undefined.Instance, nonGeneric2 };
        var root2 = new Dictionary<object, object?> { ["list"] = list2 };
        var compacted2 = Utils.Compact(root2, true);
        var list2Result = (List<object?>)compacted2["list"]!;
        list2Result.Should().HaveCount(2);
        list2Result[0].Should().BeNull(); // sparse preserved as null
        var converted2 = (Dictionary<object, object?>)list2Result[1]!;
        converted2.Should().ContainKey("keep").And.NotContainKey("drop");
    }

    [Fact]
    public void Compact_ReusesConvertedInstanceForSharedNonGenericDictionaryReferences()
    {
        IDictionary shared = new Hashtable
        {
            ["drop"] = Undefined.Instance,
            ["keep"] = 7
        };
        var list = new List<object?> { shared };
        var root = new Dictionary<object, object?>
        {
            ["map"] = shared,
            ["list"] = list
        };

        var compacted = Utils.Compact(root);

        var mapConverted = compacted["map"].Should().BeOfType<Dictionary<object, object?>>().Subject;
        var listConverted = ((List<object?>)compacted["list"]!)[0]
            .Should().BeOfType<Dictionary<object, object?>>().Subject;

        mapConverted.Should().BeSameAs(listConverted);
        mapConverted.Should().ContainKey("keep").WhoseValue.Should().Be(7);
        mapConverted.Should().NotContainKey("drop");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Compact_MaterializesAnOriginBackedSparseListIntoItsOriginWhereverItIsReached(bool allowSparseLists)
    {
        // A sparse list promoted from a dense list keeps that list as its origin; compaction must rewrite the
        // origin in place and put it everywhere the sparse list is reached, so aliases stay one list.
        var origin = new List<object?> { "stale" };
        var nested = new Dictionary<object, object?> { ["drop"] = Undefined.Instance, ["keep"] = 1 };
        var sparse = new SparseList(origin) { [0] = nested };
        sparse[4L] = "e";
        var holder = new List<object?> { sparse };
        var root = new Dictionary<object, object?> { ["a"] = sparse, ["b"] = holder };

        var compacted = Utils.Compact(root, allowSparseLists);

        compacted["a"].Should().BeSameAs(origin);
        holder[0].Should().BeSameAs(origin);
        compacted["b"].Should().BeSameAs(holder);
        if (allowSparseLists)
            origin.Should().Equal(new object?[] { nested, null, null, null, "e" });
        else
            origin.Should().Equal(new object?[] { nested, "e" });

        // The origin's own contents are walked too.
        nested.Should().ContainKey("keep").And.NotContainKey("drop");
    }

    [Fact]
    public void Compact_ReusesConvertedMap_ForRepeatedNonGenericMapValuesInObjectDictionary()
    {
        IDictionary shared = new Hashtable { ["x"] = 1 };
        var root = new Dictionary<object, object?>
        {
            ["a"] = shared,
            ["b"] = shared
        };

        var compacted = Utils.Compact(root);

        var first = compacted["a"].Should().BeOfType<Dictionary<object, object?>>().Which;
        var second = compacted["b"].Should().BeOfType<Dictionary<object, object?>>().Which;
        second.Should().BeSameAs(first);
    }

    [Fact]
    public void Compact_ReusesConvertedMap_ForRepeatedNonGenericMapValuesInStringDictionary()
    {
        IDictionary shared = new Hashtable { ["x"] = 1 };
        var inner = new Dictionary<string, object?>
        {
            ["a"] = shared,
            ["b"] = shared
        };
        var root = new Dictionary<object, object?> { ["inner"] = inner };

        var compacted = Utils.Compact(root);
        var compactedInner = compacted["inner"].Should().BeOfType<Dictionary<string, object?>>().Which;

        compactedInner["a"].Should().BeOfType<Dictionary<object, object?>>();
        compactedInner["b"].Should().BeSameAs(compactedInner["a"]);
    }

    [Fact]
    public void Compact_Respects_Visited_Set_To_Avoid_Cycles()
    {
        var a = new Dictionary<object, object?>();
        var b = new Dictionary<object, object?>();
        a["b"] = b;
        b["a"] = a;
        a["u"] = Undefined.Instance;
        b["u"] = Undefined.Instance;

        var res = Utils.Compact(a);

        // Undefined keys removed
        res.Should().NotContainKey("u");
        var bRes = (Dictionary<object, object?>)res["b"]!;
        bRes.Should().NotContainKey("u");
        // cycle preserved without infinite recursion
        ((Dictionary<object, object?>)bRes["a"]!).Should().BeSameAs(res);
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_Handles_Cycle_And_Preserves_Identity()
    {
        // root -> child (IDictionary) -> back to root
        IDictionary root = new Hashtable();
        IDictionary child = new Hashtable();
        root["child"] = child;
        child["parent"] = root;

        var result = Utils.ToStringKeyDeepNonRecursive(root);

        result.Should().ContainKey("child");
        var childOut = result["child"] as Dictionary<string, object?>;
        childOut.Should().NotBeNull();
        // The child's "parent" should reference the top result dictionary
        ReferenceEquals(childOut["parent"], result).Should().BeTrue();
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_Preserves_StringKeyed_Child_Map_Identity()
    {
        var child = new Dictionary<string, object?> { ["a"] = 1 };
        IDictionary root = new Hashtable { ["child"] = child };

        var result = Utils.ToStringKeyDeepNonRecursive(root);

        result.Should().ContainKey("child");
        ReferenceEquals(result["child"], child).Should().BeTrue();
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_Preserves_StringKeyed_Map_Inside_List()
    {
        var child = new Dictionary<string, object?> { ["a"] = 1 };
        IList list = new ArrayList { child };
        IDictionary root = new Hashtable { ["lst"] = list };

        var result = Utils.ToStringKeyDeepNonRecursive(root);
        var outList = result["lst"] as List<object?>;
        outList.Should().NotBeNull();
        ReferenceEquals(outList[0], child).Should().BeTrue();
    }

    [Fact]
    public void ConvertDictionaryToStringKeyed_Converts_NonGeneric_Keys_To_Strings()
    {
        IDictionary src = new Hashtable
        {
            [1] = "x",
            ["y"] = 2
        };

        var res = Utils.ConvertDictionaryToStringKeyed(src);
        res.Should().Equal(new Dictionary<string, object?> { ["1"] = "x", ["y"] = 2 });
    }

    [Fact]
    public void Compact_ConvertsNestedNonGenericDictionariesInsideStringMaps()
    {
        var inner = new Hashtable { ["x"] = 1 };
        var stringKeyed = new Dictionary<string, object?> { ["inner"] = inner, ["skip"] = Undefined.Create() };
        var root = new Dictionary<object, object?> { ["root"] = stringKeyed };

        var compacted = Utils.Compact(root);

        compacted.Should().ContainKey("root");
        var converted = compacted["root"].Should().BeOfType<Dictionary<string, object?>>().Which;
        converted.Should().NotContainKey("skip");
        converted["inner"].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_ThrowsForNonDictionaryRoot()
    {
        Action act = () => Utils.ToStringKeyDeepNonRecursive(new object());
        act.Should().Throw<ArgumentException>().WithMessage("*Root must be an IDictionary*");
    }

    [Fact]
    public void Compact_VisitsStringKeyedDictionaries()
    {
        var child = new Dictionary<string, object?> { ["value"] = 1 };
        var root = new Dictionary<object, object?> { ["child"] = child };

        var result = Utils.Compact(root);

        result.Should().ContainKey("child");
        result["child"].Should().BeOfType<Dictionary<string, object?>>().Which.Should().ContainKey("value");
    }

    [Fact]
    public void Compact_ConvertsNestedNonGenericDictionaryWithinStringDictionary()
    {
        var inner = new Hashtable { ["x"] = 1 };
        var map = new Dictionary<string, object?> { ["inner"] = inner };
        var root = new Dictionary<object, object?> { ["outer"] = map };

        var compacted = Utils.Compact(root);

        var converted = compacted["outer"].Should().BeOfType<Dictionary<string, object?>>().Which;
        converted["inner"].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void Compact_TrimsUndefinedAcrossMixedStructures()
    {
        var nestedObjectDict = new Dictionary<object, object?>();
        var nestedStringDict = new Dictionary<string, object?> { ["keep"] = "value" };
        var nestedList = new List<object?> { "item" };
        var oddMap = new Hashtable { ["k"] = "v" };

        var stringDict = new Dictionary<string, object?>
        {
            ["undef"] = Undefined.Create(),
            ["objectDict"] = nestedObjectDict,
            ["stringDict"] = nestedStringDict,
            ["list"] = nestedList,
            ["odd"] = oddMap
        };

        var list = new List<object?>
        {
            Undefined.Create(),
            nestedObjectDict,
            nestedStringDict,
            nestedList,
            new Hashtable { ["z"] = "w" }
        };

        var root = new Dictionary<object, object?>
        {
            ["map"] = stringDict,
            ["list"] = list
        };

        var compacted = Utils.Compact(root);

        var compactedDict = compacted["map"].Should().BeOfType<Dictionary<string, object?>>().Which;
        compactedDict.Should().NotContainKey("undef");
        compactedDict["objectDict"].Should().BeOfType<Dictionary<object, object?>>().Which.Should().BeEmpty();
        compactedDict["stringDict"].Should().BeSameAs(nestedStringDict);
        compactedDict["list"].Should().BeSameAs(nestedList);
        compactedDict["odd"].Should().BeOfType<Dictionary<object, object?>>();

        var compactedList = compacted["list"].Should().BeOfType<List<object?>>().Which;
        compactedList.Should().HaveCount(4);
        compactedList[0].Should().BeSameAs(nestedObjectDict);
        compactedList[1].Should().BeSameAs(nestedStringDict);
        compactedList[2].Should().BeSameAs(nestedList);
        compactedList[3].Should().BeOfType<Dictionary<object, object?>>();
    }

    [Fact]
    public void ShouldWalkNestedObjectStringAndListValuesForCompactStringDictionary()
    {
        var nestedObj = new Dictionary<object, object?> { ["x"] = 1 };
        var nestedStr = new Dictionary<string, object?> { ["y"] = 2 };
        var nestedList = new List<object?> { new Dictionary<string, object?> { ["z"] = 3 } };

        var root = new Dictionary<object, object?>
        {
            ["map"] = new Dictionary<string, object?>
            {
                ["obj"] = nestedObj,
                ["str"] = nestedStr,
                ["list"] = nestedList
            }
        };

        var compacted = Utils.Compact(root);
        var map = compacted["map"].Should().BeOfType<Dictionary<string, object?>>().Which;

        map["obj"].Should().BeSameAs(nestedObj);
        map["str"].Should().BeSameAs(nestedStr);
        map["list"].Should().BeSameAs(nestedList);
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_ReusesVisitedNodesInLists()
    {
        IDictionary shared = new Hashtable { ["v"] = 1 };
        IList list = new ArrayList { shared, shared };
        IDictionary root = new Hashtable { ["list"] = list };

        var result = Utils.ToStringKeyDeepNonRecursive(root);
        var convertedList = result["list"].Should().BeOfType<List<object?>>().Which;
        convertedList[0].Should().BeSameAs(convertedList[1]);
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_ReusesListsReferencedMultipleTimes()
    {
        IList shared = new ArrayList { 1 };
        IDictionary root = new Hashtable { ["a"] = shared, ["b"] = shared };

        var result = Utils.ToStringKeyDeepNonRecursive(root);
        var first = result["a"].Should().BeOfType<List<object?>>().Which;
        var second = result["b"].Should().BeOfType<List<object?>>().Which;
        second.Should().BeSameAs(first);
    }

    [Fact]
    public void ToStringKeyDeepNonRecursive_SupportsSelfReferentialLists()
    {
        var inner = new ArrayList();
        inner.Add(inner);
        IDictionary root = new Hashtable { ["loop"] = inner };

        var result = Utils.ToStringKeyDeepNonRecursive(root);
        var convertedList = result["loop"].Should().BeOfType<List<object?>>().Which;
        convertedList[0].Should().BeSameAs(convertedList);
    }
}
