// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes a <c>file-tree</c> block: a nested Markdown list drawn as folders and files.</summary>
/// <remarks>
/// An entry with indented children, or a name ending in <c>/</c>, is a folder; folders with children collapse.
/// The name runs to the first space, or is wrapped in <c>**</c> to highlight it, and the rest of the line is a note.
/// </remarks>
internal static class FileTreeWriter
{
    /// <summary>Most nesting levels kept; deeper entries are drawn at this depth.</summary>
    private const int MaxDepth = 32;

    /// <summary>Length of a <c>**</c> highlight marker.</summary>
    private const int HighlightMarkerLength = 2;

    /// <summary>Columns a tab counts as when measuring indent.</summary>
    private const int TabWidth = 4;

    /// <summary>Writes the tree.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="attributes">Extra attributes for the outer element.</param>
    /// <param name="lines">The block body.</param>
    internal static void Write(IBufferWriter<byte> writer, ReadOnlySpan<byte> attributes, ReadOnlySpan<byte> lines)
    {
        writer.Write("<div"u8);
        ComponentAttributeWriter.Write(writer, "nd-file-tree"u8, attributes);
        writer.Write("><ul>"u8);

        Span<int> openIndents = stackalloc int[MaxDepth];
        var depth = 0;
        var cursor = 0;
        var hasCurrent = TryReadEntry(lines, ref cursor, out var indent, out var item);
        while (hasCurrent)
        {
            var hasNext = TryReadEntry(lines, ref cursor, out var nextIndent, out var nextItem);
            var hasChildren = hasNext && nextIndent > indent && depth < MaxDepth;
            WriteEntry(writer, item, hasChildren);
            if (hasChildren)
            {
                openIndents[depth] = indent;
                depth++;
            }

            while (hasNext && depth > 0 && nextIndent <= openIndents[depth - 1])
            {
                writer.Write("</ul></details></li>"u8);
                depth--;
            }

            hasCurrent = hasNext;
            indent = nextIndent;
            item = nextItem;
        }

        for (; depth > 0; depth--)
        {
            writer.Write("</ul></details></li>"u8);
        }

        writer.Write("</ul></div>\n\n"u8);
    }

    /// <summary>Reads the next list entry and its indent, skipping other lines.</summary>
    /// <param name="lines">The block body.</param>
    /// <param name="cursor">Read position; moved past the entry's line.</param>
    /// <param name="indent">Number of leading spaces, with a tab counted as four.</param>
    /// <param name="item">Entry text after the list marker.</param>
    /// <returns>True when an entry was read.</returns>
    private static bool TryReadEntry(ReadOnlySpan<byte> lines, ref int cursor, out int indent, out ReadOnlySpan<byte> item)
    {
        while (cursor < lines.Length)
        {
            var lineStart = cursor;
            var lineEnd = Utf8LineSpan.LfLineEnd(lines, cursor);
            cursor = lineEnd;
            var line = lines[lineStart..lineEnd];
            var width = 0;
            var p = 0;
            for (; p < line.Length && line[p] is (byte)' ' or (byte)'\t'; p++)
            {
                width += line[p] is (byte)'\t' ? TabWidth : 1;
            }

            var rest = AsciiByteHelpers.TrimAsciiWhitespace(line[p..]);
            if (rest is not [(byte)'-' or (byte)'*', (byte)' ', ..])
            {
                continue;
            }

            indent = width;
            item = AsciiByteHelpers.TrimAsciiWhitespace(rest[HighlightMarkerLength..]);
            return true;
        }

        indent = 0;
        item = default;
        return false;
    }

    /// <summary>Writes one entry; a folder with children is left open for its children.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="item">Entry text.</param>
    /// <param name="hasChildren">Whether indented entries follow.</param>
    private static void WriteEntry(IBufferWriter<byte> writer, ReadOnlySpan<byte> item, bool hasChildren)
    {
        SplitEntry(item, out var name, out var highlighted, out var note);
        var hasFolderSuffix = name.EndsWith("/"u8);
        writer.Write(EntryOpenTag(name, hasChildren || hasFolderSuffix));
        if (hasFolderSuffix)
        {
            name = name[..^1];
        }

        writer.Write(hasChildren ? "<details open><summary>"u8 : default);
        writer.Write(highlighted ? "<strong class=\"nd-file-tree__name\">"u8 : "<span class=\"nd-file-tree__name\">"u8);
        XmlEntityEscaper.WriteEscaped(writer, name, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write(highlighted ? "</strong>"u8 : "</span>"u8);
        if (note is [_, ..])
        {
            writer.Write("<span class=\"nd-file-tree__note\">"u8);
            ComponentInlineWriter.Write(writer, note);
            writer.Write("</span>"u8);
        }

        writer.Write(hasChildren ? "</summary><ul>"u8 : "</li>"u8);
    }

    /// <summary>Returns the entry's opening tag: a placeholder, a folder or a file.</summary>
    /// <param name="name">Entry name as written.</param>
    /// <param name="isFolder">Whether indented entries follow or the name has a folder suffix.</param>
    /// <returns>The opening <c>&lt;li&gt;</c> tag.</returns>
    private static ReadOnlySpan<byte> EntryOpenTag(ReadOnlySpan<byte> name, bool isFolder)
    {
        if (name.SequenceEqual("..."u8) || name.SequenceEqual("…"u8))
        {
            return "<li class=\"nd-file-tree__more\">"u8;
        }

        return isFolder ? "<li class=\"nd-file-tree__folder\">"u8 : "<li class=\"nd-file-tree__file\">"u8;
    }

    /// <summary>Splits an entry into its name and note.</summary>
    /// <param name="item">Entry text.</param>
    /// <param name="name">The file or folder name.</param>
    /// <param name="highlighted">Whether the name was wrapped in <c>**</c>.</param>
    /// <param name="note">Text after the name.</param>
    private static void SplitEntry(ReadOnlySpan<byte> item, out ReadOnlySpan<byte> name, out bool highlighted, out ReadOnlySpan<byte> note)
    {
        if (item is [(byte)'*', (byte)'*', ..])
        {
            var close = item[HighlightMarkerLength..].IndexOf("**"u8);
            if (close > 0)
            {
                name = item.Slice(HighlightMarkerLength, close);
                note = AsciiByteHelpers.TrimAsciiWhitespace(item[(close + HighlightMarkerLength + HighlightMarkerLength)..]);
                highlighted = true;
                return;
            }
        }

        var space = item.IndexOf((byte)' ');
        name = space < 0 ? item : item[..space];
        note = space < 0 ? default : AsciiByteHelpers.TrimAsciiWhitespace(item[space..]);
        highlighted = false;
    }
}
