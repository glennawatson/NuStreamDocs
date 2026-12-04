// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes a <c>hero</c> block: the Markdown body, a row of buttons, and an optional image beside them.</summary>
internal static class HeroWriter
{
    /// <summary>Writes the hero.</summary>
    /// <param name="block">The block.</param>
    /// <param name="attributes">Extra attributes for the outer element.</param>
    /// <param name="writer">Destination.</param>
    internal static void Write(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        var options = block.Options;
        var image = ComponentOptionReader.GetValue(options, "image"u8);
        var hasImage = image is [_, ..];

        writer.Write("<div"u8);
        ComponentAttributeWriter.Write(writer, hasImage ? "nd-hero nd-hero--media"u8 : "nd-hero"u8, attributes);
        writer.Write(hasImage ? ">\n<div class=\"nd-hero__content\">\n\n"u8 : ">\n\n"u8);
        ComponentRewriter.Rewrite(block.Body, writer);
        writer.Write("\n\n"u8);
        var actions = ComponentOptionReader.GetList(options, "actions"u8);
        if (actions is [_, ..])
        {
            LinkRowWriter.Write(writer, actions, LinkRowWriter.ButtonRowClass, default, LinkRowWriter.ButtonClass, LinkRowWriter.PrimaryButtonClass);
        }

        if (hasImage)
        {
            writer.Write("</div>\n"u8);
            WriteMedia(writer, image, options);
        }

        writer.Write("</div>\n\n"u8);
    }

    /// <summary>Groups the image and its pills when the hero has media-side pills.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="image">Image address.</param>
    /// <param name="options">The hero's option lines.</param>
    private static void WriteMedia(IBufferWriter<byte> writer, ReadOnlySpan<byte> image, ReadOnlySpan<byte> options)
    {
        var pills = ComponentOptionReader.GetList(options, "media-pills"u8);
        if (pills is [])
        {
            WriteImage(writer, image, options, eager: false);
            return;
        }

        writer.Write("<div class=\"nd-hero__media\">\n"u8);
        WriteImage(writer, image, options, eager: true);
        PillWriter.WriteList(writer, pills, default);
        writer.Write("</div>\n"u8);
    }

    /// <summary>Writes the hero image. It loads eagerly at high priority because it is usually the largest element on the page.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="image">Image address.</param>
    /// <param name="options">The hero's option lines.</param>
    /// <param name="eager">Whether to emit an explicit loading hint for a grouped hero image.</param>
    private static void WriteImage(IBufferWriter<byte> writer, ReadOnlySpan<byte> image, ReadOnlySpan<byte> options, bool eager)
    {
        writer.Write("<img class=\"nd-hero__image\" src=\""u8);
        XmlEntityEscaper.WriteEscaped(writer, image, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("\" alt=\""u8);
        XmlEntityEscaper.WriteEscaped(writer, ComponentOptionReader.GetValue(options, "image-alt"u8), XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("\""u8);
        WriteSize(writer, ComponentOptionReader.GetValue(options, "image-size"u8));
        WriteOptionalAttribute(writer, " srcset=\""u8, ComponentOptionReader.GetValue(options, "image-srcset"u8));
        WriteOptionalAttribute(writer, " sizes=\""u8, ComponentOptionReader.GetValue(options, "image-sizes"u8));
        if (eager)
        {
            writer.Write(" loading=\"eager\""u8);
        }

        writer.Write(" fetchpriority=\"high\" decoding=\"async\">\n"u8);
    }

    /// <summary>Writes <c>width</c> and <c>height</c> from a size of <c>N</c> (square) or <c>WxH</c>; skips anything else.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="size">Size option value.</param>
    private static void WriteSize(IBufferWriter<byte> writer, ReadOnlySpan<byte> size)
    {
        var separator = size.IndexOf((byte)'x');
        var width = separator < 0 ? size : size[..separator];
        var height = separator < 0 ? size : size[(separator + 1)..];
        if (!IsPositiveNumber(width) || !IsPositiveNumber(height))
        {
            return;
        }

        writer.Write(" width=\""u8);
        writer.Write(width);
        writer.Write("\" height=\""u8);
        writer.Write(height);
        writer.Write("\""u8);
    }

    /// <summary>Writes <paramref name="prefix"/>, the escaped <paramref name="value"/> and a closing quote when the value is set.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="prefix">Attribute name, equals sign and opening quote, with a leading space.</param>
    /// <param name="value">Attribute value; nothing is written when empty.</param>
    private static void WriteOptionalAttribute(IBufferWriter<byte> writer, ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> value)
    {
        if (value is [])
        {
            return;
        }

        writer.Write(prefix);
        XmlEntityEscaper.WriteEscaped(writer, value, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("\""u8);
    }

    /// <summary>Returns true when <paramref name="value"/> is one or more ASCII digits.</summary>
    /// <param name="value">Text to check.</param>
    /// <returns>True for a plain number.</returns>
    private static bool IsPositiveNumber(ReadOnlySpan<byte> value) =>
        value is [_, ..] && value.IndexOfAnyExceptInRange((byte)'0', (byte)'9') < 0;
}
