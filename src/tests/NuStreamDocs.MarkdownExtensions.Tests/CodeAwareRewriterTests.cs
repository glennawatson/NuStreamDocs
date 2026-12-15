// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Unit tests for the shared CodeAwareRewriter scan loop.</summary>
public class CodeAwareRewriterTests
{
    /// <summary>Gets the marker recognized by the test probe.</summary>
    private static ReadOnlySpan<byte> ReplacementMarker => "[X]"u8;

    /// <summary>Empty source produces empty output.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyInput()
    {
        ArrayBufferWriter<byte> sink = new();
        CodeAwareRewriter.Run([], sink, NoopProbe);
        await Assert.That(sink.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Scan tables retain all byte values and always include the code openers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ScanBytesIncludeUniqueMarkersAndCodeOpeners()
    {
        const int CopiesPerMarker = 2;
        var allBytes = new byte[CopiesPerMarker * (byte.MaxValue + 1)];
        for (var i = 0; i < allBytes.Length; i++)
        {
            allBytes[i] = (byte)(i % (byte.MaxValue + 1));
        }

        var codeOnly = CodeAwareRewriter.CreateScanBytes([]);
        var allValues = CodeAwareRewriter.CreateScanBytes(allBytes);
        for (var i = 0; i <= byte.MaxValue; i++)
        {
            var value = (byte)i;
            await Assert.That(codeOnly.Contains(value)).IsEqualTo("`~<"u8.Contains(value));
            await Assert.That(allValues.Contains(value)).IsTrue();
        }
    }

    /// <summary>HTML comments pass through untouched in both scan-loop overloads.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HtmlCommentPassesThroughVerbatim()
    {
        var input = "before <!-- [X] --> after [X]"u8;
        ArrayBufferWriter<byte> unindexed = new();
        ArrayBufferWriter<byte> indexed = new();
        CodeAwareRewriter.Run(input, unindexed, AngleBracketX);
        CodeAwareRewriter.Run(input, indexed, AngleBracketX, CodeAwareRewriter.CreateScanBytes("["u8));
        await Assert.That(Encoding.UTF8.GetString(unindexed.WrittenSpan)).IsEqualTo("before <!-- [X] --> after <x/>");
        await Assert.That(Encoding.UTF8.GetString(indexed.WrittenSpan)).IsEqualTo("before <!-- [X] --> after <x/>");
    }

    /// <summary>Bytes pass through verbatim when the probe never matches.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PassthroughWhenProbeNeverMatches()
    {
        byte[] input = [.. "hello world"u8];
        ArrayBufferWriter<byte> sink = new();
        CodeAwareRewriter.Run(input, sink, NoopProbe);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo("hello world");
    }

    /// <summary>Probe substitutions replace the matched range.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ProbeSubstitutes()
    {
        ArrayBufferWriter<byte> sink = new();
        CodeAwareRewriter.Run("[X]middle[X]"u8, sink, AngleBracketX);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo("<x/>middle<x/>");
    }

    /// <summary>Inline code spans pass through and the probe never sees their interior.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InlineCodePassThrough()
    {
        ArrayBufferWriter<byte> sink = new();
        CodeAwareRewriter.Run("a `code [X] inside` b"u8, sink, AngleBracketX);
        var output = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(output).IsEqualTo("a `code [X] inside` b");
    }

    /// <summary>Fenced-code regions pass through verbatim and the probe never fires inside.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FencedCodePassThrough()
    {
        ArrayBufferWriter<byte> sink = new();
        CodeAwareRewriter.Run("before\n```\n[X]\n```\nafter [X]"u8, sink, AngleBracketX);
        var output = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(output).Contains("```\n[X]\n```");
        await Assert.That(output).Contains("after <x/>");
    }

    /// <summary>The candidate scan matches the original loop on mixed text, markers, and code.</summary>
    /// <param name="cancellationToken">Cancellation for the generated examples.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CandidateScanMatchesOriginalLoop(CancellationToken cancellationToken)
    {
        byte[][] tokens =
        [
            [.. "ordinary prose "u8], [.. ReplacementMarker], [.. "[miss"u8], [.. "\n"u8], [.. "\r\n"u8],
            [.. "`[X]`"u8], [.. "``[X]```"u8], [.. "```\n[X]\n```\n"u8], [.. "~~~\n[X]\n~~~\n"u8],
            [.. "~"u8], [.. "["u8], [.. "```bad` [X]\n"u8], [0xFF, 0x00],
        ];
        var scanBytes = CodeAwareRewriter.CreateScanBytes("["u8);
        Gen.Int[0, tokens.Length - 1].Array[0, 128].Sample(
            sequence =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = new ArrayBufferWriter<byte>();
                for (var i = 0; i < sequence.Length; i++)
                {
                    source.Write(tokens[sequence[i]]);
                }

                var original = new ArrayBufferWriter<byte>();
                var candidate = new ArrayBufferWriter<byte>();
                var streamed = new ArrayBufferWriter<byte>();
                CodeAwareRewriter.Run(source.WrittenSpan, original, AngleBracketX);
                CodeAwareRewriter.Run(source.WrittenSpan, candidate, AngleBracketX, scanBytes);
                CodeAwareRewriter.Run(source.WrittenSpan, new ForwardingWriter(streamed), AngleBracketX, scanBytes);
                return candidate.WrittenSpan.SequenceEqual(original.WrittenSpan)
                    && streamed.WrittenSpan.SequenceEqual(original.WrittenSpan);
            },
            iter: 512,
            threads: 1);
    }

    /// <summary>Probe that always returns false leaves source unchanged.</summary>
    /// <param name="source">Source.</param>
    /// <param name="offset">Cursor.</param>
    /// <param name="writer">Sink.</param>
    /// <param name="consumed">Always 0.</param>
    /// <returns>Always false.</returns>
    private static bool NoopProbe(ReadOnlySpan<byte> source, int offset, IBufferWriter<byte> writer, out int consumed)
    {
        consumed = 0;
        return false;
    }

    /// <summary>Probe that rewrites <c>[X]</c> to <c>&lt;x/&gt;</c>.</summary>
    /// <param name="source">Source.</param>
    /// <param name="offset">Cursor.</param>
    /// <param name="writer">Sink.</param>
    /// <param name="consumed">Bytes consumed on match.</param>
    /// <returns>True when the cursor sits on <c>[X]</c>.</returns>
    private static bool AngleBracketX(
        ReadOnlySpan<byte> source,
        int offset,
        IBufferWriter<byte> writer,
        out int consumed)
    {
        if (source[offset..].StartsWith(ReplacementMarker))
        {
            writer.Write("<x/>"u8);
            consumed = ReplacementMarker.Length;
            return true;
        }

        consumed = 0;
        return false;
    }

    /// <summary>Uses the generic output path without exposing the buffer's contiguous storage.</summary>
    /// <param name="buffer">Destination collecting the output.</param>
    private sealed class ForwardingWriter(ArrayBufferWriter<byte> buffer) : IBufferWriter<byte>
    {
        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Advance(int count) => buffer.Advance(count);

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Memory<byte> GetMemory(int sizeHint) => buffer.GetMemory(sizeHint);

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Span<byte> GetSpan(int sizeHint) => buffer.GetSpan(sizeHint);
    }
}
