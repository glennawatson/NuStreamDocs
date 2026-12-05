// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Common;

/// <summary>Byte-level helpers for finding heading open tags and attribute values in rendered UTF-8 HTML. Tolerant scanner, not a full HTML parser.</summary>
public static class Utf8HtmlScanner
{
    /// <summary>ASCII byte for the opening angle bracket.</summary>
    private const byte OpenAngle = (byte)'<';

    /// <summary>ASCII byte for the closing angle bracket.</summary>
    private const byte CloseAngle = (byte)'>';

    /// <summary>Lowest supported heading level.</summary>
    private const int MinHeadingLevel = 1;

    /// <summary>Highest supported heading level.</summary>
    private const int MaxHeadingLevel = 6;

    /// <summary>Bytes consumed by the <c>&lt;hN</c> stub before the level digit's trailing byte.</summary>
    private const int OpenTagStubLength = 3;

    /// <summary>Bytes that terminate an HTML tag name.</summary>
    private static readonly SearchValues<byte> TagNameDelimiters = SearchValues.Create(" \t\r\n\f/>"u8);

    /// <summary>Locates the next <c>&lt;h1&gt;</c>..<c>&lt;h6&gt;</c> open tag at or after <paramref name="from"/>.</summary>
    /// <param name="html">UTF-8 HTML.</param>
    /// <param name="from">Search-start offset.</param>
    /// <param name="tagStart">Index of the leading <c>&lt;</c> on success.</param>
    /// <param name="tagEnd">Index just past the closing <c>&gt;</c> on success.</param>
    /// <param name="level">Decoded heading level (1..6) on success.</param>
    /// <returns>True when a heading open tag was found.</returns>
    /// <remarks>Case-insensitive on the <c>h</c>; the byte after the level digit must be <c>&gt;</c> or ASCII whitespace, so <c>&lt;h1foo&gt;</c> is rejected.</remarks>
    public static bool TryFindNextHeadingOpen(
        ReadOnlySpan<byte> html,
        int from,
        out int tagStart,
        out int tagEnd,
        out int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        var cursor = 0;
        while (TryReadNextTag(html, ref cursor, out var start, out var end))
        {
            if (start < from)
            {
                continue;
            }

            level = GetHeadingLevel(html[start..end]);
            if (level == 0)
            {
                continue;
            }

            tagStart = start;
            tagEnd = end;
            return true;
        }

        tagStart = -1;
        tagEnd = -1;
        level = 0;
        return false;
    }

    /// <summary>Reads the heading level from a complete opening tag.</summary>
    /// <param name="tag">Tag bytes including both angle brackets.</param>
    /// <returns>A level from one to six, or zero if the tag is not a heading opener.</returns>
    public static int GetHeadingLevel(ReadOnlySpan<byte> tag)
    {
        if (tag.Length <= OpenTagStubLength || tag[0] != OpenAngle || tag[^1] != CloseAngle || tag[1] is not ((byte)'h' or (byte)'H'))
        {
            return 0;
        }

        var level = tag[OpenTagStubLength - 1] - (byte)'0';
        if (level is < MinHeadingLevel or > MaxHeadingLevel)
        {
            return 0;
        }

        var afterLevel = tag[OpenTagStubLength];
        return afterLevel == CloseAngle || AsciiByteHelpers.IsAsciiWhitespace(afterLevel) ? level : 0;
    }

    /// <summary>Locates the value of <paramref name="attrName"/> inside <paramref name="openTag"/>.</summary>
    /// <param name="openTag">Bytes from the leading <c>&lt;</c> up to and including the closing <c>&gt;</c> (or any prefix that contains the attribute).</param>
    /// <param name="attrName">Attribute name in lowercase ASCII (e.g. <c>"id"u8</c>, <c>"href"u8</c>).</param>
    /// <returns>The local offset+length of the value into <paramref name="openTag"/>, or <c>(-1, 0)</c> when the attribute is missing or malformed.</returns>
    /// <remarks>Handles quoted (<c>"</c> / <c>'</c>) and unquoted values; the attribute name match is case-sensitive.</remarks>
    public static (int Start, int Length) FindAttributeValue(
        ReadOnlySpan<byte> openTag,
        ReadOnlySpan<byte> attrName)
    {
        if (attrName.IsEmpty)
        {
            return (-1, 0);
        }

        // Walk every whitespace boundary. The needle is "name=" so we
        // can rule out partial-name matches like "data-id=" trying to
        // match "id=".
        var nameLen = attrName.Length;
        for (var i = 0; i < openTag.Length - nameLen - 1; i++)
        {
            var current = openTag[i];
            if (current is (byte)'"' or (byte)'\'')
            {
                var closing = FindClosingQuote(openTag, i);
                if (closing < 0)
                {
                    return (-1, 0);
                }

                i = closing;
                continue;
            }

            if (!AsciiByteHelpers.IsAsciiWhitespace(current))
            {
                continue;
            }

            var afterWs = i + 1;
            if (!openTag.Slice(afterWs, nameLen).SequenceEqual(attrName))
            {
                continue;
            }

            if (openTag[afterWs + nameLen] is not (byte)'=')
            {
                continue;
            }

            return ReadAttributeValue(openTag, afterWs + nameLen + 1);
        }

        return (-1, 0);
    }

