// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Html;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Tests;

/// <summary>Checks direct emission of scanner fragments without their surrounding blocks.</summary>
public class HtmlEmitterFragmentTests
{
    /// <summary>Standalone continuation descriptors keep their content when their owning block is omitted.</summary>
    /// <param name="markdown">Complete scanner input.</param>
    /// <param name="expected">HTML from emitting only the final descriptor.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("title\n===\n", "<p>===</p>\n")]
    [Arguments("- primary\n  *child*\n", "<p>  <em>child</em></p>\n")]
    [Arguments("\t\t\t\tcode\n", "<pre><code>\t\t\tcode\n</code></pre>\n")]
    [Arguments("<pre>\nlast\n</pre>", "</pre>\n")]
    public async Task Emit_LastScannerDescriptor_RendersItsOwnBytes(string markdown, string expected)
    {
        var source = Encoding.UTF8.GetBytes(markdown);
        ArrayBufferWriter<BlockSpan> blocks = new();
        _ = BlockScanner.Scan(source, blocks);
        ArrayBufferWriter<byte> output = new();

        HtmlEmitter.Emit(source, blocks.WrittenSpan[^1..], output);

        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo(expected);
    }

    /// <summary>Raw HTML batches preserve byte ranges, line endings, and the following block.</summary>
    /// <param name="cancellationToken">Cancellation for the generated examples.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Emit_RawHtmlRuns_MatchIndividualLines(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Byte.Array[0, 64].Array[1, 24], Gen.Bool, Gen.OneOf("\r\n", "|", "\n"), Gen.Bool).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (lines, blank, delimiter, mixed) = sample;
                var separator = Encoding.UTF8.GetBytes(delimiter);
                var source = new ArrayBufferWriter<byte>();
                var expected = new ArrayBufferWriter<byte>();
                var blocks = new BlockSpan[lines.Length + 1 + (blank ? 1 : 0)];
                var prefix = "prefix"u8;
                expected.Write(prefix);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    var kind = (i & 1) is 0 ? BlockKind.HtmlBlock : BlockKind.HtmlBlockContent;
                    blocks[i] = new(kind, source.WrittenCount, line.Length, 0);
                    source.Write(line);
                    source.Write(mixed && (i & 1) == 0 ? "\n"u8 : separator);
                    expected.Write(line);
                    expected.Write("\n"u8);
                }

                if (blank)
                {
                    blocks[lines.Length] = new(BlockKind.Blank, source.WrittenCount, 0, 0);
                }

                blocks[^1] = new(BlockKind.ThematicBreak, source.WrittenCount, 0, 0);
                expected.Write("<hr />\n"u8);
                var buffer = new ArrayBufferWriter<byte>(1);
                var presized = new ArrayBufferWriter<byte>(expected.WrittenCount);
                var streaming = new ForwardingByteWriter(new ArrayBufferWriter<byte>(1));
                buffer.Write(prefix);
                presized.Write(prefix);
                streaming.Write(prefix);

                HtmlEmitter.Emit(source.WrittenSpan, blocks, buffer);
                HtmlEmitter.Emit(source.WrittenSpan, blocks, presized);
                HtmlEmitter.Emit(source.WrittenSpan, blocks, streaming);

                return buffer.WrittenSpan.SequenceEqual(expected.WrittenSpan)
                    && presized.WrittenSpan.SequenceEqual(expected.WrittenSpan)
                    && streaming.WrittenSpan.SequenceEqual(expected.WrittenSpan);
            },
            iter: 128,
            threads: 1);
}
