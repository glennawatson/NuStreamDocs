// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Markdown;

/// <summary>Expands tabs in the leading indentation of each line, and after block-quote markers, to spaces so block structure sees consistent columns.</summary>
internal static class TabExpander
{
    /// <summary>Column width of one tab stop.</summary>
    private const int TabStop = 4;

    /// <summary>Tab byte.</summary>
    private const byte Tab = (byte)'\t';

    /// <summary>Space byte.</summary>
    private const byte Space = (byte)' ';

    /// <summary>Block-quote marker byte, counted as one column.</summary>
    private const byte QuoteMarker = (byte)'>';

    /// <summary>Line-feed byte.</summary>
    private const byte Lf = (byte)'\n';

    /// <summary>Writes <paramref name="source"/> to <paramref name="destination"/> with every tab in a line's leading whitespace replaced by spaces up to the next tab stop.</summary>
    /// <param name="source">UTF-8 markdown source.</param>
    /// <param name="start">Offset of the first tab, or zero to process the whole source.</param>
    /// <param name="destination">Receives the expanded bytes; at least <see cref="MeasureExpanded"/> bytes long. Tabs after the leading whitespace and quote markers are kept.</param>
    internal static void Expand(ReadOnlySpan<byte> source, int start, Span<byte> destination)
    {
        var lineStart = source[..start].LastIndexOf(Lf) + 1;
        source[..lineStart].CopyTo(destination);
        var written = lineStart;
        while (lineStart < source.Length)
        {
            written += ExpandIndent(source[lineStart..], destination[written..], out var consumed);
            var indentEnd = lineStart + consumed;
            var next = NextLineStart(source, indentEnd);
            source[indentEnd..next].CopyTo(destination[written..]);
            written += next - indentEnd;
            lineStart = next;
        }
    }

    /// <summary>Computes the byte length of the expanded output.</summary>
    /// <param name="source">UTF-8 markdown source.</param>
    /// <param name="start">Offset of the first tab, or zero to process the whole source.</param>
    /// <param name="needsExpansion">Whether an indentation tab changes, even if its width is one.</param>
    /// <returns>Expanded length in bytes.</returns>
    internal static int MeasureExpanded(ReadOnlySpan<byte> source, int start, out bool needsExpansion)
    {
        var lineStart = source[..start].LastIndexOf(Lf) + 1;
        var length = source.Length;
        needsExpansion = false;
        while (lineStart < source.Length)
        {
            var indentEnd = lineStart;
            var column = 0;
            while (indentEnd < source.Length && source[indentEnd] is Space or Tab or QuoteMarker)
            {
                if (source[indentEnd] is Tab)
                {
                    var extra = TabStop - 1 - (column % TabStop);
                    length = checked(length + extra);
                    column += extra;
                    needsExpansion = true;
                }

                column++;
                indentEnd++;
            }

            lineStart = NextLineStart(source, indentEnd);
        }

        return length;
    }

    /// <summary>Expands the leading spaces, tabs and quote markers of one line.</summary>
    /// <param name="source">Remaining source starting at the beginning of that line.</param>
    /// <param name="destination">Receives the expanded indentation.</param>
    /// <param name="consumed">Source bytes used by the indentation.</param>
    /// <returns>Number of destination bytes used.</returns>
    private static int ExpandIndent(ReadOnlySpan<byte> source, Span<byte> destination, out int consumed)
    {
        var written = 0;
        consumed = 0;
        while (consumed < source.Length && source[consumed] is Space or Tab or QuoteMarker)
        {
            if (source[consumed] is Tab)
            {
                var width = TabStop - (written % TabStop);
                destination.Slice(written, width).Fill(Space);
                written += width;
            }
            else
            {
                destination[written] = source[consumed];
                written++;
            }

            consumed++;
        }

        return written;
    }

    /// <summary>Returns the start of the next line, or the source length on the last line.</summary>
    /// <param name="source">UTF-8 markdown source.</param>
    /// <param name="from">An index inside the current line.</param>
    /// <returns>Start of the next line, or the source length.</returns>
    private static int NextLineStart(ReadOnlySpan<byte> source, int from)
    {
        var lf = source[from..].IndexOf(Lf);
        return lf < 0 ? source.Length : from + lf + 1;
    }
}
