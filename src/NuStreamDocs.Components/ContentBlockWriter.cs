// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes the <c>steps</c>, <c>gallery</c>, <c>specs</c>, <c>file-tree</c> and <c>verdict</c> blocks.</summary>
internal static class ContentBlockWriter
{
    /// <summary>Writes <paramref name="block"/> when it is one of this writer's blocks.</summary>
    /// <param name="block">The block.</param>
    /// <param name="attributes">Extra attributes for the outer element.</param>
    /// <param name="writer">Destination.</param>
    /// <returns>True when the block was written.</returns>
    internal static bool TryWrite(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        switch (block.Name)
        {
            case var name when name.SequenceEqual("steps"u8):
                {
                    WriteMarkdownWrapper(writer, "nd-steps"u8, attributes, block.Body);
                    return true;
                }

            case var name when name.SequenceEqual("gallery"u8):
                {
                    WriteMarkdownWrapper(writer, GalleryClass(block.Argument), attributes, block.Body);
                    return true;
                }

            case var name when name.SequenceEqual("specs"u8):
                {
                    WriteSpecs(writer, block.Argument, attributes, block.Body);
                    return true;
                }

            case var name when name.SequenceEqual("file-tree"u8):
                {
                    FileTreeWriter.Write(writer, attributes, block.Body);
                    return true;
                }

            case var name when name.SequenceEqual("verdict"u8):
                {
                    VerdictWriter.Write(block, attributes, writer);
                    return true;
                }

            default:
                {
                    return false;
                }
        }
    }

    /// <summary>Writes a <c>&lt;div&gt;</c> around a Markdown body, so the body still renders as Markdown and the styles target its list.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="baseClass">Class of the wrapper.</param>
    /// <param name="attributes">Extra attributes.</param>
    /// <param name="body">Markdown body.</param>
    private static void WriteMarkdownWrapper(IBufferWriter<byte> writer, ReadOnlySpan<byte> baseClass, ReadOnlySpan<byte> attributes, ReadOnlySpan<byte> body)
    {
        writer.Write("<div"u8);
        ComponentAttributeWriter.Write(writer, baseClass, attributes);
        writer.Write(">\n\n"u8);
        ComponentRewriter.Rewrite(body, writer);
        writer.Write("\n\n</div>\n\n"u8);
    }

    /// <summary>Returns the gallery class for a column hint of <c>2</c>, <c>3</c> or <c>4</c>.</summary>
    /// <param name="columns">The block argument.</param>
    /// <returns>The class list.</returns>
    private static ReadOnlySpan<byte> GalleryClass(ReadOnlySpan<byte> columns) => columns switch
    {
        [(byte)'2'] => "nd-gallery nd-gallery--2"u8,
        [(byte)'3'] => "nd-gallery nd-gallery--3"u8,
        [(byte)'4'] => "nd-gallery nd-gallery--4"u8,
        _ => "nd-gallery"u8,
    };

    /// <summary>Writes a spec panel from <c>- Key: value</c> items, leaving out items with no value and the whole panel when none has one.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="title">Panel title; may be empty.</param>
    /// <param name="attributes">Extra attributes.</param>
    /// <param name="lines">Lines holding the items.</param>
    private static void WriteSpecs(IBufferWriter<byte> writer, ReadOnlySpan<byte> title, ReadOnlySpan<byte> attributes, ReadOnlySpan<byte> lines)
    {
        var cursor = 0;
        var wroteAny = false;
        while (MarkdownListItemReader.TryReadNext(lines, ref cursor, out var item))
        {
            if (!TrySplitSpec(item, out var key, out var value))
            {
                continue;
            }

            if (!wroteAny)
            {
                WriteSpecsOpen(writer, title, attributes);
                wroteAny = true;
            }

            writer.Write("<dt>"u8);
            ComponentInlineWriter.Write(writer, key);
            writer.Write("</dt><dd>"u8);
            ComponentInlineWriter.Write(writer, value);
            writer.Write("</dd>"u8);
        }

        if (wroteAny)
        {
            writer.Write("</dl></aside>\n\n"u8);
        }
    }

    /// <summary>Writes the panel's opening tags and title.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="title">Panel title; may be empty.</param>
    /// <param name="attributes">Extra attributes.</param>
    private static void WriteSpecsOpen(IBufferWriter<byte> writer, ReadOnlySpan<byte> title, ReadOnlySpan<byte> attributes)
    {
        writer.Write("<aside"u8);
        ComponentAttributeWriter.Write(writer, "nd-specs"u8, attributes);
        writer.Write(">"u8);
        if (title is [_, ..])
        {
            writer.Write("<p class=\"nd-specs__title\">"u8);
            ComponentInlineWriter.Write(writer, title);
            writer.Write("</p>"u8);
        }

        writer.Write("<dl>"u8);
    }

    /// <summary>Splits <c>Key: value</c> at the first colon followed by a space or the end.</summary>
    /// <param name="item">Item text.</param>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <returns>True when both parts are present.</returns>
    private static bool TrySplitSpec(ReadOnlySpan<byte> item, out ReadOnlySpan<byte> key, out ReadOnlySpan<byte> value)
    {
        for (var i = 0; i < item.Length; i++)
        {
            if (item[i] is not (byte)':' || (i + 1 < item.Length && item[i + 1] is not (byte)' '))
            {
                continue;
            }

            key = AsciiByteHelpers.TrimAsciiWhitespace(item[..i]);
            value = AsciiByteHelpers.TrimAsciiWhitespace(item[(i + 1)..]);
            return key is [_, ..] && value is [_, ..];
        }

        key = default;
        value = default;
        return false;
    }
}
