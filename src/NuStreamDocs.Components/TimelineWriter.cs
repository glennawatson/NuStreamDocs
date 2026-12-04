// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;

namespace NuStreamDocs.Components;

/// <summary>Writes a <c>timeline</c> list and its <c>entry</c> blocks.</summary>
internal static class TimelineWriter
{
    /// <summary>Writes <paramref name="block"/> when it is a <c>timeline</c> or <c>entry</c>.</summary>
    /// <param name="block">The block.</param>
    /// <param name="attributes">Extra attributes for the outer element.</param>
    /// <param name="writer">Destination.</param>
    /// <returns>True when the block was written.</returns>
    internal static bool TryWrite(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        if (block.Name.SequenceEqual("timeline"u8))
        {
            writer.Write("<ol"u8);
            ComponentAttributeWriter.Write(writer, "nd-timeline"u8, attributes);
            writer.Write(">\n\n"u8);
            ComponentRewriter.Rewrite(block.Body, writer);
            writer.Write("\n</ol>\n\n"u8);
            return true;
        }

        if (!block.Name.SequenceEqual("entry"u8))
        {
            return false;
        }

        WriteEntry(block, attributes, writer);
        return true;
    }

    /// <summary>Writes one entry: a logo badge, the title, the <c>when</c> line and the Markdown body.</summary>
    /// <param name="block">The block; its argument is the title.</param>
    /// <param name="attributes">Extra attributes for the entry.</param>
    /// <param name="writer">Destination.</param>
    private static void WriteEntry(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        writer.Write("<li"u8);
        ComponentAttributeWriter.Write(writer, "nd-timeline__entry"u8, attributes);
        writer.Write(">\n"u8);
        var image = ComponentOptionReader.GetValue(block.Options, "logo-image"u8);
        if (image is [_, ..])
        {
            BadgeImageWriter.WriteBadge(writer, "nd-timeline__logo"u8, image, ComponentOptionReader.GetValue(block.Options, "logo-size"u8));
        }
        else
        {
            CardWriter.WriteIcon(writer, ComponentOptionReader.GetValue(block.Options, "logo"u8), "nd-timeline__logo"u8);
        }

        writer.Write("<div class=\"nd-timeline__body\">\n<h3 class=\"nd-timeline__title\">"u8);
        ComponentInlineWriter.Write(writer, block.Argument);
        writer.Write("</h3>\n"u8);

        var when = ComponentOptionReader.GetValue(block.Options, "when"u8);
        if (when is [_, ..])
        {
            writer.Write("<p class=\"nd-timeline__when\">"u8);
            ComponentInlineWriter.Write(writer, when);
            writer.Write("</p>\n"u8);
        }

        writer.Write("\n"u8);
        ComponentRewriter.Rewrite(block.Body, writer);
        writer.Write("\n\n</div>\n</li>\n\n"u8);
    }
}
