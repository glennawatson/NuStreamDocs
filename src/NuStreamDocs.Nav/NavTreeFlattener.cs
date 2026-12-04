// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;

namespace NuStreamDocs.Nav;

/// <summary>Converts a build-time <see cref="NavNode"/> graph into the flat BFS-ordered <see cref="NavTree"/> consumed by the renderer.</summary>
internal static class NavTreeFlattener
{
    /// <summary>Flattens the build-time tree rooted at <paramref name="root"/> into a <see cref="NavTree"/>.</summary>
    /// <param name="root">Build-time root node.</param>
    /// <returns>Flat nav tree; root sits at index <c>0</c>.</returns>
    internal static NavTree Flatten(NavNode root)
    {
        var count = 0;
        CountVisit(root, ref count);
        var nodes = new NavTreeNode[count];
        var pending = ArrayPool<NavNode>.Shared.Rent(count);
        try
        {
            FillNodes(root, nodes, pending);
            return new(nodes);
        }
        finally
        {
            ArrayPool<NavNode>.Shared.Return(pending, clearArray: true);
        }
    }

    /// <summary>Flattens <paramref name="root"/> and resolves <paramref name="active"/>'s position in the flat tree in one pass.</summary>
    /// <param name="root">Build-time root node.</param>
    /// <param name="active">Build-time active node, or null when no page is active.</param>
    /// <returns>The flat tree and the active node's index (<c>-1</c> when <paramref name="active"/> is null or absent).</returns>
    internal static (NavTree Tree, int ActiveIndex) FlattenWithActive(NavNode root, NavNode? active)
    {
        var tree = Flatten(root);
        if (active is null)
        {
            return (tree, -1);
        }

        var nodes = tree.Nodes;
        for (var i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].RelativePath.Value == active.RelativePath.Value
                && nodes[i].IsSection == active.IsSection)
            {
                return (tree, i);
            }
        }

        return (tree, -1);
    }

    /// <summary>Builds a flat slot from a build-time node; child range is patched later in BFS.</summary>
    /// <param name="node">Build-time node.</param>
    /// <param name="parentIndex">Parent slot index, or <c>-1</c> for the root.</param>
    /// <returns>Populated slot with no child-range yet.</returns>
    private static NavTreeNode BuildSlot(NavNode node, int parentIndex) =>
        new(
            node.Title,
            node.RelativePath,
            node.RelativeUrlBytes,
            node.IndexUrlBytes,
            parentIndex,
            -1,
            0,
            node.IsSection);

    /// <summary>Counts the nodes needed for the flat tree.</summary>
    /// <param name="node">Current build-time node.</param>
    /// <param name="count">Accumulator.</param>
    private static void CountVisit(NavNode node, ref int count)
    {
        count++;
        var children = node.Children;
        for (var i = 0; i < children.Length; i++)
        {
            CountVisit(children[i], ref count);
        }
    }

    /// <summary>Fills the slots in breadth-first order, with each parent's children contiguous.</summary>
    /// <param name="root">Root of the build-time tree.</param>
    /// <param name="nodes">Exactly sized destination slots.</param>
    /// <param name="pending">Source nodes at the same indexes as their destination slots.</param>
    private static void FillNodes(NavNode root, NavTreeNode[] nodes, NavNode[] pending)
    {
        pending[0] = root;
        nodes[0] = BuildSlot(root, -1);
        var next = 1;
        for (var index = 0; index < nodes.Length; index++)
        {
            var children = pending[index].Children;
            if (children.Length is 0)
            {
                continue;
            }

            nodes[index] = nodes[index] with { FirstChildIndex = next, ChildCount = children.Length };
            for (var i = 0; i < children.Length; i++)
            {
                var child = children[i];
                nodes[next] = BuildSlot(child, index);
                pending[next] = child;
                next++;
            }
        }
    }
}
