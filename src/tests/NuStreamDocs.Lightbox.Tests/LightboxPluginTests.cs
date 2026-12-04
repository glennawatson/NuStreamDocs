// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Lightbox.Tests;

/// <summary>Behavior tests for <c>LightboxPlugin</c>.</summary>
public class LightboxPluginTests
{
    /// <summary>Head extras emit the configured CSS link and JS bootstrap.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HeadExtrasIncludeStylesheetAndScript()
    {
        LightboxPlugin plugin = new();
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);

        var html = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(html.Contains("glightbox.min.css", StringComparison.Ordinal)).IsTrue();
        await Assert.That(html.Contains("glightbox.min.js", StringComparison.Ordinal)).IsTrue();
        await Assert.That(html.Contains("GLightbox", StringComparison.Ordinal)).IsTrue();
        await Assert.That(html.Contains("nstd:page-load", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>When wrapping is disabled, no head bootstrap script is missed but the bytes are inert.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WrapImagesFalseLeavesHeadIntact()
    {
        LightboxPlugin plugin = new(LightboxOptions.Default with { WrapImages = false });
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        await Assert.That(sink.WrittenCount).IsGreaterThan(0);
    }

    /// <summary>Image wrapping runs during the late post-render phase.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PostRenderPriority_IsLate() =>
        await Assert.That(new LightboxPlugin().PostRenderPriority).IsEqualTo(new(PluginBand.Late));

    /// <summary>The plugin only scans pages for images when wrapping is enabled.</summary>
    /// <param name="wrapImages">Whether the option is enabled.</param>
    /// <param name="html">HTML to probe.</param>
    /// <param name="expected">Whether this page is a rewrite candidate.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(true, "<img src=\"a.png\">", true)]
    [Arguments(true, "<p>Nothing to wrap.</p>", false)]
    [Arguments(false, "<img src=\"a.png\">", false)]
    public async Task NeedsRewrite_RequiresWrappingEnabledAndAnImage(bool wrapImages, string html, bool expected) =>
        await Assert.That(new LightboxPlugin(LightboxOptions.Default with { WrapImages = wrapImages }).NeedsRewrite(Encoding.UTF8.GetBytes(html)))
            .IsEqualTo(expected);

    /// <summary>Empty stylesheet URL skips the stylesheet link.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyStylesheetSkipsLink()
    {
        ArrayBufferWriter<byte> sink = new();
        new LightboxPlugin(LightboxOptions.Default with { StylesheetUrl = [] }).WriteHeadExtra(sink);
        var head = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(head).DoesNotContain("<link rel=\"stylesheet\"");
        await Assert.That(head).Contains("<script defer");
    }

    /// <summary>Empty script URL skips the script + bootstrap blocks.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyScriptSkipsScript()
    {
        ArrayBufferWriter<byte> sink = new();
        new LightboxPlugin(LightboxOptions.Default with { ScriptUrl = [] }).WriteHeadExtra(sink);
        var head = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(head).Contains("<link rel=\"stylesheet\"");
        await Assert.That(head).DoesNotContain("<script");
    }
}
