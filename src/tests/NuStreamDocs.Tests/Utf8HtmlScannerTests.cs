// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tests;

/// <summary>Checks boundaries and malformed input in the UTF-8 HTML scanner.</summary>
public class Utf8HtmlScannerTests
{
    /// <summary>The attribute under inspection.</summary>
    private const string AttributeName = "id";

    /// <summary>Only a complete opening heading tag supplies a level.</summary>
    /// <param name="markup">Candidate tag bytes.</param>
    /// <param name="expected">Expected level, or zero for non-headings.</param>
    /// <returns>The public classification assertion.</returns>
    [Test]
    [Arguments("", 0)]
    [Arguments("xh2>", 0)]
    [Arguments("<h2 ", 0)]
    [Arguments("<h2/>", 0)]
    [Arguments("<header>", 0)]
    [Arguments("<h0>", 0)]
    [Arguments("<H6 title='caption'>", 6)]
    public async Task ReadsLevelFromCompleteOpeningTag(string markup, int expected) =>
        await Assert.That(Utf8HtmlScanner.GetHeadingLevel(Encoding.UTF8.GetBytes(markup))).IsEqualTo(expected);

    /// <summary>Does not report headings from incomplete tags or other element names.</summary>
    /// <param name="html">HTML fragment with no complete heading.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("plain text")]
    [Arguments("<h1")]
    [Arguments("<p>Not a heading<h0><h7><h2alt>")]
    [Arguments("<h2 title='unfinished>")]
    [Arguments("<h2 title='finished'")]
    [Arguments("<h2 no-closing-angle")]
    [Arguments("<!-- <h2 id='comment'> -->")]
    [Arguments("<div title=\"<h1 id='example'>\"></div>")]
    [Arguments("<script>const example = '<h3 id=code>';</script>")]
    [Arguments("<STYLE>p::after { content: '<h1>'; }</STYLE>")]
    [Arguments("<textarea><h2>example</textarea><title><h1></title>")]
    public async Task IncompleteAndNonheadingTagsAreNotReported(string html)
    {
        var found = Utf8HtmlScanner.TryFindNextHeadingOpen(Encoding.UTF8.GetBytes(html), 0, out var start, out var end, out var level);
        await Assert.That(found).IsFalse();
        await Assert.That((start, end, level)).IsEqualTo((-1, -1, 0));
    }

    /// <summary>Returns exact offsets for a tag whose name is followed by a closing angle.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HeadingWithoutAttributesEndsAtItsClosingAngle()
    {
        const int HeadingLevel = 6;
        var found = Utf8HtmlScanner.TryFindNextHeadingOpen("<p><h6>caption"u8, 0, out var start, out var end, out var level);
        await Assert.That(found).IsTrue();
        await Assert.That((start, end, level)).IsEqualTo(("<p>"u8.Length, "<p><h6>"u8.Length, HeadingLevel));
    }

    /// <summary>A byte offset inside quoted or literal text does not turn the markup there into an actual heading.</summary>
    /// <param name="prefix">Fragment containing a heading-like example.</param>
    /// <returns>The offset and level checks.</returns>
    [Test]
    [Arguments("<div title='<h1>'></div>")]
    [Arguments("<!-- <h1> -->")]
    [Arguments("<script>var demo = '<h1>';</script>")]
    public async Task StartingInsideMarkupSkipsToTheNextRealHeading(string prefix)
    {
        const int HeadingLevel = 4;
        var source = Encoding.UTF8.GetBytes($"{prefix}<H4>actual</H4>");
        var from = source.AsSpan().IndexOf("<h1>"u8);
        var found = Utf8HtmlScanner.TryFindNextHeadingOpen(source, from, out var start, out var end, out var level);
        await Assert.That(found).IsTrue();
        await Assert.That((start, end, level)).IsEqualTo((prefix.Length, prefix.Length + "<H4>"u8.Length, HeadingLevel));
    }

    /// <summary>Returned markup ranges omit literal content while the cursor consumes it exactly once.</summary>
    /// <returns>The cursor and range checks.</returns>
    [Test]
    public async Task TagCursorSkipsLiteralContentAndStopsAtTheEnd()
    {
        byte[] source = [.. "1 < 2<script type='x>y'><not-a-tag></script><broken<p>text</p><"u8];
        var cursor = 0;
        List<string> tags = [];
        while (Utf8HtmlScanner.TryReadNextTag(source, ref cursor, out var start, out var end))
        {
            tags.Add(Encoding.UTF8.GetString(source.AsSpan(start, end - start)));
        }

        await Assert.That(tags.SequenceEqual(["<script type='x>y'>", "<p>", "</p>"])).IsTrue();
        await Assert.That(cursor).IsEqualTo(source.Length);
    }

