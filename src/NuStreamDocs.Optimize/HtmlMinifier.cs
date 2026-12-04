// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Optimize;

/// <summary>
/// UTF-8 HTML minifier — collapses inter-tag whitespace, strips comments, and preserves
/// <c>&lt;pre&gt;</c> / <c>&lt;code&gt;</c> / <c>&lt;textarea&gt;</c> / <c>&lt;script&gt;</c> /
/// <c>&lt;style&gt;</c> bodies verbatim.
/// </summary>
internal static class HtmlMinifier
{
    /// <summary>Length of the <c>&lt;!--</c> comment opener.</summary>
    private const int CommentOpenLength = 4;

    /// <summary>Length of the <c>--&gt;</c> comment closer.</summary>
    private const int CommentCloseLength = 3;

    /// <summary>Length of the <c>&lt;/</c> close-tag prefix.</summary>
    private const int CloseTagPrefixLength = 2;

    /// <summary>Whitespace bytes recognized between tags.</summary>
    private static readonly SearchValues<byte> Whitespace = SearchValues.Create(" \t\r\n"u8);

    /// <summary>Bytes that can terminate an HTML tag name.</summary>
    private static readonly SearchValues<byte> TagBoundaries = SearchValues.Create("> \t\n\r/"u8);

    /// <summary>Lower-case tag names whose body must be passed through verbatim.</summary>
    private static readonly byte[][] PreserveTags =
    [
        [.. "pre"u8],
        [.. "code"u8],
        [.. "textarea"u8],
        [.. "script"u8],
        [.. "style"u8]
    ];

    /// <summary>Lower-case names of block-level and non-rendered elements, whose surrounding whitespace never shows.</summary>
    private static readonly byte[][] BlockTags =
    [
        [.. "address"u8], [.. "article"u8], [.. "aside"u8], [.. "base"u8], [.. "blockquote"u8], [.. "body"u8],
        [.. "br"u8], [.. "dd"u8], [.. "details"u8], [.. "dialog"u8], [.. "div"u8], [.. "dl"u8], [.. "dt"u8],
        [.. "fieldset"u8], [.. "figcaption"u8], [.. "figure"u8], [.. "footer"u8], [.. "form"u8], [.. "h1"u8],
        [.. "h2"u8], [.. "h3"u8], [.. "h4"u8], [.. "h5"u8], [.. "h6"u8], [.. "head"u8], [.. "header"u8],
        [.. "hr"u8], [.. "html"u8], [.. "li"u8], [.. "link"u8], [.. "main"u8], [.. "meta"u8], [.. "nav"u8],
        [.. "noscript"u8], [.. "ol"u8], [.. "option"u8], [.. "p"u8], [.. "pre"u8], [.. "script"u8],
        [.. "section"u8], [.. "style"u8], [.. "summary"u8], [.. "table"u8], [.. "tbody"u8], [.. "td"u8],
        [.. "template"u8], [.. "tfoot"u8], [.. "th"u8], [.. "thead"u8], [.. "title"u8], [.. "tr"u8], [.. "ul"u8]
    ];

    /// <summary>Minifies <paramref name="source"/> into <paramref name="writer"/> in a single forward pass.</summary>
    /// <param name="source">UTF-8 HTML bytes.</param>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="options">Minify options.</param>
    internal static void Minify(ReadOnlySpan<byte> source, IBufferWriter<byte> writer, in HtmlMinifyOptions options)
    {
        var cursor = 0;
        var pendingSpace = false;

        // A whitespace run is dropped when it touches the document edge or a block-level tag, and kept as one space
        // otherwise, because the space between text and an inline element such as <strong> or <a> is visible.
        var afterBlock = true;
        while (cursor < source.Length)
        {
            if (source[cursor] is (byte)'<')
            {
                cursor = HandleAngleBracket(source, cursor, writer, options, ref pendingSpace, ref afterBlock);
                continue;
            }

            cursor = HandleText(source, cursor, writer, options, ref pendingSpace, ref afterBlock);
        }
    }

