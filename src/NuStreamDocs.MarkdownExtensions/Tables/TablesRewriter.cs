// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.MarkdownExtensions.Tables;

/// <summary>Rewrites GFM pipe-tables (header + <c>| --- | :---: |</c> separator + body rows) into <c>&lt;table&gt;</c> HTML.</summary>
internal static class TablesRewriter
{
    /// <summary>Maximum columns per table; overflow rows fold extra cells into the last cell.</summary>
    private const int MaxColumns = 32;

    /// <summary>Column alignment.</summary>
    private enum Align
    {
        /// <summary>No explicit alignment.</summary>
        None = 0,

        /// <summary>Left aligned.</summary>
        Left = 1,

        /// <summary>Right aligned.</summary>
        Right = 2,

        /// <summary>Centre aligned.</summary>
        Center = 3,
    }

    /// <summary>Gets the whitespace that surrounds table cells.</summary>
    private static ReadOnlySpan<byte> HorizontalWhitespace => " \t"u8;

    /// <summary>Rewrites <paramref name="source"/> into <paramref name="writer"/>.</summary>
    /// <param name="source">UTF-8 markdown bytes.</param>
    /// <param name="writer">UTF-8 sink.</param>
    internal static void Rewrite(ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        var pending = 0;
        var i = 0;
        while (i < source.Length)
        {
            if (LineHasPipe(source, i, out var lineEnd) && TryEmitTable(source, pending, i, lineEnd, writer, out var consumed))
            {
                i = consumed;
                pending = consumed;
                continue;
            }

            i = lineEnd;
        }

        Utf8StringWriter.Write(writer, source[pending..], hasContinuation: false);
    }

    /// <summary>Detects and emits one <c>&lt;table&gt;</c> block starting at <paramref name="start"/>; the body rows are walked exactly once.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="pending">Start of the unchanged bytes before the candidate.</param>
    /// <param name="start">Candidate line-start offset.</param>
    /// <param name="headerEnd">Exclusive end of the candidate header line.</param>
    /// <param name="writer">UTF-8 sink; only written to once header + separator are confirmed.</param>
    /// <param name="end">Set to the byte after the consumed table block on success.</param>
    /// <returns>True when a table was emitted.</returns>
    private static bool TryEmitTable(ReadOnlySpan<byte> source, int pending, int start, int headerEnd, IBufferWriter<byte> writer, out int end)
    {
        end = start;
        if (!IsSeparatorLine(source, headerEnd, out var separatorEnd))
        {
            return false;
        }

        Span<Align> alignBuffer = stackalloc Align[MaxColumns];
        var alignCount = ParseAlignments(AsciiByteHelpers.TrimTrailingNewline(source[headerEnd..separatorEnd]), alignBuffer);
        var aligns = alignBuffer[..alignCount];

        Utf8StringWriter.Write(writer, source[pending..start], hasContinuation: true);
        writer.Write("\n<table>\n<thead>\n<tr>"u8);
        EmitRow(AsciiByteHelpers.TrimTrailingNewline(source[start..headerEnd]), aligns, writer, isHeader: true);
        writer.Write("</tr>\n</thead>\n"u8);

        end = EmitBodyRows(source, separatorEnd, aligns, writer);
        writer.Write("</table>\n\n"u8);
        return true;
    }

    /// <summary>Walks body rows from <paramref name="start"/> and emits them; opens/closes <c>&lt;tbody&gt;</c> only when at least one row is present.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="start">Body-rows start offset (just past the separator line).</param>
    /// <param name="aligns">Column alignments parsed from the separator.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <returns>Offset just past the last consumed body row.</returns>
    private static int EmitBodyRows(
        ReadOnlySpan<byte> source,
        int start,
        in ReadOnlySpan<Align> aligns,
        IBufferWriter<byte> writer)
    {
        var p = start;
        var bodyOpen = false;
        while (p < source.Length && LineHasPipe(source, p, out var rowEnd))
        {
            if (!bodyOpen)
            {
                writer.Write("<tbody>\n"u8);
                bodyOpen = true;
            }

            writer.Write("<tr>"u8);
            EmitRow(AsciiByteHelpers.TrimTrailingNewline(source[p..rowEnd]), aligns, writer, isHeader: false);
            writer.Write("</tr>\n"u8);
            p = rowEnd;
        }

        if (bodyOpen)
        {
            writer.Write("</tbody>\n"u8);
        }

        return p;
    }

