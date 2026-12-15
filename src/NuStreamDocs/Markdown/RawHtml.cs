// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Markdown;

/// <summary>
/// Raw-HTML pass-through for inline content, following CommonMark §6.6 except that the tag name must be
/// a known HTML, SVG or MathML element or a custom element (a name with a hyphen), so text such as <c>List&lt;T&gt;</c>
/// stays text. Recognizes open tags, close tags,
/// self-closing tags, and HTML comments and emits them verbatim. Processing instructions, CDATA,
/// and declarations are not handled.
/// </summary>
internal static class RawHtml
{
    /// <summary>Greater-than byte.</summary>
    private const byte Gt = (byte)'>';

    /// <summary>Forward-slash byte.</summary>
    private const byte Slash = (byte)'/';

    /// <summary>Bang byte (declaration / comment leader).</summary>
    private const byte Bang = (byte)'!';

    /// <summary>Hyphen byte (HTML-comment delimiter byte).</summary>
    private const byte Hyphen = (byte)'-';

    /// <summary>Minimum length of a complete HTML comment <c>&lt;!---&gt;</c> through to its closing <c>--&gt;</c>.</summary>
    private const int MinHtmlCommentLength = 7;

    /// <summary>Bytes consumed by the closing <c>--&gt;</c> of an HTML comment.</summary>
    private const int CommentCloseLength = 3;

    /// <summary>Bytes in the closing element prefix.</summary>
    private const int CloseTagPrefixLength = 2;

    /// <summary>Offset into <c>&lt;!--</c> at which the first <c>-</c> sits.</summary>
    private const int CommentFirstHyphenOffset = 2;

    /// <summary>Offset into <c>&lt;!--</c> at which the second <c>-</c> sits.</summary>
    private const int CommentSecondHyphenOffset = 3;

    /// <summary>Length of the comment opener <c>&lt;!--</c>.</summary>
    private const int CommentOpenLength = 4;

    /// <summary>Offset of the second <c>-</c> from the cursor while scanning for the closing <c>--&gt;</c>.</summary>
    private const int CommentCloseSecondHyphenOffset = 1;

    /// <summary>Offset of the closing <c>&gt;</c> from the cursor while scanning for the closing <c>--&gt;</c>.</summary>
    private const int CommentCloseGtOffset = 2;

    /// <summary>Bytes in a self-closing tag suffix (<c>/&gt;</c>).</summary>
    private const int SelfClosingSuffixLength = 2;

    /// <summary>Tries to match a raw-HTML construct starting at <paramref name="pos"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="pos">Cursor; advanced past the construct on success.</param>
    /// <param name="pendingTextStart">Start of the pending plain-text run.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <returns>True when a raw-HTML construct was emitted.</returns>
    internal static bool TryHandle(
        ReadOnlySpan<byte> source,
        ref int pos,
        ref int pendingTextStart,
        IBufferWriter<byte> writer)
    {
        var end = FindEnd(source, pos);
        if (end < 0)
        {
            return false;
        }

        InlineRenderer.FlushText(source, pendingTextStart, pos, writer);
        Utf8StringWriter.Write(writer, source[pos..end]);
        pos = end;
        pendingTextStart = pos;
        return true;
    }

    /// <summary>Locates the end of the raw-HTML construct that starts at <paramref name="pos"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="pos">Cursor at the leading <c>&lt;</c>.</param>
    /// <returns>Exclusive end offset, or -1 when no raw-HTML construct is recognized.</returns>
    internal static int FindEnd(ReadOnlySpan<byte> source, int pos) =>
        pos + 1 >= source.Length ? -1 : FindEndAfterLessThan(source, pos);

    /// <summary>Locates the end of the raw-HTML construct that starts at <paramref name="pos"/>, which has at least one byte after it.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="pos">Cursor at the leading <c>&lt;</c>.</param>
    /// <returns>Exclusive end offset, or -1 when no raw-HTML construct is recognized.</returns>
    private static int FindEndAfterLessThan(ReadOnlySpan<byte> source, int pos) =>
        source[pos + 1] switch
        {
            Slash => FindCloseTagEnd(source, pos),
            Bang => FindCommentEnd(source, pos),
            _ => FindOpenTagEnd(source, pos)
        };

