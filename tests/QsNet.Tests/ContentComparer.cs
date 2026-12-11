using System;
using System.Collections;
using System.Collections.Generic;

namespace QsNet.Tests;

/// <summary>
///     A set comparer that reads its members' contents: a map by its <c>"id"</c> entry, which it requires, and any
///     other collection by its size. It shows whether a member was added to a set before it was populated.
/// </summary>
internal sealed class ContentComparer : IEqualityComparer<object?>
{
    public new bool Equals(object? x, object? y) => object.Equals(KeyOf(x), KeyOf(y));

    public int GetHashCode(object? obj) => KeyOf(obj)?.GetHashCode() ?? 0;

    private static object? KeyOf(object? value) => value switch
    {
        IDictionary map => map.Contains("id")
            ? map["id"]
            : throw new InvalidOperationException("A map was hashed before it was populated."),
        ICollection<object?> collection => collection.Count,
        _ => value
    };
}
