// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.SmartSymbols.Tests;

/// <summary>Lifecycle / registration tests for <c>SmartSymbolsPlugin</c>.</summary>
public class SmartSymbolsPluginTests
{
    /// <summary>Initial output capacity.</summary>
    private const int InitialOutputCapacity = 32;

    /// <summary>PreRender substitutes a known marker.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRenderSubstitutes()
    {
        ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
        PagePreRenderContext ctx = new("p.md", "(c) acme"u8, sink);
        var plugin = new SmartSymbolsPlugin();
        var needsRewrite = plugin.NeedsRewrite(ctx.Source);
        plugin.PreRender(in ctx);

        await Assert.That(plugin.PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(needsRewrite).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo("© acme");
    }

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new SmartSymbolsPlugin().Name.SequenceEqual("smartsymbols"u8)).IsTrue();

    /// <summary>UseSmartSymbols registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseSmartSymbolsRegisters()
    {
        DocBuilder builder = new();
        await Assert.That(builder.UseSmartSymbols()).IsSameReferenceAs(builder);
    }
}
