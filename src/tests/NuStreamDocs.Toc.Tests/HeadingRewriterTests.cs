// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;

namespace NuStreamDocs.Toc.Tests;

/// <summary>Tests for <c>HeadingRewriter</c>.</summary>
public class HeadingRewriterTests
{
    /// <summary>Initial capacity for rewritten heading fixtures.</summary>
    private const int OutputCapacity = 128;

    /// <summary>Rewriting without headings passes through the source unchanged.</summary>
    /// <param name="body">Heading-free HTML.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("<p>Plain content</p>")]
    public async Task NoHeadingsPassThrough(string body)
    {
        var html = Encoding.UTF8.GetBytes(body);
        ArrayBufferWriter<byte> sink = new();
        HeadingRewriter.Rewrite(html, HeadingScanner.Scan(html), "¶"u8, sink);
        await Assert.That(sink.WrittenSpan.SequenceEqual(html)).IsTrue();
    }

    /// <summary>Rewriter inserts id attributes and permalink anchors.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmitsIdAndPermalinkAnchor()
    {
        byte[] html = [.. "<h2>Hello World</h2>"u8];
        var headings = HeadingScanner.Scan(html);
        var (slugged, _) = HeadingSlugifier.AssignSlugs(html, headings);

        ArrayBufferWriter<byte> sink = new(OutputCapacity);
        HeadingRewriter.Rewrite(html, slugged, "¶"u8, sink);
        var output = Encoding.UTF8.GetString(sink.WrittenSpan);

        await Assert.That(output).Contains("<h2 id=\"hello-world\">");
        await Assert.That(output)
            .Contains(
                "<a class=\"headerlink\" href=\"#hello-world\" title=\"Permanent link\" aria-label=\"Permalink to this section\">¶</a>");
        await Assert.That(output).Contains("</h2>");
    }

    /// <summary>Existing id is not duplicated.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PreservesExistingId()
    {
        byte[] html = [.. "<h2 id=\"keep\">Body</h2>"u8];
        var headings = HeadingScanner.Scan(html);
        var (slugged, _) = HeadingSlugifier.AssignSlugs(html, headings);

        ArrayBufferWriter<byte> sink = new(OutputCapacity);
        HeadingRewriter.Rewrite(html, slugged, "#"u8, sink);
        var output = Encoding.UTF8.GetString(sink.WrittenSpan);

        await Assert.That(output).Contains("<h2 id=\"keep\">");
        await Assert.That(output).Contains("href=\"#keep\"");

        // Should not contain a duplicate id attribute.
        var firstIdx = output.IndexOf("id=", StringComparison.Ordinal);
        var secondIdx = output.IndexOf("id=", firstIdx + 1, StringComparison.Ordinal);
        await Assert.That(secondIdx).IsEqualTo(-1);
    }

    /// <summary>Non-heading content is preserved verbatim.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PreservesSurroundingContent()
    {
        byte[] html = [.. "<p>before</p><h2>Title</h2><p>after</p>"u8];
        var headings = HeadingScanner.Scan(html);
        var (slugged, _) = HeadingSlugifier.AssignSlugs(html, headings);

        ArrayBufferWriter<byte> sink = new(OutputCapacity);
        HeadingRewriter.Rewrite(html, slugged, "¶"u8, sink);
        var output = Encoding.UTF8.GetString(sink.WrittenSpan);

        await Assert.That(output).StartsWith("<p>before</p>");
        await Assert.That(output).EndsWith("<p>after</p>");
    }

    /// <summary>The first reservation includes existing and inserted IDs, the full slug, and the UTF-8 glyph.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReservesTheWholeRewriteBeforeWriting()
    {
        var html = "<p>before</p><h2 id=\"known-anchor\">Known</h2><h3>Several words for a long new anchor</h3><p>after</p>"u8.ToArray();
        var (headings, _) = HeadingSlugifier.AssignSlugs(html, HeadingScanner.Scan(html));
        var sink = new RecordingWriter();

        HeadingRewriter.Rewrite(html, headings, "↪¶↪"u8, sink);

        await Assert.That(sink.FirstSizeHint).IsEqualTo(sink.WrittenCount);
    }

    /// <summary>Records the first reservation made by the heading renderer.</summary>
    private sealed class RecordingWriter : IBufferWriter<byte>
    {
        /// <summary>Stores the result for the test.</summary>
        private readonly ArrayBufferWriter<byte> _buffer = new();

        /// <summary>Gets the first contiguous size request.</summary>
        public int FirstSizeHint { get; private set; }

        /// <summary>Gets the number of bytes actually written.</summary>
        public int WrittenCount => _buffer.WrittenCount;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Advance(int count) => _buffer.Advance(count);

        /// <inheritdoc/>
        public Memory<byte> GetMemory(int sizeHint)
        {
            RecordSize(sizeHint);
            return _buffer.GetMemory(sizeHint);
        }

        /// <inheritdoc/>
        public Span<byte> GetSpan(int sizeHint)
        {
            RecordSize(sizeHint);
            return _buffer.GetSpan(sizeHint);
        }

        /// <summary>Saves the first requested size.</summary>
        /// <param name="sizeHint">The requested number of bytes.</param>
        private void RecordSize(int sizeHint)
        {
            if (FirstSizeHint is 0)
            {
                FirstSizeHint = sizeHint;
            }
        }
    }
}
