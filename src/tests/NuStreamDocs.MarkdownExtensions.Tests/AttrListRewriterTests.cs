// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.MarkdownExtensions.AttrList;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Behavior tests for <c>AttrListRewriter</c>.</summary>
public class AttrListRewriterTests
{
    /// <summary>Expected image width attribute.</summary>
    private const string WidthAttribute = "width=\"700\"";

    /// <summary>Image carrying the expected width attribute.</summary>
    private const string SizedImage = "<img src=\"x.png\" alt=\"x\" width=\"700\">";

    /// <summary>A heading with a trailing <c>{: #id .class }</c> token lifts both onto the opening tag.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LiftsBlockIdAndClass()
    {
        var output = Rewrite("<h1>Heading {: #intro .lead }</h1>");
        await Assert.That(output).IsEqualTo("<h1 id=\"intro\" class=\"lead\">Heading</h1>");
    }

    /// <summary>An anchor followed by a <c>{: target="_blank" }</c> token lifts the kv pair.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LiftsInlinePairedKeyValue()
    {
        var output = Rewrite("<p>See <a href=\"https://x.test\">here</a>{: target=\"_blank\" } for more.</p>");
        await Assert.That(output).Contains("<a href=\"https://x.test\" target=\"_blank\">here</a>");
        await Assert.That(output).DoesNotContain("{:");
    }

    /// <summary>An <c>img</c> followed by a <c>{: }</c> token lifts the attribute onto the void element.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LiftsInlineVoidAttribute()
    {
        var output = Rewrite("<p><img src=\"/x.png\" alt=\"x\">{: .hero }</p>");
        await Assert.That(output).Contains("<img src=\"/x.png\" alt=\"x\" class=\"hero\">");
    }

    /// <summary>An existing class attribute is appended to (not overwritten by) attr-list classes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AppendsClassAttribute()
    {
        var output = Rewrite("<p class=\"existing\">Text {: .extra }</p>");
        await Assert.That(output).Contains("class=\"existing extra\"");
    }

    /// <summary>Unusual but valid tag and attribute forms preserve visible text and existing attributes.</summary>
    /// <param name="source">Rendered HTML with an attr list.</param>
    /// <param name="expected">Expected merged HTML.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<li hidden>entry {: .lead }</li>", "<li hidden class=\"lead\">entry</li>")]
    [Arguments("<q cite='note'>text</q>{: .lead }", "<q cite='note' class=\"lead\">text</q>")]
    [Arguments("<q cite='two words &amp; one'>text</q>{: .lead }", "<q cite='two words &amp; one' class=\"lead\">text</q>")]
    [Arguments("<q cite = 'two words'>text</q>{: .lead }", "<q cite='two words' class=\"lead\">text</q>")]
    [Arguments("<p class='before\"after &amp;'>text {: .lead }</p>", "<p class=\"before&quot;after &amp; lead\">text</p>")]
    [Arguments("<p CLASS='before' TITLE = \"was\">text {: .lead title=next }</p>", "<p class=\"before lead\" title=\"next\">text</p>")]
    [Arguments("<abbr title=\"name\">text</abbr>{: .lead }", "<abbr title=\"name\" class=\"lead\">text</abbr>")]
    [Arguments("<img src=\"x\"><q>text</q>{: .lead }", "<img src=\"x\"><q class=\"lead\">text</q>")]
    [Arguments("<img />{: .lead }", "<img class=\"lead\" />")]
    public async Task Rewrite_MergedList_RetainsExistingAttributeForms(string source, string expected) =>
        await Assert.That(Rewrite(source)).IsEqualTo(expected);

    /// <summary>Malformed open tags, unsupported braces and dangling markers stay literal.</summary>
    /// <param name="source">Incomplete tag or ordinary brace expression with no attribute directive.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<p {: .lead")]
    [Arguments("<img {: .lead")]
    [Arguments("<q {: .lead")]
    [Arguments("<q>text</q")]
    [Arguments("<q>text</q>{ ")]
    [Arguments("<p>body {1}</p>")]
    [Arguments("<p>body {1}{2}</p>")]
    [Arguments("<p>text {: .lead } <em>extra</em></p>")]
    public async Task Rewrite_MalformedOrOrdinaryBraceInput_PreservesText(string source) =>
        await Assert.That(Rewrite(source)).IsEqualTo(source);

