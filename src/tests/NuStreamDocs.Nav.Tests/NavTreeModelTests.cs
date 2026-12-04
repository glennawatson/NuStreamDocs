// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Checks navigation tree construction and ordering boundaries.</summary>
public class NavTreeModelTests
{
    /// <summary>Shared source path to test a page and section with the same name.</summary>
    private const string SharedPath = "guide";

    /// <summary>A flat tree always has a root and only resolves active nodes from its own page or section paths.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FlatTreeRequiresRootAndMatchesActiveKind()
    {
        NavNode leaf = new("Page", SharedPath, false, []);
        NavNode section = new("Section", SharedPath, true, [leaf]);
        NavNode root = new([], default, true, [section]);
        NavNode unrelated = new("Missing", "missing.md", false, []);

        var (tree, leafIndex) = NavTreeFlattener.FlattenWithActive(root, leaf);
        var (_, missingIndex) = NavTreeFlattener.FlattenWithActive(root, unrelated);
        var (_, unsetIndex) = NavTreeFlattener.FlattenWithActive(root, null);
        const int expectedLeafIndex = 2;
        await Assert.That(leafIndex).IsEqualTo(expectedLeafIndex);
        await Assert.That(tree.Nodes[leafIndex].ParentIndex).IsEqualTo(1);
        await Assert.That(missingIndex).IsEqualTo(-1);
        await Assert.That(unsetIndex).IsEqualTo(-1);
        await Assert.That(static () => new NavTree([])).Throws<ArgumentException>();
    }

    /// <summary>Comparers sort explicit order first, then names or titles, and handle missing entries on either side.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ComparersHonorExplicitOrderAndSortKeys()
    {
        const int explicitOrder = 5;
        FilePath first = "a.md";
        FilePath last = "z.md";
        NavNode firstName = new("Zebra", first, false, []);
        NavNode firstTitle = new("Apple", last, false, []);
        NavNode ordered = new("Zebra", last, false, []) { Order = explicitOrder };
        NavNode sameName = new("zebra", "A.MD", false, []);

        var byName = NavNodeFileNameComparer.Instance;
        var byTitle = NavNodeTitleComparer.Instance;
        await Assert.That(byName.Compare(null, firstName)).IsLessThan(0);
        await Assert.That(byName.Compare(firstName, null)).IsGreaterThan(0);
        await Assert.That(byName.Compare(ordered, firstName)).IsLessThan(0);
        await Assert.That(byName.Compare(firstName, firstTitle)).IsLessThan(0);
        await Assert.That(byName.Compare(firstName, sameName)).IsEqualTo(0);
        await Assert.That(byTitle.Compare(null, firstName)).IsLessThan(0);
        await Assert.That(byTitle.Compare(firstName, null)).IsGreaterThan(0);
        await Assert.That(byTitle.Compare(ordered, firstTitle)).IsLessThan(0);
        await Assert.That(byTitle.Compare(firstTitle, firstName)).IsLessThan(0);
        await Assert.That(byTitle.Compare(firstName, sameName)).IsEqualTo(0);
        await Assert.That(byTitle.Compare(firstName, firstName)).IsEqualTo(0);
    }
}