    /// <summary>Locates the end of an open / self-closing tag starting at <paramref name="start"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="start">Cursor at the leading <c>&lt;</c>.</param>
    /// <returns>Exclusive end offset, or -1 when no tag is recognized.</returns>
    private static int FindOpenTagEnd(ReadOnlySpan<byte> source, int start)
    {
        var nameEnd = ReadTagNameEnd(source, start + 1);
        return nameEnd < 0 || !KnownHtmlElements.IsKnown(source[(start + 1)..nameEnd]) ? -1 : ReadOpenTagTail(source, nameEnd);
    }

    /// <summary>Reads a tag name starting at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">First byte after <c>&lt;</c> or <c>&lt;/</c>.</param>
    /// <returns>Offset past the tag name, or -1 when invalid.</returns>
    private static int ReadTagNameEnd(ReadOnlySpan<byte> source, int offset)
    {
        if (offset >= source.Length || !IsTagNameStart(source[offset]))
        {
            return -1;
        }

        var p = offset + 1;
        while (p < source.Length && IsTagNameByte(source[p]))
        {
            p++;
        }

        return p;
    }

    /// <summary>Reads zero or more attributes followed by <c>&gt;</c> or <c>/&gt;</c>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="cursor">Offset immediately past the tag name.</param>
    /// <returns>Exclusive end offset of the open tag, or -1 when invalid.</returns>
    private static int ReadOpenTagTail(ReadOnlySpan<byte> source, int cursor)
    {
        var p = cursor;
        while (p < source.Length)
        {
            var beforeSpaces = p;
            p = AsciiByteHelpers.SkipHorizontalWhitespace(source, p);
            if (TryMatchOpenTagTerminator(source, p, out var tagEnd))
            {
                return tagEnd;
            }

            p = ReadOneAttribute(source, p, p > beforeSpaces);
            if (p < 0)
            {
                return -1;
            }
        }

        return -1;
    }

    /// <summary>Checks whether <paramref name="offset"/> terminates an open tag with <c>&gt;</c> or <c>/&gt;</c>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Candidate terminator offset.</param>
    /// <param name="tagEnd">Exclusive end offset on match; -1 when a leading slash is not followed by <c>&gt;</c>.</param>
    /// <returns>True when <paramref name="offset"/> reaches end-of-tag or end-of-input.</returns>
    private static bool TryMatchOpenTagTerminator(ReadOnlySpan<byte> source, int offset, out int tagEnd)
    {
        if (offset >= source.Length)
        {
            tagEnd = -1;
            return true;
        }

        if (source[offset] == Gt)
        {
            tagEnd = offset + 1;
            return true;
        }

        if (source[offset] == Slash)
        {
            tagEnd = offset + 1 < source.Length && source[offset + 1] == Gt
                ? offset + SelfClosingSuffixLength
                : -1;
            return true;
        }

        tagEnd = 0;
        return false;
    }

    /// <summary>Reads one HTML attribute starting at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Start of the attribute name.</param>
    /// <param name="precededBySpace">Whether horizontal whitespace separated this attribute from the prior token.</param>
    /// <returns>Offset past the attribute, or -1 when invalid.</returns>
    private static int ReadOneAttribute(ReadOnlySpan<byte> source, int offset, bool precededBySpace)
    {
        if (!precededBySpace || !IsAttributeNameStart(source[offset]))
        {
            return -1;
        }

        var p = offset + 1;
        while (p < source.Length && IsAttributeNameByte(source[p]))
        {
            p++;
        }

        return ReadOptionalAttributeValue(source, p);
    }

    /// <summary>Reads an optional <c>= value</c> clause after an attribute name.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="afterName">Cursor immediately past the attribute name.</param>
    /// <returns>Updated cursor on success, or -1 when the value syntax is malformed.</returns>
    private static int ReadOptionalAttributeValue(ReadOnlySpan<byte> source, int afterName)
    {
        var equalsIndex = AsciiByteHelpers.SkipHorizontalWhitespace(source, afterName);
        if (equalsIndex >= source.Length || source[equalsIndex] is not (byte)'=')
        {
            return afterName;
        }

        var valueStart = AsciiByteHelpers.SkipHorizontalWhitespace(source, equalsIndex + 1);
        if (valueStart >= source.Length)
        {
            return -1;
        }

        var delimiter = source[valueStart];
        return delimiter is (byte)'"' or (byte)'\''
            ? ReadQuotedAttributeValue(source, valueStart + 1, delimiter)
            : ReadUnquotedAttributeValue(source, valueStart);
    }