    /// <summary>Finds the closing angle of a tag, ignoring angles inside quoted attribute values.</summary>
    /// <param name="tagTail">Input following the tag name.</param>
    /// <returns>The relative closing offset, or -1 for an incomplete tag.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FindClosingAngle(ReadOnlySpan<byte> tagTail) => FindTagDelimiter(tagTail, false);

    /// <summary>Finds the end of a tag or comment.</summary>
    /// <param name="tail">Bytes after the opening angle bracket.</param>
    /// <returns>Offset of the closing angle bracket, or minus one for unfinished markup.</returns>
    public static int FindTagEnd(ReadOnlySpan<byte> tail)
    {
        if (!tail.StartsWith("!--"u8))
        {
            return FindClosingAngle(tail);
        }

        var terminator = "-->"u8;
        var end = tail.IndexOf(terminator);
        return end < 0 ? -1 : end + terminator.Length - 1;
    }

    /// <summary>Returns the name at the beginning of an opening or closing tag.</summary>
    /// <param name="source">Bytes starting at the name.</param>
    /// <returns>Tag name bytes.</returns>
    public static ReadOnlySpan<byte> ReadTagName(ReadOnlySpan<byte> source)
    {
        var end = source.IndexOfAny(TagNameDelimiters);
        return end < 0 ? source : source[..end];
    }

    /// <summary>Finds the first body tag outside comments and text-only elements.</summary>
    /// <param name="html">Rendered HTML bytes.</param>
    /// <param name="attributesStart">Offset just past the tag name.</param>
    /// <param name="closingAngle">Offset of the closing angle bracket.</param>
    /// <returns>True when a complete opening body tag is present.</returns>
    public static bool TryFindBodyTag(ReadOnlySpan<byte> html, out int attributesStart, out int closingAngle)
    {
        var cursor = 0;
        while (TryReadNextTag(html, ref cursor, out var start, out var end))
        {
            var name = ReadTagName(html[(start + 1)..end]);
            if (!AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "body"u8))
            {
                continue;
            }

            attributesStart = start + 1 + name.Length;
            closingAngle = end - 1;
            return true;
        }

