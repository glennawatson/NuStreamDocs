// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.Toc;

/// <summary>Locates <c>&lt;h1&gt;</c>..<c>&lt;h6&gt;</c> open/close tag pairs in a UTF-8 HTML snapshot.</summary>
internal static class HeadingScanner
{
    /// <summary>Initial heading capacity.</summary>
    private const int InitialHeadingCapacity = 16;

    /// <summary>Expansion factor for headings that exceed the local capacity.</summary>
    private const int HeadingGrowthFactor = 2;

    /// <summary>ASCII byte for the opening angle bracket.</summary>
    private const byte OpenAngle = (byte)'<';

    /// <summary>ASCII byte for the closing angle bracket.</summary>
    private const byte CloseAngle = (byte)'>';

    /// <summary>ASCII byte for the forward slash that begins a close tag.</summary>
    private const byte Slash = (byte)'/';

    /// <summary>Index of the <c>/</c> byte inside a close-tag candidate.</summary>
    private const int CloseTagSlashOffset = 1;

    /// <summary>Index of the <c>h</c>/<c>H</c> byte inside a close-tag candidate.</summary>
    private const int CloseTagHOffset = 2;

    /// <summary>Index of the level digit inside a close-tag candidate.</summary>
    private const int CloseTagLevelOffset = 3;

    /// <summary>Index of the closing <c>&gt;</c> inside a close-tag candidate.</summary>
    private const int CloseTagGtOffset = 4;

    /// <summary>Scans <paramref name="html"/> for heading tags.</summary>
    /// <param name="html">Rendered HTML snapshot (UTF-8).</param>
    /// <returns>Heading records ordered by appearance.</returns>
    internal static Heading[] Scan(ReadOnlySpan<byte> html)
    {
        Heading[] rental = [];
        try
        {
            return ScanRented(html, ref rental).ToArray();
        }
        finally
        {
            ReturnRental(rental);
        }
    }

    /// <summary>Scans a page for headings whose records are borrowed until the buffer is returned.</summary>
    /// <param name="html">Rendered HTML snapshot.</param>
    /// <param name="rental">The shared empty array initially. The caller returns the final buffer.</param>
    /// <returns>Heading records in source order.</returns>
    internal static Span<Heading> ScanRented(ReadOnlySpan<byte> html, scoped ref Heading[] rental)
    {
        var count = 0;
        var cursor = 0;
        var anchorDepth = 0;
        while (Utf8HtmlScanner.TryReadNextTag(html, ref cursor, out var tagStart, out var tagEnd))
        {
            var openTag = html[tagStart..tagEnd];
            var level = Utf8HtmlScanner.GetHeadingLevel(openTag);
            if (level == 0 || anchorDepth > 0)
            {
                anchorDepth = ApplyAnchorTag(openTag[1..], anchorDepth);
                continue;
            }

            var closeIdx = FindCloseTag(html, ref cursor, level, ref anchorDepth);
            if (closeIdx < 0)
            {
                continue;
            }

            var (idLocal, idLen) = Utf8HtmlScanner.FindAttributeValue(openTag, "id"u8);
            var idAbsStart = idLen is 0 ? -1 : tagStart + idLocal;
            if (count == rental.Length)
            {
                var capacity = Math.Max(InitialHeadingCapacity, rental.Length * HeadingGrowthFactor);
                var expanded = ArrayPool<Heading>.Shared.Rent(capacity);
                rental.AsSpan().CopyTo(expanded);
                ReturnRental(rental);
                rental = expanded;
            }

            rental[count] = new(level, tagStart, tagEnd, closeIdx, tagEnd, closeIdx, idAbsStart, idLen, []);
            count++;
        }

        return rental.AsSpan(0, count);
    }

    /// <summary>Returns a rented heading buffer without retaining any slug references.</summary>
    /// <param name="rental">The rented buffer, or the shared empty array before the first rent.</param>
    internal static void ReturnRental(Heading[] rental)
    {
        if (rental.Length is not 0)
        {
            ArrayPool<Heading>.Shared.Return(rental, clearArray: true);
        }
    }

