// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Search.Tests;

/// <summary>Unit tests for <c>HtmlTextExtractor</c>.</summary>
public class HtmlTextExtractorTests
{
    /// <summary>Plain HTML should reduce to its visible text.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExtractsVisibleText()
    {
        var (text, title) = Extract("<p>hello <em>world</em></p>"u8);
        await Assert.That(text).IsEqualTo("hello world");
        await Assert.That(title).IsEqualTo(string.Empty);
    }

    /// <summary>The first H1 should land in the title slot, body still includes its text.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CapturesFirstH1AsTitle()
    {
        var (text, title) = Extract("<h1>Greetings</h1><p>body text</p><h1>Second</h1>"u8);
        await Assert.That(title).IsEqualTo("Greetings");
        await Assert.That(text).Contains("Greetings");
        await Assert.That(text).Contains("body text");
    }

    /// <summary>The title is independent of the sink and excludes bytes already written by the caller.</summary>
    /// <param name="wrappedSink">Whether the supplied writer only exposes the buffer writer interface.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AppendingToEitherSinkReturnsOnlyTheFirstHeading(bool wrappedSink)
    {
        ArrayBufferWriter<byte> buffer = new();
        buffer.Write("prefix:"u8);
        IBufferWriter<byte> sink = wrappedSink ? new ForwardingWriter(buffer) : buffer;

        var title = HtmlTextExtractor.Extract("start<h1> \tfirst <b>part</b> </h1><h1>second</h1><h1>third"u8, sink);

        await Assert.That(Encoding.UTF8.GetString(buffer.WrittenSpan)).IsEqualTo("prefix:start first part secondthird");
        buffer.Clear();
        await Assert.That(Encoding.UTF8.GetString(title)).IsEqualTo(" first part ");
    }

    /// <summary>Script and style blocks should be dropped from the visible text.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DropsScriptAndStyle()
    {
        var (text, _) =
            Extract("<p>visible</p><script>var hidden=1;</script><style>.x{color:red}</style><p>also visible</p>"u8);
        await Assert.That(text).Contains("visible");
        await Assert.That(text).DoesNotContain("hidden");
        await Assert.That(text).DoesNotContain("color:red");
    }

    /// <summary>Whitespace runs should collapse to a single space.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CollapsesWhitespace()
    {
        var (text, _) = Extract("<p>a  \n\t b</p>"u8);
        await Assert.That(text).IsEqualTo("a b");
    }

    /// <summary>Tag matching ignores ASCII case; a stray closing heading does not consume the title slot.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Extract_UppercaseTagsAndStrayClose_KeepsFirstHeading()
    {
        var (text, title) = Extract("</h1><SCRIPT>hidden</SCRIPT><STYLE>hidden</STYLE><H1>Title One</H1> <h1>Title Two</h1>"u8);

        await Assert.That(text).IsEqualTo("Title One Title Two");
        await Assert.That(title).IsEqualTo("Title One");
    }

    /// <summary>Tag names end at punctuation, another encoding, or the end of the input.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Extract_IncompleteTags_PreservesPrecedingVisibleText()
    {
        var (text, title) = Extract("<0tag></0tag><_></_><é></é><a^></a^><9></9>okay<"u8);
        var (afterName, _) = Extract("okay<hx"u8);

        await Assert.That(text).IsEqualTo("okay");
        await Assert.That(title).IsEqualTo(string.Empty);
        await Assert.That(afterName).IsEqualTo("okay");
    }

    /// <summary>Quoted attribute contents are excluded while the actual heading text remains indexed.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task QuotedGreaterThanIsNotATagBoundary()
    {
        var (text, title) = Extract("<h1 data-label='left > right'>Page title</h1> <p>page content</p>"u8);

        await Assert.That(text).IsEqualTo("Page title page content");
        await Assert.That(title).IsEqualTo("Page title");
    }

    /// <summary>Less-than signs in a script or stylesheet do not consume the closing tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RawTextBlocksResumeAtTheirOwnClosingTags()
    {
        var (text, title) = Extract("<script>if (left<right) { x = y; }</script><style>.x{content:'<label'}</style><h1>Visible</h1>"u8);

        await Assert.That(text).IsEqualTo("Visible");
        await Assert.That(title).IsEqualTo("Visible");
    }

    /// <summary>A custom tag with an H1 or script prefix is not a built-in HTML element.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CustomElementNamesDoNotActLikeBuiltInTags()
    {
        var (text, title) = Extract("<h1-widget>Widget</h1-widget> <script-label>Label</script-label> <h1>Heading</h1>"u8);

        await Assert.That(text).IsEqualTo("Widget Label Heading");
        await Assert.That(title).IsEqualTo("Heading");
    }

