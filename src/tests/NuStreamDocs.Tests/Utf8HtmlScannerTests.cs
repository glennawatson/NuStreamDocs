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