    /// <summary>Handles a non-tag byte (text or whitespace).</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="cursor">Cursor offset.</param>
    /// <param name="writer">Destination.</param>
    /// <param name="options">Options.</param>
    /// <param name="pendingSpace">Whether a single collapsed space is pending emission.</param>
    /// <param name="afterBlock">Whether the previous emission was a block-level tag or the document start.</param>
    /// <returns>New cursor offset.</returns>
    private static int HandleText(
        ReadOnlySpan<byte> source,
        int cursor,
        IBufferWriter<byte> writer,
        in HtmlMinifyOptions options,
        ref bool pendingSpace,
        ref bool afterBlock)
    {
        var b = source[cursor];
        if (options.CollapseWhitespace && Whitespace.Contains(b))
        {
            pendingSpace |= !afterBlock;
            return cursor + 1;
        }

        if (pendingSpace)
        {
            WriteByte(writer, (byte)' ');
            pendingSpace = false;
        }

        WriteByte(writer, b);
        afterBlock = false;
        return cursor + 1;
    }

    /// <summary>Dispatches a <c>&lt;</c> to comment, preserve-block, or regular-tag handlers.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor offset of the <c>&lt;</c>.</param>
    /// <param name="writer">Destination.</param>
    /// <param name="options">Options.</param>
    /// <param name="pendingSpace">Whether a collapsed space is pending; written before an inline tag and cleared.</param>
    /// <param name="afterBlock">Whether the previous emission was a block-level tag; updated to this tag.</param>
    /// <returns>Cursor positioned just past the handled construct.</returns>
    private static int HandleAngleBracket(
        ReadOnlySpan<byte> source,
        int offset,
        IBufferWriter<byte> writer,
        in HtmlMinifyOptions options,
        ref bool pendingSpace,
        ref bool afterBlock)
    {
        if (options.StripComments && source[offset..].StartsWith("<!--"u8))
        {
            return SkipComment(source, offset + CommentOpenLength);
        }

        var isBlock = IsBlockTagAt(source, offset);
        if (pendingSpace && !isBlock)
        {
            WriteByte(writer, (byte)' ');
        }

        pendingSpace = false;
        afterBlock = isBlock;
        var preserveTag = MatchPreserveTag(source, offset);
        return !preserveTag.IsEmpty
            ? CopyPreserveBlock(source, offset, preserveTag, writer)
            : CopyTag(source, offset, writer);
    }

