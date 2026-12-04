// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Announcement.Tests;

/// <summary>Tests how the announcement bar locates a page's opening body tag.</summary>
public class AnnouncementBarTests
{
    /// <summary>Comment text, raw text, and attribute values cannot stand in for the page body.</summary>
    /// <param name="cancellationToken">Cancellation for generating HTML fixtures.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void BodySearchMatchesTheMarkupModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, 200], Gen.OneOf("body", "BODY", "bOdY"), Gen.OneOf("title", "script", "style", "textarea"), Gen.Bool)
            .Sample(
                (page, bodyTag, textTag, singleQuote) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var quote = singleQuote ? '\'' : '"';
                    var openingMarkup = $"<html><head><!-- <body> --><{textTag}>label <body></{textTag}></head><{bodyTag} data-title={quote}Café {page} > welcome{quote}>";
                    var html = Encoding.UTF8.GetBytes($"{openingMarkup}<p>Content</p></{bodyTag}></html>");

                    return new AnnouncementPlugin().NeedsRewrite(html)
                        && AnnouncementBar.FindBodyContentStart(html) == Encoding.UTF8.GetByteCount(openingMarkup);
                },
                seed: "0000007mYRGG",
                iter: 256,
                threads: 1);

    /// <summary>Rejects a body-like prefix when no complete opening body tag follows it.</summary>
    /// <param name="html">The page without a complete opening body tag.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("<body")]
    [Arguments("<bodyguard>")]
    [Arguments("<body id='no closing quote>")]
    [Arguments("<!-- <body> -->")]
    public async Task FindBodyContentStart_WithoutCompleteBodyTag_ReturnsNotFound(string html) =>
        await Assert.That(AnnouncementBar.FindBodyContentStart(Encoding.UTF8.GetBytes(html))).IsEqualTo(-1);

    /// <summary>Skips a body-like prefix and returns the offset after the real body tag.</summary>
    /// <param name="openingMarkup">Markup through the end of the opening body tag.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("<bodyguard><body>")]
    [Arguments("<bodyguard><body\tdata-text='a>b'>")]
    public async Task FindBodyContentStart_AfterSimilarTag_ReturnsBodyContentOffset(string openingMarkup)
    {
        var html = Encoding.UTF8.GetBytes($"{openingMarkup}<p>Content</p>");

        await Assert.That(AnnouncementBar.FindBodyContentStart(html)).IsEqualTo(Encoding.UTF8.GetByteCount(openingMarkup));
    }
}
