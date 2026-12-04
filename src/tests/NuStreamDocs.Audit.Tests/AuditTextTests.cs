// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Audit.Tests;

/// <summary>Tests how the audit interprets text inside interactive elements.</summary>
public class AuditTextTests
{
    /// <summary>Treats visible text or a potentially named descendant as discernible content.</summary>
    /// <param name="html">The content inside an interactive element.</param>
    /// <param name="expected">Whether the content supplies a plausible name.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("Open <span></span>", true)]
    [Arguments(" <span></span> Open", true)]
    [Arguments(" <span> </span> ", false)]
    [Arguments("<i aria-label='Open'></i>", true)]
    [Arguments("<svg></svg>", true)]
    [Arguments("<img src=icon.png>", true)]
    [Arguments("<picture></picture>", true)]
    public async Task HasDiscernibleContent_InnerMarkup_ReturnsWhetherItSuppliesAName(string html, bool expected) =>
        await Assert.That(AuditText.HasDiscernibleContent(Encoding.UTF8.GetBytes(html))).IsEqualTo(expected);

    /// <summary>Recognizes only the requested end tag, including delimiters the browser permits after its name.</summary>
    /// <param name="html">The text containing the potential end tag.</param>
    /// <param name="expected">The expected byte offset or minus one when absent.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("", -1)]
    [Arguments("plain text", -1)]
    [Arguments("<", -1)]
    [Arguments("</", -1)]
    [Arguments("</abbr> tail", -1)]
    [Arguments("</a\v>", -1)]
    [Arguments("text <i></i></A>", 12)]
    [Arguments("</a", 0)]
    [Arguments("</a >", 0)]
    [Arguments("</a\t>", 0)]
    [Arguments("</a\r>", 0)]
    [Arguments("</a\n>", 0)]
    public async Task FindCloseTag_CandidateText_ReturnsMatchingOffset(string html, int expected) =>
        await Assert.That(AuditText.FindCloseTag(Encoding.UTF8.GetBytes(html), 0, "a"u8)).IsEqualTo(expected);
}
