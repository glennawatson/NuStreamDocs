// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.SuperFences.Tests;

/// <summary>End-to-end lifecycle tests for <c>SuperFencesPlugin</c>.</summary>
public class SuperFencesPluginLifecycleTests
{
    /// <summary>Initial output capacity.</summary>
    private const int InitialOutputCapacity = 128;

    /// <summary>Fence discovery and rewriting run in the normal priority band.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UsesNormalLifecyclePriorities()
    {
        SuperFencesPlugin plugin = new();
        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.PostRenderPriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>Without ConfigureAsync the plugin is signalled as no-op via NeedsRewrite.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoOpBeforeConfigure() =>
        await Assert
            .That(new SuperFencesPlugin().NeedsRewrite("<pre><code class=\"language-mermaid\">x</code></pre>"u8))
            .IsFalse();

    /// <summary>ConfigureAsync discovers ICustomFenceHandler plugins and dispatches matching blocks.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DiscoversHandlersAndDispatches()
    {
        SuperFencesPlugin plugin = new();
        StubHandler stub = new();
        BuildConfigureContext ctx = new("/in", "/out", [plugin, stub], new());
        await plugin.ConfigureAsync(ctx, CancellationToken.None);

        var output = RunPostRender(plugin, "<pre><code class=\"language-stub\">body</code></pre>"u8);
        await Assert.That(Encoding.UTF8.GetString(output)).Contains("<stub>body</stub>");
    }

    /// <summary>HTML without any fence blocks short-circuits before dispatch.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoOpWhenNoFenceMarkup()
    {
        SuperFencesPlugin plugin = new();
        BuildConfigureContext ctx = new("/in", "/out", [plugin, new StubHandler()], new());
        await plugin.ConfigureAsync(ctx, CancellationToken.None);

        await Assert.That(plugin.NeedsRewrite("<p>plain</p>"u8)).IsFalse();
    }

    /// <summary>A candidate for rewriting without a matching handler retains its original markup.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PostRenderPreservesFenceWithUnregisteredLanguage()
    {
        SuperFencesPlugin plugin = new();
        BuildConfigureContext context = new("/in", "/out", [plugin, new StubHandler()], new());
        await plugin.ConfigureAsync(context, CancellationToken.None);

        var html = "<pre><code class=\"language-unregistered\">body</code></pre>"u8;
        var needsRewrite = plugin.NeedsRewrite(html);
        var output = RunPostRender(plugin, html);
        var expected = Encoding.UTF8.GetString(html);
        await Assert.That(needsRewrite).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(output)).IsEqualTo(expected);
    }

    /// <summary>An empty handler set is a no-op even when fences are present.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoOpWhenNoHandlers()
    {
        SuperFencesPlugin plugin = new();
        BuildConfigureContext ctx = new("/in", "/out", [plugin], new());
        await plugin.ConfigureAsync(ctx, CancellationToken.None);

        await Assert.That(plugin.NeedsRewrite("<pre><code class=\"language-stub\">x</code></pre>"u8)).IsFalse();
    }

    /// <summary>Handlers that report a null/empty Language are silently dropped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyLanguageHandlerIgnored()
    {
        SuperFencesPlugin plugin = new();
        EmptyLanguageHandler bad = new();
        BuildConfigureContext ctx = new("/in", "/out", [plugin, bad], new());
        await plugin.ConfigureAsync(ctx, CancellationToken.None);

        await Assert.That(plugin.NeedsRewrite("<pre><code class=\"language-stub\">x</code></pre>"u8)).IsFalse();
    }

    /// <summary>Drives one PostRender call against a fresh sink and returns the rewritten bytes.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Input HTML bytes.</param>
    /// <returns>Rewritten output bytes.</returns>
    private static byte[] RunPostRender(SuperFencesPlugin plugin, ReadOnlySpan<byte> html)
    {
        ArrayBufferWriter<byte> output = new(InitialOutputCapacity);
        PagePostRenderContext ctx = new("p.md", default, html, output);
        plugin.PostRender(in ctx);
        return [.. output.WrittenSpan];
    }

    /// <summary>Stub fence handler used by the dispatch path tests.</summary>
    private sealed class StubHandler : IPlugin, ICustomFenceHandler
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "stub-handler"u8;

        /// <inheritdoc/>
        public ReadOnlySpan<byte> Language => "stub"u8;

        /// <inheritdoc/>
        public void Render(ReadOnlySpan<byte> content, IBufferWriter<byte> writer)
        {
            ArgumentNullException.ThrowIfNull(writer);
            writer.Write("<stub>"u8);
            writer.Write(content);
            writer.Write("</stub>"u8);
        }
    }

    /// <summary>Handler that reports an empty language; should be filtered out.</summary>
    private sealed class EmptyLanguageHandler : IPlugin, ICustomFenceHandler
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "empty-lang"u8;

        /// <inheritdoc/>
        public ReadOnlySpan<byte> Language => default;

        /// <inheritdoc/>
        public void Render(ReadOnlySpan<byte> content, IBufferWriter<byte> writer)
        {
            // Should never be called.
            _ = content;
            _ = writer;
        }
    }
}
