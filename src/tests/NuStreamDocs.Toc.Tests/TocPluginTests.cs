// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Plugins;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Toc.Tests;

/// <summary>End-to-end tests exercising <c>TocPlugin</c> via its post-render hook.</summary>
public class TocPluginTests
{
    /// <summary>Marker placed by the theme for a table of contents.</summary>
    private const string TocMarker = "<!--@@toc@@-->";

    /// <summary>Relative path passed to the post-render hook.</summary>
    private const string PagePath = "page.md";

    /// <summary>Plugin rewrites headings with ids + permalinks.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RewritesHeadingsAndAddsPermalinks()
    {
        RecordingDiagnosticLogger logger = new();
        var output = RunPostRender(new(TocOptions.Default, logger), "<h1>Page</h1><h2>Section</h2>"u8);
        await Assert.That(logger.Messages).Contains($"Toc start for {PagePath}");
        await Assert.That(logger.Messages[1]).Contains("2 heading(s), 0 collision(s)");
        var rendered = Encoding.UTF8.GetString(output);
        await Assert.That(rendered).Contains("<h1 id=\"page\">");
        await Assert.That(rendered).Contains("<h2 id=\"section\">");
        await Assert.That(rendered).Contains("class=\"headerlink\"");
    }

    /// <summary>Marker is replaced with the rendered TOC fragment.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SubstitutesTocMarker()
    {
        var output = RunPostRender(new(), "<aside><!--@@toc@@--></aside><h2>Alpha</h2><h2>Beta</h2>"u8);
        var rendered = Encoding.UTF8.GetString(output);
        await Assert.That(rendered).DoesNotContain(TocMarker);
        await Assert.That(rendered).Contains("md-nav--secondary");
        await Assert.That(rendered).Contains("href=\"#alpha\"");
        await Assert.That(rendered).Contains("href=\"#beta\"");
    }

    /// <summary>An empty render buffer is signalled as no-op via NeedsRewrite.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyBufferIsNoOp() =>
        await Assert.That(new TocPlugin().NeedsRewrite(default)).IsFalse();

    /// <summary>An empty post-render input writes no bytes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmptyPostRenderWritesNothing() =>
        await Assert.That(RunPostRender(new(), []).Length).IsEqualTo(0);

    /// <summary>Disabling substitution preserves the marker and an empty glyph emits no text.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NoSubstitutionOrPermalinkGlyph()
    {
        TocPlugin plugin = new(TocOptions.Default with { MarkerSubstitute = false, PermalinkSymbol = string.Empty });
        var output = RunPostRender(plugin, "<!--@@toc@@--><h2>Section</h2>"u8);
        var rendered = Encoding.UTF8.GetString(output);
        await Assert.That(rendered).Contains(TocMarker);
        await Assert.That(rendered).Contains("<a class=\"headerlink\" href=\"#section\"");
        await Assert.That(rendered).Contains("aria-label=\"Permalink to this section\"></a>");
        await Assert.That(plugin.NeedsRewrite("<p>Body</p>"u8)).IsFalse();
    }

    /// <summary>HTML without any heading is left untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoHeadingsLeavesHtmlUnchanged()
    {
        const string Body = "<p>just a paragraph</p>";
        var output = RunPostRender(new(), "<p>just a paragraph</p>"u8);
        await Assert.That(Encoding.UTF8.GetString(output)).IsEqualTo(Body);
    }

    /// <summary>Marker substitution active but marker absent leaves the rewrite output intact.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MarkerSubstituteWithoutMarkerLeavesBodyAlone()
    {
        TocPlugin plugin = new(TocOptions.Default with { MarkerSubstitute = true });
        var output = RunPostRender(plugin, "<h1>Heading</h1><p>body</p>"u8);
        var rendered = Encoding.UTF8.GetString(output);
        await Assert.That(rendered).Contains("<h1");
        await Assert.That(rendered).DoesNotContain(TocMarker);
    }

    /// <summary>The contiguous and streaming sinks replace only the first marker and preserve surrounding bytes.</summary>
    /// <param name="includeHeading">Whether the heading passes the TOC level filter.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task MarkerSpliceMatchesStreamingOutput(bool includeHeading)
    {
        var html = includeHeading
            ? "<header>before</header><!--@@toc@@--><h2>A &amp; B</h2><!--@@toc@@--><footer>after</footer>"u8
            : "<header>before</header><!--@@toc@@--><h1>A &amp; B</h1><!--@@toc@@--><footer>after</footer>"u8;
        TocPlugin plugin = new();
        ArrayBufferWriter<byte> contiguous = new();
        ArrayBufferWriter<byte> streamed = new();
        contiguous.Write("preamble"u8);
        streamed.Write("preamble"u8);

        PagePostRenderContext direct = new(PagePath, default, html, contiguous);
        PagePostRenderContext fallback = new(PagePath, default, html, new ForwardingWriter(streamed));
        plugin.PostRender(in direct);
        plugin.PostRender(in fallback);

        var rendered = Encoding.UTF8.GetString(contiguous.WrittenSpan);
        await Assert.That(contiguous.WrittenSpan.SequenceEqual(streamed.WrittenSpan)).IsTrue();
        await Assert.That(rendered).StartsWith("preamble<header>before</header>");
        await Assert.That(rendered).EndsWith("<!--@@toc@@--><footer>after</footer>");
        await Assert.That(rendered.Contains("md-nav--secondary", StringComparison.Ordinal)).IsEqualTo(includeHeading);
    }

    /// <summary>Stripped title markup must not cause a fitted output buffer to grow.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MarkerSpliceDoesNotGrowAFittedBuffer()
    {
        var html = "<!--@@toc@@--><h2><em title=\"a long inline tag that does not reach the navigation title\">A</em></h2><h3>Child &amp;</h3>"u8;
        var expected = new ArrayBufferWriter<byte>();
        TocPlugin plugin = new();
        PagePostRenderContext reference = new(PagePath, default, html, new ForwardingWriter(expected));
        plugin.PostRender(in reference);

        var fitted = new ArrayBufferWriter<byte>(expected.WrittenCount);
        PagePostRenderContext context = new(PagePath, default, html, fitted);
        plugin.PostRender(in context);

        await Assert.That(fitted.Capacity).IsEqualTo(expected.WrittenCount);
        await Assert.That(fitted.WrittenSpan.SequenceEqual(expected.WrittenSpan)).IsTrue();
    }

    /// <summary>Drives one PostRender call against a fresh sink and returns the rewritten bytes.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Input HTML bytes.</param>
    /// <returns>Rewritten output bytes.</returns>
    private static byte[] RunPostRender(TocPlugin plugin, ReadOnlySpan<byte> html)
    {
        const int outputCapacity = 256;
        ArrayBufferWriter<byte> output = new(outputCapacity);
        PagePostRenderContext ctx = new(PagePath, default, html, output);
        plugin.PostRender(in ctx);
        return [.. output.WrittenSpan];
    }

    /// <summary>Exposes the writer through the general sink path.</summary>
    /// <param name="buffer">Destination for the written bytes.</param>
    private sealed class ForwardingWriter(ArrayBufferWriter<byte> buffer) : IBufferWriter<byte>
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Advance(int count) => buffer.Advance(count);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Memory<byte> GetMemory(int sizeHint) => buffer.GetMemory(sizeHint);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Span<byte> GetSpan(int sizeHint) => buffer.GetSpan(sizeHint);
    }
}
