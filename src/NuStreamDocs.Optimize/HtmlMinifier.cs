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
        if (options.StripComments && StartsWith(source, offset, "<!--"u8))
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
        var preserveLen = MatchPreserveTag(source, offset);
        return preserveLen > 0
            ? CopyPreserveBlock(source, offset, preserveLen, writer)
            : CopyTag(source, offset, writer);
    }

    /// <summary>Returns true when the tag at <paramref name="offset"/> is block-level or not rendered, so whitespace beside it has no effect.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Offset of the leading <c>&lt;</c>.</param>
    /// <returns>True for a block-level or non-rendered tag, a doctype, or a comment.</returns>
    private static bool IsBlockTagAt(ReadOnlySpan<byte> source, int offset)
    {
        var start = offset + 1;
        if (start < source.Length && source[start] is (byte)'/')
        {
            start++;
        }

        if (start >= source.Length || source[start] is (byte)'!' or (byte)'?')
        {
            return true;
        }

        var end = start;
        while (end < source.Length && !IsTagBoundary(source[end]))
        {
            end++;
        }

        var name = source[start..end];
        for (var i = 0; i < BlockTags.Length; i++)
        {
            if (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, BlockTags[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Determines whether <paramref name="source"/> at <paramref name="offset"/> starts with <paramref name="prefix"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor.</param>
    /// <param name="prefix">Bytes to compare.</param>
    /// <returns>True on a prefix match.</returns>
    private static bool StartsWith(ReadOnlySpan<byte> source, int offset, ReadOnlySpan<byte> prefix) =>
        offset + prefix.Length <= source.Length && source.Slice(offset, prefix.Length).SequenceEqual(prefix);

    /// <summary>Returns the length of a preserve-tag opener (e.g. <c>&lt;pre&gt;</c>) starting at <paramref name="offset"/>, or 0.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Offset of the leading <c>&lt;</c>.</param>
    /// <returns>Length in bytes of the matched <c>tag</c> name (without the <c>&lt;</c>), or 0 when no preserve tag matches.</returns>
    private static int MatchPreserveTag(ReadOnlySpan<byte> source, int offset)
    {
        for (var i = 0; i < PreserveTags.Length; i++)
        {
            var name = PreserveTags[i];
            var nameStart = offset + 1;
            var end = nameStart + name.Length;
            if (end > source.Length)
            {
                continue;
            }

            if (!AsciiByteHelpers.EqualsIgnoreAsciiCase(source.Slice(nameStart, name.Length), name))
            {
                continue;
            }

            if (end < source.Length && !IsTagBoundary(source[end]))
            {
                continue;
            }

            return name.Length;
        }

        return 0;
    }

    /// <summary>Returns true when <paramref name="b"/> can terminate a tag name (whitespace, <c>/</c>, or <c>&gt;</c>).</summary>
    /// <param name="b">Source byte.</param>
    /// <returns>True when the byte is a tag-name terminator.</returns>
    private static bool IsTagBoundary(byte b) =>
        b is (byte)'>' or (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r' or (byte)'/';

    /// <summary>Copies a preserve-tag block (open tag through matching close tag) verbatim into <paramref name="writer"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Offset of the leading <c>&lt;</c>.</param>
    /// <param name="nameLength">Length of the preserve-tag name.</param>
    /// <param name="writer">Destination.</param>
    /// <returns>Cursor positioned just past the closing tag, or source-end on truncation.</returns>
    private static int CopyPreserveBlock(
        ReadOnlySpan<byte> source,
        int offset,
        int nameLength,
        IBufferWriter<byte> writer)
    {
        var name = PreserveTags[PreserveTagIndex(nameLength)];
        var closeAt = FindCloseTag(source, offset + 1 + nameLength, name);
        if (closeAt < 0)
        {
            Write(writer, source[offset..]);
            return source.Length;
        }

        var endOfClose = SkipUntil(source, closeAt, (byte)'>') + 1;
        Write(writer, source[offset..endOfClose]);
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
        if (!StartsWith(source, cursor, "</"u8))
        {
            return false;
        }

        var nameStart = cursor + CloseTagPrefixLength;
        var end = nameStart + name.Length;
        if (end > source.Length)
        {
            return false;
        }

        return AsciiByteHelpers.EqualsIgnoreAsciiCase(source.Slice(nameStart, name.Length), name)
               && (end == source.Length || IsTagBoundary(source[end]));
    }

    /// <summary>Returns the index in <see cref="PreserveTags"/> matching a known length.</summary>
    /// <param name="length">Length of the preserve-tag name in bytes.</param>
    /// <returns>Index into <see cref="PreserveTags"/>.</returns>
    private static int PreserveTagIndex(int length)
    {
        for (var i = 0; i < PreserveTags.Length; i++)
        {
            if (PreserveTags[i].Length == length)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>Copies a regular tag (open or close, leading <c>&lt;</c> through trailing <c>&gt;</c>) verbatim.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Offset of <c>&lt;</c>.</param>
    /// <param name="writer">Destination.</param>
    /// <returns>Cursor positioned just past <c>&gt;</c>.</returns>
    private static int CopyTag(ReadOnlySpan<byte> source, int offset, IBufferWriter<byte> writer)
    {
        var end = SkipUntil(source, offset, (byte)'>');
        if (end >= source.Length)
        {
            Write(writer, source[offset..]);
            return source.Length;
        }

        Write(writer, source[offset..(end + 1)]);
        return end + 1;
    }

    /// <summary>Returns the index of <paramref name="needle"/> at or after <paramref name="offset"/>, or source-end when not found.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor.</param>
    /// <param name="needle">Byte to find.</param>
    /// <returns>Absolute offset.</returns>
    private static int SkipUntil(ReadOnlySpan<byte> source, int offset, byte needle)
    {
        var rel = source[offset..].IndexOf(needle);
        return rel < 0 ? source.Length : offset + rel;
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

    /// <summary>Bulk-writes <paramref name="bytes"/> into <paramref name="writer"/>.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="bytes">Bytes to write.</param>
    private static void Write(IBufferWriter<byte> writer, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        var dst = writer.GetSpan(bytes.Length);
        bytes.CopyTo(dst);
        writer.Advance(bytes.Length);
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
