// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes an attribute list such as <c>{ .extra #id data-stat="x" }</c> as HTML attributes.</summary>
/// <remarks>
/// Keys may hold only letters, digits, <c>-</c>, <c>_</c> and <c>:</c>, and event-handler keys starting with <c>on</c>
/// are dropped, so page text cannot add script to the output.
/// </remarks>
internal static class ComponentAttributeWriter
{
    /// <summary>Writes <c> class="baseClass extra"</c> followed by the list's other attributes.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="baseClass">Class the element always has; may be empty.</param>
    /// <param name="attributes">Text between the braces; may be empty.</param>
    internal static void Write(IBufferWriter<byte> writer, ReadOnlySpan<byte> baseClass, ReadOnlySpan<byte> attributes)
    {
        WriteClass(writer, baseClass, attributes);
        var cursor = 0;
        while (TryReadToken(attributes, ref cursor, out var token))
        {
            WriteToken(writer, token);
        }
    }

    /// <summary>Splits a trailing attribute list attached to <paramref name="text"/>, as in <c>value{ .x }</c>.</summary>
    /// <param name="text">Text that may end with <c>{...}</c>.</param>
    /// <param name="requireSpace">When true the list must follow whitespace; when false it must touch the text.</param>
    /// <param name="content">Text before the list.</param>
    /// <param name="attributes">Text between the braces, or empty.</param>
    /// <returns>True when a list was found.</returns>
    internal static bool TrySplitTrailing(
        ReadOnlySpan<byte> text,
        bool requireSpace,
        out ReadOnlySpan<byte> content,
        out ReadOnlySpan<byte> attributes)
    {
        content = text;
        attributes = default;
        var open = text.LastIndexOf((byte)'{');
        if (text is not [.., (byte)'}'] || open < 1 || AsciiByteHelpers.IsAsciiWhitespace(text[open - 1]) != requireSpace)
        {
            return false;
        }

        content = AsciiByteHelpers.TrimAsciiWhitespace(text[..open]);
        attributes = text[(open + 1)..^1];
        return true;
    }

    /// <summary>Writes the merged class attribute.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="baseClass">Base class; may be empty.</param>
    /// <param name="attributes">Attribute list text.</param>
    private static void WriteClass(IBufferWriter<byte> writer, ReadOnlySpan<byte> baseClass, ReadOnlySpan<byte> attributes)
    {
        var any = baseClass is [_, ..];
        if (any)
        {
            writer.Write(" class=\""u8);
            XmlEntityEscaper.WriteEscaped(writer, baseClass, XmlEntityEscaper.Mode.HtmlAttribute);
        }

        var cursor = 0;
        while (TryReadToken(attributes, ref cursor, out var token))
        {
            if (token is not [(byte)'.', _, ..])
            {
                continue;
            }

            writer.Write(any ? " "u8 : " class=\""u8);
            XmlEntityEscaper.WriteEscaped(writer, token[1..], XmlEntityEscaper.Mode.HtmlAttribute);
            any = true;
        }

        if (any)
        {
            writer.Write("\""u8);
        }
    }

    /// <summary>Writes one <c>#id</c> or <c>key=value</c> token; class tokens are written by <see cref="WriteClass"/>.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="token">One token.</param>
    private static void WriteToken(IBufferWriter<byte> writer, ReadOnlySpan<byte> token)
    {
        if (token is [(byte)'#', _, ..])
        {
            writer.Write(" id=\""u8);
            XmlEntityEscaper.WriteEscaped(writer, token[1..], XmlEntityEscaper.Mode.HtmlAttribute);
            writer.Write("\""u8);
            return;
        }

        var equals = token.IndexOf((byte)'=');
        var key = equals < 0 ? token : token[..equals];
        if (token is [(byte)'.', ..] || !IsSafeKey(key))
        {
            return;
        }

        writer.Write(" "u8);
        writer.Write(key);
        writer.Write("=\""u8);
        var value = equals < 0 ? default : ComponentOptionReader.Unquote(token[(equals + 1)..]);
        XmlEntityEscaper.WriteEscaped(writer, value, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("\""u8);
    }

    /// <summary>Returns true when <paramref name="key"/> is a plain attribute name that is not an event handler.</summary>
    /// <param name="key">Attribute name.</param>
    /// <returns>True when the key is safe to write.</returns>
    private static bool IsSafeKey(ReadOnlySpan<byte> key)
    {
        if (key is [] || AsciiByteHelpers.StartsWithIgnoreAsciiCase(key, 0, "on"u8))
        {
            return false;
        }

        for (var i = 0; i < key.Length; i++)
        {
            if (!AsciiByteHelpers.IsAsciiIdentifierByte(key[i]) && key[i] is not ((byte)'-' or (byte)':'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Reads the next whitespace-separated token, keeping quoted values whole.</summary>
    /// <param name="attributes">Attribute list text.</param>
    /// <param name="cursor">Read position.</param>
    /// <param name="token">The token.</param>
    /// <returns>True when a token was read.</returns>
    private static bool TryReadToken(ReadOnlySpan<byte> attributes, ref int cursor, out ReadOnlySpan<byte> token)
    {
        cursor = AsciiByteHelpers.SkipWhitespace(attributes, cursor);
        var start = cursor;
        byte quote = 0;
        while (cursor < attributes.Length)
        {
            var b = attributes[cursor];
            if (quote is 0 && AsciiByteHelpers.IsAsciiWhitespace(b))
            {
                break;
            }

            quote = NextQuoteState(quote, b);
            cursor++;
        }

        token = attributes[start..cursor];
        return token is [_, ..];
    }

    /// <summary>Returns the open quote after reading <paramref name="b"/>: a quote opens, its match closes, others leave it.</summary>
    /// <param name="quote">Open quote byte, or 0 when outside quotes.</param>
    /// <param name="b">Byte just read.</param>
    /// <returns>The new open quote byte, or 0.</returns>
    private static byte NextQuoteState(byte quote, byte b)
    {
        if (b is not ((byte)'"' or (byte)'\''))
        {
            return quote;
        }

        if (quote is 0)
        {
            return b;
        }

        return quote == b ? (byte)0 : quote;
    }
}
