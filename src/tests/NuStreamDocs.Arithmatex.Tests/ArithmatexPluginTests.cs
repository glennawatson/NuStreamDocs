// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Arithmatex.Tests;

/// <summary>Lifecycle / registration tests for <c>ArithmatexPlugin</c>.</summary>
public class ArithmatexPluginTests
{
    /// <summary>Initial output capacity.</summary>
    private const int InitialOutputCapacity = 64;

    /// <summary>PreRender wraps inline math.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreRenderWrapsInlineMath()
    {
        ArrayBufferWriter<byte> sink = new(InitialOutputCapacity);
        PagePreRenderContext ctx = new("p.md", "solve $x+1$"u8, sink);
        new ArithmatexPlugin().PreRender(in ctx);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains("arithmatex");
    }

    /// <summary>Rendered HTML preserves inline math delimiters and the original TeX punctuation.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RenderingPreservesInlineTex()
    {
        ArrayBufferWriter<byte> markdown = new(InitialOutputCapacity);
        PagePreRenderContext context = new("p.md", """Solve $x_{i} < x_{j} + \pi$."""u8, markdown);
        new ArithmatexPlugin().PreRender(in context);

        ArrayBufferWriter<byte> html = new(InitialOutputCapacity);
        MarkdownRenderer.Render(markdown.WrittenSpan, html);
        await Assert.That(Encoding.UTF8.GetString(html.WrittenSpan))
            .Contains("""<span class="arithmatex">\(x_{i} &lt; x_{j} + \pi\)</span>""");
    }

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new ArithmatexPlugin().Name.SequenceEqual("arithmatex"u8)).IsTrue();

    /// <summary>UseArithmatex registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseArithmatexRegisters()
    {
        DocBuilder builder = new();
        await Assert.That(builder.UseArithmatex()).IsSameReferenceAs(builder);
    }
}
