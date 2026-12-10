#if NETSTANDARD2_0
using System;
#endif
using System.Runtime.CompilerServices;

namespace QsNet.Internal;

/// <summary>
///     A (target, source) pair compared by reference, for the merge cycle guard (Decision D6).
/// </summary>
internal readonly struct ContainerPair : IEquatable<ContainerPair>
{
    private readonly object _target;
    private readonly object _source;

    public ContainerPair(object target, object source)
    {
        _target = target;
        _source = source;
    }

    public bool Equals(ContainerPair other) =>
        ReferenceEquals(_target, other._target) && ReferenceEquals(_source, other._source);

    public override bool Equals(object? obj) => obj is ContainerPair other && Equals(other);

    public override int GetHashCode() =>
        unchecked(RuntimeHelpers.GetHashCode(_target) * 31 + RuntimeHelpers.GetHashCode(_source));
}