    /// <summary>Recognizes bare attribute keys while skipping ordinary braces and truncated brace openers.</summary>
    /// <param name="html">Rendered page fragment.</param>
    /// <param name="expected">Whether the page may contain a marker.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("{", false)]
    [Arguments("{1}", false)]
    [Arguments("{1}{width=24}", true)]
    [Arguments("{WIDTH=24}", true)]
    [Arguments("{_role=note}", true)]
    public async Task NeedsRewrite_BareKeyShorthand_RecognizesOnlyAttributeStarts(string html, bool expected) =>
        await Assert.That(AttrListRewriter.NeedsRewrite(Encoding.UTF8.GetBytes(html))).IsEqualTo(expected);

    /// <summary>HTML without the <c>{:</c> marker is left untouched.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PassesThroughWhenNoMarker() =>
        await Assert.That(AttrListRewriter.NeedsRewrite("<h1>Heading</h1><p>Body</p>"u8)).IsFalse();

    /// <summary>The <c>{#id}</c> shorthand triggers the <see cref="AttrListRewriter.NeedsRewrite"/> gate so the rewriter actually runs on pages that only contain the colon-less form.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NeedsRewriteAcceptsHashShorthand() =>
        await Assert.That(AttrListRewriter.NeedsRewrite("<p><a href=\"\"></a>{#T:Foo}</p>"u8)).IsTrue();

    /// <summary>The <c>{.class}</c> shorthand triggers <see cref="AttrListRewriter.NeedsRewrite"/> alongside the hash form.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NeedsRewriteAcceptsDotShorthand() =>
        await Assert.That(AttrListRewriter.NeedsRewrite("<p><span></span>{.callout}</p>"u8)).IsTrue();

    /// <summary>
    /// End-to-end: pages whose only marker is the <c>{#id}</c> shorthand pass the
    /// <see cref="AttrListRewriter.NeedsRewrite"/> gate and are rewritten by
    /// <see cref="AttrListRewriter.RewriteInto"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FullPipelineLiftsHashShorthandWithMethodSignature()
    {
        const string Html =
            "<p><a href=\"\"></a>{#M:Foo.Bar.Baz(Foo.IThing)}</p>";
        await Assert.That(AttrListRewriter.NeedsRewrite("<p><a href=\"\"></a>{#M:Foo.Bar.Baz(Foo.IThing)}</p>"u8)).IsTrue();

        var output = Rewrite(Html);
        await Assert.That(output).Contains("id=\"M:Foo.Bar.Baz(Foo.IThing)\"");
        await Assert.That(output).DoesNotContain("{#M:");
    }

    /// <summary>The mkdocs-material shorthand <c>{ .class }</c> (open-brace + space, no colon) is recognized.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SpaceFormLiftsClass()
    {
        var output = Rewrite("<p><a href=\"/get-started/\">Get started</a>{ .md-button .md-button--primary }</p>");
        await Assert.That(output)
            .Contains("<a href=\"/get-started/\" class=\"md-button md-button--primary\">Get started</a>");
        await Assert.That(output).DoesNotContain("{ .md-button");
    }

    /// <summary>The space form lifts a key/value pair onto a paired inline element.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SpaceFormLiftsInlinePairedKeyValue()
    {
        var output = Rewrite("<p><a href=\"https://x.test\">here</a>{ target=\"_blank\" }</p>");
        await Assert.That(output).Contains("<a href=\"https://x.test\" target=\"_blank\">here</a>");
        await Assert.That(output).DoesNotContain("{ target=");
    }

    /// <summary>The space form lifts <c>#id</c> tokens onto block elements.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SpaceFormLiftsBlockId()
    {
        var output = Rewrite("<h1>Heading { #intro }</h1>");
        await Assert.That(output).Contains("id=\"intro\"");
    }

    /// <summary>The space form applies classes to inline SVG so icon shortcodes can size correctly.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SpaceFormLiftsSvgClasses()
    {
        var output = Rewrite("<p><svg viewBox=\"0 0 24 24\"></svg>{ .lg .middle }</p>");
        await Assert.That(output).Contains("<svg viewBox=\"0 0 24 24\" class=\"lg middle\"></svg>");
        await Assert.That(output).DoesNotContain("{ .lg .middle }");
    }

    /// <summary>An incidental <c>{ </c> in a code block (no attr-list lead bytes after the brace) is left alone.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IncidentalBraceInCodeBlockIsIgnored()
    {
        // The gate is permissive (any `{ ` triggers it) but the per-position matcher rejects
        // because `{ foo:` parses as kv-pair rather than an attr-list lead, and the body
        // contains a closing tag's `<` before the marker would close.
        const string Html = "<pre><code>var x = { foo: 1 };</code></pre>";
        var output = Rewrite(Html);
        await Assert.That(output).IsEqualTo(Html);
    }

