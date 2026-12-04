// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.Components;

/// <summary>Rewrites component blocks in Markdown into HTML, leaving everything else as it is.</summary>
internal static class ComponentRewriter
{
    /// <summary>Gets the option that adds an attribute list to a component's outer element.</summary>
    internal static ReadOnlySpan<byte> AttributesOption => "attributes"u8;

    /// <summary>Rewrites <paramref name="source"/> into <paramref name="writer"/>.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="writer">Destination.</param>
    internal static void Rewrite(ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        var i = 0;
        while (i < source.Length)
        {
            if (MarkdownCodeScanner.TryConsumeFence(source, i, out var fenceEnd))
            {
                writer.Write(source[i..fenceEnd]);
                i = fenceEnd;
                continue;
            }

            if (source[i] is (byte)'/' && ComponentBlockScanner.TryRead(source, i, out var block))
            {
                if (!TryWrite(block, writer))
                {
                    writer.Write(source[i..block.End]);
                }

                i = block.End;
                continue;
            }

            var lineEnd = Utf8LineSpan.LfLineEnd(source, i);
            writer.Write(source[i..lineEnd]);
            i = lineEnd;
        }
    }

    /// <summary>Writes <paramref name="block"/> when it names a known component.</summary>
    /// <param name="block">The block.</param>
    /// <param name="writer">Destination.</param>
    /// <returns>True when the block was written.</returns>
    private static bool TryWrite(in ComponentBlock block, IBufferWriter<byte> writer)
    {
        var attributes = ComponentOptionReader.GetValue(block.Options, AttributesOption);
        switch (block.Name)
        {
            case var name when name.SequenceEqual("cards"u8):
                {
                    WriteCardGrid(block, attributes, writer);
                    return true;
                }

            case var name when name.SequenceEqual("card"u8):
                {
                    CardWriter.Write(block, attributes, writer);
                    return true;
                }

            case var name when name.SequenceEqual("pills"u8):
                {
                    PillWriter.WriteList(writer, block.Body, attributes);
                    writer.Write("\n"u8);
                    return true;
                }

            case var name when name.SequenceEqual("stats"u8):
                {
                    StatWriter.WriteRow(writer, block.Body, attributes);
                    writer.Write("\n"u8);
                    return true;
                }

            case var name when name.SequenceEqual("section"u8):
                {
                    WriteLayout(block.Body, attributes, "section"u8, writer);
                    return true;
                }

            case var name when name.SequenceEqual("container"u8):
                {
                    WriteLayout(block.Body, attributes, "div"u8, writer);
                    return true;
                }

            default:
                {
                    return FeatureBlockWriter.TryWrite(block, attributes, writer)
                        || ContentBlockWriter.TryWrite(block, attributes, writer)
                        || TimelineWriter.TryWrite(block, attributes, writer);
                }
        }
    }

    /// <summary>Wraps Markdown and nested components without imposing a layout style.</summary>
    /// <param name="body">Markdown inside the block.</param>
    /// <param name="attributes">Extra attributes for the wrapper.</param>
    /// <param name="tag">HTML element name.</param>
    /// <param name="writer">Destination.</param>
    private static void WriteLayout(ReadOnlySpan<byte> body, ReadOnlySpan<byte> attributes, ReadOnlySpan<byte> tag, IBufferWriter<byte> writer)
    {
        writer.Write("<"u8);
        writer.Write(tag);
        ComponentAttributeWriter.Write(writer, default, attributes);
        writer.Write(">\n\n"u8);
        Rewrite(body, writer);
        writer.Write("\n</"u8);
        writer.Write(tag);
        writer.Write(">\n\n"u8);
    }

    /// <summary>Writes a <c>cards</c> grid; its argument is a column count of <c>2</c>, <c>3</c> or <c>4</c>.</summary>
    /// <param name="block">The block.</param>
    /// <param name="attributes">Extra attributes.</param>
    /// <param name="writer">Destination.</param>
    private static void WriteCardGrid(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        var gridClass = block.Argument switch
        {
            [(byte)'2'] => "nd-cards nd-cards--2"u8,
            [(byte)'3'] => "nd-cards nd-cards--3"u8,
            [(byte)'4'] => "nd-cards nd-cards--4"u8,
            _ => "nd-cards"u8,
        };

        writer.Write("<div"u8);
        ComponentAttributeWriter.Write(writer, gridClass, attributes);
        writer.Write(">\n\n"u8);
        Rewrite(block.Body, writer);
        writer.Write("\n</div>\n\n"u8);
    }
}
