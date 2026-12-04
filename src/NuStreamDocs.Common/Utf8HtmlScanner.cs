// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;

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
        tagStart = -1;
        tagEnd = -1;
        level = 0;

        var cursor = from;
        while (cursor < html.Length)
        {
            var rel = html[cursor..].IndexOf(OpenAngle);
            if (rel < 0)
            {
                return false;
            }

            var i = cursor + rel;
            if (i + OpenTagStubLength >= html.Length)
            {
                return false;
            }

            if (!IsHeadingStub(html, i, out var detectedLevel))
            {
                cursor = i + 1;
                continue;
            }

            var closeRel = FindClosingAngle(html[(i + OpenTagStubLength)..]);
            if (closeRel < 0)
            {
                return false;
            }

            tagStart = i;
            tagEnd = i + OpenTagStubLength + closeRel + 1;
            level = detectedLevel;
            return true;
        }

        return false;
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
    internal static int FindClosingAngle(ReadOnlySpan<byte> tagTail)
    {
        var cursor = 0;
        while (cursor < tagTail.Length)
        {
            var next = tagTail[cursor..].IndexOfAny(CloseAngle, (byte)'"', (byte)'\'');
            if (next < 0)
            {
                return -1;
            }

            var position = cursor + next;
            if (tagTail[position] is CloseAngle)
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

    /// <summary>Finds the end of a tag or comment.</summary>
    /// <param name="tail">Bytes after the opening angle bracket.</param>
    /// <returns>Offset of the closing angle bracket, or minus one for unfinished markup.</returns>
    internal static int FindTagEnd(ReadOnlySpan<byte> tail)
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
    internal static ReadOnlySpan<byte> ReadTagName(ReadOnlySpan<byte> source)
    {
        var end = source.IndexOfAny(TagNameDelimiters);
        return end < 0 ? source : source[..end];
    }

    /// <summary>Finds the first body tag outside comments and text-only elements.</summary>
    /// <param name="html">Rendered HTML bytes.</param>
    /// <param name="attributesStart">Offset just past the tag name.</param>
    /// <param name="closingAngle">Offset of the closing angle bracket.</param>
    /// <returns>True when a complete opening body tag is present.</returns>
    internal static bool TryFindBodyTag(ReadOnlySpan<byte> html, out int attributesStart, out int closingAngle)
    {
        var cursor = 0;
        while (cursor < html.Length)
        {
            var opening = html[cursor..].IndexOf(OpenAngle);
            if (opening < 0)
            {
                break;
            }

            cursor += opening + 1;
            var tail = html[cursor..];
            var closing = FindTagEnd(tail);
            if (closing < 0)
            {
                break;
            }

            var name = ReadTagName(tail[..closing]);
            if (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "body"u8))
            {
                attributesStart = cursor + name.Length;
                closingAngle = cursor + closing;
                return true;
            }

            cursor += closing + 1;
            if (IsTextOnlyElement(name))
            {
                cursor += SkipRawText(html[cursor..], name);
            }
        }

        attributesStart = 0;
        closingAngle = 0;
        return false;
    }

    /// <summary>Skips a text-only element and its corresponding closing tag.</summary>
    /// <param name="source">Bytes after the opening tag.</param>
    /// <param name="element">Name of the raw text element.</param>
    /// <returns>Number of bytes to skip.</returns>
    internal static int SkipRawText(ReadOnlySpan<byte> source, ReadOnlySpan<byte> element)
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
    private static bool IsTextOnlyElement(ReadOnlySpan<byte> name) =>
        AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "script"u8)
        || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "style"u8)
        || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "title"u8)
        || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "textarea"u8);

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

    /// <summary>True when <paramref name="html"/> starts a heading open-tag at <paramref name="absOpen"/>.</summary>
    /// <param name="html">UTF-8 source.</param>
    /// <param name="absOpen">Index of the candidate <c>&lt;</c>.</param>
    /// <param name="level">Decoded heading level when the test passes.</param>
    /// <returns>True for <c>&lt;hN</c> with N in 1..6 followed by <c>&gt;</c> / whitespace.</returns>
    private static bool IsHeadingStub(ReadOnlySpan<byte> html, int absOpen, out int level)
    {
        level = 0;
        var maybeH = html[absOpen + 1];
        if (maybeH is not ((byte)'h' or (byte)'H'))
        {
            return false;
        }

        var detectedLevel = html[absOpen + OpenTagStubLength - 1] - (byte)'0';
        if (detectedLevel is < MinHeadingLevel or > MaxHeadingLevel)
        {
            return false;
        }

        var afterLevel = html[absOpen + OpenTagStubLength];
        if (afterLevel is not (byte)'>' && !AsciiByteHelpers.IsAsciiWhitespace(afterLevel))
        {
            return false;
        }

        level = detectedLevel;
        return true;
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
