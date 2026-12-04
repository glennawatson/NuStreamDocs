// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Snippets;

/// <summary>Extracts snippet sections delimited by <c>&lt;!-- @section name --&gt;</c> ... <c>&lt;!-- @endsection --&gt;</c> markers.</summary>
internal static class SnippetSectionExtractor
{
    /// <summary>Length of the trailing <c>\r\n</c> line terminator stripped from a marker line.</summary>
    private const int CrLfLength = 2;

    /// <summary>Gets the UTF-8 prefix common to a section open marker.</summary>
    private static ReadOnlySpan<byte> SectionOpenPrefix => "<!-- @section "u8;

    /// <summary>Gets the UTF-8 trailing close of a section marker comment.</summary>
    private static ReadOnlySpan<byte> CommentClose => " -->"u8;

    /// <summary>Gets the UTF-8 marker that ends the active section.</summary>
    private static ReadOnlySpan<byte> SectionEndMarker => "<!-- @endsection -->"u8;

    /// <summary>Locates the <paramref name="section"/> block in <paramref name="source"/>.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="section">Section name (raw UTF-8 bytes; matched verbatim — no case folding).</param>
    /// <param name="bodyStart">Byte offset where the section body begins (immediately after the open marker line).</param>
    /// <param name="bodyLength">Byte length of the section body (excluding the end marker line).</param>
    /// <returns>True when the section was found.</returns>
    internal static bool TryFind(
        ReadOnlySpan<byte> source,
        ReadOnlySpan<byte> section,
        out int bodyStart,
        out int bodyLength)
    {
        bodyStart = 0;
        bodyLength = 0;

        if (!TryFindOpen(source, section, out var openLineEnd))
        {
            return false;
        }

        bodyStart = openLineEnd;
        return TryFindClose(source[bodyStart..], out bodyLength);
    }

    /// <summary>Walks <paramref name="source"/> looking for the open marker for <paramref name="section"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="section">Section name bytes.</param>
    /// <param name="lineEnd">Byte offset just past the newline that terminates the marker line.</param>
    /// <returns>True when an open marker for this section is found.</returns>
    private static bool TryFindOpen(ReadOnlySpan<byte> source, ReadOnlySpan<byte> section, out int lineEnd)
    {
        lineEnd = 0;
        var cursor = 0;
        while (cursor < source.Length)
        {
            var thisLineEnd = Utf8LineSpan.LfLineEnd(source, cursor);
            var line = source[cursor..thisLineEnd];
            if (LineMatchesOpen(line, section))
            {
                lineEnd = thisLineEnd;
                return true;
            }

            cursor = thisLineEnd;
        }

        return false;
    }

    /// <summary>Returns true when <paramref name="line"/> is exactly <c>&lt;!-- @section &lt;name&gt; --&gt;</c> for <paramref name="section"/>.</summary>
    /// <param name="line">UTF-8 line bytes (may include a trailing newline).</param>
    /// <param name="section">Section name bytes.</param>
    /// <returns>True on a verbatim match.</returns>
    private static bool LineMatchesOpen(ReadOnlySpan<byte> line, ReadOnlySpan<byte> section)
    {
        var trimmed = StripTrailingNewline(line);
        if (!trimmed.StartsWith(SectionOpenPrefix))
        {
            return false;
        }

        var afterPrefix = trimmed[SectionOpenPrefix.Length..];
        if (!afterPrefix.EndsWith(CommentClose))
        {
            return false;
        }

        var name = afterPrefix[..^CommentClose.Length];
        return name.SequenceEqual(section);
    }

    /// <summary>Strips a single trailing <c>\r\n</c> or <c>\n</c> from <paramref name="line"/>.</summary>
    /// <param name="line">UTF-8 line bytes.</param>
    /// <returns>Slice without the line terminator.</returns>
    private static ReadOnlySpan<byte> StripTrailingNewline(ReadOnlySpan<byte> line)
    {
        if (line[^1] is not (byte)'\n')
        {
            return line;
        }

        return line.Length >= CrLfLength && line[^CrLfLength] is (byte)'\r' ? line[..^CrLfLength] : line[..^1];
    }

    /// <summary>Finds the standalone section end marker without treating prose containing it as a boundary.</summary>
    /// <param name="body">Bytes following the section's open marker.</param>
    /// <param name="length">Length of the body before the close marker on success.</param>
    /// <returns>True when a closing marker was found.</returns>
    private static bool TryFindClose(ReadOnlySpan<byte> body, out int length)
    {
        var cursor = 0;
        while (cursor < body.Length)
        {
            var next = body[cursor..].IndexOf(SectionEndMarker);
            if (next < 0)
            {
                break;
            }

            var marker = cursor + next;
            var lineStart = body[..marker].LastIndexOf((byte)'\n') + 1;
            cursor = Utf8LineSpan.LfLineEnd(body, marker + SectionEndMarker.Length);
            if (!AsciiByteHelpers.TrimAsciiWhitespace(body[lineStart..cursor]).SequenceEqual(SectionEndMarker))
            {
                continue;
            }

            length = lineStart;
            return true;
        }

        length = 0;
        return false;
    }
}
