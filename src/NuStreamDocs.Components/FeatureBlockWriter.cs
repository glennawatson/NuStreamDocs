// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Writes the <c>hero</c>, <c>buttons</c> and <c>quote</c> blocks.</summary>
internal static class FeatureBlockWriter
{
    /// <summary>Writes <paramref name="block"/> when it is a <c>hero</c>, <c>buttons</c> or <c>quote</c> block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="attributes">Extra attributes for the outer element.</param>
    /// <param name="writer">Destination.</param>
    /// <returns>True when the block was written.</returns>
    internal static bool TryWrite(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        switch (block.Name)
        {
            case var name when name.SequenceEqual("hero"u8):
                {
                    WriteHero(block, attributes, writer);
                    return true;
                }

            case var name when name.SequenceEqual("buttons"u8):
                {
                    WriteButtons(writer, block.Body, attributes);
                    writer.Write("\n"u8);
                    return true;
                }

            case var name when name.SequenceEqual("quote"u8):
                {
                    WriteQuote(block, attributes, writer);
                    return true;
                }

            default:
                {
                    return false;
                }
        }
    }

    /// <summary>Writes a hero: the Markdown body, such as the page heading and a tagline, then a row of buttons.</summary>
    /// <param name="block">The block.</param>
    /// <param name="attributes">Extra attributes.</param>
    /// <param name="writer">Destination.</param>
    private static void WriteHero(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        writer.Write("<div"u8);
        ComponentAttributeWriter.Write(writer, "nd-hero"u8, attributes);
        writer.Write(">\n\n"u8);
        ComponentRewriter.Rewrite(block.Body, writer);
        writer.Write("\n\n"u8);
        var actions = ComponentOptionReader.GetList(block.Options, "actions"u8);
        if (actions is [_, ..])
        {
            WriteButtons(writer, actions, default);
        }

        writer.Write("</div>\n\n"u8);
    }

    /// <summary>Writes a row of buttons; the first is highlighted.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="lines">Lines holding <c>- [text](url)</c> entries.</param>
    /// <param name="attributes">Extra attributes for the row.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteButtons(IBufferWriter<byte> writer, ReadOnlySpan<byte> lines, ReadOnlySpan<byte> attributes) =>
        LinkRowWriter.Write(writer, lines, LinkRowWriter.ButtonRowClass, attributes, LinkRowWriter.ButtonClass, LinkRowWriter.PrimaryButtonClass);

    /// <summary>Writes a quote card: the Markdown body as the quote, then the author, date and source link.</summary>
    /// <param name="block">The block; its argument is the author.</param>
    /// <param name="attributes">Extra attributes.</param>
    /// <param name="writer">Destination.</param>
    private static void WriteQuote(in ComponentBlock block, ReadOnlySpan<byte> attributes, IBufferWriter<byte> writer)
    {
        writer.Write("<figure"u8);
        ComponentAttributeWriter.Write(writer, "nd-quote"u8, attributes);
        writer.Write(">\n<blockquote>\n\n"u8);
        ComponentRewriter.Rewrite(block.Body, writer);
        writer.Write("\n\n</blockquote>\n"u8);
        WriteQuoteCaption(
            writer,
            block.Argument,
            ComponentOptionReader.GetValue(block.Options, "when"u8),
            ComponentOptionReader.GetValue(block.Options, "source"u8));
        writer.Write("</figure>\n\n"u8);
    }

    /// <summary>Writes the quote's caption. The source links the date, or the author when there is no date.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="author">Author; may be empty.</param>
    /// <param name="when">Date text; may be empty.</param>
    /// <param name="source">Address of the original; may be empty.</param>
    private static void WriteQuoteCaption(IBufferWriter<byte> writer, ReadOnlySpan<byte> author, ReadOnlySpan<byte> when, ReadOnlySpan<byte> source)
    {
        if (author is [] && when is [])
        {
            return;
        }

        writer.Write("<figcaption class=\"nd-quote__caption\">"u8);
        var linkAuthor = when is [] && source is [_, ..];
        if (author is [_, ..])
        {
            WriteMaybeLinked(writer, author, linkAuthor ? source : default, "cite"u8);
        }

        if (when is [_, ..])
        {
            writer.Write(author is [_, ..] ? " · "u8 : default);
            WriteMaybeLinked(writer, when, source, "span"u8);
        }

        writer.Write("</figcaption>\n"u8);
    }

    /// <summary>Writes <paramref name="text"/> in a <paramref name="tag"/> element, inside a link when <paramref name="href"/> is set.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="text">Text.</param>
    /// <param name="href">Link target; may be empty.</param>
    /// <param name="tag">Element name.</param>
    private static void WriteMaybeLinked(IBufferWriter<byte> writer, ReadOnlySpan<byte> text, ReadOnlySpan<byte> href, ReadOnlySpan<byte> tag)
    {
        if (href is [_, ..])
        {
            writer.Write("<a href=\""u8);
            XmlEntityEscaper.WriteEscaped(writer, href, XmlEntityEscaper.Mode.HtmlAttribute);
            writer.Write("\">"u8);
        }

        writer.Write("<"u8);
        writer.Write(tag);
        writer.Write(">"u8);
        ComponentInlineWriter.Write(writer, text);
        writer.Write("</"u8);
        writer.Write(tag);
        writer.Write(">"u8);
        writer.Write(href is [_, ..] ? "</a>"u8 : default);
    }
}
