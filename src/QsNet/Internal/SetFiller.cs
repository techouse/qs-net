#if NETSTANDARD2_0
using System.Collections.Generic;
#endif
using System;
using System.Collections;

namespace QsNet.Internal;

/// <summary>
///     Fills the sets a copying walk created, once the walk has populated every other copy. A set's comparer hashes
///     a member when it is added and may read its contents, so each set is filled after every set reachable from
///     its members, through maps and lists too. Members that lead back to a set still being filled (a cycle) are
///     added as they are.
/// </summary>
internal static class SetFiller
{
    /// <param name="fills">Each set with the members to add to it, in any order. Cleared when done.</param>
    /// <param name="isOwned">Whether a container was created by the walk; only those are walked to find nested sets.</param>
    /// <param name="budget">The merge limit of the decode, which counts what a comparer may read.</param>
    public static void Fill(
        List<(HashSet<object?> Target, List<object?> Members)> fills,
        Func<object, bool> isOwned,
        MergeBudget? budget = null
    )
    {
        if (fills.Count == 0)
            return;

        var pending = new Dictionary<object, List<object?>>(ReferenceEqualityComparer.Instance);
        foreach (var (target, members) in fills)
            pending[target] = members;

        var walk = new Walk(pending, isOwned, budget);
        foreach (var (target, _) in fills)
            walk.From(target);

        fills.Clear();
    }

    private sealed class Walk(
        Dictionary<object, List<object?>> pending,
        Func<object, bool> isOwned,
        MergeBudget? budget)
    {
        private readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);
        private readonly Stack<(object Node, IEnumerator Children)> _stack = new();

        public void From(object root)
        {
            Enter(root);
            while (_stack.Count > 0)
            {
                var (node, children) = _stack.Peek();
                if (children.MoveNext())
                {
                    if (children.Current is { } child && isOwned(child))
                        Enter(child);
                    continue;
                }

                _stack.Pop();
                // Post-order: every set reachable from this node is filled by now.
                if (pending.TryGetValue(node, out var members))
                {
                    var set = (HashSet<object?>)node;
                    budget?.Hashing(set.Comparer, members);
                    foreach (var member in members)
                        set.Add(member);
                }
            }
        }

        private void Enter(object node)
        {
            if (_seen.Add(node))
                _stack.Push((node, ChildrenOf(node)));
        }

        // Every container a walk creates is a map, a list or a set.
        private IEnumerator ChildrenOf(object node) => node switch
        {
            _ when pending.TryGetValue(node, out var members) => members.GetEnumerator(),
            IDictionary map => map.Values.GetEnumerator(),
            _ => ((IEnumerable)node).GetEnumerator()
        };
    }
}
