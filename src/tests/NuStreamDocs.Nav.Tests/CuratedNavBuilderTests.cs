// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;

namespace NuStreamDocs.Nav.Tests;

/// <summary>End-to-end tests for the curated-nav builder integration with <c>NavPlugin</c>.</summary>
public class CuratedNavBuilderTests
{
    /// <summary>The IndexFile fixture value.</summary>
    private const string IndexFile = "index.md";

    /// <summary>The GuideFile fixture value.</summary>
    private const string GuideFile = "guide.md";

    /// <summary>The GuideMarkdown fixture value.</summary>
    private const string GuideMarkdown = "# Guide";

    /// <summary>The GuideTitle fixture value.</summary>
    private const string GuideTitle = "Guide";

    /// <summary>A default entry has no children or path and is skipped even inside a section.</summary>
    /// <returns>The record and navigation tree checks.</returns>
    [Test]
    public async Task DefaultEntryIsPrintableAndSkipped()
    {
        NavEntry empty = default;
        var leaf = empty with { Path = "https://example.test/guide"u8.ToArray() };
        var section = empty with { Children = [empty, leaf] };
        using var fixture = TempDocsTree.Create();
        var root = CuratedNavBuilder.Build(fixture.Root, [empty, section]);

        await Assert.That(empty.IsSection).IsFalse();
        await Assert.That(empty.ToString()).Contains("IsSection = False");
        await Assert.That(root.Children).HasSingleItem();
        await Assert.That(root.Children[0].Children).HasSingleItem();
        await Assert.That(root.Children[0].Children[0].IsSection).IsFalse();
    }

