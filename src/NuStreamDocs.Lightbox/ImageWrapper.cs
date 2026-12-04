// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Lightbox;

/// <summary>Wraps standalone, non-decorative images in glightbox anchors.</summary>
public static class ImageWrapper
{
    /// <summary>Rewrites <paramref name="source"/> into <paramref name="sink"/>, wrapping standalone images.</summary>
    /// <param name="source">UTF-8 HTML.</param>
    /// <param name="selector">UTF-8 class name applied to the wrapping anchor.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <returns>The number of images that were wrapped.</returns>
    /// <exception cref="ArgumentException">Thrown when <c>selector.IsEmpty</c>.</exception>
    public static int Rewrite(ReadOnlySpan<byte> source, ReadOnlySpan<byte> selector, IBufferWriter<byte> sink)
    {
        if (selector.IsEmpty)
        {
            throw new ArgumentException("Selector must be non-empty.", nameof(selector));
        }

        var wrapped = 0;
        var anchorDepth = 0;
        var cursor = 0;
        while (cursor < source.Length)
        {
            var rest = source[cursor..];
            var lt = rest.IndexOf((byte)'<');
            if (lt < 0)
            {
                Write(sink, rest);
                break;
            }

            Write(sink, rest[..lt]);
            var tagStart = cursor + lt;
            var tailStart = tagStart + 1;
            var end = Utf8HtmlScanner.FindTagEnd(source[tailStart..]);
            if (end < 0)
            {
                Write(sink, source[tagStart..]);
                break;
            }

            var tagEnd = tailStart + end + 1;
            var tag = source[tagStart..tagEnd];
            UpdateAnchorDepth(tag, ref anchorDepth);

            if (anchorDepth == 0 && tag.StartsWith("<img "u8) && TryWrapImage(tag, selector, sink))
            {
                cursor = tagEnd;
                wrapped++;
                continue;
            }

            cursor = SkipRawElement(source, tag, tagEnd);
            Write(sink, source[tagStart..cursor]);
        }

        return wrapped;
    }

    /// <summary>Adjusts <paramref name="anchorDepth"/> when <paramref name="tag"/> opens or closes an <c>&lt;a&gt;</c>.</summary>
    /// <param name="tag">Source slice starting at <c>&lt;</c>.</param>
    /// <param name="anchorDepth">Open-anchor counter; never decremented below zero.</param>
    private static void UpdateAnchorDepth(ReadOnlySpan<byte> tag, ref int anchorDepth)
    {
        if (tag.StartsWith("<a "u8) || tag.StartsWith("<a>"u8))
        {
            anchorDepth++;
            return;
        }

        if (!tag.StartsWith("</a>"u8) || anchorDepth <= 0)
        {
            return;
        }

        anchorDepth--;
    }

    /// <summary>Emits a glightbox anchor around a complete <c>&lt;img&gt;</c> tag.</summary>
    /// <param name="tag">UTF-8 image tag.</param>
    /// <param name="selector">UTF-8 class name applied to the wrapping anchor.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <returns>True when the image was wrapped; false leaves the caller to emit the tag verbatim.</returns>
    private static bool TryWrapImage(ReadOnlySpan<byte> tag, ReadOnlySpan<byte> selector, IBufferWriter<byte> sink)
    {
        var (start, length) = Utf8HtmlScanner.FindAttributeValue(tag, "src"u8);
        if (length <= 0 || tag[start - 1] is not (byte)'"' || HasEmptyAltText(tag) || HasOptOut(tag))
        {
            return false;
        }

        Write(sink, "<a href=\""u8);
        Write(sink, tag.Slice(start, length));
        Write(sink, "\" class=\""u8);
        Write(sink, selector);
        Write(sink, "\">"u8);
        Write(sink, tag);
        Write(sink, "</a>"u8);
        return true;
    }

    /// <summary>Finds the opt-out attribute without matching text inside a quoted value.</summary>
    /// <param name="tag">Complete image tag.</param>
    /// <returns>True when the image opts out of automatic wrapping.</returns>
    private static bool HasOptOut(ReadOnlySpan<byte> tag)
    {
        for (var i = 1; i < tag.Length; i++)
        {
            var current = tag[i];
            if (current is (byte)'"' or (byte)'\'')
            {
                // FindTagEnd has already verified that every quote closes.
                i += tag[(i + 1)..].IndexOf(current) + 1;
                continue;
            }

            if (IsOptOutAt(tag, i))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks the attribute name and its boundaries at the given offset.</summary>
    /// <param name="tag">Complete image tag.</param>
    /// <param name="offset">Candidate attribute start.</param>
    /// <returns>True when the opt-out name is present.</returns>
    private static bool IsOptOutAt(ReadOnlySpan<byte> tag, int offset)
    {
        var name = "data-no-lightbox"u8;
        var after = offset + name.Length;
        return after < tag.Length
            && AsciiByteHelpers.IsAsciiWhitespace(tag[offset - 1])
            && AsciiByteHelpers.StartsWithIgnoreAsciiCase(tag, offset, name)
            && (tag[after] is (byte)'=' or (byte)'>' or (byte)'/' || AsciiByteHelpers.IsAsciiWhitespace(tag[after]));
    }

    /// <summary>Checks whether the image is explicitly marked decorative.</summary>
    /// <param name="tag">Complete image tag.</param>
    /// <returns>True for an empty or whitespace-only alt attribute.</returns>
    private static bool HasEmptyAltText(ReadOnlySpan<byte> tag)
    {
        var (start, length) = Utf8HtmlScanner.FindAttributeValue(tag, "alt"u8);
        return start >= 0 && AsciiByteHelpers.TrimAsciiWhitespace(tag.Slice(start, length)).IsEmpty;
    }

    /// <summary>Advances past an element whose text cannot contain markup.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="tag">Complete tag.</param>
    /// <param name="tagEnd">Index after the tag.</param>
    /// <returns>The tag end, or the end of its raw text element.</returns>
    private static int SkipRawElement(ReadOnlySpan<byte> source, ReadOnlySpan<byte> tag, int tagEnd)
    {
        var name = Utf8HtmlScanner.ReadTagName(tag[1..]);
        return AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "script"u8)
            || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "style"u8)
            || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "textarea"u8)
            || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "title"u8)
            ? tagEnd + Utf8HtmlScanner.SkipRawText(source[tagEnd..], name)
            : tagEnd;
    }

    /// <summary>Bulk write of UTF-8 bytes into <paramref name="sink"/>.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="bytes">Bytes to write.</param>
    private static void Write(IBufferWriter<byte> sink, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        var dst = sink.GetSpan(bytes.Length);
        bytes.CopyTo(dst);
        sink.Advance(bytes.Length);
    }
}