    /// <summary>Streams <paramref name="heading"/>'s inner-text bytes into <paramref name="sink"/>, stripping nested tags and decoding HTML entities. Output is not trimmed.</summary>
    /// <param name="html">Original HTML snapshot.</param>
    /// <param name="heading">Heading record.</param>
    /// <param name="sink">UTF-8 sink.</param>
    internal static void DecodeTextInto(ReadOnlySpan<byte> html, in Heading heading, IBufferWriter<byte> sink)
    {
        var inner = html[heading.TextStart..heading.TextEnd];
        var cursor = 0;
        while (cursor < inner.Length)
        {
            HtmlEntityDecoder.DecodeInto(sink, ReadHeadingTextRun(inner, ref cursor));
        }
    }

    /// <summary>Reads text before the next tag, dropping comments and non-display markup from the title.</summary>
    /// <param name="inner">The heading's original inner HTML.</param>
    /// <param name="cursor">Start of the run, advanced past the following tag or text-only element.</param>
    /// <returns>Source text before the intervening markup.</returns>
    internal static ReadOnlySpan<byte> ReadHeadingTextRun(ReadOnlySpan<byte> inner, ref int cursor)
    {
        var start = cursor;
        var markup = inner[start..].IndexOf(OpenAngle);
        if (markup < 0)
        {
            cursor = inner.Length;
            return inner[start..];
        }

        cursor = start + markup;
        return Utf8HtmlScanner.TryReadNextTag(inner, ref cursor, out var tagStart, out _)
            ? inner[start..tagStart]
            : inner.Slice(start, markup);
    }

    /// <summary>Adjusts the enclosing link depth for an actual tag encountered during the heading scan.</summary>
    /// <param name="tag">Tag bytes after the opening bracket, including the closing bracket.</param>
    /// <param name="depth">Previous enclosing link depth.</param>
    /// <returns>The depth after this tag.</returns>
    private static int ApplyAnchorTag(ReadOnlySpan<byte> tag, int depth)
    {
        if (tag[0] is Slash)
        {
            return IsAnchorName(tag[1..]) ? Math.Max(0, depth - 1) : depth;
        }

        return IsAnchorName(tag) ? depth + 1 : depth;
    }

    /// <summary>Recognizes an anchor name in an opening or closing tag, rather than an anchor-prefixed element.</summary>
    /// <param name="tag">Tag bytes starting at its name and including its closing bracket.</param>
    /// <returns>True for an anchor.</returns>
    private static bool IsAnchorName(ReadOnlySpan<byte> tag) =>
        tag[0] is (byte)'a' or (byte)'A' && (tag[1] is CloseAngle || AsciiByteHelpers.IsAsciiWhitespace(tag[1]));

    /// <summary>Finds the next <c>&lt;/hN&gt;</c> close tag.</summary>
    /// <param name="html">Full snapshot.</param>
    /// <param name="cursor">The first byte of the heading body, advanced past the end tag on success.</param>
    /// <param name="level">Expected heading level.</param>
    /// <param name="anchorDepth">Enclosing anchor depth, updated on success.</param>
    /// <returns>Offset of the close-tag <c>&lt;</c>, or -1 if none.</returns>
    private static int FindCloseTag(ReadOnlySpan<byte> html, ref int cursor, int level, ref int anchorDepth)
    {
        var from = cursor;
        var depth = anchorDepth;
        var levelByte = (byte)('0' + level);
        while (Utf8HtmlScanner.TryReadNextTag(html, ref from, out var pos, out var closeEnd))
        {
            if (closeEnd - pos > CloseTagGtOffset
                && html[pos + CloseTagSlashOffset] is Slash
                && html[pos + CloseTagHOffset] is (byte)'h' or (byte)'H'
                && html[pos + CloseTagLevelOffset] == levelByte
                && (html[pos + CloseTagGtOffset] is CloseAngle || AsciiByteHelpers.IsAsciiWhitespace(html[pos + CloseTagGtOffset])))
            {
                cursor = from;
                anchorDepth = depth;
                return pos;
            }

            depth = ApplyAnchorTag(html[(pos + 1)..closeEnd], depth);
        }

        return -1;
    }
}