    /// <summary>Returns true when the line at <paramref name="offset"/> contains at least one <c>|</c> character.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="offset">Line-start offset.</param>
    /// <param name="lineEnd">Set to the exclusive line end on success.</param>
    /// <returns>True when the line has a pipe and is non-blank.</returns>
    private static bool LineHasPipe(ReadOnlySpan<byte> source, int offset, out int lineEnd)
    {
        lineEnd = Utf8LineSpan.LfLineEnd(source, offset);
        var line = source[offset..lineEnd];
        return line.IndexOf((byte)'|') >= 0;
    }

    /// <summary>Returns true when the line at <paramref name="offset"/> is a GFM separator (<c>| --- | :---: |</c>).</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="offset">Line-start offset.</param>
    /// <param name="lineEnd">Set to the exclusive line end on success.</param>
    /// <returns>True when the line is a separator.</returns>
    private static bool IsSeparatorLine(ReadOnlySpan<byte> source, int offset, out int lineEnd)
    {
        lineEnd = Utf8LineSpan.LfLineEnd(source, offset);
        var line = AsciiByteHelpers.TrimTrailingNewline(source[offset..lineEnd]);
        if (line.IndexOf((byte)'|') < 0)
        {
            return false;
        }

        return line.IndexOfAnyExcept("|-: \t"u8) < 0 && line.IndexOf((byte)'-') >= 0;
    }

    /// <summary>Parses alignment tokens out of a separator line into <paramref name="aligns"/>.</summary>
    /// <param name="separator">UTF-8 separator line (no terminator).</param>
    /// <param name="aligns">Output alignment buffer.</param>
    /// <returns>Number of alignments populated.</returns>
    private static int ParseAlignments(ReadOnlySpan<byte> separator, in Span<Align> aligns)
    {
        Span<CellRange> cellBuffer = stackalloc CellRange[MaxColumns];
        var count = SplitCellsInto(separator, cellBuffer);
        var cap = Math.Min(count, aligns.Length);
        for (var i = 0; i < cap; i++)
        {
            var cell = Trim(separator.Slice(cellBuffer[i].Start, cellBuffer[i].Length));
            var startsColon = !cell.IsEmpty && cell[0] is (byte)':';
            var endsColon = !cell.IsEmpty && cell[^1] is (byte)':';
            aligns[i] = (startsColon, endsColon) switch
            {
                (true, true) => Align.Center,
                (false, true) => Align.Right,
                (true, false) => Align.Left,
                _ => Align.None
            };
        }

        return cap;
    }

    /// <summary>Splits <paramref name="row"/> into cell ranges, writing into <paramref name="cells"/>.</summary>
    /// <param name="row">UTF-8 row bytes (no terminator).</param>
    /// <param name="cells">Output range buffer.</param>
    /// <returns>Number of cells populated; capped at <paramref name="cells"/>.Length with the overflow rolled into the final range.</returns>
    private static int SplitCellsInto(ReadOnlySpan<byte> row, in Span<CellRange> cells)
    {
        // Each caller has already confirmed at least one pipe.
        var leading = row.IndexOfAnyExcept(HorizontalWhitespace);
        var trailing = row.LastIndexOfAnyExcept(HorizontalWhitespace) + 1;
        if (row[leading] is (byte)'|')
        {
            leading++;
        }

        if (trailing > leading && row[trailing - 1] is (byte)'|')
        {
            trailing--;
        }

        return CollectCellRanges(row, leading, trailing, cells);
    }

