// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown.Common;
using NuStreamDocs.MarkdownExtensions.AttrList.Bytes;

namespace NuStreamDocs.MarkdownExtensions.AttrList;

/// <summary>Recognises bracketed spans before the Markdown renderer consumes their delimiters.</summary>
internal static class SpanAttrListRewriter
{
    /// <summary>Maximum nested bracket depth within an inline label.</summary>
    private const int MaximumLabelDepth = 32;

    /// <summary>Number of bytes in a backslash escape.</summary>
    private const int EscapeLength = 2;

    /// <summary>Number of enclosing quotes around a quoted value.</summary>
    private const int QuoteCount = 2;

    /// <summary>Characters allowed in an explicit attribute name.</summary>
    private static readonly SearchValues<byte> AttributeNameBytes =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_:-."u8);

    /// <summary>Checks for the adjacent link-label and attribute delimiters.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <returns>True when the page may use a bracketed span.</returns>
    internal static bool NeedsRewrite(ReadOnlySpan<byte> source) => source.IndexOf("]{"u8) >= 0;

    /// <summary>Preserves reference links before rewriting bracketed spans.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="writer">Destination.</param>
    internal static void Rewrite(ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        PageBuilderRental rental = default;
        try
        {
            if (LinkReferenceRewriter.TryRewriteToRental(source, ref rental))
            {
                source = rental.Writer.WrittenSpan;
            }

            CodeAwareRewriter.Run(source, writer, TryRewrite);
        }
        finally
        {
            rental.Dispose();
        }
    }

    /// <summary>Copies escapes and raw tags intact, or rewrites a bracketed span at the cursor.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="offset">Current byte offset.</param>
    /// <param name="writer">Destination.</param>
    /// <param name="consumed">Bytes consumed on success.</param>
    /// <returns>True when bytes were emitted.</returns>
    private static bool TryRewrite(ReadOnlySpan<byte> source, int offset, IBufferWriter<byte> writer, out int consumed)
    {
        var rest = source[offset..];
        consumed = rest[0] switch
        {
            (byte)'\\' when rest.Length >= EscapeLength => EscapeLength,
            (byte)'<' => ReadHtmlTag(rest),
            _ => 0,
        };
        if (consumed > 0)
        {
            writer.Write(rest[..consumed]);
            return true;
        }

        if (rest[0] is not (byte)'[')
        {
            return false;
        }

        return TryWriteBracket(rest, IsImageOrReferenceLabel(source, offset), writer, out consumed);
    }

    /// <summary>Copies a complete Markdown link before considering the bracket as a span.</summary>
    /// <param name="rest">Markdown starting at the opening bracket.</param>
    /// <param name="linkLabel">Whether the bracket is part of an image or reference link.</param>
    /// <param name="writer">Destination.</param>
    /// <param name="consumed">Bytes consumed on success.</param>
    /// <returns>True when bytes were written.</returns>
    private static bool TryWriteBracket(ReadOnlySpan<byte> rest, bool linkLabel, IBufferWriter<byte> writer, out int consumed)
    {
        consumed = 0;
        var line = rest[..Utf8LineSpan.LfLineEnd(rest, 0)];
        var close = FindClosing(line, (byte)'[', (byte)']');
        if (close < 0)
        {
            return false;
        }

        var suffix = line[(close + 1)..];
        if (suffix is [(byte)'(', ..])
        {
            var destinationEnd = FindClosing(suffix, (byte)'(', (byte)')');
            if (destinationEnd >= 0)
            {
                consumed = close + 1 + destinationEnd + 1;
                writer.Write(line[..consumed]);
                return true;
            }
        }

        return !linkLabel && TryWriteSpan(line, close, writer, out consumed);
    }

    /// <summary>Identifies a bracket that starts image alt text or a second reference label.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="offset">Opening bracket position.</param>
    /// <returns>True when the label must remain Markdown.</returns>
    private static bool IsImageOrReferenceLabel(ReadOnlySpan<byte> source, int offset) =>
        offset > 0 && source[offset - 1] is (byte)'!' or (byte)']';

    /// <summary>Emits a span with the same attribute rules as an ordinary AttrList marker.</summary>
    /// <param name="line">Markdown line starting at the label opener.</param>
    /// <param name="close">The closing bracket position.</param>
    /// <param name="writer">Destination.</param>
    /// <param name="consumed">Bytes in the span on success.</param>
    /// <returns>True when a complete span was written.</returns>
    private static bool TryWriteSpan(ReadOnlySpan<byte> line, int close, IBufferWriter<byte> writer, out int consumed)
    {
        consumed = 0;
        if (close <= 1 || line[(close + 1)..] is not [(byte)'{', ..]
            || !AttrListMarker.TryMatchMarker(line, close + 1, out var start, out var end, out var markerEnd)
            || !IsValidAttributeList(line[start..end]))
        {
            return false;
        }

        writer.Write("<span"u8);
        AttrListMarker.EmitMerged(line, 0, 0, start, end, writer);
        writer.Write(">"u8);
        writer.Write(line[1..close]);
        writer.Write("</span>"u8);
        consumed = markerEnd;
        return true;
    }

