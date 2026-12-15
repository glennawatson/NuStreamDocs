// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Tests;

/// <summary>Branch-coverage edge cases for the inline raw-HTML scanner via InlineRenderer.</summary>
public class RawHtmlBranchTests
{
    /// <summary>Self-closing void tag passes through.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SelfClosingPassThrough() =>
        await Assert.That(Render("a<br/>b")).IsEqualTo("a<br/>b");

    /// <summary>Tag attributes with quoted value pass through.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TagWithQuotedAttribute() =>
        await Assert.That(Render("<a href=\"x\">go</a>")).Contains("<a href=\"x\">go</a>");

    /// <summary>Closing tag with whitespace before > passes through.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CloseTagWithSpace() =>
        await Assert.That(Render("</a >")).Contains("</a >");

    /// <summary>Lone less-than at end of input is escaped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LtAtEnd() =>
        await Assert.That(Render("end<")).Contains("&lt;");

    /// <summary>Less-than followed by digit (not a tag-name byte) is escaped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LtFollowedByDigit() =>
        await Assert.That(Render("<5x")).Contains("&lt;5");

    /// <summary>Bang without comment leader is escaped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BangNotComment() =>
        await Assert.That(Render("<!fragment")).Contains("&lt;");

    /// <summary>Comment with embedded -- inside still terminates at the next -->.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CommentWithDashes() =>
        await Assert.That(Render("a<!-- a-b -->b")).Contains("<!-- a-b -->");

    /// <summary>Tag with mixed-case name passes through.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MixedCaseTagName() =>
        await Assert.That(Render("<DiV>x</DiV>")).Contains("<DiV>");

    /// <summary>Only complete inline tag syntax is consumed from an offset within a text run.</summary>
    /// <param name="tag">Candidate tag.</param>
    /// <param name="isComplete">Whether it matches the supported inline grammar.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<A>", true)]
    [Arguments("<A", false)]
    [Arguments("<é>", false)]
    [Arguments("<[>", false)]
    [Arguments("<a\nfield>", false)]
    [Arguments("</", false)]
    [Arguments("</9>", false)]
    [Arguments("</a", false)]
    [Arguments("</a ", false)]
    [Arguments("</a;>", false)]
    [Arguments("</a\t>", true)]
    [Arguments("</a9->", true)]
    [Arguments("<A, B>", false)]
    [Arguments("<TFrom, TTo>", false)]
    [Arguments("<T?>", false)]
    [Arguments("<a href=\"a, b\">", true)]
    [Arguments("<br />", true)]
    [Arguments("<input disabled>", true)]
    public async Task FindsOnlyCompleteTags(string tag, bool isComplete)
    {
        const string prefix = "begin ";
        var source = Encoding.UTF8.GetBytes($"{prefix}{tag}");
        await Assert.That(RawHtml.FindEnd(source, prefix.Length)).IsEqualTo(isComplete ? source.Length : -1);
    }

    /// <summary>Unknown element names such as C# generic parameters render as text, known and custom elements pass through.</summary>
    /// <param name="tag">Candidate tag.</param>
    /// <param name="isComplete">Whether it is recognized as raw HTML.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<T>", false)]
    [Arguments("<TKey>", false)]
    [Arguments("</T>", false)]
    [Arguments("<Foo>", false)]
    [Arguments("<my-widget>", true)]
    [Arguments("</my-widget>", true)]
    [Arguments("<SPAN>", true)]
    [Arguments("<svg>", true)]
    [Arguments("<h6>", true)]
    [Arguments("<averyveryverylongunknowntag>", false)]
    public async Task OnlyKnownElementsAreRawHtml(string tag, bool isComplete)
    {
        var source = Encoding.UTF8.GetBytes(tag);
        await Assert.That(RawHtml.FindEnd(source, 0)).IsEqualTo(isComplete ? source.Length : -1);
    }

    /// <summary>A generic type name in a link label renders as escaped text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GenericTypeInLinkLabelRendersAsText() =>
        await Assert.That(Render("[IEnumerable<T>](https://x.test/a)"))
            .IsEqualTo("<a href=\"https://x.test/a\">IEnumerable&lt;T&gt;</a>");

    /// <summary>Helper that runs the inline renderer.</summary>
    /// <param name="input">Source.</param>
    /// <returns>Rendered HTML.</returns>
    private static string Render(string input)
    {
        ArrayBufferWriter<byte> sink = new();
        InlineRenderer.Render(Encoding.UTF8.GetBytes(input), sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
