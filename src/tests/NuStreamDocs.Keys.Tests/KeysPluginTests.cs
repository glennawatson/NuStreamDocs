// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Keys.Tests;

/// <summary>Lifecycle / registration tests for <c>KeysPlugin</c>.</summary>
public class KeysPluginTests
{
    /// <summary>PreRender wraps a key combo into kbd elements.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRenderWrapsKeys()
    {
        ArrayBufferWriter<byte> sink = new();
        PagePreRenderContext ctx = new("p.md", "press ++ctrl+c++"u8, sink);
        IPagePreRenderPlugin preRender = new KeysPlugin();
        preRender.PreRender(in ctx);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains("<kbd");
    }

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new KeysPlugin().Name.SequenceEqual("keys"u8)).IsTrue();

    /// <summary>Keyboard shortcut rewriting runs in the normal pre-render phase.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRenderPriority_IsNormal() =>
        await Assert.That(new KeysPlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);

    /// <summary>The cheap rewrite check requires a double-plus marker.</summary>
    /// <param name="markdown">Page source.</param>
    /// <param name="expected">Whether the plugin should inspect it.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("C++", true)]
    [Arguments("ctrl+enter", false)]
    public async Task NeedsRewrite_RequiresDoublePlus(string markdown, bool expected) =>
        await Assert.That(new KeysPlugin().NeedsRewrite(Encoding.UTF8.GetBytes(markdown))).IsEqualTo(expected);

    /// <summary>UseKeys registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseKeysRegisters()
    {
        DocBuilder builder = new();
        await Assert.That(builder.UseKeys()).IsSameReferenceAs(builder);
    }
}
