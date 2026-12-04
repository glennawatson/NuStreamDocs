// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Markdown.Common;

/// <summary>
/// Drives the code-aware rewrite scan loop: fenced-code regions and inline-code spans pass
/// through verbatim, other bytes are offered to a per-cursor probe, and unmatched bytes are
/// copied 1:1.
/// </summary>
public static class CodeAwareRewriter
{
    /// <summary>Creates the search set for a rewrite with known opening bytes.</summary>
    /// <param name="markerStarts">Every byte that can start a substitution.</param>
    /// <returns>The marker bytes plus the inline-code and fence openers.</returns>
    public static SearchValues<byte> CreateScanBytes(ReadOnlySpan<byte> markerStarts)
    {
        var codeMarkers = "`~"u8;
        Span<byte> candidates = stackalloc byte[byte.MaxValue + 1];
        codeMarkers.CopyTo(candidates);
        var count = codeMarkers.Length;
        for (var i = 0; i < markerStarts.Length; i++)
        {
            var marker = markerStarts[i];
            if (candidates[..count].Contains(marker))
            {
                continue;
            }

            candidates[count] = marker;
            count++;
        }

        return SearchValues.Create(candidates[..count]);
    }

    /// <summary>Walks <paramref name="source"/> through the canonical scan loop, dispatching markers to <paramref name="tryRewrite"/>.</summary>
    /// <param name="source">UTF-8 markdown bytes.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="tryRewrite">Per-cursor probe.</param>
    public static void Run(ReadOnlySpan<byte> source, IBufferWriter<byte> writer, TryRewriteAt tryRewrite)
    {
        var i = 0;
        while (i < source.Length)
        {
            if (MarkdownCodeScanner.AtLineStart(source, i)
                && MarkdownCodeScanner.TryConsumeFence(source, i, out var fenceEnd))
            {
                writer.Write(source[i..fenceEnd]);
                i = fenceEnd;
                continue;
            }

            if (source[i] is (byte)'`')
            {
                var inlineEnd = MarkdownCodeScanner.ConsumeInlineCode(source, i);
                writer.Write(source[i..inlineEnd]);
                i = inlineEnd;
                continue;
            }

            if (tryRewrite(source, i, writer, out var consumed))
            {
                i += consumed;
                continue;
            }

            var dst = writer.GetSpan(1);
            dst[0] = source[i];
            writer.Advance(1);
            i++;
        }
    }

    /// <summary>Copies unchanged runs and probes only candidates outside inline and fenced code.</summary>
    /// <param name="source">UTF-8 markdown bytes.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="tryRewrite">Probe called for possible opening bytes.</param>
    /// <param name="scanBytes">Cached set from <see cref="CreateScanBytes"/> for this rewrite.</param>
    public static void Run(
        ReadOnlySpan<byte> source,
        IBufferWriter<byte> writer,
        TryRewriteAt tryRewrite,
        SearchValues<byte> scanBytes)
    {
        var cursor = 0;
        var pending = 0;
        while (cursor < source.Length)
        {
            var relative = source[cursor..].IndexOfAny(scanBytes);
            if (relative < 0)
            {
                break;
            }

            cursor += relative;
            if (MarkdownCodeScanner.AtLineStart(source, cursor)
                && MarkdownCodeScanner.TryConsumeFence(source, cursor, out var fenceEnd))
            {
                cursor = fenceEnd;
                continue;
            }

            if (source[cursor] is (byte)'`')
            {
                cursor = MarkdownCodeScanner.ConsumeInlineCode(source, cursor);
                continue;
            }

            if (pending < cursor)
            {
                Utf8StringWriter.Write(writer, source[pending..cursor], hasContinuation: true);
            }

            pending = cursor;
            if (tryRewrite(source, cursor, writer, out var consumed))
            {
                cursor += consumed;
                pending = cursor;
                continue;
            }

            cursor++;
        }

        if (pending < source.Length)
        {
            Utf8StringWriter.Write(writer, source[pending..], hasContinuation: false);
        }
    }
}
