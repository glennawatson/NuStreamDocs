// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.MarkdownExtensions.MdInHtml;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Behavior tests for <c>MdInHtmlRewriter</c>.</summary>
public class MdInHtmlRewriterTests
{
    /// <summary>Body surrounded by blank lines.</summary>
    private const string PaddedBody = "\n\nx\n\n";

    /// <summary>Attribute enabling Markdown parsing.</summary>
    private const string MarkdownAttribute = "markdown=\"1\"";

    /// <summary>A <c>markdown="1"</c> attribute is stripped and blank lines pad the body.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MarkdownAttributeIsStrippedAndBodyPadded()
    {
        const string Source = "<div markdown=\"1\">**bold**</div>";
        const string Expected = "<div>\n\n**bold**\n\n</div>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Expected);
    }

    /// <summary><c>markdown="block"</c> and <c>markdown="span"</c> both trigger.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BlockAndSpanValuesTrigger()
    {
        await Assert.That(Rewrite("<section markdown=\"block\">x</section>"))
            .IsEqualTo("<section>\n\nx\n\n</section>");
        await Assert.That(Rewrite("<span markdown=\"span\">x</span>"))
            .IsEqualTo("<span>\n\nx\n\n</span>");
    }

    /// <summary>Other attributes on the open tag are preserved.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OtherAttributesArePreserved()
    {
        const string Source = "<div class=\"note\" markdown=\"1\" id=\"n1\">x</div>";
        const string Expected = "<div class=\"note\" id=\"n1\">\n\nx\n\n</div>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Expected);
    }

    /// <summary>Nested same-name tags are matched by depth.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NestedSameNameTagsBalance()
    {
        const string Source = "<div markdown=\"1\"><div>inner</div>outer</div>";
        const string Expected = "<div>\n\n<div>inner</div>outer\n\n</div>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Expected);
    }

    /// <summary>Common indentation is removed while deeper indentation, blank lines, and CRLF are retained.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_IndentedCustomTag_PreservesRelativeIndentation()
    {
        const string Source = "<X-unit_2 markdown=\"1\">\r\n\t\tfirst\r\n\r\n    \tsecond</X-unit_2>";
        const string Expected = "<X-unit_2>\n\n\r\nfirst\r\n\r\n  \tsecond\n\n</X-unit_2>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Expected);
    }

    /// <summary>Balances child tags of the same name when the opening tag includes whitespace before attributes.</summary>
    /// <param name="separator">Whitespace after the nested tag name.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(" ")]
    [Arguments("\t")]
    [Arguments("\n")]
    public async Task Rewrite_NestedTagWithAttributes_BalancesOutermostBlock(string separator)
    {
        var child = $"<section{separator}id=\"inner\">content</section>";
        await Assert.That(Rewrite($"<section markdown=\"1\">{child}more</section>"))
            .IsEqualTo($"<section>\n\n{child}more\n\n</section>");
    }

    /// <summary>Malformed tags cannot cause the rewriter to consume unrelated text.</summary>
    /// <param name="source">HTML fragment with incomplete or nonmatching tags.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("literal <")]
    [Arguments("literal <tag")]
    [Arguments("<div markdown=>text</div>")]
    [Arguments("<div markdown=\"1\">text</div")]
    [Arguments("<div markdown=\"1\">text</divider>")]
    [Arguments("<div markdown=\"1\"><divider>text")]
    [Arguments("<div markdown=\"1\">content</div ")]
    [Arguments("<div markdown=\"1\"><div ")]
    public async Task Rewrite_TruncatedOrWrongClosingTag_PreservesInput(string source) =>
        await Assert.That(Rewrite(source)).IsEqualTo(source);

    /// <summary>Whitespace-only content does not invent any dedented text.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_WhitespaceOnlyBody_RetainsBodyBytes() =>
        await Assert.That(Rewrite("<div markdown=\"1\">\n \t\n</div>")).IsEqualTo("<div>\n\n\n \t\n\n\n</div>");

    /// <summary>A non-recognized <c>markdown</c> value (e.g. <c>0</c>) leaves the tag alone.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnrecognizedValueIsIgnored()
    {
        const string Source = "<div markdown=\"0\">leave me</div>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Source);
    }

    /// <summary>Tags without the attribute pass through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TagsWithoutAttributeArePreserved()
    {
        const string Source = "<div class=\"x\">**not parsed**</div>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Source);
    }

    /// <summary>Fenced code blocks pass through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FencedCodePassesThrough()
    {
        const string Source = "```\n<div markdown=\"1\">x</div>\n```";
        await Assert.That(Rewrite(Source)).IsEqualTo(Source);
    }

    /// <summary>Plain text round-trips byte-for-byte.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PlainTextRoundTrips()
    {
        const string Source = "Just regular markdown text.";
        await Assert.That(Rewrite(Source)).IsEqualTo(Source);
    }

    /// <summary>The plugin probe recognizes bare and assigned attributes but not longer names or incomplete tokens.</summary>
    /// <param name="source">Markdown or HTML to scan.</param>
    /// <param name="expected">Whether the plugin should inspect the source further.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<div class=\"grid cards\" markdown>", true)]
    [Arguments("<div markdown=\"1\">", true)]
    [Arguments("<div markdown id=\"x\">", true)]
    [Arguments("<div markdown\tid=\"x\">", true)]
    [Arguments("<div markdown\rid=\"x\">", true)]
    [Arguments("<div markdown\nid=\"x\">", true)]
    [Arguments("<div markdown\vid=\"x\">", false)]
    [Arguments("<div markdown\fid=\"x\">", false)]
    [Arguments("<div markdownish=\"x\" markdown>", true)]
    [Arguments("<div data-markdown-id=\"x\">y</div>", false)]
    [Arguments("<div markdown", false)]
    [Arguments("<div markdownx", false)]
    [Arguments("<br>", false)]
    public async Task MarkdownAttributeProbeHonorsTokenBoundaries(string source, bool expected) =>
        await Assert.That(new MdInHtmlPlugin().NeedsRewrite(Encoding.UTF8.GetBytes(source))).IsEqualTo(expected);

