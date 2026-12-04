// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Components.Tests;

/// <summary>Tests the rendering hooks and stylesheet registration for components.</summary>
public class ComponentsPluginTests
{
    /// <summary>Path under the output root where the stylesheet is published.</summary>
    private const string StylesheetPath = "assets/extensions/components.css";

    /// <summary>Source path passed to plugin callbacks.</summary>
    private const string PagePath = "guide.md";

    /// <summary>Registers the plugin on the builder and publishes the CSS linked from the page head.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseComponents_RegistersPluginAndLinksPublishedStylesheet()
    {
        var builder = new DocBuilder();
        var plugin = new ComponentsPlugin();
        var head = new ArrayBufferWriter<byte>();

        plugin.WriteHeadExtra(head);
        var assets = plugin.StaticAssets;

        await Assert.That(builder.UseComponents()).IsSameReferenceAs(builder);
        await Assert.That(plugin.Name.SequenceEqual("components"u8)).IsTrue();
        await Assert.That(assets.Length).IsEqualTo(1);
        await Assert.That(assets[0].Path.Value).IsEqualTo(StylesheetPath);
        await Assert.That(Encoding.UTF8.GetString(assets[0].Bytes)).Contains(".nd-verdict");
        await Assert.That(Encoding.UTF8.GetString(head.WrittenSpan)).IsEqualTo($"<link rel=\"stylesheet\" href=\"/{StylesheetPath}\">");
    }

    /// <summary>The plugin rewrites slash blocks early enough for other plugins to see the emitted HTML.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRender_ClaimsComponentMarkdownAndProducesHtml()
    {
        var plugin = new ComponentsPlugin();
        var output = new ArrayBufferWriter<byte>();
        var source = "/// card | Title\nBody.\n///\n"u8;
        var needsRewrite = plugin.NeedsRewrite(source);
        PagePreRenderContext context = new(PagePath, source, output);

        plugin.PreRender(in context);

        await Assert.That(plugin.PreRenderPriority.Band).IsEqualTo(PluginBand.Early);
        await Assert.That(plugin.NeedsRewrite("No block"u8)).IsFalse();
        await Assert.That(needsRewrite).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).Contains("<h3 class=\"nd-card__title\">Title</h3>");
    }

    /// <summary>Final HTML retains the stylesheet only when a rendered component uses it.</summary>
    /// <param name="body">Page body.</param>
    /// <param name="unused">True when the plugin should prune the stylesheet.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<p>Plain page</p>", true)]
    [Arguments("<section class=\"nd-verdict\">Review</section>", false)]
    public async Task PostRender_PrunesOnlyUnusedStylesheet(string body, bool unused)
    {
        var input = $"<head><title>Guide</title><link rel=\"stylesheet\" href=\"../{StylesheetPath}\"></head><body>{body}</body>";
        var bytes = Encoding.UTF8.GetBytes(input);
        IPagePostRenderPlugin plugin = new ComponentsPlugin();
        var output = new ArrayBufferWriter<byte>();
        var needsRewrite = plugin.NeedsRewrite(bytes);
        if (needsRewrite)
        {
            PagePostRenderContext context = new(PagePath, default, bytes, output);
            plugin.PostRender(in context);
        }

        var rendered = needsRewrite ? Encoding.UTF8.GetString(output.WrittenSpan) : input;
        var expected = unused ? $"<head><title>Guide</title></head><body>{body}</body>" : input;
        await Assert.That(plugin.PostRenderPriority).IsEqualTo(PageStylesheetPruner.PostRenderPriority);
        await Assert.That(needsRewrite).IsEqualTo(unused);
        await Assert.That(rendered).IsEqualTo(expected);
    }
}
