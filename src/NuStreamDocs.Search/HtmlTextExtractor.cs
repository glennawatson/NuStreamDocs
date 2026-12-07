// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Search;

/// <summary>Strips HTML tags from UTF-8 bytes and writes visible text to an <see cref="IBufferWriter{T}"/>.</summary>
public static class HtmlTextExtractor
{
    /// <summary>Less-than byte (tag open).</summary>
    private const byte Lt = (byte)'<';

    /// <summary>Bytes that stop a run of visible, non-whitespace text.</summary>
    private static readonly SearchValues<byte> TextBoundaries = SearchValues.Create("< \t\r\n"u8);

    /// <summary>Extracts visible text and the first H1 title from rendered HTML.</summary>
    /// <param name="html">UTF-8 HTML bytes.</param>
    /// <param name="text">UTF-8 sink for the stripped body text.</param>
    /// <returns>The first H1 contents as UTF-8 bytes, or empty when none.</returns>
    public static byte[] Extract(ReadOnlySpan<byte> html, IBufferWriter<byte> text)
    {
        if (text is ArrayBufferWriter<byte> buffer)
        {
            // The normalized title is already a contiguous range of the emitted body.
            var start = buffer.WrittenCount;
            var (titleStart, titleLength) = ExtractInto(html, text, null);
            return [.. buffer.WrittenSpan.Slice(start + titleStart, titleLength)];
        }

        using var titleRental = PageBuilderPool.Rent();
        _ = ExtractInto(html, text, titleRental.Writer);
        return [.. titleRental.Writer.WrittenSpan];
    }

    /// <summary>Emits normalized text and identifies the first heading's range in the new text.</summary>
    /// <param name="html">UTF-8 HTML bytes.</param>
    /// <param name="text">UTF-8 body sink.</param>
    /// <param name="title">Optional title sink for a body writer that cannot be read back.</param>
    /// <returns>Heading offset and length, relative to the first byte emitted.</returns>
    private static (int Start, int Length) ExtractInto(ReadOnlySpan<byte> html, IBufferWriter<byte> text, IBufferWriter<byte>? title)
    {
        var bodyLength = 0;
        var titleStart = -1;
        var titleLength = 0;
        var capturingTitle = false;
        var emittedSpace = true;

        while (!html.IsEmpty)
        {
            if (html[0] is Lt)
            {
                if (!TryReadTag(ref html, out var name, out var isClose))
                {
                    break;
                }

                capturingTitle = UpdateTitleCapture(name, isClose, bodyLength, ref titleStart, capturingTitle);
                continue;
            }

            var run = ReadTextRun(ref html, ref emittedSpace);
            if (run.IsEmpty)
            {
                continue;
            }

            text.Write(run);
            bodyLength += run.Length;
            if (!capturingTitle)
            {
                continue;
            }

            titleLength += run.Length;
            title?.Write(run);
        }

        return (Math.Max(titleStart, 0), titleLength);
    }

    /// <summary>Starts or finishes capture of the first heading.</summary>
    /// <param name="name">Current tag name.</param>
    /// <param name="isClose">Whether the tag is a closing tag.</param>
    /// <param name="bodyLength">Number of visible bytes emitted so far.</param>
    /// <param name="titleStart">First heading offset, or -1 before capture.</param>
    /// <param name="capturingTitle">Whether capture was already active.</param>
    /// <returns>Whether the next visible bytes belong to the first heading.</returns>
    private static bool UpdateTitleCapture(ReadOnlySpan<byte> name, bool isClose, int bodyLength, ref int titleStart, bool capturingTitle)
    {
        if (!AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "h1"u8))
        {
            return capturingTitle;
        }

        if (isClose)
        {
            return false;
        }

        if (titleStart >= 0)
        {
            return capturingTitle;
        }

        titleStart = bodyLength;
        return true;
    }

    /// <summary>Consumes a tag and skips script or style contents.</summary>
    /// <param name="html">Remaining HTML starting with a less-than byte.</param>
    /// <param name="name">Tag name on success.</param>
    /// <param name="isClose">Whether the tag is a closing tag.</param>
    /// <returns>True when a complete tag was read.</returns>
    private static bool TryReadTag(ref ReadOnlySpan<byte> html, out ReadOnlySpan<byte> name, out bool isClose)
    {
        const int CompactTagWidth = 2; // The single-letter name and closing angle bracket.
        var tail = html[1..];
        var nameOffset = tail.StartsWith("/"u8) ? 1 : 0;
        var nameAndTail = tail[nameOffset..];
        if (nameAndTail.Length >= CompactTagWidth && nameAndTail[1] is (byte)'>' && char.IsAsciiLetter((char)nameAndTail[0]))
        {
            name = nameAndTail[..1];
            isClose = nameOffset != 0;
            html = nameAndTail[CompactTagWidth..];
            return true;
        }

        var end = Utf8HtmlScanner.FindTagEnd(tail);
        if (end < 0)
        {
            name = default;
            isClose = false;
            return false;
        }

        var tag = tail[..end];
        isClose = nameOffset != 0;
        name = Utf8HtmlScanner.ReadTagName(isClose ? tag[1..] : tag);
        html = tail[(end + 1)..];
        if (!isClose && (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "script"u8) || AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "style"u8)))
        {
            html = html[Utf8HtmlScanner.SkipRawText(html, name)..];
        }

        return true;
    }

    /// <summary>Consumes the next visible text or whitespace run.</summary>
    /// <param name="html">Remaining input starting with a non-tag byte.</param>
    /// <param name="emittedSpace">Whether the preceding emitted byte was a normalized space or no byte was emitted yet.</param>
    /// <returns>Bytes to emit, or empty for whitespace that was already emitted.</returns>
    private static ReadOnlySpan<byte> ReadTextRun(ref ReadOnlySpan<byte> html, ref bool emittedSpace)
    {
        if (AsciiByteHelpers.IsAsciiWhitespace(html[0]))
        {
            html = html[AsciiByteHelpers.SkipWhitespace(html, 0)..];
            if (emittedSpace)
            {
                return [];
            }

            emittedSpace = true;
            return " "u8;
        }

        var boundary = html.IndexOfAny(TextBoundaries);
        var length = boundary < 0 ? html.Length : boundary;
        emittedSpace = length < html.Length && html[length] == (byte)' ';
        if (emittedSpace)
        {
            // The first literal space is already normalized and can travel with the word.
            length++;
        }

        var run = html[..length];
        html = html[length..];
        return run;
    }
}