    /// <summary>Empty input yields empty output.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyInputEmptyOutput() => await Assert.That(Rewrite(string.Empty)).IsEqualTo(string.Empty);

    /// <summary>An open tag with no matching close passes through unchanged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnmatchedOpenPassesThrough()
    {
        const string Source = "<div markdown=\"1\">unterminated";
        await Assert.That(Rewrite(Source)).IsEqualTo(Source);
    }

    /// <summary>Less-than not followed by a tag-name letter passes through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LessThanNotTagName() =>
        await Assert.That(Rewrite("<5 less than")).IsEqualTo("<5 less than");

    /// <summary>Open tag without a closer is left untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OpenTagWithoutClose() =>
        await Assert.That(Rewrite("<div markdown=\"1\"")).Contains(MarkdownAttribute);

    /// <summary>Tag with markdown attribute but no matching close stays untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoMatchingCloseTag() =>
        await Assert.That(Rewrite("<div markdown=\"1\">body")).Contains(MarkdownAttribute);

    /// <summary>Unquoted markdown attribute is not recognized.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnquotedAttribute() =>
        await Assert.That(Rewrite("<div markdown=1>x</div>")).IsEqualTo("<div markdown=1>x</div>");

    /// <summary>Close tag with whitespace inside the angle bracket is recognized.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CloseTagWithWhitespace() =>
        await Assert.That(Rewrite("<div markdown=\"1\">x</div >")).Contains(PaddedBody);

    /// <summary>Close tag with non-whitespace inside the angle bracket is rejected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CloseTagWithGarbage() =>
        await Assert.That(Rewrite("<div markdown=\"1\">x</divx>")).Contains(MarkdownAttribute);

    /// <summary>Tag with tab between attributes is handled.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TagWithTabBetweenAttributes() =>
        await Assert.That(Rewrite("<div\tmarkdown=\"1\">x</div>")).Contains(PaddedBody);

    /// <summary>Open tag with attribute on a new line.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OpenTagWithNewlineWhitespace() =>
        await Assert.That(Rewrite("<div\nmarkdown=\"1\">x</div>")).Contains(PaddedBody);

    /// <summary>Self-closing tag (no body) is left untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SelfClosingNotRewritten() =>
        await Assert.That(Rewrite("<br markdown=\"1\"/>")).Contains(MarkdownAttribute);

    /// <summary>Tag whose name continues with digits and hyphens is recognized.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TagNameWithDigitsAndHyphens() =>
        await Assert.That(Rewrite("<my-tag2 markdown=\"1\">x</my-tag2>")).Contains(PaddedBody);

    /// <summary>Open tag at end of input without close angle is left alone.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OpenTagAtEndOfInput() =>
        await Assert.That(Rewrite("<div ")).IsEqualTo("<div ");

    /// <summary>Markdown attribute with no value at end of input.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MarkdownAttrAtEnd() =>
        await Assert.That(Rewrite("<div markdown=")).IsEqualTo("<div markdown=");

    /// <summary>Markdown attribute with no closing quote is rejected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MarkdownAttrUnclosedQuote() =>
        await Assert.That(Rewrite("<div markdown=\"1>body</div>")).IsEqualTo("<div markdown=\"1>body</div>");

    /// <summary>Bare <c>markdown</c> attribute (no value) is recognised and stripped — the shorthand mkdocs-material conventions emit, e.g. <c>&lt;div class="grid cards" markdown&gt;</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BareMarkdownAttributeIsRecognised()
    {
        const string Source = "<div markdown>**bold**</div>";
        const string Expected = "<div>\n\n**bold**\n\n</div>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Expected);
    }

    /// <summary>Bare <c>markdown</c> at end of attribute area, after another attribute, is recognised.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BareMarkdownAfterClassAttribute()
    {
        const string Source = "<div class=\"grid cards\" markdown>**bold**</div>";
        const string Expected = "<div class=\"grid cards\">\n\n**bold**\n\n</div>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Expected);
    }

    /// <summary>Bare <c>markdown</c> followed by another attribute is recognised.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BareMarkdownFollowedByAnotherAttribute()
    {
        const string Source = "<div markdown class=\"hero\">x</div>";
        const string Expected = "<div class=\"hero\">\n\nx\n\n</div>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Expected);
    }

    /// <summary>Attribute with a name that *starts* with <c>markdown</c> (e.g. <c>markdownish</c>) is left alone.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AttributeNameContainingMarkdownIsNotMatched()
    {
        const string Source = "<div markdownish=\"1\">x</div>";
        await Assert.That(Rewrite(Source)).IsEqualTo(Source);
    }

    /// <summary>Rewrites <paramref name="input"/> via <c>MdInHtmlRewriter</c>.</summary>
    /// <param name="input">Markdown source.</param>
    /// <returns>Rewritten text.</returns>
    private static string Rewrite(string input)
    {
        var bytes = Encoding.UTF8.GetBytes(input);
        ArrayBufferWriter<byte> sink = new(Math.Max(bytes.Length, 1));
        MdInHtmlRewriter.Rewrite(bytes, sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
