// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using CsCheck;
using NuStreamDocs.Html;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Tests;

/// <summary>Tests nested render buffer reuse and retention limits.</summary>
public class NestedContentScratchTests
{
    /// <summary>Nested quotes are rendered beyond the cache depth without changing surrounding content.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DeepQuotesRenderPastTheCachedDepth()
    {
        const int DepthBeyondCache = 36;
        var markdown = new StringBuilder().Insert(0, "> ", DepthBeyondCache).Append("deep\n\noutside\n");
        var expected = new StringBuilder().Insert(0, "<blockquote>\n", DepthBeyondCache)
            .Append("<p>deep</p>\n");
        _ = expected.Insert(expected.Length, "</blockquote>\n", DepthBeyondCache).Append("<p>outside</p>\n");
        ArrayBufferWriter<byte> sink = new();
        MarkdownRenderer.Render(Encoding.UTF8.GetBytes(markdown.ToString()), sink);

        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(expected.ToString());
    }

    /// <summary>Oversized buffers are not kept at a cached nesting level.</summary>
    /// <param name="growBody">True to grow the body buffer; false to grow the block buffer.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task LargeBodyOrBlockBufferIsDiscarded(bool growBody)
    {
        const int OversizedBody = (256 * 1024) + 1;
        const int OversizedBlocks = (16 * 1024) + 1;
        NestedContentScratch used;
        using (var rental = NestedContentScratch.Rent())
        {
            used = rental.Scratch;
            if (growBody)
            {
                used.Body.Write(new byte[OversizedBody]);
            }
            else
            {
                used.Blocks.Write(new BlockSpan[OversizedBlocks]);
            }
        }

        bool replaced;
        using (var next = NestedContentScratch.Rent())
        {
            replaced = !ReferenceEquals(next.Scratch, used) && next.Scratch.Body.WrittenCount == 0 && next.Scratch.Blocks.WrittenCount == 0;
        }

        await Assert.That(replaced).IsTrue();
    }

    /// <summary>Child rentals cannot modify parent data and are empty when rented again.</summary>
    /// <param name="cancellationToken">Cancellation for the generated cases.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RepeatedChildRentalsKeepParentPayloadIsolated(CancellationToken cancellationToken)
    {
        const int MaxPayloadLength = 256;
        const int Samples = 128;
        var payload = Gen.Byte.Array[1, MaxPayloadLength];
        await Gen.Select(payload, payload).SampleAsync(
            async (parent, child) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Assert.That(ReusesIsolatedChild(parent, child)).IsTrue();
            },
            iter: Samples);
    }

    /// <summary>Checks that the next child is empty while the parent retains its source bytes.</summary>
    /// <param name="parent">Payload retained by the outer rental.</param>
    /// <param name="child">Payload written into its child rental.</param>
    /// <returns>True if the child is reused empty and the parent is unchanged.</returns>
    private static bool ReusesIsolatedChild(byte[] parent, byte[] child)
    {
        using var parentRental = NestedContentScratch.Rent();
        parentRental.Scratch.Body.Write(parent);
        NestedContentScratch usedChild;
        using (var childRental = NestedContentScratch.Rent())
        {
            usedChild = childRental.Scratch;
            usedChild.Body.Write(child);
            usedChild.Blocks.Write([new(BlockKind.Paragraph, 0, child.Length, 0)]);
        }

        using var next = NestedContentScratch.Rent();
        return ReferenceEquals(next.Scratch, usedChild)
            && next.Scratch.Body.WrittenCount == 0
            && next.Scratch.Blocks.WrittenCount == 0
            && parentRental.Scratch.Body.WrittenSpan.SequenceEqual(parent);
    }
}
