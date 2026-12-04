// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes sized badge images without adding a Lightbox link.</summary>
internal static class BadgeImageWriter
{
    /// <summary>Gets the bytes before a Markdown image's alternative text.</summary>
    private static ReadOnlySpan<byte> ImageOpen => "!["u8;

    /// <summary>Gets the delimiter between image alternative text and its destination.</summary>
    private static ReadOnlySpan<byte> ImageMiddle => "]("u8;

    /// <summary>Writes a decorative image in the standard card or timeline badge.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="badgeClass">Class of the existing badge.</param>
    /// <param name="image">Image address.</param>
    /// <param name="size">Square badge size in pixels.</param>
    internal static void WriteBadge(IBufferWriter<byte> writer, ReadOnlySpan<byte> badgeClass, ReadOnlySpan<byte> image, ReadOnlySpan<byte> size)
    {
        writer.Write("<span class=\""u8);
        writer.Write(badgeClass);
        writer.Write("\" data-image>"u8);
        var pixels = size.IndexOfAnyExceptInRange((byte)'0', (byte)'9') < 0 && size.IndexOfAnyExcept((byte)'0') >= 0 ? size : "40"u8;
        WriteImage(writer, image, default, pixels);
        writer.Write("</span>\n"u8);
    }

    /// <summary>Writes a pill's leading Markdown image, leaving its text for the pill renderer.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="content">Pill text and any leading image.</param>
    /// <returns>The pill text without a recognised leading image.</returns>
    internal static ReadOnlySpan<byte> WritePillPrefix(IBufferWriter<byte> writer, ReadOnlySpan<byte> content)
    {
        if (!content.StartsWith(ImageOpen))
        {
            return content;
        }

        var middle = content.IndexOf(ImageMiddle);
        if (middle < ImageOpen.Length)
        {
            return content;
        }

        var target = content[(middle + ImageMiddle.Length)..];
        var close = FindDestinationEnd(target);
        if (close <= 0 || AsciiByteHelpers.TrimAsciiWhitespace(target[..close]) is [])
        {
            return content;
        }

        var rest = AsciiByteHelpers.TrimAsciiWhitespace(target[(close + 1)..]);
        WriteImage(writer, AsciiByteHelpers.TrimAsciiWhitespace(target[..close]), rest is [] ? content[ImageOpen.Length..middle] : default, "16"u8);
        return rest;
    }

    /// <summary>Finds the closing parenthesis of a Markdown image destination.</summary>
    /// <param name="target">Text immediately after the opening parenthesis.</param>
    /// <returns>The zero-based closing position, or -1.</returns>
    private static int FindDestinationEnd(ReadOnlySpan<byte> target)
    {
        var depth = 0;
        for (var i = 0; i < target.Length; i++)
        {
            switch (target[i])
            {
                case (byte)'(':
                    {
                        depth++;
                        break;
                    }

                case (byte)')' when depth is 0:
                    return i;
                case (byte)')':
                    {
                        depth--;
                        break;
                    }
            }
        }

        return -1;
    }

    /// <summary>Writes one image along with an explicit square fitting box.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="image">Image address.</param>
    /// <param name="alt">Accessible name, or empty for a decorative image.</param>
    /// <param name="size">Image width and height in pixels.</param>
    private static void WriteImage(IBufferWriter<byte> writer, ReadOnlySpan<byte> image, ReadOnlySpan<byte> alt, ReadOnlySpan<byte> size)
    {
        writer.Write("<img class=\"nd-badge__image\" src=\""u8);
        XmlEntityEscaper.WriteEscaped(writer, image, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("\" alt=\""u8);
        XmlEntityEscaper.WriteEscaped(writer, alt, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("\" width=\""u8);
        writer.Write(size);
        writer.Write("\" height=\""u8);
        writer.Write(size);
        writer.Write("\" data-no-lightbox=\"\">"u8);
    }
}
