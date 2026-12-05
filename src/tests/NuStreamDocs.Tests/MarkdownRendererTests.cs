// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Tests;

/// <summary>Smoke tests for the public <c>MarkdownRenderer</c> entry point.</summary>
public class MarkdownRendererTests
{
    /// <summary>An ATX heading should render as the matching <c>&lt;hN&gt;</c> element.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RendersAtxHeading()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("# Hello"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<h1>");
        await Assert.That(html).Contains("Hello");
    }

    /// <summary>Plain text should render as a <c>&lt;p&gt;</c> with HTML entities escaped.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EscapesParagraphContent()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("a < b & c"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("&lt;");
        await Assert.That(html).Contains("&amp;");
    }

    /// <summary>Leading YAML frontmatter is stripped before block-scanning so the <c>---</c> opener and key-value lines never reach the rendered article body.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StripsLeadingFrontmatter()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("---\ntitle: Home\nhide:\n  - navigation\n  - toc\n---\n\n# Hello"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<h1>");
        await Assert.That(html).Contains("Hello");
        await Assert.That(html).DoesNotContain("title: Home");
        await Assert.That(html).DoesNotContain("---");
    }

    /// <summary>A <c>&lt;div&gt;</c> opener (CommonMark Type 6 HTML block) is emitted verbatim instead of being paragraph-wrapped.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmitsType6HtmlBlockVerbatim()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("<div class=\"admonition info\">\n<p>inner</p>\n</div>"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<div class=\"admonition info\">");
        await Assert.That(html).DoesNotContain("<p><div");
        await Assert.That(html).DoesNotContain("&lt;div");
    }

    /// <summary>A <c>&lt;table&gt;</c> opener is recognized as a Type 6 HTML block.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmitsTableHtmlBlockVerbatim()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("<table>\n<tr><td>cell</td></tr>\n</table>"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<table>");
        await Assert.That(html).Contains("<td>cell</td>");
        await Assert.That(html).DoesNotContain("<p><table");
    }

    /// <summary>A <c>&lt;details&gt;&lt;summary&gt;</c> block is emitted verbatim.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmitsDetailsHtmlBlockVerbatim()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("<details>\n<summary>Click</summary>\nhidden\n</details>"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<details>");
        await Assert.That(html).Contains("<summary>Click</summary>");
        await Assert.That(html).DoesNotContain("<p><details");
    }

    /// <summary>A <c>&lt;pre&gt;</c> Type 1 block continues until the matching <c>&lt;/pre&gt;</c> regardless of intervening blank lines.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmitsType1PreBlockUntilCloseTag()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("<pre>\nfirst\n\nsecond\n</pre>"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<pre>");
        await Assert.That(html).Contains("first");
        await Assert.That(html).Contains("second");
        await Assert.That(html).Contains("</pre>");
        await Assert.That(html).DoesNotContain("<p>second");
    }

    /// <summary>A Type 6 HTML block ends at the first blank line; markdown after the blank line resumes normal rendering.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Type6BlockEndsAtBlankLine()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("<div>raw</div>\n\n# After"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<div>raw</div>");
        await Assert.That(html).Contains("<h1>");
        await Assert.That(html).Contains("After");
    }

    /// <summary>A leading <c>&lt;</c> with a non-tag-name byte right after (like <c>&lt; b</c>) falls through to paragraph + entity escape — does not open an HTML block.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BareAngleBracketDoesNotOpenHtmlBlock()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("< not-a-tag"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<p>");
        await Assert.That(html).Contains("&lt;");
    }

    /// <summary>
    /// Full reference-style links (<c>[text][label]</c> with a trailing <c>[label]: url</c> definition)
    /// resolve to <c>&lt;a&gt;</c> elements and the definition line is stripped from the output.
    /// </summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ResolvesFullReferenceStyleLinks()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("See [the docs][docs] for details.\n\n[docs]: https://example.com/docs"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<a href=\"https://example.com/docs\">");
        await Assert.That(html).Contains(">the docs</a>");
        await Assert.That(html).DoesNotContain("[docs]:");
    }

    /// <summary>Collapsed reference-style links (<c>[label][]</c>) reuse the visible label as the lookup key.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ResolvesCollapsedReferenceStyleLinks()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("Try [search][] later.\n\n[search]: /search/"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<a href=\"/search/\">");
        await Assert.That(html).Contains(">search</a>");
    }

    /// <summary>Shortcut reference-style links (<c>[label]</c> with no second bracket pair) resolve when the label maps to a definition.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ResolvesShortcutReferenceStyleLinks()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("Read the [intro] first.\n\n[intro]: /guide/intro/"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<a href=\"/guide/intro/\">");
        await Assert.That(html).Contains(">intro</a>");
    }

    /// <summary>Reference-link labels match case-insensitively and treat internal whitespace runs as a single space.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReferenceLabelsMatchCaseInsensitively()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("See [Docs][CORE doc].\n\n[core  doc]: index.md"u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<a href=\"index.md\">");
        await Assert.That(html).Contains(">Docs</a>");
    }

    /// <summary>4-space indented code blocks render as <c>&lt;pre&gt;&lt;code&gt;</c> with the indent stripped; the previous behaviour leaked them as paragraphs.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IndentedCodeRendersAsPreCodeBlock()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("Header line.\n\n    Install-Package ReactiveUI.WPF\n\nTrailing prose."u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<pre><code>Install-Package ReactiveUI.WPF\n</code></pre>");
        await Assert.That(html).DoesNotContain("<p>    Install-Package");
    }

    /// <summary>Multi-line indented blocks coalesce into a single <c>&lt;pre&gt;&lt;code&gt;</c>, with internal blank lines preserved as empty body lines (CommonMark §4.4).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IndentedCodePreservesInternalBlankLines()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render(":\n\n    line one\n\n    line three\n\nafter."u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("<pre><code>line one\n\nline three\n</code></pre>");
    }

    /// <summary>Definition titles are accepted by the parser; the href still resolves cleanly even when a title is present (titles are dropped pending native <c>LinkSpan</c> support).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReferenceDefinitionsAcceptTitles()
    {
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.Render("Visit [home][h].\n\n[h]: /home \"Home page\""u8, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(html).Contains("href=\"/home\"");
        await Assert.That(html).Contains(">home</a>");
    }

    /// <summary>Renders both line endings and preserves all headings on either side of the stack buffer limit.</summary>
    [Test]
    public void GeneratedHeadingDocumentsMatchTheirModel()
    {
        const int MaximumLines = 500;
        const int Samples = 80;
        Gen.Select(Gen.Int[0, MaximumLines], Gen.Bool).Sample(
            static (count, useCrlf) =>
            {
                var (source, expected) = CreateHeadings(count, useCrlf);
                ArrayBufferWriter<byte> writer = new();
                MarkdownRenderer.Render(source, writer);
                return writer.WrittenSpan.SequenceEqual(expected);
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>Renders after growing the cached buffer and after a document too large to cache.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task Render_ChangesInDocumentSize_PreserveOutput()
    {
        int[] sizes = [256, 257, 512, 4097, 257];
        ArrayBufferWriter<byte> writer = new();
        MarkdownRenderer.ClearBlockBuffer();
        var matched = true;
        foreach (var size in sizes)
        {
            writer.ResetWrittenCount();
            var (source, expected) = CreateHeadings(size, useCrlf: true);
            MarkdownRenderer.Render(source, writer);
            matched &= writer.WrittenSpan.SequenceEqual(expected);
        }

        await Assert.That(matched).IsTrue();
    }

    /// <summary>A writer that renders another document does not replace the active block descriptors.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task Render_ReentrantWriter_PreservesBothDocuments()
    {
        const int OuterCount = 330;
        const int InnerCount = 280;
        var (outerSource, outerExpected) = CreateHeadings(OuterCount, useCrlf: true);
        var (innerSource, innerExpected) = CreateHeadings(InnerCount, useCrlf: false);
        ArrayBufferWriter<byte> outer = new();
        ArrayBufferWriter<byte> inner = new();
        MarkdownRenderer.Render(outerSource, outer);
        outer.ResetWrittenCount();

        MarkdownRenderer.Render(outerSource, new ReentrantWriter(outer, () => MarkdownRenderer.Render(innerSource, inner)));

        await Assert.That(outer.WrittenSpan.SequenceEqual(outerExpected)).IsTrue();
        await Assert.That(inner.WrittenSpan.SequenceEqual(innerExpected)).IsTrue();
    }

    /// <summary>Builds a heading sequence and the corresponding HTML without running the renderer.</summary>
    /// <param name="count">Number of headings.</param>
    /// <param name="useCrlf">Whether to separate headings with CRLF.</param>
    /// <returns>Markdown and expected HTML bytes.</returns>
    private static (byte[] Source, byte[] Expected) CreateHeadings(int count, bool useCrlf)
    {
        var newline = useCrlf ? "\r\n" : "\n";
        var source = new StringBuilder();
        var expected = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            if (i != 0)
            {
                _ = source.Append(newline);
            }

            if ((i & 1) == 0)
            {
                _ = source.Append("# Café");
                _ = expected.Append("<h1>Café</h1>\n");
            }
            else
            {
                _ = source.Append("## A & B");
                _ = expected.Append("<h2>A &amp; B</h2>\n");
            }
        }

        return (Encoding.UTF8.GetBytes(source.ToString()), Encoding.UTF8.GetBytes(expected.ToString()));
    }

    /// <summary>Renders an inner page on the first request for outer destination space.</summary>
    /// <param name="writer">Output for the outer page.</param>
    /// <param name="renderInner">Callback that renders the inner page.</param>
    private sealed class ReentrantWriter(ArrayBufferWriter<byte> writer, Action renderInner) : IBufferWriter<byte>
    {
        /// <summary>Pending inner render.</summary>
        private Action? _renderInner = renderInner;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Advance(int count) => writer.Advance(count);

        /// <inheritdoc/>
        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            RenderInnerOnce();
            return writer.GetMemory(sizeHint);
        }

        /// <inheritdoc/>
        public Span<byte> GetSpan(int sizeHint = 0)
        {
            RenderInnerOnce();
            return writer.GetSpan(sizeHint);
        }

        /// <summary>Runs the pending inner render if it has not run yet.</summary>
        private void RenderInnerOnce()
        {
            var render = _renderInner;
            _renderInner = null;
            render?.Invoke();
        }
    }
}
