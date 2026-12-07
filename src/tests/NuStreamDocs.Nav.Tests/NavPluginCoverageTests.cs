// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Tests navigation discovery, marker substitution, and optional state.</summary>
public class NavPluginCoverageTests
{
    /// <summary>Page path with no discovered navigation entry.</summary>
    private const string UnknownPage = "unknown.md";

    /// <summary>Cancelled refresh preserves the previous tree, and a later successful refresh publishes every changed title.</summary>
    /// <param name="cancellationToken">Cancels reads and writes outside the intentional cancellation.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedCancelledRefreshRetainsTheLastPublishedTree(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaximumPages = 9;
        await Gen.Int[1, MaximumPages].SampleAsync(
            async count =>
            {
                using var fixture = TempDocsTree.Create();
                var plugin = new NavPlugin();
                BuildDiscoverContext context = new(fixture.Root, fixture.Output, [], new());
                for (var i = 0; i < count; i++)
                {
                    await File.WriteAllTextAsync(Path.Combine(fixture.Root, $"page{i}.md"), $"# Initial {i}", cancellationToken);
                }

                await plugin.DiscoverAsync(context, cancellationToken);
                var initial = plugin.GetRoot();
                for (var i = 0; i < count; i++)
                {
                    await File.WriteAllTextAsync(Path.Combine(fixture.Root, $"page{i}.md"), $"# Changed title {i}", cancellationToken);
                }

                await Assert.That(() => plugin.DiscoverAsync(context, new(true)).AsTask()).Throws<OperationCanceledException>();
                await Assert.That(plugin.GetRoot()).IsSameReferenceAs(initial);
                await plugin.DiscoverAsync(context, cancellationToken);
                var children = plugin.GetRoot()!.Children;
                await Assert.That(children.Length).IsEqualTo(count);
                for (var i = 0; i < count; i++)
                {
                    await Assert.That(Encoding.UTF8.GetString(children[i].Title)).IsEqualTo($"Changed title {i}");
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Name returns "nav".</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameAccessor()
    {
        NavPlugin plugin = new();
        await Assert.That(plugin.Name.SequenceEqual("nav"u8)).IsTrue();
        await Assert.That(plugin.DiscoverPriority).IsEqualTo(new(PluginBand.Early));
    }

    /// <summary>GetRoot is null before DiscoverAsync runs.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GetRootBeforeConfigure()
    {
        NavPlugin plugin = new();
        await Assert.That(plugin.GetRoot()).IsNull();
    }

    /// <summary>Before discovery, the plugin leaves the input and marker unchanged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MarkerPassesThroughBeforeDiscovery()
    {
        NavPlugin plugin = new();
        var output = Render(plugin, "<main><!--@@nav@@--></main>"u8, UnknownPage);
        await Assert.That(plugin.NeedsRewrite(NavPlugin.NavMarker)).IsFalse();
        await Assert.That(plugin.ShouldHidePrimarySidebar(UnknownPage)).IsFalse();
        await Assert.That(plugin.GetNeighbours(UnknownPage)).IsEqualTo(NavNeighbours.None);
        await Assert.That(output).IsEqualTo("<main><!--@@nav@@--></main>");
    }

    /// <summary>Tabs and nav markers are replaced in source order, including marker-only tails.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReplacesBothMarkersInAuthoredOrder()
    {
        using var fixture = TempDocsTree.Create();
        NavPlugin plugin = new(NavOptions.Default with
        {
            Tabs = true,
            CuratedEntries = [NavEntryFactory.Leaf("Start", "start.md")]
        });
        await plugin.DiscoverAsync(new(fixture.Root, fixture.Output, [], new()), CancellationToken.None);
        var output = Render(plugin, "<header><!--@@nav-tabs@@--></header><main><!--@@nav@@--></main><!--@@nav@@-->"u8, UnknownPage);

        await Assert.That(plugin.NeedsRewrite(NavPlugin.NavTabsMarker)).IsTrue();
        await Assert.That(plugin.NeedsRewrite("<main>Unchanged</main>"u8)).IsFalse();
        await Assert.That(plugin.ShouldHidePrimarySidebar(UnknownPage)).IsFalse();
        await Assert.That(output).StartsWith("<header><nav class=\"md-tabs\"");
        await Assert.That(output).Contains("</header><main><ul class=\"md-nav__list\"");
        await Assert.That(output).Contains("</main><ul class=\"md-nav__list\"");
        await Assert.That(output).DoesNotContain("<!--@@nav");
        await Assert.That(plugin.NeedsRewrite(NavPlugin.NavMarker)).IsTrue();

        var reversed = Render(plugin, "<!--@@nav@@--><!--@@nav-tabs@@-->"u8, UnknownPage);
        await Assert.That(reversed).StartsWith("<ul class=\"md-nav__list\"");
        await Assert.That(reversed).Contains("</ul><nav class=\"md-tabs\"");
    }

    /// <summary>The tabs marker is not consumed when navigation tabs are disabled.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DisabledTabsDoNotRewritePlaceholder()
    {
        using var fixture = TempDocsTree.Create();
        NavPlugin plugin = new();
        await plugin.DiscoverAsync(new(fixture.Root, fixture.Output, [], new()), CancellationToken.None);
        var output = Render(plugin, NavPlugin.NavTabsMarker, UnknownPage);
        await Assert.That(plugin.NeedsRewrite(NavPlugin.NavTabsMarker)).IsFalse();
        await Assert.That(output).IsEqualTo("<!--@@nav-tabs@@-->");
    }

    /// <summary>Automatic navigation reuses a tree while its input is unchanged and replaces it when documents change.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RediscoversChangedDiskPages()
    {
        using var fixture = TempDocsTree.Create();
        var path = Path.Combine(fixture.Root, "first.md");
        await File.WriteAllTextAsync(path, "# First", CancellationToken.None);
        NavPlugin plugin = new();
        BuildDiscoverContext context = new(fixture.Root, fixture.Output, [], new());
        await plugin.DiscoverAsync(context, CancellationToken.None);
        var initial = plugin.GetRoot();
        await plugin.DiscoverAsync(context, CancellationToken.None);
        await Assert.That(plugin.GetRoot()).IsSameReferenceAs(initial);

        await File.WriteAllTextAsync(path, "# Updated document", CancellationToken.None);
        await plugin.DiscoverAsync(context, CancellationToken.None);
        var updated = plugin.GetRoot()!;
        await Assert.That(ReferenceEquals(initial, updated)).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(updated.Children[0].Title)).IsEqualTo("Updated document");

        await File.WriteAllTextAsync(Path.Combine(fixture.Root, ".pages"), "nav:\n- Authored label: first.md\n", CancellationToken.None);
        await plugin.DiscoverAsync(context, CancellationToken.None);
        await Assert.That(Encoding.UTF8.GetString(plugin.GetRoot()!.Children[0].Title)).IsEqualTo("Authored label");
    }

    /// <summary>Synthetic contributions are discoverable even when no source folder or disk pages exist.</summary>
    /// <param name="inputExists">Whether the source folder exists.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SyntheticProvidersContributeWithoutDiskPages(bool inputExists)
    {
        using var fixture = TempDocsTree.Create();
        var input = inputExists ? fixture.Root : Path.Combine(fixture.Root, "not-created");
        NavPlugin plugin = new();
        SyntheticProvider empty = new([]);
        SyntheticProvider alpha = new([new("alpha.md", null, null, false)]);
        SyntheticProvider beta = new([new("beta.md", null, null, false)]);
        var context = new BuildDiscoverContext(input, fixture.Output, [plugin, empty, alpha, beta], new()) { UseDirectoryUrls = true };
        await plugin.DiscoverAsync(context, CancellationToken.None);

        var children = plugin.GetRoot()!.Children;
        const int expectedCount = 2;
        await Assert.That(children.Length).IsEqualTo(expectedCount);
        await Assert.That(Encoding.UTF8.GetString(children[0].RelativeUrlBytes)).IsEqualTo("alpha/");
        await Assert.That(Encoding.UTF8.GetString(children[1].RelativeUrlBytes)).IsEqualTo("beta/");
    }

    /// <summary>Changing the synthetic nav metadata updates navigation even when no disk content changes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SyntheticMetadataChangesInvalidateNavigation()
    {
        const string syntheticPath = "virtual.md";
        using var fixture = TempDocsTree.Create();
        NavPlugin plugin = new();
        SyntheticProvider initial = new([new(syntheticPath, "Original"u8.ToArray(), null, false)]);
        BuildDiscoverContext context = new(fixture.Root, fixture.Output, [initial], new());
        await plugin.DiscoverAsync(context, CancellationToken.None);
        var previous = plugin.GetRoot();
        await plugin.DiscoverAsync(context, CancellationToken.None);
        await Assert.That(plugin.GetRoot()).IsSameReferenceAs(previous);

        SyntheticProvider changed = new([new(syntheticPath, "Updated"u8.ToArray(), null, false)]);
        await plugin.DiscoverAsync(context with { Plugins = [changed] }, CancellationToken.None);
        await Assert.That(Encoding.UTF8.GetString(plugin.GetRoot()!.Children[0].Title)).IsEqualTo("Updated");

        SyntheticProvider hidden = new([new(syntheticPath, null, 0, true)]);
        await plugin.DiscoverAsync(context with { Plugins = [hidden] }, CancellationToken.None);
        await Assert.That(plugin.GetRoot()!.Children).IsEmpty();

        await plugin.DiscoverAsync(context with { Plugins = [] }, CancellationToken.None);
        await Assert.That(plugin.GetRoot()!.Children).IsEmpty();
    }

    /// <summary>Discovery tolerates a missing source directory with no provider entries.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingSourceWithoutProvidersHasEmptyTree()
    {
        using var fixture = TempDocsTree.Create();
        var missing = Path.Combine(fixture.Root, "missing");
        NavPlugin plugin = new();
        BuildDiscoverContext context = new(missing, fixture.Output, [], new());
        await plugin.DiscoverAsync(context, CancellationToken.None);
        var root = plugin.GetRoot()!;
        await Assert.That(root.Children).IsEmpty();
        await plugin.DiscoverAsync(context, CancellationToken.None);
        await Assert.That(plugin.GetRoot()).IsSameReferenceAs(root);
    }

    /// <summary>Cancellation is observed before discovery publishes a new tree.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CancelledDiscoveryDoesNotPublishTree()
    {
        using var fixture = TempDocsTree.Create();
        NavPlugin plugin = new();
        BuildDiscoverContext context = new(fixture.Root, fixture.Output, [], new());
        await Assert.That(() => plugin.DiscoverAsync(context, new(true)).AsTask()).Throws<OperationCanceledException>();
        await Assert.That(plugin.GetRoot()).IsNull();
    }

    /// <summary>The root index can activate the home tab with either supported URL style.</summary>
    /// <param name="directoryUrls">Whether directory URLs are enabled.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task HomeTabIsActiveForRootIndex(bool directoryUrls)
    {
        const string home = "index.md";
        using var fixture = TempDocsTree.Create();
        NavPlugin plugin = new(NavOptions.Default with
        {
            Tabs = true,
            HomeTab = true,
            HomeTabLabel = "Start here"u8.ToArray(),
            UseDirectoryUrls = directoryUrls,
            CuratedEntries = [NavEntryFactory.Leaf("Landing page", home)]
        });
        await plugin.DiscoverAsync(new(fixture.Root, fixture.Output, [], new()), CancellationToken.None);

        var markup = Render(plugin, NavPlugin.NavTabsMarker, home);
        await Assert.That(markup).Contains("md-tabs__item--active");
        await Assert.That(markup).Contains("href=\"/\">Start here</a>");
    }

    /// <summary>Renders an HTML fragment through the plugin's post-render hook.</summary>
    /// <param name="plugin">Navigation plugin.</param>
    /// <param name="input">HTML fragment.</param>
    /// <param name="page">Source page path.</param>
    /// <returns>The rendered HTML.</returns>
    private static string Render(NavPlugin plugin, ReadOnlySpan<byte> input, FilePath page)
    {
        ArrayBufferWriter<byte> writer = new();
        plugin.PostRender(new(page, default, input, writer));
        return Encoding.UTF8.GetString(writer.WrittenSpan);
    }

    /// <summary>Exposes fixed test entries to normal plugin discovery.</summary>
    /// <param name="entries">Synthetic entries to contribute.</param>
    private sealed class SyntheticProvider(SyntheticNavEntry[] entries) : ISyntheticNavProvider
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "nav fixture"u8;

        /// <inheritdoc/>
        public IReadOnlyList<SyntheticNavEntry> SyntheticNavEntries { get; } = entries;
    }
}
