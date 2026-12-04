// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.MagicLink.Tests;

/// <summary>Lifecycle / registration tests for <c>MagicLinkPlugin</c>.</summary>
public class MagicLinkPluginTests
{
    /// <summary>PreRender wraps a bare URL.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRenderWrapsBareUrl()
    {
        ArrayBufferWriter<byte> sink = new();
        PagePreRenderContext ctx = new("p.md", "see https://example.com here"u8, sink);
        new MagicLinkPlugin().PreRender(in ctx);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains("<https://example.com>");
    }

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new MagicLinkPlugin().Name.SequenceEqual("magiclink"u8)).IsTrue();

    /// <summary>The plugin participates in the normal pre-render band for every source page.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PreRenderUsesTheNormalUnconditionalHook()
    {
        var plugin = new MagicLinkPlugin();

        await Assert.That(plugin.PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.NeedsRewrite("ordinary prose"u8)).IsTrue();
    }

    /// <summary>UseMagicLink registers the plugin.</summary>
    /// <param name="configured">Whether the caller supplies options.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UseMagicLinkRegisters(bool configured)
    {
        DocBuilder builder = new();
        var registered = configured ? builder.UseMagicLink(new() { ExpandUserMentions = true }) : builder.UseMagicLink();
        await Assert.That(registered).IsSameReferenceAs(builder);
    }
}
