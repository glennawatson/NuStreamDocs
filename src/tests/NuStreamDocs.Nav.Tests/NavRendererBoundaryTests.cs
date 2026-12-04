// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Checks navigation markup for empty, deep, and index-free structures.</summary>
public class NavRendererBoundaryTests
{
    /// <summary>Marker for an active tab.</summary>
    private const string ActiveTab = "md-tabs__item--active";

    /// <summary>Top-level readme page, which should not get its own tab.</summary>
    private const string ReadmePage = "README.md";

    /// <summary>An optional home tab replaces a root landing page, without becoming active for ordinary pages.</summary>
    /// <param name="startPath">Source path of the home page.</param>
    /// <param name="homeActive">Whether the home page is the current page.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ReadmePage, true)]
    [Arguments("index.md", false)]
    [Arguments(ReadmePage, false)]
    public async Task HomeTabTakesOverRootLandingPage(string startPath, bool homeActive)
    {
        NavNode home = new("Landing", startPath, false, [], true);
        NavNode article = new("Article", "article.md", false, [], true);
        NavNode root = new([], default, true, [home, article], true);
        var (tree, active) = NavTreeFlattener.FlattenWithActive(root, homeActive ? home : article);
        ArrayBufferWriter<byte> writer = new();
        NavRenderer.RenderTabs(tree, active, writer, true, "Start here"u8);

        var markup = Encoding.UTF8.GetString(writer.WrittenSpan);
        const string link = "href=\"/\">Start here";
        await Assert.That(markup).Contains(link);
        await Assert.That(markup).DoesNotContain(">Landing<");
        var homeTag = markup.AsSpan(0, markup.IndexOf(link, StringComparison.Ordinal));
        await Assert.That(homeTag.Contains(ActiveTab, StringComparison.Ordinal)).IsEqualTo(homeActive);
    }

    /// <summary>Empty trees render no sidebar items.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyTreeSuppressesSidebarList()
    {
        var tree = NavTreeFlattener.Flatten(new([], default, true, []));
        ArrayBufferWriter<byte> writer = new();
        NavRenderer.RenderSidebarFull(tree, -1, writer);
        await Assert.That(writer.WrittenCount).IsEqualTo(0);
    }

    /// <summary>A group with no destination remains a label and only shows a chevron when its contents are collapsed.</summary>
    /// <param name="active">Whether the group is on the active path.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UnlinkedGroupUsesLabelInsteadOfAnchor(bool active)
    {
        NavNode inner = new("Empty subheading", default, true, []);
        NavNode parent = new("Unlinked group", default, true, [inner]);
        NavNode root = new([], default, true, [parent]);
        var tree = NavTreeFlattener.Flatten(root);
        var selectedIndex = active ? tree.Nodes[NavTree.RootIndex].FirstChildIndex : -1;
        ArrayBufferWriter<byte> writer = new();
        NavRenderer.RenderSidebarPruned(tree, selectedIndex, writer);
        NavRenderer.RenderTabs(tree, selectedIndex, writer);

        var markup = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(markup).Contains("<span class=\"md-tabs__link\">Unlinked group</span>");
        await Assert.That(markup).DoesNotContain("href=");
        await Assert.That(markup.Contains("Empty subheading", StringComparison.Ordinal)).IsEqualTo(active);
        await Assert.That(markup).Contains("md-nav__icon");
    }

    /// <summary>A section uses the first reachable landing page in its descendants, skipping empty groups.</summary>
    /// <param name="indexed">Whether the descendant uses an explicit landing page instead of a leaf.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UnindexedGroupFindsFirstDescendantDestination(bool indexed)
    {
        const string leafPath = "guide/start.md";
        NavNode empty = new("Empty", default, true, []);
        NavNode leaf = new("Start", leafPath, false, []);
        var nested = indexed ? new NavNode("Nested", default, true, [], leafPath) : new("Nested", default, true, [leaf]);
        NavNode group = new("Guide", default, true, [empty, nested]);
        var tree = NavTreeFlattener.Flatten(new([], default, true, [group]));
        ArrayBufferWriter<byte> writer = new();
        NavRenderer.RenderPruned(tree, -1, writer);

        var markup = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(markup).Contains("href=\"/guide/start.html\"");
        await Assert.That(markup).DoesNotContain(">Nested<");
    }

    /// <summary>Section roots receive a trailing slash exactly once when no descendant can supply an href.</summary>
    /// <param name="path">Source path of an empty section.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("reference")]
    [Arguments("reference/")]
    public async Task IndexedUrlFallbackDoesNotDuplicateSlash(string path)
    {
        NavNode section = new("Reference", path, true, []);
        var tree = NavTreeFlattener.Flatten(new([], default, true, [section]));
        ArrayBufferWriter<byte> writer = new();
        NavRenderer.RenderFull(tree, -1, writer);
        NavRenderer.RenderTabs(tree, -1, writer);
        var markup = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(markup).Contains("href=\"/reference/\"");
        await Assert.That(markup).DoesNotContain("href=\"/reference//");
    }

    /// <summary>A section tab prefers its authored landing page over its folder URL.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IndexedSectionTabUsesLandingPage()
    {
        NavNode section = new("Reference", "reference", true, [], "reference/start.md");
        var tree = NavTreeFlattener.Flatten(new([], default, true, [section]));
        ArrayBufferWriter<byte> writer = new();
        NavRenderer.RenderTabs(tree, -1, writer);
        var markup = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(markup).Contains("href=\"/reference/start.html\"");
    }

    /// <summary>A deep active branch stays visible in the pruned sidebar.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DeepActiveBranchRemainsVisible()
    {
        const int levels = 15;
        NavNode leaf = new("Deep page", "guides/deep.md", false, []);
        var current = leaf;
        for (var level = 0; level < levels; level++)
        {
            current = new($"Section {level}", $"guides/section-{level}", true, [current]);
        }

        var (tree, active) = NavTreeFlattener.FlattenWithActive(new([], default, true, [current]), leaf);
        ArrayBufferWriter<byte> writer = new();
        NavRenderer.RenderSidebarPruned(tree, active, writer);
        var markup = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(markup).Contains("aria-current=\"page\" href=\"/guides/deep.html\"");
        await Assert.That(markup).Contains("Section 14");
        await Assert.That(markup).DoesNotContain("md-nav__item--pruned");
    }
}
