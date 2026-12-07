// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.MarkdownExtensions.AttrList;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Coverage for bracketed spans embedded in Markdown prose.</summary>
public class AttributedSpanTests
{
    /// <summary>Valid labels and attributes produce an inline span without discarding Markdown.</summary>
    /// <param name="source">Markdown using a bracketed span.</param>
    /// <param name="expected">HTML fragment expected after rendering.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("[label]{ .note #status hidden }", """<span id="status" class="note" hidden>label</span>""")]
    [Arguments("[label]{ data-kind=primary }", """<span data-kind="primary">label</span>""")]
    [Arguments("[label]{ data-kind=primary title='One & two' }", """<span data-kind="primary" title="One &amp; two">label</span>""")]
    [Arguments("[label]{ title=\"One\" data-kind=primary }", """<span title="One" data-kind="primary">label</span>""")]
    [Arguments("""[left \] right]{ .name }""", """<span class="name">left ] right</span>""")]
    [Arguments("[use `]` here]{ .name }", """<span class="name">use <code>]</code> here</span>""")]
    [Arguments("[ordinary [nested] text]{ .name }", """<span class="name">ordinary [nested] text</span>""")]
    [Arguments("[site]{ .link } and [plain]{ .note }\n\n[site]: https://example.test", """<a href="https://example.test">site</a>{ .link } and <span class="note">plain</span>""")]
    [Arguments("Prose [site]: /literal near [plain]{ .note }", """Prose [site]: /literal near <span class="note">plain</span>""")]
    public async Task ValidSpansRenderInlineContent(string source, string expected)
    {
        var markdown = Rewrite(source);
        ArrayBufferWriter<byte> html = new();
        MarkdownRenderer.Render(Encoding.UTF8.GetBytes(markdown), html);
        await Assert.That(Encoding.UTF8.GetString(html.WrittenSpan)).Contains(expected);
    }

    /// <summary>Unbalanced labels, invalid attributes, and link-like text stay Markdown.</summary>
    /// <param name="source">Markdown to preserve.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("\\")]
    [Arguments("\\[escaped]{ .note }")]
    [Arguments("[")]
    [Arguments("[no close")]
    [Arguments("[plain label]")]
    [Arguments("[label](")]
    [Arguments("[label](incomplete")]
    [Arguments("[label](path(v2).html \"[literal]{ .note }\")")]
    [Arguments("![label]{ .note }")]
    [Arguments("[label][unknown]{ .note }")]
    [Arguments("[]{ .note }")]
    [Arguments("[label]{ .note")]
    [Arguments("[label]{ }")]
    [Arguments("[label]{ .note =value }")]
    [Arguments("[label]{ . }")]
    [Arguments("[label]{ #no<tag }")]
    [Arguments("[label]{ data-note@=value }")]
    [Arguments("[label]{ onfocus=ignored }")]
    [Arguments("[label]{ data-note= }")]
    [Arguments("[label]{ data-note=\"unclosed }")]
    [Arguments("[label]{ data-note='x'joined }")]
    [Arguments("[label]{ data-note=bad<value }")]
    public async Task InvalidSpansStayLiteral(string source) => await Assert.That(Rewrite(source)).IsEqualTo(source);

    /// <summary>Excessively deep delimiters do not hijack the Markdown source.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DeeplyNestedBracketsStayLiteral()
    {
        const int BracketDepth = 34;
        var source = $"{new string('[', BracketDepth)}label{new string(']', BracketDepth)}{{ .note }}";
        await Assert.That(Rewrite(source)).IsEqualTo(source);
    }

    /// <summary>Raw inline tags and incomplete HTML tokens pass through without rewriting their attributes.</summary>
    /// <param name="html">Raw HTML or an incomplete token.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<")]
    [Arguments("< text")]
    [Arguments("<1")]
    [Arguments("<_")]
    [Arguments("<{")]
    [Arguments("<small")]
    [Arguments("<Tag\n")]
    [Arguments("<span title=\"[keep]{ .note }\">")]
    [Arguments("<SPAN title='[keep]{ .note }'>")]
    [Arguments("<span title=\"unfinished")]
    [Arguments("<span title=\"closed\"")]
    [Arguments("</span>")]
    [Arguments("<!--[keep]{ .note }-->")]
    [Arguments("<?tag [keep]{ .note }?>")]
    public async Task HtmlTokensStayLiteral(string html)
    {
        const string SourcePrefix = "[label]{ .note } ";
        const string ExpectedPrefix = """<span class="note">label</span> """;
        await Assert.That(Rewrite(SourcePrefix + html)).IsEqualTo(ExpectedPrefix + html);
    }

    /// <summary>Runs the bracketed-span rewrite.</summary>
    /// <param name="source">Markdown source.</param>
    /// <returns>Markdown ready for rendering.</returns>
    private static string Rewrite(string source)
    {
        ArrayBufferWriter<byte> output = new();
        SpanAttrListRewriter.Rewrite(Encoding.UTF8.GetBytes(source), output);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