        attributesStart = 0;
        closingAngle = 0;
        return false;
    }

    /// <summary>Skips a text-only element and its corresponding closing tag.</summary>
    /// <param name="source">Bytes after the opening tag.</param>
    /// <param name="element">Name of the raw text element.</param>
    /// <returns>Number of bytes to skip.</returns>
    public static int SkipRawText(ReadOnlySpan<byte> source, ReadOnlySpan<byte> element)
    {
        var closePrefix = "</"u8;
        var cursor = 0;
        while (cursor < source.Length)
        {
            var closing = source[cursor..].IndexOf(closePrefix);
            if (closing < 0)
            {
                break;
            }

            cursor += closing + closePrefix.Length;
            var tail = source[cursor..];
            if (AsciiByteHelpers.CompareIgnoreAsciiCase(ReadTagName(tail), element) != 0)
            {
                continue;
            }

            var end = FindClosingAngle(tail);
            return end < 0 ? source.Length : cursor + end + 1;
        }

        return source.Length;
    }

    /// <summary>Tests whether a tag's text can contain markup-looking bytes without starting a new element.</summary>
    /// <param name="name">Opening tag name.</param>
    /// <returns>True for script, style, title, and textarea.</returns>
    public static bool IsTextOnlyElement(ReadOnlySpan<byte> name) =>
        AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "script"u8)
        || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "style"u8)
        || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "title"u8)
        || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "textarea"u8);

    /// <summary>Reads one complete tag or markup declaration, ignoring angle brackets inside quoted values and comments.</summary>
    /// <param name="html">Rendered HTML fragment.</param>
    /// <param name="cursor">
    /// Start at zero or the previous cursor. The next read starts after the tag or, for text-only elements, after the corresponding end tag.
    /// On failure the cursor advances to the end of the fragment.
    /// </param>
    /// <param name="tagStart">Opening angle bracket, or -1 on failure.</param>
    /// <param name="tagEnd">First byte after the closing angle bracket of the reported tag, or -1 on failure.</param>
    /// <returns>True if a tag or markup declaration was found.</returns>
    public static bool TryReadNextTag(ReadOnlySpan<byte> html, ref int cursor, out int tagStart, out int tagEnd)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        while (cursor < html.Length)
        {
            var opening = html[cursor..].IndexOf(OpenAngle);
            if (opening < 0)
            {
                break;
            }

            var start = cursor + opening;
            cursor = start + 1;
            var tail = html[cursor..];
            if (tail.IsEmpty)
            {
                break;
            }

            var first = tail[0];
            if (!CanStartTag(first))
            {
                continue;
            }

            var close = tail.StartsWith("!--"u8) ? FindTagEnd(tail) : FindTagDelimiter(tail, true);
            if (close < 0)
            {
                break;
            }

            if (tail[close] == OpenAngle)
            {
                cursor += close;
                continue;
            }

            cursor += close + 1;
            tagStart = start;
            tagEnd = cursor;
            cursor += TextOnlyContentLength(tail[..close], html[cursor..]);
            return true;
        }

        cursor = html.Length;
        tagStart = -1;
        tagEnd = -1;
        return false;
    }

    /// <summary>Finds the closing delimiter of a quoted HTML attribute.</summary>
    /// <param name="source">Tag or tag part containing the delimiter.</param>
    /// <param name="opening">Offset of the opening delimiter.</param>
    /// <returns>The closing delimiter offset, or -1 when it is missing.</returns>
    private static int FindClosingQuote(ReadOnlySpan<byte> source, int opening)
    {
        var afterOpening = opening + 1;
        var relativeEnd = source[afterOpening..].IndexOf(source[opening]);
        return relativeEnd < 0 ? -1 : afterOpening + relativeEnd;
    }

    /// <summary>Finds a tag delimiter outside quoted attribute values.</summary>
    /// <param name="tagTail">Bytes after the tag's opening bracket.</param>
    /// <param name="recover">Whether an unquoted opening angle starts a new tag rather than continuing this one.</param>
    /// <returns>Relative delimiter offset, or -1 for an incomplete tag.</returns>
    private static int FindTagDelimiter(ReadOnlySpan<byte> tagTail, bool recover)
    {
        var cursor = 0;
        while (cursor < tagTail.Length)
        {
            var remaining = tagTail[cursor..];
            var next = recover ? remaining.IndexOfAny("<>\"'"u8) : remaining.IndexOfAny(CloseAngle, (byte)'"', (byte)'\'');
            if (next < 0)
            {
                return -1;
            }

            var position = cursor + next;
            if (tagTail[position] is not ((byte)'"' or (byte)'\''))
            {
                return position;
            }

            var closing = FindClosingQuote(tagTail, position);
            if (closing < 0)
            {
                return -1;
            }

            cursor = closing + 1;
        }

        return -1;
    }

    /// <summary>Checks whether a byte after a less-than sign can open HTML markup.</summary>
    /// <param name="first">First byte after the opening angle bracket.</param>
    /// <returns>True for a tag, end tag or markup declaration.</returns>
    private static bool CanStartTag(byte first) =>
        AsciiByteHelpers.IsAsciiLetter(first) || first is (byte)'/' or (byte)'!' or (byte)'?';

    /// <summary>Measures literal content to skip after a script, style, title or textarea opener.</summary>
    /// <param name="tag">Tag bytes after the opening angle bracket.</param>
    /// <param name="remaining">Content following the opening tag.</param>
    /// <returns>Number of bytes to skip.</returns>
    private static int TextOnlyContentLength(ReadOnlySpan<byte> tag, ReadOnlySpan<byte> remaining)
    {
        if (tag[0] is not ((byte)'s' or (byte)'S' or (byte)'t' or (byte)'T'))
        {
            return 0;
        }

        var name = ReadTagName(tag);
        return IsTextOnlyElement(name) ? SkipRawText(remaining, name) : 0;
    }

    /// <summary>Reads a quoted or unquoted attribute value at <paramref name="valueStart"/> in <paramref name="openTag"/>.</summary>
    /// <param name="openTag">Open-tag bytes.</param>
    /// <param name="valueStart">Index of the value's first byte (the opening quote, if any).</param>
    /// <returns>Local offset+length, or <c>(-1, 0)</c> when malformed.</returns>
    private static (int Start, int Length) ReadAttributeValue(ReadOnlySpan<byte> openTag, int valueStart)
    {
        if (valueStart >= openTag.Length)
        {
            return (-1, 0);
        }

        var quote = openTag[valueStart];
        if (quote is (byte)'"' or (byte)'\'')
        {
            var end = FindClosingQuote(openTag, valueStart);
            var contentStart = valueStart + 1;
            return end < 0 ? (-1, 0) : (contentStart, end - contentStart);
        }

        var stop = ScanUnquotedValueLength(openTag[valueStart..]);
        return stop is 0 ? (-1, 0) : (valueStart, stop);
    }

    /// <summary>Returns the length of an unquoted attribute value at the start of <paramref name="rest"/>, stopping at whitespace or <c>&gt;</c>.</summary>
    /// <param name="rest">Bytes starting at the value's first char.</param>
    /// <returns>Byte count consumed.</returns>
    private static int ScanUnquotedValueLength(ReadOnlySpan<byte> rest)
    {
        for (var i = 0; i < rest.Length; i++)
        {
            var b = rest[i];
            if (b is CloseAngle || AsciiByteHelpers.IsAsciiWhitespace(b))
            {
                return i;
            }
        }

        return rest.Length;
    }
}
