// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Tests for the <c>INavNeighboursProvider</c> implementation on <c>NavPlugin</c>.</summary>
public class NavNeighboursTests
{
    /// <summary>The AlphaDirectory fixture value.</summary>
    private const string AlphaDirectory = "alpha";

    /// <summary>The GuideDirectory fixture value.</summary>
    private const string GuideDirectory = "guide";

    /// <summary>Discovered curated sections keep global neighbours across boundaries and section neighbours within them.</summary>
    /// <param name="cancellationToken">Cancels the generated builds.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedSectionBoundariesMatchTheRenderedActivePage(CancellationToken cancellationToken)
    {
        const int Samples = 24;
        const int MaxLength = 16;
        return Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxLength], Gen.Bool, Gen.Bool).SampleAsync(
            async (name, breakBefore, pretty) =>
            {
                using var fixture = TempDocsTree.Create();
                var first = $"one-{name}.md";
                var current = $"two-{name}.md";
                var last = $"three-{name}.md";
                var left = NavEntryFactory.Leaf("One", first);
                var middle = NavEntryFactory.Leaf("Two", current);
                var right = NavEntryFactory.Leaf("Three", last);
                var sectionOne = NavEntryFactory.Section("First", breakBefore ? [left] : [left, middle]);
                var sectionTwo = NavEntryFactory.Section("Last", breakBefore ? [middle, right] : [right]);
                foreach (var page in new[] { first, current, last })
                {
                    await File.WriteAllTextAsync(Path.Combine(fixture.Root, page), "# Title", cancellationToken);
                }

                var plugin = new NavPlugin(NavOptions.Default.WithCuratedEntries([sectionOne, sectionTwo]) with { UseDirectoryUrls = pretty });
                await new DocBuilder().WithInput(fixture.Root).WithOutput(fixture.Output).UseDirectoryUrls(pretty).UsePlugin(plugin).BuildAsync(cancellationToken);
                var global = plugin.GetNeighbours(current);
                var section = plugin.GetSectionNeighbours(current);
                ArrayBufferWriter<byte> markup = new();
                plugin.PostRender(new(current, default, NavPlugin.NavMarker, markup));
                var route = pretty ? $"/two-{name}/" : $"/two-{name}.html";
                return global.PreviousPath.Value == first && global.NextPath.Value == last
                    && (breakBefore ? section.PreviousPath.IsEmpty && section.NextPath.Value == last : section.PreviousPath.Value == first && section.NextPath.IsEmpty)
                    && Encoding.UTF8.GetString(markup.WrittenSpan).Contains($"aria-current=\"page\" href=\"{route}\"", StringComparison.Ordinal);
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>Across two sibling sections, GetNeighbours crosses section boundaries.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GetNeighboursCrossesSectionBoundary()
    {
        using var fixture = TempDocsTree.Create();
        _ = Directory.CreateDirectory(Path.Combine(fixture.Root, AlphaDirectory));
        _ = Directory.CreateDirectory(Path.Combine(fixture.Root, "beta"));
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, AlphaDirectory, "a.md"), "a");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, AlphaDirectory, "b.md"), "b");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "beta", "c.md"), "c");

        NavPlugin plugin = new(NavOptions.Default with { Indexes = false });
        await new DocBuilder().WithInput(fixture.Root).WithOutput(fixture.Output).UsePlugin(plugin).BuildAsync();

        var neighbours = plugin.GetNeighbours("alpha/b.md");
        await Assert.That(neighbours.PreviousPath).IsEqualTo("alpha/a.md");
        await Assert.That(neighbours.NextPath).IsEqualTo("beta/c.md");
    }

    /// <summary>GetSectionNeighbours stops at section boundaries.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GetSectionNeighboursStaysWithinSection()
    {
        using var fixture = TempDocsTree.Create();
        _ = Directory.CreateDirectory(Path.Combine(fixture.Root, AlphaDirectory));
        _ = Directory.CreateDirectory(Path.Combine(fixture.Root, "beta"));
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, AlphaDirectory, "a.md"), "a");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, AlphaDirectory, "b.md"), "b");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "beta", "c.md"), "c");

        NavPlugin plugin = new(NavOptions.Default with { Indexes = false });
        await new DocBuilder().WithInput(fixture.Root).WithOutput(fixture.Output).UsePlugin(plugin).BuildAsync();

        INavNeighboursProvider provider = plugin;
        var neighbours = provider.GetSectionNeighbours("alpha/b.md");
        await Assert.That(neighbours.PreviousPath).IsEqualTo("alpha/a.md");
        await Assert.That(neighbours.NextPath.IsEmpty).IsTrue();
    }

    /// <summary>An unknown path returns <c>NavNeighbours.None</c>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UnknownPathReturnsNone()
    {
        using var fixture = TempDocsTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "only.md"), "only");

        NavPlugin plugin = new();
        await new DocBuilder().WithInput(fixture.Root).WithOutput(fixture.Output).UsePlugin(plugin).BuildAsync();

        var neighbours = plugin.GetNeighbours("not-in-tree.md");
        await Assert.That(neighbours).IsEqualTo(NavNeighbours.None);
    }

    /// <summary>Navigation.indexes promotes <c>index.md</c> so the section's landing leaf appears in the linear order.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PromotedIndexAppearsInLinearOrder()
    {
        using var fixture = TempDocsTree.Create();
        _ = Directory.CreateDirectory(Path.Combine(fixture.Root, GuideDirectory));
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, GuideDirectory, "index.md"), "intro");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, GuideDirectory, "next.md"), "next");

        NavPlugin plugin = new(NavOptions.Default with { Indexes = true });
        await new DocBuilder().WithInput(fixture.Root).WithOutput(fixture.Output).UsePlugin(plugin).BuildAsync();

        var neighbours = plugin.GetNeighbours("guide/next.md");
        await Assert.That(neighbours.PreviousPath).IsEqualTo("guide/index.md");
    }

    /// <summary>Root and unknown pages have no neighbors, and singleton sections stay isolated.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RootAndSingletonSectionHaveNoSectionNeighbours()
    {
        const string home = "index.md";
        const string single = "guide/only.md";
        using var fixture = TempDocsTree.Create();
        var curated = NavOptions.Default.WithCuratedEntries(
            [
                NavEntryFactory.Leaf("Home", home),
                NavEntryFactory.Section("Guide", [NavEntryFactory.Leaf("Only", single)])
            ]);
        NavPlugin plugin = new(curated);
        await plugin.DiscoverAsync(new(fixture.Root, fixture.Output, [], new()), CancellationToken.None);

        await Assert.That(plugin.GetNeighbours(home)).IsEqualTo(NavNeighbours.None);
        await Assert.That(plugin.GetSectionNeighbours(home)).IsEqualTo(NavNeighbours.None);
        await Assert.That(plugin.GetSectionNeighbours("missing.md")).IsEqualTo(NavNeighbours.None);
        await Assert.That(plugin.GetSectionNeighbours(single)).IsEqualTo(NavNeighbours.None);
        await Assert.That(plugin.GetNeighbours(single).PreviousPath.Value).IsEqualTo(home);
        await Assert.That(plugin.GetNeighbours(home).NextPath.IsEmpty).IsTrue();
    }

    /// <summary>Long and non-Markdown curated paths support active lookups without truncation or file extension changes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LongCuratedPathsStayActive()
    {
        const int nameLength = 120;
        const string ordinaryPath = "article.md";
        var longName = new string('é', nameLength);
        var download = $"{longName}.pdf";
        using var fixture = TempDocsTree.Create();
        var options = NavOptions.Default.WithCuratedEntries(
            [
                NavEntryFactory.Leaf("Download", download),
                NavEntryFactory.Leaf("Article", ordinaryPath)
            ]);
        NavPlugin plugin = new(options with { UseDirectoryUrls = true });
        await plugin.DiscoverAsync(new(fixture.Root, fixture.Output, [], new()), CancellationToken.None);

        ArrayBufferWriter<byte> writer = new();
        plugin.PostRender(new(download, default, NavPlugin.NavMarker, writer));
        var markup = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(markup).Contains($"aria-current=\"page\" href=\"/{download}\"");
        writer.ResetWrittenCount();
        plugin.PostRender(new(ordinaryPath, default, NavPlugin.NavMarker, writer));
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).Contains("aria-current=\"page\" href=\"/article/\"");
        var neighbours = plugin.GetNeighbours(download);
        await Assert.That(neighbours.PreviousPath.IsEmpty).IsTrue();
        await Assert.That(neighbours.NextPath.Value).IsEqualTo(ordinaryPath);
    }
}
