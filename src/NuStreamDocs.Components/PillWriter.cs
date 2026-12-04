// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes a row of pills from list items such as <c>[:material-star: Stars **9.6k**{ data-stat=x }](url){ .quiet }</c>.</summary>
internal static class PillWriter
{
    /// <summary>Gets the class of the pill list.</summary>
    private static ReadOnlySpan<byte> ListClass => "nd-pills"u8;

    /// <summary>Gets the class of one pill.</summary>
    private static ReadOnlySpan<byte> PillClass => "nd-pill"u8;

    /// <summary>Gets the bytes between a Markdown link's text and its target.</summary>
    private static ReadOnlySpan<byte> LinkMiddle => "]("u8;

    /// <summary>Writes a <c>&lt;ul class="nd-pills"&gt;</c> holding one pill per list item in <paramref name="lines"/>.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="lines">Lines holding <c>- item</c> entries.</param>
    /// <param name="listAttributes">Extra attributes for the list; may be empty.</param>
    internal static void WriteList(IBufferWriter<byte> writer, ReadOnlySpan<byte> lines, ReadOnlySpan<byte> listAttributes)
    {
        writer.Write("<ul"u8);
        ComponentAttributeWriter.Write(writer, ListClass, listAttributes);
        writer.Write(">"u8);
        var cursor = 0;
        while (MarkdownListItemReader.TryReadNext(lines, ref cursor, out var item))
        {
            WriteItem(writer, item);
        }

        writer.Write("</ul>\n"u8);
    }

    /// <summary>Writes one <c>&lt;li&gt;</c> pill.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="item">Item text.</param>
    internal static void WriteItem(IBufferWriter<byte> writer, ReadOnlySpan<byte> item)
    {
        _ = ComponentAttributeWriter.TrySplitTrailing(item, true, out var content, out var pillAttributes);
        var isLink = TrySplitLink(content, out var inner, out var href);
        writer.Write(isLink ? "<li><a"u8 : "<li><span"u8);
        ComponentAttributeWriter.Write(writer, PillClass, pillAttributes);
        if (isLink)
        {
            writer.Write(" href=\""u8);
            XmlEntityEscaper.WriteEscaped(writer, href, XmlEntityEscaper.Mode.HtmlAttribute);
            writer.Write("\""u8);
        }

        writer.Write(">"u8);
        WriteContent(writer, BadgeImageWriter.WritePillPrefix(writer, isLink ? inner : content));
        writer.Write(isLink ? "</a></li>"u8 : "</span></li>"u8);
    }

    /// <summary>Splits a Markdown link <c>[inner](href)</c> that spans all of <paramref name="content"/>.</summary>
    /// <param name="content">Item text.</param>
    /// <param name="inner">Link text.</param>
    /// <param name="href">Link target.</param>
    /// <returns>True when the item is a link.</returns>
    internal static bool TrySplitLink(ReadOnlySpan<byte> content, out ReadOnlySpan<byte> inner, out ReadOnlySpan<byte> href)
    {
        inner = default;
        href = default;
        var middle = content.LastIndexOf(LinkMiddle);
        if (content is not [(byte)'[', .., (byte)')'] || middle < 1)
        {
            return false;
        }

        inner = content[1..middle];
        href = content[(middle + LinkMiddle.Length)..^1];
        return true;
    }

    /// <summary>Writes the icon, label and bold value of a pill.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="content">Pill text without its link or attributes.</param>
    private static void WriteContent(IBufferWriter<byte> writer, ReadOnlySpan<byte> content)
    {
        if (!ComponentValueParser.TrySplit(content, out var label, out var value, out var valueAttributes, out var rest))
        {
            ComponentInlineWriter.Write(writer, content);
            return;
        }

        ComponentInlineWriter.Write(writer, label);
        writer.Write("<b"u8);
        ComponentAttributeWriter.Write(writer, default, valueAttributes);
        writer.Write(">"u8);
        ComponentInlineWriter.Write(writer, value);
        writer.Write("</b>"u8);
        ComponentInlineWriter.Write(writer, rest);
    }
}
