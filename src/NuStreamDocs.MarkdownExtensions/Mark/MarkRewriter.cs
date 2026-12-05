// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.MarkdownExtensions.Mark;

/// <summary>Rewrites <c>==text==</c> spans into <c>&lt;mark&gt;</c>. Code spans pass through.</summary>
internal static class MarkRewriter
{
    /// <summary>Width of the <c>==</c> marker on each side of a span.</summary>
    private const int MarkerLength = 2;

    /// <summary>Checks for a complete mark outside code.</summary>
    /// <param name="source">UTF-8 markdown bytes.</param>
    /// <returns>Whether rewriting would change the input.</returns>
    internal static bool NeedsRewrite(ReadOnlySpan<byte> source) =>
        MarkdownMarkerProbes.HasMarkSpan(source) && TryFindMark(source, 0, out _, out _);

    /// <summary>Rewrites <paramref name="source"/> into <paramref name="writer"/>.</summary>
    /// <param name="source">UTF-8 markdown bytes.</param>
    /// <param name="writer">UTF-8 sink.</param>
    internal static void Rewrite(ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        var literalStart = 0;
        while (TryFindMark(source, literalStart, out var open, out var close))
        {
            if (literalStart < open)
            {
                writer.Write(source[literalStart..open]);
            }

            WriteMark(source[(open + MarkerLength)..close], writer);
            literalStart = close + MarkerLength;
        }

        if (literalStart < source.Length)
        {
            writer.Write(source[literalStart..]);
        }
    }

    /// <summary>Writes a complete element into the current buffer segment when it fits.</summary>
    /// <param name="content">Original text between the delimiters.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WriteMark(ReadOnlySpan<byte> content, IBufferWriter<byte> writer)
    {
        var open = "<mark>"u8;
        var close = "</mark>"u8;
        var destination = writer.GetSpan(open.Length);
        open.CopyTo(destination);
        if (content.Length <= destination.Length - open.Length - close.Length)
        {
            content.CopyTo(destination[open.Length..]);
            close.CopyTo(destination[(open.Length + content.Length)..]);
            writer.Advance(open.Length + content.Length + close.Length);
            return;
        }

        writer.Advance(open.Length);
        writer.Write(content);
        writer.Write(close);
    }

    /// <summary>Locates the next mark while skipping inline and fenced code.</summary>
    /// <param name="source">UTF-8 markdown bytes.</param>
    /// <param name="start">Offset after the previous mark, or zero.</param>
    /// <param name="open">Opening marker offset on success.</param>
    /// <param name="close">Closing marker offset on success.</param>
    /// <returns>Whether a complete mark was found.</returns>
    private static bool TryFindMark(ReadOnlySpan<byte> source, int start, out int open, out int close)
    {
        var i = start;
        while (i < source.Length)
        {
            switch (source[i])
            {
                case (byte)'~' or (byte)'`':
                    {
                        if (MarkdownCodeScanner.AtLineStart(source, i)
                            && MarkdownCodeScanner.TryConsumeFence(source, i, out var fenceEnd))
                        {
                            i = fenceEnd;
                            continue;
                        }

                        if (source[i] == (byte)'`')
                        {
                            i = MarkdownCodeScanner.ConsumeInlineCode(source, i);
                            continue;
                        }

                        break;
                    }

                case (byte)'=' when source[i..].StartsWith("=="u8)
                                    && TryFindClose(source, i + MarkerLength, out close):
                    {
                        open = i;
                        return true;
                    }
            }

            var offset = source[(i + 1)..].IndexOfAny((byte)'=', (byte)'`', (byte)'~');
            if (offset < 0)
            {
                break;
            }

            i += offset + 1;
        }

        open = 0;
        close = 0;
        return false;
    }

    /// <summary>Searches for the closing <c>==</c> on the same line.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="start">Offset just past the opening <c>==</c>.</param>
    /// <param name="contentEnd">Offset of the closing <c>==</c> on success.</param>
    /// <returns>True when a closing marker was found.</returns>
    private static bool TryFindClose(ReadOnlySpan<byte> source, int start, out int contentEnd)
    {
        contentEnd = 0;
        if (start >= source.Length || source[start] is (byte)' ' or (byte)'=' or (byte)'\n')
        {
            return false;
        }

        for (var p = start; p + 1 < source.Length; p++)
        {
            switch (source[p])
            {
                case (byte)'\n':
                    return false;
                case (byte)'=' when source[p + 1] == (byte)'=':
                    {
                        contentEnd = p;
                        return true;
                    }
            }
        }

        return false;
    }
}
