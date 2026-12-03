// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes one-line component text as HTML: escaped text, icon shortcodes and <c>[text]{ attrs }</c> spans.</summary>
/// <remarks>
/// An icon shortcode such as <c>:material-star:</c> is wrapped in <c>&lt;i class="nd-glyph"&gt;</c> and left for the
/// icon plugin to resolve. An attribute list touching the shortcode, as in <c>:material-star:{ .gold }</c>, adds to
/// that wrapper.
/// </remarks>
internal static class ComponentInlineWriter
{
    /// <summary>The two colons around a shortcode name.</summary>
    private const int ShortcodeColons = 2;

    /// <summary>Gets the class every icon wrapper has.</summary>
    private static ReadOnlySpan<byte> GlyphClass => "nd-glyph"u8;

    /// <summary>Writes <paramref name="text"/> to <paramref name="writer"/>.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="text">One line of component text.</param>
    internal static void Write(IBufferWriter<byte> writer, ReadOnlySpan<byte> text)
    {
        var plainStart = 0;
        var i = 0;
        while (i < text.Length)
        {
            var consumed = text[i] switch
            {
                (byte)':' => TryWriteIcon(writer, text, plainStart, i),
                (byte)'[' => TryWriteSpan(writer, text, plainStart, i),
                _ => 0,
            };

            if (consumed is 0)
            {
                i++;
                continue;
            }

            i += consumed;
            plainStart = i;
        }

        XmlEntityEscaper.WriteEscaped(writer, text[plainStart..], XmlEntityEscaper.Mode.Xml);
    }

    /// <summary>Writes an icon shortcode at <paramref name="offset"/>, after the plain text before it.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="text">Component text.</param>
    /// <param name="plainStart">Start of the pending plain text.</param>
    /// <param name="offset">Offset of the opening colon.</param>
    /// <returns>Bytes consumed, or 0 when no shortcode starts here.</returns>
    private static int TryWriteIcon(IBufferWriter<byte> writer, ReadOnlySpan<byte> text, int plainStart, int offset)
    {
        var close = text[(offset + 1)..].IndexOf((byte)':');
        if (close < 1 || !IsShortcodeName(text.Slice(offset + 1, close)))
        {
            return 0;
        }

        var shortcodeEnd = offset + close + ShortcodeColons;
        var end = shortcodeEnd;
        var attributes = ReadAttachedAttributes(text, ref end);
        XmlEntityEscaper.WriteEscaped(writer, text[plainStart..offset], XmlEntityEscaper.Mode.Xml);
        writer.Write("<i"u8);
        ComponentAttributeWriter.Write(writer, GlyphClass, attributes);
        writer.Write(">"u8);
        writer.Write(text[offset..shortcodeEnd]);
        writer.Write("</i>"u8);
        return end - offset;
    }

    /// <summary>Writes a <c>[text]{ attrs }</c> span at <paramref name="offset"/>, after the plain text before it.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="text">Component text.</param>
    /// <param name="plainStart">Start of the pending plain text.</param>
    /// <param name="offset">Offset of the opening bracket.</param>
    /// <returns>Bytes consumed, or 0 when no span starts here.</returns>
    private static int TryWriteSpan(IBufferWriter<byte> writer, ReadOnlySpan<byte> text, int plainStart, int offset)
    {
        var close = text[offset..].IndexOf("]{"u8);
        if (close < 0)
        {
            return 0;
        }

        var end = offset + close + 1;
        var attributes = ReadAttachedAttributes(text, ref end);
        if (end == offset + close + 1)
        {
            return 0;
        }

        XmlEntityEscaper.WriteEscaped(writer, text[plainStart..offset], XmlEntityEscaper.Mode.Xml);
        writer.Write("<span"u8);
        ComponentAttributeWriter.Write(writer, default, attributes);
        writer.Write(">"u8);
        XmlEntityEscaper.WriteEscaped(writer, text.Slice(offset + 1, close - 1), XmlEntityEscaper.Mode.Xml);
        writer.Write("</span>"u8);
        return end - offset;
    }

    /// <summary>Reads a <c>{...}</c> list that starts exactly at <paramref name="end"/>, moving <paramref name="end"/> past it.</summary>
    /// <param name="text">Component text.</param>
    /// <param name="end">Offset after the preceding element.</param>
    /// <returns>Text between the braces, or empty.</returns>
    private static ReadOnlySpan<byte> ReadAttachedAttributes(ReadOnlySpan<byte> text, ref int end)
    {
        if (end >= text.Length || text[end] is not (byte)'{')
        {
            return default;
        }

        var close = text[end..].IndexOf((byte)'}');
        if (close < 0)
        {
            return default;
        }

        var attributes = text.Slice(end + 1, close - 1);
        end += close + 1;
        return attributes;
    }

    /// <summary>Returns true when <paramref name="name"/> looks like an icon shortcode, such as <c>material-star</c>.</summary>
    /// <param name="name">Text between the colons.</param>
    /// <returns>True for lower-case letters, digits and dashes with at least one dash.</returns>
    private static bool IsShortcodeName(ReadOnlySpan<byte> name)
    {
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] is not ((>= (byte)'a' and <= (byte)'z') or (>= (byte)'0' and <= (byte)'9') or (byte)'-'))
            {
                return false;
            }
        }

        // The dash separates the icon set from the icon name, so it cannot be the first byte.
        return name is [not (byte)'-', _, ..] && name[1..].IndexOf((byte)'-') >= 0;
    }
}
