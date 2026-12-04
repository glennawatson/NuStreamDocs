// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Optimize.Tests;

/// <summary>Branch-coverage edge cases for HtmlMinifier.</summary>
public class HtmlMinifierBranchTests
{
    /// <summary>Comment without a closing --> consumes to end-of-input.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnclosedComment() =>
        await Assert.That(Minify("a<!-- never ends")).IsEqualTo("a");

    /// <summary>Style tag content is preserved (whitespace + comment-like markers).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreservesStyleContent()
    {
        const string Input = "<style>  body { color: red; /* note */ }\n  </style>";
        await Assert.That(Minify(Input)).IsEqualTo(Input);
    }

    /// <summary>Textarea preserves whitespace.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreservesTextarea()
    {
        const string Input = "<textarea>  raw   text\n</textarea>";
        await Assert.That(Minify(Input)).IsEqualTo(Input);
    }

    /// <summary>A &lt;pre that is not actually the pre tag (e.g. &lt;preX) does not preserve.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NotAPreserveTag() =>
        await Assert.That(Minify("<preX>  spaced  </preX>")).Contains("spaced");

    /// <summary>Mixed-case preserve tag is recognized case-insensitively.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MixedCasePreserve()
    {
        const string Input = "<PRE>  raw\n  </PRE>";
        await Assert.That(Minify(Input)).IsEqualTo(Input);
    }

    /// <summary>Preserve block without an end tag is copied to end-of-input.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnterminatedPreserve()
    {
        var result = Minify("<pre>  never ends");
        await Assert.That(result).Contains("<pre>  never ends");
    }

    /// <summary>Incomplete tags at end-of-input are copied literally, including inside preserve blocks.</summary>
    /// <param name="html">Source ending partway through a tag.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<div ")]
    [Arguments("<")]
    [Arguments("</")]
    [Arguments("<pre>  text\n</pre")]
    [Arguments("<pre>  text\n</pre ")]
    [Arguments("<pre>  text\n</pr")]
    [Arguments("<pre>  text\n<")]
    [Arguments("<pre")]
    public async Task IncompleteTagAtEnd_IsCopiedVerbatim(string html) =>
        await Assert.That(Minify(html)).IsEqualTo(html);

    /// <summary>Close-tag lookalikes cannot end a preserved body.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreserveBlock_IgnoresLookalikeClosingTags()
    {
        const string Block = "<pre class=\"sample\">  <em>raw</em>\n</wrong>\n</prefix>  </pre>";

        await Assert.That(Minify($"{Block}   <p> after </p>")).IsEqualTo($"{Block}<p>after</p>");
    }

    /// <summary>Declarations and complete block names still remove visually irrelevant whitespace.</summary>
    /// <param name="tag">A declaration, processing instruction, or self-closing block tag.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<!doctype html>")]
    [Arguments("<?xml version=\"1.0\"?>")]
    [Arguments("<br/>")]
    [Arguments("<div\tdata-one=\"1\"></div>")]
    [Arguments("<div\ndata-one=\"1\"></div>")]
    [Arguments("<div\rdata-one=\"1\"></div>")]
    public async Task BlockTagBoundaries_RemoveOnlyOutsideWhitespace(string tag) =>
        await Assert.That(Minify($"a   {tag}   b")).IsEqualTo($"a{tag}b");

    /// <summary>Drives the minifier with default options.</summary>
    /// <param name="html">Source.</param>
    /// <returns>Minified output.</returns>
    private static string Minify(string html)
    {
        ArrayBufferWriter<byte> sink = new(Math.Max(1, html.Length));
        HtmlMinifier.Minify(Encoding.UTF8.GetBytes(html), sink, HtmlMinifyOptions.Default);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
