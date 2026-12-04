// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Audit.Tests;

/// <summary>Tests the tag tokens the audit sees in rendered HTML.</summary>
public class HtmlTagCursorTests
{
    /// <summary>Skips markup inside comments and ends the scan when a comment never closes.</summary>
    /// <param name="html">The HTML containing comments.</param>
    /// <param name="expected">The actual tag names outside the comments.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<!-- <script> --> <x:item />", "x:item")]
    [Arguments("<!-- <h1> never closed", "")]
    [Arguments("<p> <!-- <img> never closed", "p")]
    [Arguments("<p><", "p")]
    [Arguments("</", "")]
    [Arguments("<body", "")]
    [Arguments("<a href='>\" never closed", "")]
    public async Task MoveNext_CommentsAndIncompleteTags_OnlyReturnsCompleteTags(string html, string expected)
    {
        HtmlTagCursor cursor = new(Encoding.UTF8.GetBytes(html));
        var tags = new List<string>();
        while (cursor.MoveNext())
        {
            tags.Add(Encoding.UTF8.GetString(cursor.Name));
        }

        await Assert.That(string.Join(',', tags)).IsEqualTo(expected);
    }

    /// <summary>Returns all raw content instead of reporting text inside a raw element as tags.</summary>
    /// <param name="html">A page or fragment starting with a raw text element.</param>
    /// <param name="expected">The raw contents of the element.</param>
    /// <param name="expectedFollowingTag">The next real tag after that element, if any.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<script><a href='/x'> </SCRIPT><h1>Title", "<a href='/x'> ", "h1")]
    [Arguments("<style><h1> not markup", "<h1> not markup", "")]
    [Arguments("<title>Incomplete close</title", "Incomplete close", "")]
    [Arguments("<textarea><input></textarea><img/>", "<input>", "img")]
    public async Task MoveNext_RawTextElements_HidesNestedMarkup(string html, string expected, string expectedFollowingTag)
    {
        HtmlTagCursor cursor = new(Encoding.UTF8.GetBytes(html));
        var found = cursor.MoveNext();
        var rawText = Encoding.UTF8.GetString(cursor.RawText);
        var followingTag = cursor.MoveNext() ? Encoding.UTF8.GetString(cursor.Name) : string.Empty;

        await Assert.That(found).IsTrue();
        await Assert.That(rawText).IsEqualTo(expected);
        await Assert.That(followingTag).IsEqualTo(expectedFollowingTag);
    }

    /// <summary>Reads attributes up to an unquoted closing bracket and marks the self-closing tag.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MoveNext_QuotedBracketAndSelfClosingTag_PreservesValue()
    {
        HtmlTagCursor cursor = new("<x:item TITLE='a>b'/>"u8);
        var found = cursor.MoveNext();
        var selfClosing = cursor.IsSelfClosing;
        var hasTitle = cursor.TryGetAttribute("title"u8, out var title);
        var value = Encoding.UTF8.GetString(title);

        await Assert.That(found).IsTrue();
        await Assert.That(selfClosing).IsTrue();
        await Assert.That(hasTitle).IsTrue();
        await Assert.That(value).IsEqualTo("a>b");
    }
}
