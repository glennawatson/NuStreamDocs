// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Html;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.Arithmatex;

/// <summary>Wraps inline <c>$x$</c> and block <c>$$x$$</c> math spans in the generic pymdownx.arithmatex output shape.</summary>
internal static class ArithmatexRewriter
{
    /// <summary>Width of the block-math <c>$$</c> marker.</summary>
    private const int BlockMarkerLength = 2;

    /// <summary>Bytes that can start math spans or code.</summary>
    private static readonly SearchValues<byte> ScanBytes = CodeAwareRewriter.CreateScanBytes("$"u8);

    /// <summary>Rewrites <paramref name="source"/> into <paramref name="writer"/>.</summary>
    /// <param name="source">UTF-8 markdown bytes.</param>
    /// <param name="writer">UTF-8 sink.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Rewrite(ReadOnlySpan<byte> source, IBufferWriter<byte> writer) =>
        CodeAwareRewriter.Run(source, writer, TryRewriteMath, ScanBytes);

    /// <summary>Tries to match a math span starting at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor.</param>
    /// <param name="writer">Sink.</param>
    /// <param name="consumed">Bytes consumed on success.</param>
    /// <returns>True when a math span was emitted.</returns>
    private static bool TryRewriteMath(
        ReadOnlySpan<byte> source,
        int offset,
        IBufferWriter<byte> writer,
        out int consumed)
    {
        if (source[offset] is not (byte)'$' || IsEscapedDollar(source, offset))
        {
            consumed = 0;
            return false;
        }

        return offset + 1 < source.Length && source[offset + 1] is (byte)'$'
            ? TryRewriteBlockMath(source, offset, writer, out consumed)
            : TryRewriteInlineMath(source, offset, writer, out consumed);
    }

    /// <summary>Tries to match a <c>$$x$$</c> block-math span.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor on the leading <c>$</c>.</param>
    /// <param name="writer">Sink.</param>
    /// <param name="consumed">Bytes consumed on success.</param>
    /// <returns>True on match.</returns>
    private static bool TryRewriteBlockMath(
        ReadOnlySpan<byte> source,
        int offset,
        IBufferWriter<byte> writer,
        out int consumed)
    {
        consumed = 0;
        var contentStart = offset + BlockMarkerLength;
        var contentEnd = FindBlockClose(source, contentStart);
        if (contentEnd <= contentStart)
        {
            return false;
        }

        writer.Write("<div class=\"arithmatex\">\\["u8);
        HtmlEscape.EscapeCode(source[contentStart..contentEnd], writer);
        writer.Write("\\]</div>"u8);
        consumed = contentEnd + BlockMarkerLength - offset;
        return true;
    }

    /// <summary>Tries to match a <c>$x$</c> inline-math span.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Cursor on the leading <c>$</c>.</param>
    /// <param name="writer">Sink.</param>
    /// <param name="consumed">Bytes consumed on success.</param>
    /// <returns>True on match.</returns>
    private static bool TryRewriteInlineMath(
        ReadOnlySpan<byte> source,
        int offset,
        IBufferWriter<byte> writer,
        out int consumed)
    {
        consumed = 0;
        var contentStart = offset + 1;
        if (contentStart >= source.Length || source[contentStart] is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'$')
        {
            return false;
        }

        var closeOffset = FindInlineClose(source, contentStart);
        if (closeOffset < 0)
        {
            return false;
        }

        // Markdown still parses inline HTML contents. Escape the delimiters and TeX punctuation
        // so MathJax receives the original text instead of Markdown formatting.
        writer.Write("<span class=\"arithmatex\">\\\\("u8);
        WriteInlineTex(source[contentStart..closeOffset], writer);
        writer.Write("\\\\)</span>"u8);
        consumed = closeOffset + 1 - offset;
        return true;
    }

    /// <summary>Finds the first unescaped double-dollar closing marker.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="contentStart">Offset after the opening marker.</param>
    /// <returns>Closing offset, or -1 when no closer exists.</returns>
    private static int FindBlockClose(ReadOnlySpan<byte> source, int contentStart)
    {
        var cursor = contentStart;
        while (true)
        {
            var relative = source[cursor..].IndexOf("$$"u8);
            if (relative < 0)
            {
                return -1;
            }

            var close = cursor + relative;
            if (!IsEscapedDollar(source, close))
            {
                return close;
            }

            cursor = close + 1;
        }
    }

    /// <summary>Writes TeX with Markdown punctuation escaped.</summary>
    /// <param name="tex">UTF-8 inline TeX.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WriteInlineTex(ReadOnlySpan<byte> tex, IBufferWriter<byte> writer)
    {
        var start = 0;
        for (var i = 0; i < tex.Length; i++)
        {
            if (tex[i] is not (>= (byte)'!' and <= (byte)'/' or >= (byte)':' and <= (byte)'@'
                or >= (byte)'[' and <= (byte)'`' or >= (byte)'{' and <= (byte)'~'))
            {
                continue;
            }

            writer.Write(tex[start..i]);
            writer.Write("\\"u8);
            start = i;
        }

        writer.Write(tex[start..]);
    }

    /// <summary>Scans for the matching closing <c>$</c> for an inline-math span.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="contentStart">Offset just past the opening <c>$</c>.</param>
    /// <returns>Offset of the closing <c>$</c>, or -1 if no valid close was found.</returns>
    private static int FindInlineClose(ReadOnlySpan<byte> source, int contentStart)
    {
        // The opener rejected '$' and line breaks as the first content byte.
        for (var p = contentStart + 1; p < source.Length; p++)
        {
            switch (source[p])
            {
                case (byte)'\n':
                    return -1;
                case (byte)'$' when IsValidInlineClose(source, p):
                    return p;
            }
        }

        return -1;
    }

    /// <summary>Returns true when the <c>$</c> at <paramref name="offset"/> is a valid inline-math close.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Position of the candidate <c>$</c>.</param>
    /// <returns>True when the close passes pymdownx's whitespace + digit-suffix rules.</returns>
    private static bool IsValidInlineClose(ReadOnlySpan<byte> source, int offset)
    {
        if (AsciiByteHelpers.IsAsciiHorizontalWhitespace(source[offset - 1]) || IsEscapedDollar(source, offset))
        {
            return false;
        }

        // Reject when the close-$ is followed by an ASCII digit (price-like input).
        return offset + 1 >= source.Length || source[offset + 1] is < (byte)'0' or > (byte)'9';
    }

    /// <summary>Checks whether a dollar sign follows an unmatched backslash.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="offset">Offset of the dollar sign.</param>
    /// <returns>True when a backslash escapes the dollar sign.</returns>
    private static bool IsEscapedDollar(ReadOnlySpan<byte> source, int offset)
    {
        var escaped = false;
        for (var index = offset - 1; index >= 0 && source[index] is (byte)'\\'; index--)
        {
            escaped = !escaped;
        }

        return escaped;
    }
}