    /// <summary>Records every <c>|</c>-bounded cell between <paramref name="leading"/> and <paramref name="trailing"/> as a range into <paramref name="cells"/>.</summary>
    /// <param name="row">UTF-8 row bytes.</param>
    /// <param name="leading">Inclusive inner start.</param>
    /// <param name="trailing">Exclusive inner end.</param>
    /// <param name="cells">Output range buffer.</param>
    /// <returns>Number of cells populated.</returns>
    private static int CollectCellRanges(ReadOnlySpan<byte> row, int leading, int trailing, in Span<CellRange> cells)
    {
        var count = 0;
        var cellStart = leading;
        for (var i = leading; i < trailing; i++)
        {
            if (row[i] is not (byte)'|')
            {
                continue;
            }

            if (count >= cells.Length - 1)
            {
                break;
            }

            cells[count] = new(cellStart, i - cellStart);
            count++;
            cellStart = i + 1;
        }

        cells[count] = new(cellStart, trailing - cellStart);
        return count + 1;
    }

    /// <summary>Emits the cells of one row.</summary>
    /// <param name="row">UTF-8 row bytes (no terminator).</param>
    /// <param name="aligns">Column alignments.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="isHeader">Whether this row contains header cells.</param>
    private static void EmitRow(
        ReadOnlySpan<byte> row,
        in ReadOnlySpan<Align> aligns,
        IBufferWriter<byte> writer,
        bool isHeader)
    {
        Span<CellRange> cellBuffer = stackalloc CellRange[MaxColumns];
        var count = SplitCellsInto(row, cellBuffer);
        var closeTag = isHeader ? "</th>"u8 : "</td>"u8;
        for (var i = 0; i < count; i++)
        {
            var align = i < aligns.Length ? aligns[i] : Align.None;
            writer.Write(GetOpenCellTag(align, isHeader));

            // Cells render as inline markdown — `[label](href)`, emphasis, code spans, autolinks —
            // so links inside table cells resolve to anchor tags instead of staying literal.
            InlineRenderer.Render(Trim(row.Slice(cellBuffer[i].Start, cellBuffer[i].Length)), writer);
            writer.Write(closeTag);
        }
    }

    /// <summary>Gets the opening tag for a table cell.</summary>
    /// <param name="align">Column alignment.</param>
    /// <param name="isHeader">Whether the cell is in the header.</param>
    /// <returns>The opening tag with its alignment, if set.</returns>
    private static ReadOnlySpan<byte> GetOpenCellTag(Align align, bool isHeader) =>
        align switch
        {
            Align.Left => isHeader ? "<th style=\"text-align:left\">"u8 : "<td style=\"text-align:left\">"u8,
            Align.Right => isHeader ? "<th style=\"text-align:right\">"u8 : "<td style=\"text-align:right\">"u8,
            Align.Center => isHeader ? "<th style=\"text-align:center\">"u8 : "<td style=\"text-align:center\">"u8,
            _ => isHeader ? "<th>"u8 : "<td>"u8,
        };

    /// <summary>Strips leading/trailing horizontal whitespace.</summary>
    /// <param name="value">UTF-8 input.</param>
    /// <returns>Trimmed slice.</returns>
    private static ReadOnlySpan<byte> Trim(ReadOnlySpan<byte> value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && AsciiByteHelpers.IsAsciiHorizontalWhitespace(value[start]))
        {
            start++;
        }

        while (end > start && AsciiByteHelpers.IsAsciiHorizontalWhitespace(value[end - 1]))
        {
            end--;
        }

        return value[start..end];
    }

    /// <summary>One cell's slice into the row span.</summary>
    /// <param name="Start">Inclusive start offset.</param>
    /// <param name="Length">Slice length in bytes.</param>
    private readonly record struct CellRange(int Start, int Length);
}
