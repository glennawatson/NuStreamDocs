// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;

namespace NuStreamDocs.Components;

/// <summary>Writes a stats row from list items such as <c>**570M+**{ data-stat=x } NuGet downloads</c>.</summary>
internal static class StatWriter
{
    /// <summary>Gets the class of the stats row.</summary>
    private static ReadOnlySpan<byte> RowClass => "nd-stats"u8;

    /// <summary>Writes a <c>&lt;div class="nd-stats"&gt;</c> holding one stat per list item in <paramref name="lines"/>.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="lines">Lines holding <c>- item</c> entries.</param>
    /// <param name="rowAttributes">Extra attributes for the row; may be empty.</param>
    internal static void WriteRow(IBufferWriter<byte> writer, ReadOnlySpan<byte> lines, ReadOnlySpan<byte> rowAttributes)
    {
        writer.Write("<div"u8);
        ComponentAttributeWriter.Write(writer, RowClass, rowAttributes);
        writer.Write(">"u8);
        var cursor = 0;
        while (MarkdownListItemReader.TryReadNext(lines, ref cursor, out var item))
        {
            WriteStat(writer, item);
        }

        writer.Write("</div>\n"u8);
    }

    /// <summary>Writes one stat: the bold value and its caption.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="item">Item text.</param>
    private static void WriteStat(IBufferWriter<byte> writer, ReadOnlySpan<byte> item)
    {
        writer.Write("<div class=\"nd-stat\"><b"u8);
        if (ComponentValueParser.TrySplit(item, out _, out var value, out var valueAttributes, out var caption))
        {
            ComponentAttributeWriter.Write(writer, default, valueAttributes);
            writer.Write(">"u8);
            ComponentInlineWriter.Write(writer, value);
        }
        else
        {
            writer.Write(">"u8);
            caption = item;
        }

        writer.Write("</b><span>"u8);
        ComponentInlineWriter.Write(writer, caption);
        writer.Write("</span></div>"u8);
    }
}
