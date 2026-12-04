// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Tests nav-relative paths for the supported input shapes.</summary>
public class NavPathHelperTests
{
    /// <summary>Same or unset locations produce an empty relative path.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EquivalentLocationsHaveEmptyRelativePaths()
    {
        using var fixture = TempDocsTree.Create();
        DirectoryPath root = fixture.Root;
        FilePath sameFile = fixture.Root;
        var sameDirectory = NavPathHelper.ToForwardSlashRelative(root, root);
        var blankDirectory = NavPathHelper.ToForwardSlashRelative(default, default(DirectoryPath));
        var blankFile = NavPathHelper.ToForwardSlashRelative(default, default(FilePath));
        await Assert.That(NavPathHelper.ToForwardSlashRelative(root, sameFile).IsEmpty).IsTrue();
        await Assert.That(sameDirectory.IsEmpty).IsTrue();
        await Assert.That(blankDirectory.IsEmpty).IsTrue();
        await Assert.That(blankFile.IsEmpty).IsTrue();
    }

    /// <summary>Paths within the root lose the shared prefix and normalize either slash style.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DescendantsNormalizeBothSlashStyles()
    {
        using var fixture = TempDocsTree.Create();
        DirectoryPath rootWithSlash = $"{fixture.Root}/";
        DirectoryPath rootWithBackslash = $"{fixture.Root}\\";
        FilePath leaf = $"{fixture.Root}\\guide\\intro.md";
        var section = rootWithSlash / "guide";
        await Assert.That(NavPathHelper.ToForwardSlashRelative(rootWithBackslash, leaf).Value).IsEqualTo("guide/intro.md");
        await Assert.That(NavPathHelper.ToForwardSlashRelative(rootWithSlash, section).Value).IsEqualTo("guide");
    }

    /// <summary>Parent and sibling paths are relative without mistaking a shared prefix for a directory boundary.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AncestorsAndSiblingPathsUseTheirTrueRelationship()
    {
        using var fixture = TempDocsTree.Create();
        DirectoryPath parent = fixture.Root;
        var docs = parent / "docs";
        var sharedPrefix = (parent / "docs-other").File("page.md");
        var otherPrefix = (parent / "media").File("page.md");
        await Assert.That(NavPathHelper.ToForwardSlashRelative(docs, parent).Value).IsEqualTo("..");
        await Assert.That(NavPathHelper.ToForwardSlashRelative(docs, sharedPrefix).Value).IsEqualTo("../docs-other/page.md");
        await Assert.That(NavPathHelper.ToForwardSlashRelative(docs, otherPrefix).Value).IsEqualTo("../media/page.md");
    }

    /// <summary>A relative file requires a nonempty base directory.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RelativePathRequiresBaseDirectory()
    {
        FilePath leaf = "guide.md";
        await Assert.That(() => NavPathHelper.ToForwardSlashRelative(default, leaf)).Throws<ArgumentException>();
    }
}