    /// <summary>Body insertion uses the real element and ignores examples in a quoted tag, comment or script.</summary>
    /// <returns>The exact insertion offsets.</returns>
    [Test]
    public async Task FindsBodyOutsideExamples()
    {
        var prefix = "<span title='<body>'>text</span><!-- <body> --><script>'</other><body>'</script>"u8;
        var body = "<BoDy class='x>y'>"u8;
        byte[] html = [.. prefix, .. body, .. "visible</body>"u8];
        var expected = (prefix.Length + "<BoDy"u8.Length, prefix.Length + body.Length - 1);
        var found = Utf8HtmlScanner.TryFindBodyTag(html, out var attributes, out var closing);
        await Assert.That(found).IsTrue();
        await Assert.That((attributes, closing)).IsEqualTo(expected);
    }

    /// <summary>An unfinished literal element or comment cannot supply a body tag.</summary>
    /// <param name="markup">Incomplete HTML.</param>
    /// <returns>The failed lookup and offsets.</returns>
    [Test]
    [Arguments("<script>")]
    [Arguments("<script>no closing tag")]
    [Arguments("<script>example</script")]
    [Arguments("<!-- <body>")]
    public async Task MissingBodyHasNoInsertionPoint(string markup)
    {
        var found = Utf8HtmlScanner.TryFindBodyTag(Encoding.UTF8.GetBytes(markup), out var attributes, out var closing);
        await Assert.That(found).IsFalse();
        await Assert.That((attributes, closing)).IsEqualTo((0, 0));
    }

    /// <summary>A quoted angle is not a boundary in an ordinary tag.</summary>
    /// <returns>The actual closing offset.</returns>
    [Test]
    public async Task TagEndSkipsQuotedAngle()
    {
        var expected = "a title='>'"u8.Length;
        await Assert.That(Utf8HtmlScanner.FindTagEnd("a title='>'>text"u8)).IsEqualTo(expected);
    }

    /// <summary>Locates valid values and rejects incomplete or different attributes.</summary>
    /// <param name="openTag">Open tag or prefix.</param>
    /// <param name="name">Attribute to find.</param>
    /// <param name="expected">Expected value, or null when missing or malformed.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<x id=entry>", AttributeName, "entry")]
    [Arguments("<x id=entry other=2>", AttributeName, "entry")]
    [Arguments("<x id=entry", AttributeName, "entry")]
    [Arguments("<x id='entry'>", AttributeName, "entry")]
    [Arguments("<x title=\"embedded id='decoy'\" id='entry'>", AttributeName, "entry")]
    [Arguments("<x id=\"\">", AttributeName, "")]
    [Arguments("<x id= >", AttributeName, null)]
    [Arguments("<x id=>", AttributeName, null)]
    [Arguments("<x id=", AttributeName, null)]
    [Arguments("<x id='unfinished", AttributeName, null)]
    [Arguments("<x title='embedded id=\"decoy\"", AttributeName, null)]
    [Arguments("<x data-id='entry' id-name='different'>", AttributeName, null)]
    [Arguments("<x ID='entry'>", AttributeName, null)]
    [Arguments("<x id='entry'>", "", null)]
    public async Task AttributesRespectTagAndValueBoundaries(string openTag, string name, string? expected)
    {
        var source = Encoding.UTF8.GetBytes(openTag);
        var (start, length) = Utf8HtmlScanner.FindAttributeValue(source, Encoding.UTF8.GetBytes(name));
        var value = start < 0 ? null : Encoding.UTF8.GetString(source.AsSpan(start, length));
        await Assert.That(value).IsEqualTo(expected);
    }

    /// <summary>Reads only complete style bodies, excluding quoted text from the opening tag.</summary>
    /// <param name="html">HTML containing zero or one complete style block.</param>
    /// <param name="expected">Expected style body, or null when the block is incomplete.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("plain text", null)]
    [Arguments("<style media", null)]
    [Arguments("<style>text", null)]
    [Arguments("<style></style>", "")]
    [Arguments("<style data-name='a > b'>x{color:red}</style>", "x{color:red}")]
    public async Task StyleBlocksIgnoreAnglesInsideOpeningAttributes(string html, string? expected)
    {
        List<string> bodies = [];
        var source = Encoding.UTF8.GetBytes(html);
        foreach (var body in new Utf8InlineBlockEnumerator(source, "<style"u8, "</style>"u8))
        {
            bodies.Add(Encoding.UTF8.GetString(body));
        }

        if (expected is null)
        {
            await Assert.That(bodies).IsEmpty();
            return;
        }

        await Assert.That(bodies.Count).IsEqualTo(1);
        await Assert.That(bodies[0]).IsEqualTo(expected);
    }
}
