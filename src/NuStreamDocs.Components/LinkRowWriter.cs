// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes a row of links, such as buttons or a card's footer links, from <c>- [text](url){ attrs }</c> list items.</summary>
internal static class LinkRowWriter
{
    /// <summary>Gets the class of a button row.</summary>
    internal static ReadOnlySpan<byte> ButtonRowClass => "nd-buttons"u8;

    /// <summary>Gets the class of one button.</summary>
    internal static ReadOnlySpan<byte> ButtonClass => "nd-button"u8;

    /// <summary>Gets the class of the first, highlighted button.</summary>
    internal static ReadOnlySpan<byte> PrimaryButtonClass => "nd-button nd-button--primary"u8;

    /// <summary>Writes a <c>&lt;p&gt;</c> holding one link per list item in <paramref name="lines"/>.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="lines">Lines holding <c>- item</c> entries.</param>
    /// <param name="rowClass">Class of the row.</param>
    /// <param name="rowAttributes">Extra attributes for the row; may be empty.</param>
    /// <param name="itemClass">Class of each link; may be empty.</param>
    /// <param name="firstItemClass">Class of the first link; may be empty.</param>
    internal static void Write(
        IBufferWriter<byte> writer,
        ReadOnlySpan<byte> lines,
        ReadOnlySpan<byte> rowClass,
        ReadOnlySpan<byte> rowAttributes,
        ReadOnlySpan<byte> itemClass,
        ReadOnlySpan<byte> firstItemClass)
    {
        writer.Write("<p"u8);
        ComponentAttributeWriter.Write(writer, rowClass, rowAttributes);
        writer.Write(">"u8);
        var cursor = 0;
        var first = true;
        while (MarkdownListItemReader.TryReadNext(lines, ref cursor, out var item))
        {
            if (!first)
            {
                writer.Write(" "u8);
            }

            WriteItem(writer, item, first ? firstItemClass : itemClass);
            first = false;
        }

        writer.Write("</p>\n"u8);
    }

    /// <summary>Writes one link, or a <c>&lt;span&gt;</c> when the item is not a link.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="item">Item text.</param>
    /// <param name="itemClass">Class of the element; may be empty.</param>
    private static void WriteItem(IBufferWriter<byte> writer, ReadOnlySpan<byte> item, ReadOnlySpan<byte> itemClass)
    {
        _ = ComponentAttributeWriter.TrySplitTrailing(item, false, out var content, out var attributes);
        var isLink = PillWriter.TrySplitLink(content, out var inner, out var href);
        writer.Write(isLink ? "<a"u8 : "<span"u8);
        ComponentAttributeWriter.Write(writer, itemClass, attributes);
        if (isLink)
        {
            writer.Write(" href=\""u8);
            XmlEntityEscaper.WriteEscaped(writer, href, XmlEntityEscaper.Mode.HtmlAttribute);
            writer.Write("\""u8);
        }

        writer.Write(">"u8);
        ComponentInlineWriter.Write(writer, isLink ? inner : content);
        writer.Write(isLink ? "</a>"u8 : "</span>"u8);
    }
}
