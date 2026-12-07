// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.MarkdownExtensions.Mark;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Behavior tests for <c>MarkRewriter</c>.</summary>
public class MarkRewriterTests
{
    /// <summary>Opening HTML tag emitted for a mark.</summary>
    private const string OpeningTag = "<mark>";

    /// <summary>A matched <c>==text==</c> span becomes a <c>&lt;mark&gt;</c> element.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RewritesMatchedSpan()
    {
        var output = Rewrite("hello ==world== there");
        await Assert.That(output).IsEqualTo("hello <mark>world</mark> there");
    }

    /// <summary>Mark tokens inside a fenced-code block are left untouched.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IgnoresFencedCodeBlocks()
    {
        var output = Rewrite("```\nx ==y== z\n```\n");
        await Assert.That(output).Contains("x ==y== z");
        await Assert.That(output).DoesNotContain(OpeningTag);
    }

    /// <summary>Mark tokens inside an inline-code span are left untouched.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IgnoresInlineCodeSpans()
    {
        var output = Rewrite("call `foo ==bar== baz` ok");
        await Assert.That(output).DoesNotContain(OpeningTag);
    }

    /// <summary>An unmatched <c>==</c> opener is left as plain text.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LeavesUnmatchedOpenerAlone()
    {
        var output = Rewrite("just == text without a closer");
        await Assert.That(output).IsEqualTo("just == text without a closer");
    }

    /// <summary>Only matched marks split literal runs, including inline and fenced code.</summary>
    /// <param name="source">Markdown input.</param>
    /// <param name="expected">Expected rewritten text.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("", "")]
    [Arguments("==one====two==", "<mark>one</mark><mark>two</mark>")]
    [Arguments("α=1~2\n~~~\n==skip==\n~~~\n`==skip==` ==猫==!", "α=1~2\n~~~\n==skip==\n~~~\n`==skip==` <mark>猫</mark>!")]
    public async Task PreservesInterveningLiteralRuns(string source, string expected) =>
        await Assert.That(Rewrite(source)).IsEqualTo(expected);

    /// <summary>A mark can span writer segments without losing its content or closing tag.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    public async Task WritesMarkAcrossBufferBoundary()
    {
        var sink = new ArrayBufferWriter<byte>(OpeningTag.Length);
        MarkRewriter.Rewrite("==猫=="u8, sink);
        await Assert.That(sink.WrittenSpan.SequenceEqual("<mark>猫</mark>"u8)).IsTrue();
    }

    /// <summary>Marks finish on the same line with a full closing run.</summary>
    /// <param name="source">Input with a malformed or incomplete mark.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("end ==")]
    [Arguments("==start=middle")]
    [Arguments("==open\n cannot close ==")]
    public async Task Rewrite_UnclosedOrMultilineMark_LeavesSourceLiteral(string source) =>
        await Assert.That(Rewrite(source)).IsEqualTo(source);

    /// <summary>Helper that runs the rewriter and returns the string result.</summary>
    /// <param name="source">UTF-8 source markdown.</param>
    /// <returns>Rewritten output.</returns>
    private static string Rewrite(string source)
    {
        ArrayBufferWriter<byte> sink = new();
        MarkRewriter.Rewrite(Encoding.UTF8.GetBytes(source), sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
