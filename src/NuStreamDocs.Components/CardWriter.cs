// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes a <c>card</c> block: an optional image or icon, a title, a Markdown body, pills, links and a footer line.</summary>
/// <remarks>
/// When the card has an <c>href</c>, the title link is stretched over the whole card in CSS. The card stays a
/// <c>&lt;div&gt;</c> so its Markdown body still renders, and screen readers hear only the title as the link.
/// </remarks>
internal static class CardWriter
{
    /// <summary>Writes the card.</summary>
    /// <param name="block">The block; its argument is the title.</param>
    /// <param name="attributes">Extra attributes for the card.</param>
    /// <param name="writer">Destination.</param>
    internal static void Write(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        var options = block.Options;
        writer.Write("<div"u8);
        ComponentAttributeWriter.Write(writer, "nd-card"u8, attributes);
        writer.Write(">\n"u8);
        WriteImage(writer, ComponentOptionReader.GetValue(options, "image"u8), ComponentOptionReader.GetValue(options, "image-size"u8));
        WriteBadge(writer, options);
        WriteTitle(writer, block.Argument, ComponentOptionReader.GetValue(options, "href"u8));
        writer.Write("\n"u8);
        ComponentRewriter.Rewrite(block.Body, writer);
        writer.Write("\n\n"u8);

        var pills = ComponentOptionReader.GetList(options, "pills"u8);
        if (pills is [_, ..])
        {
            PillWriter.WriteList(writer, pills, default);
        }

        var links = ComponentOptionReader.GetList(options, "links"u8);
        if (links is [_, ..])
        {
            LinkRowWriter.Write(writer, links, "nd-card__links"u8, default, default, default);
        }

        var meta = ComponentOptionReader.GetValue(options, "meta"u8);
        if (meta is [_, ..])
        {
            writer.Write("<p class=\"nd-card__meta\">"u8);
            ComponentInlineWriter.Write(writer, meta);
            writer.Write("</p>\n"u8);
        }

        writer.Write("</div>\n\n"u8);
    }

    /// <summary>Writes an icon shortcode, or short text such as <c>AI</c>, inside a badge.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="icon">Option value; nothing is written when empty.</param>
    /// <param name="badgeClass">Class of the badge.</param>
    internal static void WriteIcon(IBufferWriter<byte> writer, ReadOnlySpan<byte> icon, ReadOnlySpan<byte> badgeClass)
    {
        if (icon is [])
        {
            return;
        }

        writer.Write("<span class=\""u8);
        writer.Write(badgeClass);
        writer.Write(icon is [(byte)':', ..] ? "\">"u8 : "\" data-text>"u8);
        ComponentInlineWriter.Write(writer, icon);
        writer.Write("</span>\n"u8);
    }

    /// <summary>Writes a local image badge or falls back to the text or shortcode badge.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="options">The card's option lines.</param>
    private static void WriteBadge(IBufferWriter<byte> writer, ReadOnlySpan<byte> options)
    {
        var image = ComponentOptionReader.GetValue(options, "icon-image"u8);
        if (image is [_, ..])
        {
            BadgeImageWriter.WriteBadge(writer, "nd-card__icon"u8, image, ComponentOptionReader.GetValue(options, "icon-size"u8));
            return;
        }

        WriteIcon(writer, ComponentOptionReader.GetValue(options, "icon"u8), "nd-card__icon"u8);
    }

    /// <summary>Writes the card image.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="image">Image address; nothing is written when empty.</param>
    /// <param name="size">Width and height in pixels; omitted when empty or not a number.</param>
    private static void WriteImage(IBufferWriter<byte> writer, ReadOnlySpan<byte> image, ReadOnlySpan<byte> size)
    {
        if (image is [])
        {
            return;
        }

        writer.Write("<img class=\"nd-card__image\" src=\""u8);
        XmlEntityEscaper.WriteEscaped(writer, image, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("\" alt=\"\""u8);
        if (size is [_, ..] && size.IndexOfAnyExceptInRange((byte)'0', (byte)'9') < 0)
        {
            writer.Write(" width=\""u8);
            writer.Write(size);
            writer.Write("\" height=\""u8);
            writer.Write(size);
            writer.Write("\""u8);
        }

        writer.Write(" loading=\"lazy\" decoding=\"async\">\n"u8);
    }

    /// <summary>Writes the title heading, linked when <paramref name="href"/> is set.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="title">Title text.</param>
    /// <param name="href">Link target; may be empty.</param>
    private static void WriteTitle(IBufferWriter<byte> writer, ReadOnlySpan<byte> title, ReadOnlySpan<byte> href)
    {
        writer.Write("<h3 class=\"nd-card__title\">"u8);
        if (href is [_, ..])
        {
            writer.Write("<a class=\"nd-card__link\" href=\""u8);
            XmlEntityEscaper.WriteEscaped(writer, href, XmlEntityEscaper.Mode.HtmlAttribute);
            writer.Write("\">"u8);
        }

        ComponentInlineWriter.Write(writer, title);
        writer.Write(href is [_, ..] ? "</a></h3>\n"u8 : "</h3>\n"u8);
    }
}
