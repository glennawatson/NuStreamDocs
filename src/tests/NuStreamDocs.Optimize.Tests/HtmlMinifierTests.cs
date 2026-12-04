// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Optimize.Tests;

/// <summary>Behavior tests for <c>HtmlMinifier</c>.</summary>
public class HtmlMinifierTests
{
    /// <summary>Quoted attributes and retained comments are preserved byte-for-byte despite internal angle brackets.</summary>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedMarkup_PreservesQuotedAttributesAndOptionalComments()
    {
        const int Samples = 72;
        var words = Gen.String[Gen.Char['a', 'z'], 1, 16];
        await Gen.Select(words, Gen.Bool, Gen.Bool).SampleAsync(
            static async (word, useSingleQuotes, keepComment) =>
            {
                var quote = useSingleQuotes ? '\'' : '"';
                var attributes = $" title={quote}{word}>  café  <guide>{quote}";
                var comment = $"<!-- {word}>  do not rewrite  -->";
                var input = $"<p><span{attributes}>A   B</span>{comment}<strong>C</strong></p>";
                var expected = $"<p><span{attributes}>A B</span>{(keepComment ? comment : string.Empty)}<strong>C</strong></p>";
                var options = new HtmlMinifyOptions(!keepComment, true);
                await Assert.That(Minify(input, options)).IsEqualTo(expected);
            },
            iter: Samples);
    }

    /// <summary>Inter-tag whitespace runs collapse to a single space (or vanish entirely between tags).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CollapsesWhitespaceBetweenTags() =>
        await Assert.That(Minify("<p>  hello   world  </p>")).IsEqualTo("<p>hello world</p>");

    /// <summary>HTML comments are stripped by default.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StripsComments() =>
        await Assert.That(Minify("<p>a<!-- ignore me -->b</p>")).IsEqualTo("<p>ab</p>");

    /// <summary>Whitespace inside <c>&lt;pre&gt;</c> is preserved verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreservesPreContent()
    {
        const string Input = "<pre>  line1\n    line2\n</pre>";
        await Assert.That(Minify(Input)).IsEqualTo(Input);
    }

    /// <summary>Whitespace and comment-like markers inside <c>&lt;script&gt;</c> are preserved.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreservesScriptContent()
    {
        const string Input = "<script>  var x = 1; // comment\n  var y = 2;</script>";
        await Assert.That(Minify(Input)).IsEqualTo(Input);
    }

    /// <summary>Tag attributes survive the rewrite intact.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreservesTagAttributes() => await Assert.That(Minify("<a href=\"x\"  class=\"y\" >link</a>"))
        .IsEqualTo("<a href=\"x\"  class=\"y\" >link</a>");

    /// <summary>Whitespace between block-level tags collapses to nothing (no leading space after a tag).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DropsWhitespaceBetweenBlockTags() =>
        await Assert.That(Minify("<p>a</p>\n\n  <p>b</p>")).IsEqualTo("<p>a</p><p>b</p>");

    /// <summary>The space between text and an inline element is visible, so it stays as one space.</summary>
    /// <param name="input">HTML with whitespace beside inline elements.</param>
    /// <param name="expected">Minified HTML.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<p>I am a <strong>MVP</strong>, an <strong>engineer</strong>.</p>", "<p>I am a <strong>MVP</strong>, an <strong>engineer</strong>.</p>")]
    [Arguments("<p>than <span>570 million</span>\n   times</p>", "<p>than <span>570 million</span> times</p>")]
    [Arguments("<p>consider <a href=\"x\">sponsoring</a> me</p>", "<p>consider <a href=\"x\">sponsoring</a> me</p>")]
    [Arguments("<p><em>a</em>\n  <em>b</em></p>", "<p><em>a</em> <em>b</em></p>")]
    [Arguments("<p>code <code>x</code> here</p>", "<p>code <code>x</code> here</p>")]
    public async Task KeepsOneSpaceBesideInlineElements(string input, string expected) =>
        await Assert.That(Minify(input)).IsEqualTo(expected);

    /// <summary>Whitespace beside block-level and head elements is dropped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DropsWhitespaceBesideBlockAndHeadElements()
    {
        const string Input = """
                             <!doctype html>
                             <html>
                              <head>
                               <meta charset="utf-8">
                               <title>T</title>
                              </head>
                              <body>
                               <ul>
                                <li> <a href="/">x</a> </li>
                               </ul>
                              </body>
                             </html>

                             """;
        const string Expected = "<!doctype html><html><head><meta charset=\"utf-8\"><title>T</title></head><body><ul><li><a href=\"/\">x</a></li></ul></body></html>";
        await Assert.That(Minify(Input)).IsEqualTo(Expected);
    }

    /// <summary>Empty input produces empty output.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyInput() => await Assert.That(Minify(string.Empty)).IsEqualTo(string.Empty);

    /// <summary>Disabling whitespace collapse passes text through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RespectsCollapseDisabledOption()
    {
        HtmlMinifyOptions options = new(true, false);
        await Assert.That(Minify("<p>  a   b  </p>", options)).IsEqualTo("<p>  a   b  </p>");
    }

    /// <summary>Disabling comment-strip leaves comments intact.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RespectsKeepCommentsOption()
    {
        HtmlMinifyOptions options = new(false, true);
        await Assert.That(Minify("<p>a<!-- keep -->b</p>", options)).IsEqualTo("<p>a<!-- keep -->b</p>");
    }

    /// <summary>Drives the minifier with default options.</summary>
    /// <param name="html">Source HTML string.</param>
    /// <returns>Minified HTML string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Minify(string html) => Minify(html, HtmlMinifyOptions.Default);

    /// <summary>Drives the minifier with the supplied options.</summary>
    /// <param name="html">Source HTML string.</param>
    /// <param name="options">Options.</param>
    /// <returns>Minified HTML string.</returns>
    private static string Minify(string html, HtmlMinifyOptions options)
    {
        ArrayBufferWriter<byte> sink = new(Math.Max(1, html.Length));
        HtmlMinifier.Minify(Encoding.UTF8.GetBytes(html), sink, options);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