    /// <summary>Finds a closing delimiter while ignoring escapes and inline code.</summary>
    /// <param name="line">A line starting at the opening delimiter.</param>
    /// <param name="open">Opening delimiter.</param>
    /// <param name="close">Closing delimiter.</param>
    /// <returns>The closing position, or -1.</returns>
    private static int FindClosing(ReadOnlySpan<byte> line, byte open, byte close)
    {
        var depth = 1;
        for (var i = 1; i < line.Length; i++)
        {
            switch (line[i])
            {
                case (byte)'\\':
                    {
                        i++;
                        break;
                    }

                case (byte)'`':
                    {
                        i = MarkdownCodeScanner.ConsumeInlineCode(line, i) - 1;
                        break;
                    }

                case var value when value == open && depth is MaximumLabelDepth:
                    return -1;
                case var value when value == open:
                    {
                        depth++;
                        break;
                    }

                case var value when value == close:
                    {
                        depth--;
                        if (depth is 0)
                        {
                            return i;
                        }

                        break;
                    }
            }
        }

        return -1;
    }

    /// <summary>Checks new spans for well-formed attribute tokens before emitting raw HTML.</summary>
    /// <param name="attrs">Attribute text between the braces.</param>
    /// <returns>True for a non-empty list of valid tokens.</returns>
    private static bool IsValidAttributeList(ReadOnlySpan<byte> attrs)
    {
        if (attrs is [])
        {
            return false;
        }

        var offset = 0;
        while (offset < attrs.Length)
        {
            var tail = attrs[offset..];
            var stop = tail.IndexOfAny(" \t\r\n="u8);
            var name = stop < 0 ? tail : tail[..stop];
            if (!IsValidAttributeName(name))
            {
                return false;
            }

            offset += name.Length;
            if (offset < attrs.Length && attrs[offset] is (byte)'=')
            {
                var length = ReadValueLength(attrs[(offset + 1)..]);
                if (length is 0)
                {
                    return false;
                }

                offset += length + 1;
            }

            offset = AsciiByteHelpers.SkipWhitespace(attrs, offset);
        }

        return true;
    }

    /// <summary>Validates an attribute key or a class or ID shortcut.</summary>
    /// <param name="name">Attribute token name.</param>
    /// <returns>True when the name is valid and is not an event handler.</returns>
    private static bool IsValidAttributeName(ReadOnlySpan<byte> name)
    {
        if (name is [])
        {
            return false;
        }

        if (name[0] is (byte)'.' or (byte)'#')
        {
            name = name[1..];
            return name is [_, ..] && name.IndexOfAny("\"'<>{}"u8) < 0;
        }

        return !AsciiByteHelpers.StartsWithIgnoreAsciiCase(name, 0, "on"u8) && name.IndexOfAnyExcept(AttributeNameBytes) < 0;
    }

    /// <summary>Reads the length of a valid quoted or unquoted attribute value.</summary>
    /// <param name="tail">Text just after the equals sign.</param>
    /// <returns>Length of the value, or zero when malformed.</returns>
    private static int ReadValueLength(ReadOnlySpan<byte> tail)
    {
        if (tail is [])
        {
            return 0;
        }

        if (tail[0] is (byte)'"' or (byte)'\'')
        {
            var afterQuote = tail[1..].IndexOf(tail[0]) + QuoteCount;
            return afterQuote > 1 && (afterQuote == tail.Length || AsciiByteHelpers.IsAsciiWhitespace(tail[afterQuote])) ? afterQuote : 0;
        }

        var end = tail.IndexOfAny(" \t\r\n"u8);
        var value = end < 0 ? tail : tail[..end];
        return value.IndexOfAny("\"'<>=`{"u8) < 0 ? value.Length : 0;
    }

    /// <summary>Skips raw inline HTML tags, including any quoted attribute values.</summary>
    /// <param name="source">Text starting at an opening angle bracket.</param>
    /// <returns>Tag length, or zero when this is not a complete tag.</returns>
    private static int ReadHtmlTag(ReadOnlySpan<byte> source)
    {
        if (source.Length <= 1 || !IsHtmlTagLead(source[1]))
        {
            return 0;
        }

        var position = 1;
        while (position < source.Length)
        {
            var next = source[position..].IndexOfAny(">\"'\n"u8);
            if (next < 0)
            {
                return 0;
            }

            position += next;
            var value = source[position];
            position++;
            if (value is (byte)'>' or (byte)'\n')
            {
                return value == (byte)'>' ? position : 0;
            }

            var closingQuote = source[position..].IndexOf(value);
            if (closingQuote < 0)
            {
                return 0;
            }

            position += closingQuote + 1;
        }

        return 0;
    }

    /// <summary>Recognises the start of an HTML tag, comment, or processing instruction.</summary>
    /// <param name="value">Byte after the opening angle bracket.</param>
    /// <returns>True when the byte can start an HTML token.</returns>
    private static bool IsHtmlTagLead(byte value) =>
        value is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or (byte)'/' or (byte)'!' or (byte)'?';
}