    /// <summary>Reads a single-line quoted attribute value closed by <paramref name="quote"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="contentStart">Offset immediately after the opening quote.</param>
    /// <param name="quote">Closing quote byte.</param>
    /// <returns>Offset past the closing quote, or -1 when unclosed or multi-line.</returns>
    private static int ReadQuotedAttributeValue(ReadOnlySpan<byte> source, int contentStart, byte quote)
    {
        for (var p = contentStart; p < source.Length; p++)
        {
            var current = source[p];
            if (current is (byte)'\n' or (byte)'\r')
            {
                return -1;
            }

            if (current == quote)
            {
                return p + 1;
            }
        }

        return -1;
    }

    /// <summary>Reads a non-empty unquoted attribute value starting at <paramref name="valueStart"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="valueStart">First value byte.</param>
    /// <returns>Offset past the value, or -1 when empty.</returns>
    private static int ReadUnquotedAttributeValue(ReadOnlySpan<byte> source, int valueStart)
    {
        var end = valueStart;
        while (end < source.Length && IsUnquotedAttributeValueByte(source[end]))
        {
            end++;
        }

        return end > valueStart ? end : -1;
    }

    /// <summary>Locates the end of a close tag starting at <paramref name="start"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="start">Cursor at the leading <c>&lt;</c>.</param>
    /// <returns>Exclusive end offset, or -1 when no close tag is recognized.</returns>
    private static int FindCloseTagEnd(ReadOnlySpan<byte> source, int start)
    {
        var p = start + CloseTagPrefixLength;
        if (p >= source.Length || !IsTagNameStart(source[p]))
        {
            return -1;
        }

        var nameStart = p;
        p++;
        while (p < source.Length && IsTagNameByte(source[p]))
        {
            p++;
        }

        if (!KnownHtmlElements.IsKnown(source[nameStart..p]))
        {
            return -1;
        }

        // Optional whitespace before '>'.
        while (p < source.Length && AsciiByteHelpers.IsAsciiHorizontalWhitespace(source[p]))
        {
            p++;
        }

        return p < source.Length && source[p] == Gt ? p + 1 : -1;
    }

    /// <summary>Locates the end of an HTML comment starting at <paramref name="start"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="start">Cursor at the leading <c>&lt;</c>.</param>
    /// <returns>Exclusive end offset, or -1 when no comment is recognized.</returns>
    private static int FindCommentEnd(ReadOnlySpan<byte> source, int start)
    {
        if (start + MinHtmlCommentLength > source.Length
            || source[start + 1] != Bang
            || source[start + CommentFirstHyphenOffset] != Hyphen
            || source[start + CommentSecondHyphenOffset] != Hyphen)
        {
            return -1;
        }

        for (var p = start + CommentOpenLength; p + CommentCloseLength <= source.Length; p++)
        {
            if (source[p] == Hyphen
                && source[p + CommentCloseSecondHyphenOffset] == Hyphen
                && source[p + CommentCloseGtOffset] == Gt)
            {
                return p + CommentCloseLength;
            }
        }

        return -1;
    }

    /// <summary>True when <paramref name="b"/> may begin a tag name (ASCII letter).</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns>True for letters.</returns>
    private static bool IsTagNameStart(byte b) =>
        b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z';

    /// <summary>True when <paramref name="b"/> may continue a tag name (alphanumeric or hyphen).</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns>True for alphanumerics and hyphen.</returns>
    private static bool IsTagNameByte(byte b) =>
        IsTagNameStart(b)
        || b is >= (byte)'0' and <= (byte)'9'
        || b == Hyphen;

    /// <summary>True when <paramref name="b"/> may begin an HTML attribute name per CommonMark §6.6.</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns>True for ASCII letters, underscore, and colon.</returns>
    private static bool IsAttributeNameStart(byte b) =>
        IsTagNameStart(b) || b is (byte)'_' or (byte)':';

    /// <summary>True when <paramref name="b"/> may continue an HTML attribute name per CommonMark §6.6.</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns>True for attribute-name continuation bytes.</returns>
    private static bool IsAttributeNameByte(byte b) =>
        IsAttributeNameStart(b)
        || b is >= (byte)'0' and <= (byte)'9' or (byte)'.' or Hyphen;

    /// <summary>True when <paramref name="b"/> is permitted in an unquoted HTML attribute value per CommonMark §6.6.</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns>True when allowed unquoted.</returns>
    private static bool IsUnquotedAttributeValueByte(byte b) =>
        b is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'"' or (byte)'\'' or (byte)'=' or (byte)'<' or Gt or (byte)'`');
}
