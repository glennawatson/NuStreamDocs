// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Components.Tests;

/// <summary>Tests local badge sizing and how leading images are split from pill content.</summary>
public class BadgeImageWriterTests
{
    /// <summary>Invalid and zero sizes fall back to the default square badge.</summary>
    /// <param name="size">Configured badge size.</param>
    /// <param name="expected">Expected pixel size.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("", "40")]
    [Arguments("0", "40")]
    [Arguments("wide", "40")]
    [Arguments("32", "32")]
    public async Task BadgeSizeFallsBackForMissingOrInvalidValues(string size, string expected)
    {
        ArrayBufferWriter<byte> html = new();
        BadgeImageWriter.WriteBadge(html, "logo"u8, "/mark.webp"u8, Encoding.UTF8.GetBytes(size));
        var output = Encoding.UTF8.GetString(html.WrittenSpan);

        await Assert.That(output).Contains($"alt=\"\" width=\"{expected}\" height=\"{expected}\" data-no-lightbox=\"\"");
    }

    /// <summary>Malformed image syntax leaves the full pill label for the ordinary writer.</summary>
    /// <param name="source">Pill content.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("![missing destination]")]
    [Arguments("![missing closer](/mark.svg")]
    [Arguments("![empty destination]()")]
    [Arguments("![whitespace destination]( )")]
    public async Task IncompleteImageLeavesPillUntouched(string source)
    {
        ArrayBufferWriter<byte> html = new();
        var rest = BadgeImageWriter.WritePillPrefix(html, Encoding.UTF8.GetBytes(source));
        var remaining = Encoding.UTF8.GetString(rest);

        await Assert.That(html.WrittenCount).IsEqualTo(0);
        await Assert.That(remaining).IsEqualTo(source);
    }

    /// <summary>A destination with a balanced pair of parentheses remains intact.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PillImageRetainsParenthesesInFileName()
    {
        ArrayBufferWriter<byte> html = new();
        var rest = BadgeImageWriter.WritePillPrefix(html, "![Project](/mark(2).svg) Studio"u8);
        var remaining = Encoding.UTF8.GetString(rest);
        var output = Encoding.UTF8.GetString(html.WrittenSpan);

        await Assert.That(output).Contains("""src="/mark(2).svg" alt="" """);
        await Assert.That(remaining).IsEqualTo("Studio");
    }

    /// <summary>A timeline uses its configured image or the existing text badge.</summary>
    /// <param name="logoOption">The timeline entry's logo option.</param>
    /// <param name="expected">Expected badge markup.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("logo: GW", """<span class="nd-timeline__logo" data-text>GW</span>""")]
    [Arguments("logo-image: /mark.webp", """<span class="nd-timeline__logo" data-image><img class="nd-badge__image" src="/mark.webp" alt="" width="40" height="40" data-no-lightbox=""></span>""")]
    public async Task TimelineUsesConfiguredLogo(string logoOption, string expected)
    {
        var source = $"""
                      //// timeline
                      /// entry | Project
                          {logoOption}
                      Content.
                      ///
                      ////
                      """;
        ArrayBufferWriter<byte> html = new();
        ComponentRewriter.Rewrite(Encoding.UTF8.GetBytes(source), html);
        await Assert.That(Encoding.UTF8.GetString(html.WrittenSpan)).Contains(expected);
    }
}