    /// <summary>Curated entries fed via <see cref="NavOptions.CuratedEntries"/> drive the rendered tree instead of the directory walk.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CuratedEntriesDriveRenderedTree()
    {
        const int ExpectedCount = 2;
        using var fixture = TempDocsTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, IndexFile), "# Home");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, GuideFile), GuideMarkdown);
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "extra.md"), "# Extra");

        NavEntry[] entries =
        [
            NavEntryFactory.Leaf("Home", IndexFile),
            NavEntryFactory.Leaf(GuideTitle, GuideFile)
        ];
        var options = NavOptions.Default.WithCuratedEntries(entries);
        NavPlugin plugin = new(options);

        await new DocBuilder()
            .WithInput(fixture.Root)
            .WithOutput(fixture.Output)
            .UsePlugin(plugin)
            .BuildAsync();

        var root = (NavNode)plugin.Root!;
        await Assert.That(root.Children.Length).IsEqualTo(ExpectedCount);
        await Assert.That(Encoding.UTF8.GetString(root.Children[0].Title)).IsEqualTo("Home");
        await Assert.That(Encoding.UTF8.GetString(root.Children[1].Title)).IsEqualTo(GuideTitle);
    }

    /// <summary>An empty curated list falls back to the auto-discovery walker.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyCuratedListFallsBackToAutoDiscovery()
    {
        const int ExpectedCount = 3;
        using var fixture = TempDocsTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, IndexFile), "# Home");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, GuideFile), GuideMarkdown);
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "extra.md"), "# Extra");

        NavPlugin plugin = new(NavOptions.Default);
        await new DocBuilder()
            .WithInput(fixture.Root)
            .WithOutput(fixture.Output)
            .UsePlugin(plugin)
            .BuildAsync();

        var root = (NavNode)plugin.Root!;

        // Auto-discovery picks up every top-level .md file (3 here).
        await Assert.That(root.Children.Length).IsEqualTo(ExpectedCount);
    }

    /// <summary>Curated entries honor directory-style served URLs.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CuratedEntriesHonorDirectoryUrls()
    {
        using var fixture = TempDocsTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, GuideFile), GuideMarkdown);

        var root = CuratedNavBuilder.Build(
            fixture.Root,
            [NavEntryFactory.Leaf(GuideTitle, GuideFile)],
            true);

        await Assert.That(Encoding.UTF8.GetString(root.Children[0].RelativeUrlBytes)).IsEqualTo("guide/");
    }

    /// <summary>Unchecked entries with no path are omitted without dropping valid siblings or their parents.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CuratedSectionsSkipMalformedEntries()
    {
        using var fixture = TempDocsTree.Create();
        NavEntry malformed = new([], [], []);
        NavEntry untitled = new([], [], [NavEntryFactory.Leaf("Intro"u8, "guide/intro.md"u8)]);
        var indexed = NavEntryFactory.SectionWithIndex("Guide", "guide/index.md", [malformed, untitled]);
        var root = CuratedNavBuilder.Build(fixture.Root, [malformed, indexed], NullLogger.Instance);

        await Assert.That(root.Children.Length).IsEqualTo(1);
        var section = root.Children[0];
        await Assert.That(section.Children.Length).IsEqualTo(1);
        var group = section.Children[0];
        await Assert.That(group.Children.Length).IsEqualTo(1);
        var leaf = group.Children[0];
        await Assert.That(section.Parent).IsSameReferenceAs(root);
        await Assert.That(Encoding.UTF8.GetString(section.IndexUrlBytes)).IsEqualTo("guide/index.html");
        await Assert.That(group.Parent).IsSameReferenceAs(section);
        await Assert.That(group.Title).IsEmpty();
        await Assert.That(group.IndexPath.IsEmpty).IsTrue();
        await Assert.That(leaf.Parent).IsSameReferenceAs(group);
        await Assert.That(leaf.RelativePath.Value).IsEqualTo("guide/intro.md");
    }

    /// <summary>Untitled entries use valid front matter when present or fall back to the filename stem.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UntitledCuratedEntriesUseFrontMatterOrFileStem()
    {
        using var fixture = TempDocsTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "guide.MD"), "---\ntitle: Guide from front matter\n---\n", CancellationToken.None);
        var root = CuratedNavBuilder.Build(
            fixture.Root,
            [
                NavEntryFactory.Leaf(""u8, "guide.MD"u8),
                NavEntryFactory.Leaf(""u8, "missing.md"u8),
                NavEntryFactory.Leaf(""u8, "bundle.txt"u8),
                NavEntryFactory.Leaf(""u8, "a"u8),
                NavEntryFactory.Leaf(""u8, "http://example.test/external.md"u8),
                NavEntryFactory.Leaf(""u8, "https://example.test/remote.md"u8)
            ]);

        var titles = Array.ConvertAll(root.Children, static child => Encoding.UTF8.GetString(child.Title));
        await Assert.That(string.Join('|', titles)).IsEqualTo("Guide from front matter|missing|bundle|a|external|remote");
    }

    /// <summary>An absolute web URL remains external in tabs and sidebar links regardless of local URL settings.</summary>
    /// <param name="useDirectoryUrls">Whether local documents use directory or file URLs.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CuratedAbsoluteLinksKeepTheirOriginalUrls(bool useDirectoryUrls)
    {
        using var fixture = TempDocsTree.Create();
        var root = CuratedNavBuilder.Build(
            fixture.Root,
            [
                NavEntryFactory.Leaf("Source", "HTTPS://example.test/reference.md"),
                NavEntryFactory.Leaf("Search", "http://example.test/search?a=1&b=2"),
                NavEntryFactory.Leaf(GuideTitle, GuideFile)
            ],
            useDirectoryUrls);
        var tree = NavTreeFlattener.Flatten(root);
        ArrayBufferWriter<byte> writer = new();
        NavRenderer.RenderFull(tree, -1, writer);
        NavRenderer.RenderTabs(tree, -1, writer);

        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        var localHref = useDirectoryUrls ? "/guide/" : "/guide.html";
        await Assert.That(html).Contains("href=\"HTTPS://example.test/reference.md\"");
        await Assert.That(html).Contains("href=\"http://example.test/search?a=1&amp;b=2\"");
        await Assert.That(html).Contains($"href=\"{localHref}\"");
        await Assert.That(html).DoesNotContain("href=\"/HTTP");
        await Assert.That(html).DoesNotContain("href=\"/http");
    }
}
