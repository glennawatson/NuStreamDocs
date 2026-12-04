// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Tests;

/// <summary>Tests the boundary between emphasis and surrounding inline constructs.</summary>
public class EmphasisBoundaryTests
{
    /// <summary>Unmatched link, image, and HTML punctuation stays literal without hiding adjacent markers.</summary>
    /// <param name="source">Inline Markdown.</param>
    /// <param name="expected">Expected HTML.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("*a [ b*", "<em>a [ b</em>")]
    [Arguments("*a <! b*", "<em>a &lt;! b</em>")]
    [Arguments("*a < b*", "<em>a &lt; b</em>")]
    [Arguments("*a*!", "<em>a</em>!")]
    [Arguments("*a*![", "<em>a</em>![")]
    public async Task IncompleteInlineConstructsDoNotHideEmphasis(string source, string expected) =>
        await Assert.That(Render(source)).IsEqualTo(expected);

    /// <summary>Rendering a range skips an opener outside the range but retains the nested pair.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SuffixKeepsOnlyItsOwnPairs() =>
        await Assert.That(RenderMixedRunSuffix()).IsEqualTo("<strong>a</strong>*");

    /// <summary>Renders inline Markdown to HTML.</summary>
    /// <param name="source">Inline Markdown.</param>
    /// <returns>Rendered HTML.</returns>
    private static string Render(string source)
    {
        ArrayBufferWriter<byte> writer = new();
        InlineRenderer.Render(Encoding.UTF8.GetBytes(source), writer);
        return Encoding.UTF8.GetString(writer.WrittenSpan);
    }

    /// <summary>Renders a suffix that begins inside a delimiter run of the complete source.</summary>
    /// <returns>Rendered HTML.</returns>
    private static string RenderMixedRunSuffix()
    {
        const int markers = 6;
        const int pairs = markers / 2;
        var source = "***a***"u8;
        Span<EmphasisRun> runs = stackalloc EmphasisRun[markers];
        Span<EmphasisPair> pairBuffer = stackalloc EmphasisPair[pairs];
        Span<int> stack = stackalloc int[markers];
        EmphasisTable table = new(runs, pairBuffer, stack);
        EmphasisMatcher.Build(source, ref table);
        ArrayBufferWriter<byte> writer = new();
        InlineRenderer.RenderRange(source[1..], 1, writer, ref table);
        return Encoding.UTF8.GetString(writer.WrittenSpan);
    }
}
