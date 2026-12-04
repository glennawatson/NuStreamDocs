// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Tests;

/// <summary>Checks the boundary between inline syntax and the text its handlers preserve.</summary>
public class InlineOutputBoundaryTests
{
    /// <summary>Hard breaks consume a run of spaces even when the first space starts the pending text.</summary>
    /// <param name="source">Inline source.</param>
    /// <param name="expected">Expected HTML.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("  \ntext", "<br />\ntext")]
    [Arguments("first  \n  \nlast", "first<br />\n<br />\nlast")]
    public async Task HardBreakAtPendingTextStart(string source, string expected) =>
        await Assert.That(Render(source)).IsEqualTo(expected);

    /// <summary>Reducing one inline link in alt text does not erase a link nested inside its label.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NestedInlineLinksKeepTheInnermostLinkText() =>
        await Assert.That(Render("![outer [middle [inner](one)](two)](image)"))
            .IsEqualTo("<img alt=\"outer middle [inner](one)\" src=\"image\" />");

    /// <summary>A backslash before an ordinary letter remains part of the image description.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ImageDescriptionPreservesLiteralBackslash() =>
        await Assert.That(Render("![page\\name](image)")).IsEqualTo("<img alt=\"page\\name\" src=\"image\" />");

    /// <summary>A backslash at the end of an href remains literal when there is no punctuation to escape.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TrailingDestinationBackslashRemainsLiteral() =>
        await Assert.That(Render("[label](folder\\ \"title\")"))
            .IsEqualTo("<a href=\"folder\\\" title=\"title\">label</a>");

    /// <summary>Unencoded ASCII control bytes cannot enter a URI autolink.</summary>
    /// <param name="control">ASCII control octet.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(0)]
    [Arguments(9)]
    [Arguments(31)]
    [Arguments(127)]
    public async Task RejectsUnencodedAutolinkControlBytes(int control)
    {
        var source = $"<https://example.test/a{(char)control}b>";
        await Assert.That(AutoLink.FindEnd(Encoding.UTF8.GetBytes(source), 0)).IsEqualTo(-1);
        await Assert.That(Render(source)).DoesNotContain("<a href=");
    }

    /// <summary>URI schemes use at most 32 characters.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EnforcesUriSchemeLengthLimit()
    {
        const int schemeLimit = 32;
        var scheme = new string('s', schemeLimit);
        await Assert.That(AutoLink.IsAutolink(Encoding.UTF8.GetBytes($"{scheme}:link"))).IsTrue();
        await Assert.That(AutoLink.IsAutolink(Encoding.UTF8.GetBytes($"{scheme}s:link"))).IsFalse();
    }

    /// <summary>Email domain labels use at most 63 characters each.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EnforcesEmailDomainLabelLengthLimit()
    {
        const int labelLimit = 63;
        var label = new string('d', labelLimit);
        await Assert.That(AutoLink.IsEmailAddress(Encoding.UTF8.GetBytes($"inbox@{label}.test"))).IsTrue();
        await Assert.That(AutoLink.IsEmailAddress(Encoding.UTF8.GetBytes($"inbox@{label}d.test"))).IsFalse();
    }

    /// <summary>Encodes the bytes written by the inline renderer.</summary>
    /// <param name="source">Inline Markdown.</param>
    /// <returns>Rendered HTML.</returns>
    private static string Render(string source)
    {
        ArrayBufferWriter<byte> writer = new();
        InlineRenderer.Render(Encoding.UTF8.GetBytes(source), writer);
        return Encoding.UTF8.GetString(writer.WrittenSpan);
    }
}
