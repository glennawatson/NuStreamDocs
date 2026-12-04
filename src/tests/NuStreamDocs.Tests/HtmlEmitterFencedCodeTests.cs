// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Html;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Tests;

/// <summary>End-to-end tests exercising HtmlEmitter fenced-code paths.</summary>
public class HtmlEmitterFencedCodeTests
{
    /// <summary>Maximum Heading Level used by the test cases.</summary>
    private const int MaximumHeadingLevel = 6;

    /// <summary>Renders a fenced code block with a language tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FencedCodeWithLanguage()
    {
        var html = Render("```cs\nvar x = 1;\n```\n");
        await Assert.That(html).Contains("<pre><code class=\"language-cs\">");
        await Assert.That(html).Contains("var x = 1;");
        await Assert.That(html).Contains("</code></pre>");
    }

    /// <summary>Tabs delimit a fenced code language and any trailing metadata.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TabsSeparateLanguageAndMetadata()
    {
        var html = Render("```\tcs\t \ttitle=\"Sample\"\t\ncode\n```\n");

        await Assert.That(html).Contains("<pre><code class=\"language-cs\" data-info=\"title=&quot;Sample&quot;\">");
    }

    /// <summary>A literal quote in the info token stays inside the emitted attribute.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task QuotedLanguageTokenIsEscapedAsAttributeText()
    {
        var html = Render("```c\"sharp\ncode\n```\n");

        await Assert.That(html).Contains("<pre><code class=\"language-c&quot;sharp\">");
    }

    /// <summary>Emitting a span fragment keeps code content even if the opener was omitted.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CodeContentFragmentRemainsVisible()
    {
        var source = "```\n*body*\n```\n"u8;
        ArrayBufferWriter<BlockSpan> blocks = new();
        _ = BlockScanner.Scan(source, blocks);
        ArrayBufferWriter<byte> html = new();

        HtmlEmitter.Emit(source, blocks.WrittenSpan.Slice(1, 1), html);

        await Assert.That(Encoding.UTF8.GetString(html.WrittenSpan)).IsEqualTo("<p><em>body</em></p>\n");
    }

    /// <summary>When a caller omits a closing descriptor, the next non-code block still renders.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FenceFragmentDoesNotConsumeFollowingHeading()
    {
        const int OpenerAndBody = 2;
        var source = "```\nbody\n```\n# Next\n"u8;
        ArrayBufferWriter<BlockSpan> blocks = new();
        _ = BlockScanner.Scan(source, blocks);
        ReadOnlySpan<BlockSpan> withoutCloser = [.. blocks.WrittenSpan[..OpenerAndBody], blocks.WrittenSpan[^1]];
        ArrayBufferWriter<byte> html = new();

        HtmlEmitter.Emit(source, withoutCloser, html);

        await Assert.That(Encoding.UTF8.GetString(html.WrittenSpan)).IsEqualTo("<pre><code>body\n</code></pre>\n<h1>Next</h1>\n");
    }

    /// <summary>Renders a fenced code block with no language.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FencedCodeNoLanguage()
    {
        var html = Render("```\nplain\n```\n");
        await Assert.That(html).Contains("<pre><code>");
        await Assert.That(html).Contains("plain");
    }

    /// <summary>Tilde fences also produce a code block.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TildeFences()
    {
        var html = Render("~~~py\nprint(1)\n~~~\n");
        await Assert.That(html).Contains("language-py");
    }

    /// <summary>A fence with no closing line runs to the end of the document and its content is emitted once.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnclosedFenceEmitsContentOnce()
    {
        var html = Render("```\nfirst\nsecond");
        await Assert.That(html).IsEqualTo("<pre><code>first\nsecond\n</code></pre>\n");
    }

    /// <summary>A fence opener that is the last line emits an empty code block.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnclosedFenceOpenerAloneEmitsEmptyBlock()
    {
        var html = Render("```");
        await Assert.That(html).IsEqualTo("<pre><code></code></pre>\n");
    }

    /// <summary>Code body characters needing escape are escaped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EscapesCodeBody()
    {
        var html = Render("```\n<div>\n```\n");
        await Assert.That(html).Contains("&lt;div&gt;");
    }

    /// <summary>Headings of various levels render with the right tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HeadingLevels()
    {
        var html = Render("# h1\n## h2\n### h3\n#### h4\n##### h5\n###### h6\n");
        for (var i = 1; i <= MaximumHeadingLevel; i++)
        {
            await Assert.That(html).Contains($"<h{i}>");
        }
    }

    /// <summary>Helper that runs the full block→inline→HTML pipeline.</summary>
    /// <param name="markdown">UTF-8 markdown source.</param>
    /// <returns>Rendered HTML string.</returns>
    private static string Render(string markdown)
    {
        var bytes = Encoding.UTF8.GetBytes(markdown);
        ArrayBufferWriter<BlockSpan> blockSink = new();
        _ = BlockScanner.Scan(bytes, blockSink);
        ArrayBufferWriter<byte> htmlSink = new();
        HtmlEmitter.Emit(bytes, blockSink.WrittenSpan, htmlSink);
        return Encoding.UTF8.GetString(htmlSink.WrittenSpan);
    }
}