    /// <summary>Returns true when the tag at <paramref name="offset"/> is block-level or not rendered, so whitespace beside it has no effect.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Offset of the leading <c>&lt;</c>.</param>
    /// <returns>True for a block-level or non-rendered tag, a doctype, or a comment.</returns>
    private static bool IsBlockTagAt(ReadOnlySpan<byte> source, int offset)
    {
        var tag = source[(offset + 1)..];
        if (tag.StartsWith("/"u8))
        {
            tag = tag[1..];
        }

        if (tag.IsEmpty || tag[0] is (byte)'!' or (byte)'?')
        {
            return true;
        }

        var boundary = tag.IndexOfAny(TagBoundaries);
        var name = boundary < 0 ? tag : tag[..boundary];
        for (var i = 0; i < BlockTags.Length; i++)
        {
            if (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, BlockTags[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Finds the name of a preserve-tag opener at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Offset of the leading <c>&lt;</c>.</param>
    /// <returns>The lowercase tag name, or an empty span when no preserve tag matches.</returns>
    private static ReadOnlySpan<byte> MatchPreserveTag(ReadOnlySpan<byte> source, int offset)
    {
        var nameStart = offset + 1;
        for (var i = 0; i < PreserveTags.Length; i++)
        {
            var name = PreserveTags[i];
            if (!AsciiByteHelpers.StartsWithIgnoreAsciiCase(source, nameStart, name))
            {
                continue;
            }

            var end = nameStart + name.Length;
            if (end < source.Length && !TagBoundaries.Contains(source[end]))
            {
                continue;
            }

            return name;
        }

        return [];
    }

    /// <summary>Copies a preserve-tag block (open tag through matching close tag) verbatim into <paramref name="writer"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Offset of the leading <c>&lt;</c>.</param>
    /// <param name="name">Lowercase preserve-tag name.</param>
    /// <param name="writer">Destination.</param>
    /// <returns>Cursor positioned just past the closing tag, or source-end on truncation.</returns>
    private static int CopyPreserveBlock(
        ReadOnlySpan<byte> source,
        int offset,
        ReadOnlySpan<byte> name,
        IBufferWriter<byte> writer)
    {
        var closeAt = FindCloseTag(source, offset + 1 + name.Length, name);
        var endOfClose = closeAt < 0 ? source.Length : FindTagEnd(source, closeAt);
        writer.Write(source[offset..endOfClose]);
        return endOfClose;
    }

    /// <summary>Finds the offset of the matching <c>&lt;/name&gt;</c> close tag at or after <paramref name="cursor"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="cursor">Search start.</param>
    /// <param name="name">Lower-case tag name.</param>
    /// <returns>Offset of <c>&lt;</c> on the close tag, or -1 when truncated.</returns>
    private static int FindCloseTag(ReadOnlySpan<byte> source, int cursor, ReadOnlySpan<byte> name)
    {
        while (cursor < source.Length)
        {
            var rel = source[cursor..].IndexOf((byte)'<');
            if (rel < 0)
            {
                return -1;
            }

            cursor += rel;
            if (IsCloseTagAt(source, cursor, name))
            {
                return cursor;
            }

            cursor++;
        }

        return -1;
    }

    /// <summary>Determines whether the bytes at <paramref name="cursor"/> form <c>&lt;/name&gt;</c> with a tag-boundary terminator.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="cursor">Cursor offset (must point at <c>&lt;</c>).</param>
    /// <param name="name">Lower-case tag name.</param>
    /// <returns>True when the cursor is positioned at a matching close tag.</returns>
    private static bool IsCloseTagAt(ReadOnlySpan<byte> source, int cursor, ReadOnlySpan<byte> name)
    {
        if (!source[cursor..].StartsWith("</"u8))
        {
            return false;
        }

        var nameStart = cursor + CloseTagPrefixLength;
        if (!AsciiByteHelpers.StartsWithIgnoreAsciiCase(source, nameStart, name))
        {
            return false;
        }

        var end = nameStart + name.Length;
        return end == source.Length || TagBoundaries.Contains(source[end]);
    }

    /// <summary>Copies a regular tag (open or close, leading <c>&lt;</c> through trailing <c>&gt;</c>) verbatim.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Offset of <c>&lt;</c>.</param>
    /// <param name="writer">Destination.</param>
    /// <returns>Cursor positioned just past <c>&gt;</c>.</returns>
    private static int CopyTag(ReadOnlySpan<byte> source, int offset, IBufferWriter<byte> writer)
    {
        var end = FindTagEnd(source, offset);
        writer.Write(source[offset..end]);
        return end;
    }

    /// <summary>Returns the offset just past <c>&gt;</c>, or source-end when the tag is incomplete.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor.</param>
    /// <returns>Cursor positioned after the tag.</returns>
    private static int FindTagEnd(ReadOnlySpan<byte> source, int offset)
    {
        var tailStart = offset + 1;
        var closing = Utf8HtmlScanner.FindTagEnd(source[tailStart..]);
        return closing < 0 ? source.Length : tailStart + closing + 1;
    }

    /// <summary>Returns the offset just past <c>--&gt;</c>, or source-end when truncated.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor (just past <c>&lt;!--</c>).</param>
    /// <returns>Cursor positioned after <c>--&gt;</c>.</returns>
    private static int SkipComment(ReadOnlySpan<byte> source, int offset)
    {
        var rel = source[offset..].IndexOf("-->"u8);
        return rel < 0 ? source.Length : offset + rel + CommentCloseLength;
    }

    /// <summary>Writes a single byte to <paramref name="writer"/>.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="b">Byte.</param>
    private static void WriteByte(IBufferWriter<byte> writer, byte b)
    {
        var dst = writer.GetSpan(1);
        dst[0] = b;
        writer.Advance(1);
    }
}