    /// <summary>Figures and quotes inside an HTML comment stay outside the index.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CommentsDoNotContributeVisibleText()
    {
        var (text, title) = Extract("<!-- editor's note: 3 > 2 --> <h1>Heading</h1>"u8);

        await Assert.That(text).IsEqualTo("Heading");
        await Assert.That(title).IsEqualTo(text);
    }

    /// <summary>Unfinished markup stays hidden and only the matching closing tag resumes visible text.</summary>
    /// <param name="html">Markup to index.</param>
    /// <param name="expected">Expected visible text.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("before<!-- unfinished > note", "before")]
    [Arguments("before<script>", "before")]
    [Arguments("before<script>unclosed", "before")]
    [Arguments("before<script>unfinished </", "before")]
    [Arguments("before<style>unfinished</style ", "before")]
    [Arguments("before<script>hidden</style>still hidden</script> after", "before after")]
    public async Task RawMarkupStopsOnlyAtItsOwnTerminator(string html, string expected)
    {
        var (text, _) = Extract(Encoding.UTF8.GetBytes(html));

        await Assert.That(text).IsEqualTo(expected);
    }

    /// <summary>Mixed-case headings, either attribute quote, and inline descendants round-trip their visible Unicode text.</summary>
    /// <param name="cancellationToken">Cancellation for the generated inputs.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void IndexedTextMatchesTheVisibleDocumentModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, 10_000], Gen.Bool, Gen.Bool, Gen.Bool).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (id, upperCase, doubleQuote, hasGreaterThan) = sample;
                var tag = upperCase ? "H1" : "h1";
                var quote = doubleQuote ? '"' : '\'';
                var attribute = hasGreaterThan ? "left > right" : "left right";
                var expectedTitle = $"Édition {id}";
                var source = $"<{tag} data-note={quote}{attribute}{quote}>{expectedTitle}</{tag}>\n<p>Éléments <em>visibles</em></p>";
                var (text, title) = Extract(Encoding.UTF8.GetBytes(source));
                return title == expectedTitle && text == $"{expectedTitle} Éléments visibles";
            },
            iter: 256);

    /// <summary>Adjacent whitespace collapses to one space without changing long words in headings or body text.</summary>
    /// <param name="cancellationToken">Cancellation for the generated inputs.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ProseAndHeadingsNormalizeWhitespaceAcrossLongRuns(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[245, 520], Gen.OneOf(" ", "  ", " \t ", "\r\n", "\n  "), Gen.Bool)
            .Sample(
                sample =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (length, delimiter, splitMarkup) = sample;
                    var lead = new string('a', length);
                    var middle = splitMarkup ? "<em>two words</em>" : "two words";
                    var (body, title) = Extract(Encoding.UTF8.GetBytes($"<h1>{lead}{delimiter}{middle}{delimiter}é</h1> end"));
                    var normalized = $"{lead} two words é";
                    return title == normalized && body == $"{normalized} end";
                },
                seed: "0000007mYRGG",
                iter: 256);

    /// <summary>Single-letter tags with and without attributes preserve the visible text.</summary>
    /// <param name="cancellationToken">Cancellation for the generated inputs.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ShortTagsPreserveTheHeadingAndVisibleText(CancellationToken cancellationToken) =>
        Gen.Select(Gen.OneOf("a", "B", "h", "i", "p", "Q", "s"), Gen.Bool, Gen.Int[0, 10_000]).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (tag, withAttribute, id) = sample;
                var opening = withAttribute ? $"<{tag} data-note='left > right'>" : $"<{tag}>";
                var heading = $"Édition {id}";
                var source = $"{opening}before</{tag}> <h1>{heading} {opening}body</{tag}></h1><script>hidden</script> after";
                var (text, title) = Extract(Encoding.UTF8.GetBytes(source));
                return title == $"{heading} body" && text == $"before {heading} body after";
            },
            iter: 128);

    /// <summary>Convenience: extract and decode.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <returns>Tuple of decoded body text and title string.</returns>
    private static (string Text, string Title) Extract(ReadOnlySpan<byte> html)
    {
        ArrayBufferWriter<byte> sink = new();
        var titleBytes = HtmlTextExtractor.Extract(html, sink);
        return (Encoding.UTF8.GetString(sink.WrittenSpan), Encoding.UTF8.GetString(titleBytes));
    }

    /// <summary>Exposes a buffer as a write-only sink.</summary>
    /// <param name="buffer">Destination for written bytes.</param>
    private sealed class ForwardingWriter(ArrayBufferWriter<byte> buffer) : IBufferWriter<byte>
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Advance(int count) => buffer.Advance(count);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Memory<byte> GetMemory(int sizeHint = 0) => buffer.GetMemory(sizeHint);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Span<byte> GetSpan(int sizeHint = 0) => buffer.GetSpan(sizeHint);
    }
}