    /// <summary>The shorthand <c>{#id}</c> (no leading colon or whitespace) lifts the id onto the enclosing block.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HashShorthandLiftsBlockId()
    {
        var output = Rewrite("<p><a href=\"\"></a>{#T:Akavache.NewtonsoftJson.AkavacheBuilderExtensions}</p>");
        await Assert.That(output).Contains("id=\"T:Akavache.NewtonsoftJson.AkavacheBuilderExtensions\"");
        await Assert.That(output).DoesNotContain("{#T:");
    }

    /// <summary>Method-shape ids that include parentheses round-trip through the shorthand path.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HashShorthandLiftsBlockIdWithParens()
    {
        var output =
            Rewrite(
                "<p><a href=\"\"></a>{#M:Akavache.EncryptedSqlite3.AkavacheBuilderExtensions.WithEncryptedSqliteProvider(Akavache.IAkavacheBuilder)}</p>");
        await Assert.That(output)
            .Contains(
                "id=\"M:Akavache.EncryptedSqlite3.AkavacheBuilderExtensions.WithEncryptedSqliteProvider(Akavache.IAkavacheBuilder)\"");
        await Assert.That(output).DoesNotContain("{#M:");
    }

    /// <summary>The mkdocs-material image-attribute shorthand <c>{ width="700" }</c> attaches a quoted kv to the preceding image.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SpaceFormLiftsQuotedKvOntoImg()
    {
        var output = Rewrite("<p><img src=\"x.png\" alt=\"x\">{ width=\"700\" }</p>");
        await Assert.That(output).Contains(SizedImage);
        await Assert.That(output).DoesNotContain("&quot;");
    }

    /// <summary>The bare-shorthand <c>{key="val"}</c> (no leading whitespace, no colon) attaches to the preceding image.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BareShorthandLiftsQuotedKvOntoImg()
    {
        var output = Rewrite("<p><img src=\"x.png\" alt=\"x\">{width=\"700\"}</p>");
        await Assert.That(output).Contains(SizedImage);
        await Assert.That(output).DoesNotContain("&quot;");
    }

    /// <summary>Bare-shorthand marker whose <c>"</c> are HTML-escaped to <c>&amp;quot;</c> by the inline renderer still attaches as <c>width="700"</c>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    /// <remarks>Regression guard for the case where the markdown renderer encodes <c>"</c> inside paragraph text before AttrList runs.</remarks>
    [Test]
    public async Task BareShorthandWithEntityEscapedQuotesAttaches()
    {
        var output = Rewrite("<p><img src=\"x.png\" alt=\"x\">{width=&quot;700&quot;}</p>");
        await Assert.That(output).Contains(SizedImage);
        await Assert.That(output).DoesNotContain("{width=");
    }

    /// <summary><c>&amp;#34;</c> and <c>&amp;#x22;</c> numeric quote entities are equivalent to <c>"</c> inside markers.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task BareShorthandNumericQuoteEntitiesAttach()
    {
        var decimalForm = Rewrite("<p><img src=\"x.png\" alt=\"x\">{width=&#34;700&#34;}</p>");
        await Assert.That(decimalForm).Contains(WidthAttribute);
        var hexForm = Rewrite("<p><img src=\"x.png\" alt=\"x\">{width=&#x22;700&#x22;}</p>");
        await Assert.That(hexForm).Contains(WidthAttribute);
    }

    /// <summary>Quote entities outside any <c>{...}</c> region pass through unchanged.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task QuoteEntitiesOutsideMarkerArePreserved()
    {
        var output = Rewrite("<p>The phrase &quot;hi&quot; stays intact.</p>");
        await Assert.That(output).Contains("&quot;hi&quot;");
    }

    /// <summary>Quoted kv attaches cleanly even when the preceding image's alt contains HTML-entity-escaped angle brackets and quotes (mimicking the post-Abbr rendered shape).</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task QuotedKvLiftsThroughAltWithEscapedHtml()
    {
        const string Source =
            "<p><img src=\"x.png\" alt=\"&lt;abbr title=&quot;Foo&quot;&gt;F&lt;/abbr&gt; structure\">{ width=\"700\" }</p>";
        var output = Rewrite(Source);
        await Assert.That(output).Contains(WidthAttribute);
        await Assert.That(output).DoesNotContain("width=\"&quot;");
    }

    /// <summary>Helper that runs the rewriter and returns the string result.</summary>
    /// <param name="source">HTML input.</param>
    /// <returns>Rewritten HTML.</returns>
    private static string Rewrite(string source)
    {
        ArrayBufferWriter<byte> sink = new();
        AttrListRewriter.RewriteInto(Encoding.UTF8.GetBytes(source), sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
