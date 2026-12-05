// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Metadata.Tests;

/// <summary>Tests metadata registration and splicing through the plugin lifecycle.</summary>
public class MetadataPluginLifecycleTests
{
    /// <summary>Page body used to distinguish unchanged Markdown from inherited metadata.</summary>
    private const string PageMarkdown = "hello";

    /// <summary>Gets the UTF-8 source passed to page callbacks.</summary>
    private static ReadOnlySpan<byte> PageMarkdownBytes => "hello"u8;

    /// <summary>A missing docs directory leaves the metadata plugin inactive.</summary>
    /// <param name="cancellationToken">Cancellation for plugin configuration.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConfigureAsync_MissingDocsDirectory_DoesNotRequestRewrite(CancellationToken cancellationToken)
    {
        using var temp = TempTree.Create();
        var plugin = new MetadataPlugin();

        await plugin.ConfigureAsync(new(Path.Combine(temp.Root, "missing"), temp.Root, [], new()), cancellationToken);

        await Assert.That(plugin.NeedsRewrite("# Page"u8)).IsFalse();
    }

    /// <summary>Metadata registry setup and Markdown rewriting use the normal plugin phases.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Priorities_AreNormal()
    {
        var plugin = new MetadataPlugin();

        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.PreRenderPriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>A configured registry applies metadata to known paths but cannot infer a source path.</summary>
    /// <param name="relativePath">Path supplied by the caller.</param>
    /// <param name="expected">Expected Markdown after splicing.</param>
    /// <param name="cancellationToken">Cancellation for setup and configuration.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("page.md", $"---\nauthor: Root\n---\n{PageMarkdown}")]
    [Arguments("", PageMarkdown)]
    public async Task PreRender_ConfiguredPlugin_UsesKnownRelativePath(string relativePath, string expected, CancellationToken cancellationToken)
    {
        using var temp = TempTree.Create();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "_meta.yml"), "# Site metadata\nauthor: Root\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "page.md"), PageMarkdown, cancellationToken);
        var plugin = new MetadataPlugin();
        await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()), cancellationToken);
        ArrayBufferWriter<byte> sink = new();
        PagePreRenderContext context = new(relativePath, PageMarkdownBytes, sink);

        plugin.PreRender(in context);

        await Assert.That(plugin.NeedsRewrite(PageMarkdownBytes)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(expected);
    }

    /// <summary>Configuration exits before walking the tree when the build was canceled.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConfigureAsync_WhenCanceled_DoesNotPopulateRegistry()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var plugin = new MetadataPlugin();

        await Assert.That(async () => await plugin.ConfigureAsync(default, cancellation.Token)).Throws<OperationCanceledException>();
        await Assert.That(plugin.NeedsRewrite(PageMarkdownBytes)).IsFalse();
    }

    /// <summary>PreRender passes the source through when no metadata is registered.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRenderPassesThrough()
    {
        ArrayBufferWriter<byte> sink = new();
        PagePreRenderContext ctx = new("page.md", PageMarkdownBytes, sink);
        IPagePreRenderPlugin preRender = new MetadataPlugin();
        preRender.PreRender(in ctx);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(PageMarkdown);
    }
}
