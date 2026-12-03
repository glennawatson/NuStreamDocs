// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.MarkdownExtensions.Admonitions;
using NuStreamDocs.MarkdownExtensions.CheckList;
using NuStreamDocs.MarkdownExtensions.Details;
using NuStreamDocs.MarkdownExtensions.Tabs;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Static-asset / head-extra contract tests for plugins that ship CSS.</summary>
public class MarkdownExtensionPluginAssetTests
{
    /// <summary>Initial capacity for a stylesheet link.</summary>
    private const int HeadBufferCapacity = 64;

    /// <summary>A rendered page with a tab group and the tabs stylesheet link.</summary>
    private const string LinkedPage =
        "<html><head><link rel=\"stylesheet\" href=\"/assets/extensions/tabs.css\">\n</head><body><div class=\"tabbed-set\"></div></body></html>";

    /// <summary>Asset count when only the stylesheet ships.</summary>
    private const int StylesheetOnlyAssetCount = 1;

    /// <summary>Asset count when the stylesheet and the link script ship.</summary>
    private const int LinkedAssetCount = 2;

    /// <summary>AdmonitionPlugin ships its stylesheet via IStaticAssetProvider.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AdmonitionStaticAssets()
    {
        var assets = new AdmonitionPlugin().StaticAssets;
        await Assert.That(assets.Length).IsEqualTo(1);
        await Assert.That(assets[0].Path.Value).Contains("admonition");
        await Assert.That(assets[0].Bytes.Length).IsGreaterThan(0);
    }

    /// <summary>AdmonitionPlugin emits its head-extra link tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AdmonitionHeadExtra()
    {
        ArrayBufferWriter<byte> sink = new(HeadBufferCapacity);
        new AdmonitionPlugin().WriteHeadExtra(sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains("admonition");
    }

    /// <summary>DetailsPlugin ships its stylesheet.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DetailsStaticAssets() =>
        await Assert.That(new DetailsPlugin().StaticAssets.Length).IsGreaterThan(0);

    /// <summary>DetailsPlugin emits head extras.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DetailsHeadExtra()
    {
        ArrayBufferWriter<byte> sink = new(HeadBufferCapacity);
        new DetailsPlugin().WriteHeadExtra(sink);
        await Assert.That(sink.WrittenCount).IsGreaterThan(0);
    }

    /// <summary>CheckListPlugin ships its stylesheet.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CheckListStaticAssets() =>
        await Assert.That(new CheckListPlugin().StaticAssets.Length).IsGreaterThan(0);

    /// <summary>CheckListPlugin emits head extras.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CheckListHeadExtra()
    {
        ArrayBufferWriter<byte> sink = new(HeadBufferCapacity);
        new CheckListPlugin().WriteHeadExtra(sink);
        await Assert.That(sink.WrittenCount).IsGreaterThan(0);
    }

    /// <summary>TabsPlugin ships its stylesheet.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TabsStaticAssets() =>
        await Assert.That(new TabsPlugin().StaticAssets.Length).IsGreaterThan(0);

    /// <summary>Tab linking is off by default, so no script asset ships and no script is injected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TabsLinkingIsOffByDefault()
    {
        var plugin = new TabsPlugin();
        await Assert.That(TabsOptions.Default.LinkTabs).IsFalse();
        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(StylesheetOnlyAssetCount);
        await Assert.That(PostRenderRewrites(plugin, LinkedPage)).IsFalse();
    }

    /// <summary>Enabling tab linking ships the script asset.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TabsLinkingShipsScriptAsset()
    {
        var assets = CreateLinkedPlugin().StaticAssets;
        await Assert.That(assets.Length).IsEqualTo(LinkedAssetCount);
        await Assert.That(assets[1].Path.Value).EndsWith("tabs-link.js");
        await Assert.That(Encoding.UTF8.GetString(assets[1].Bytes)).Contains("nstd:page-load");
    }

    /// <summary>With linking on, a page with tabs gets a deferred script in its head.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TabsLinkingInjectsDeferredScriptOnTabPages()
    {
        var html = RenderPostRender(CreateLinkedPlugin(), LinkedPage);
        await Assert.That(html).Contains("<script defer src=\"/assets/extensions/tabs-link.js\"></script>\n</head>");
    }

    /// <summary>With linking on, a page without tabs gets no script.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TabsLinkingSkipsPagesWithoutTabs()
    {
        var html = RenderPostRender(CreateLinkedPlugin(), "<html><head></head><body><p>x</p></body></html>");
        await Assert.That(html).DoesNotContain("tabs-link.js");
    }

    /// <summary>TabsPlugin emits head extras.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TabsHeadExtra()
    {
        ArrayBufferWriter<byte> sink = new(HeadBufferCapacity);
        new TabsPlugin().WriteHeadExtra(sink);
        await Assert.That(sink.WrittenCount).IsGreaterThan(0);
    }

    /// <summary>Creates a tabs plugin with linking enabled.</summary>
    /// <returns>The plugin.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static TabsPlugin CreateLinkedPlugin() => new(new() { LinkTabs = true });

    /// <summary>Runs the post-render phase of <paramref name="plugin"/> over <paramref name="html"/>.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Rendered page HTML.</param>
    /// <returns>The rewritten HTML.</returns>
    private static string RenderPostRender(TabsPlugin plugin, string html)
    {
        ArrayBufferWriter<byte> sink = new(HeadBufferCapacity);
        FilePath path = new("page.md");
        PagePostRenderContext context = new(path, default, Encoding.UTF8.GetBytes(html), sink);
        plugin.PostRender(context);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }

    /// <summary>Asks <paramref name="plugin"/> whether it would rewrite <paramref name="html"/>.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Rendered page HTML.</param>
    /// <returns>True when a rewrite is needed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool PostRenderRewrites(TabsPlugin plugin, string html) =>
        ((IPagePostRenderPlugin)plugin).NeedsRewrite(Encoding.UTF8.GetBytes(html));
}
