// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Markdown.Common;

/// <summary>Byte-level scanning helpers for walking markdown source while passing fenced-code and inline-code regions through verbatim.</summary>
public static class MarkdownCodeScanner
{
    /// <summary>Gets the fenced-code triple-backtick marker.</summary>
    public static ReadOnlySpan<byte> Backticks => "```"u8;

    /// <summary>Gets the fenced-code triple-tilde marker.</summary>
    public static ReadOnlySpan<byte> Tildes => "~~~"u8;

    /// <summary>Gets the HTML comment opening delimiter.</summary>
    private static ReadOnlySpan<byte> HtmlCommentOpen => "<!--"u8;

    /// <summary>Gets the HTML comment closing delimiter.</summary>
    private static ReadOnlySpan<byte> HtmlCommentClose => "-->"u8;

    /// <summary>Returns true when <paramref name="offset"/> is the start of a line.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="offset">Candidate offset.</param>
    /// <returns>True when at line start.</returns>
    public static bool AtLineStart(ReadOnlySpan<byte> source, int offset) =>
        offset is 0 || source[offset - 1] == (byte)'\n';

    /// <summary>Consumes a fenced-code block opening at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="offset">Line-start offset of the opening fence.</param>
    /// <param name="fenceEnd">Exclusive end of the consumed block on success; the source length when the closing fence is missing.</param>
    /// <returns>True when a fenced block was consumed.</returns>
    public static bool TryConsumeFence(ReadOnlySpan<byte> source, int offset, out int fenceEnd)
    {
        fenceEnd = 0;
        ReadOnlySpan<byte> marker;
        if (offset + Backticks.Length <= source.Length && source[offset..].StartsWith(Backticks))
        {
            marker = Backticks;
        }
        else if (offset + Tildes.Length <= source.Length && source[offset..].StartsWith(Tildes))
        {
            marker = Tildes;
        }
        else
        {
            return false;
        }

        var markerByte = marker[0];
        var openLength = marker.Length + AsciiByteHelpers.RunLength(source, offset + marker.Length, markerByte);
        var p = Utf8LineSpan.LfLineEnd(source, offset + openLength);
        if (markerByte is (byte)'`' && source[(offset + openLength)..p].Contains(markerByte))
        {
            return false;
        }

        while (p < source.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(source, p);
            if (IsClosingFence(source[p..lineEnd], marker, openLength))
            {
                fenceEnd = lineEnd;
                return true;
            }

            p = lineEnd;
        }

        fenceEnd = source.Length;
        return true;
    }

    /// <summary>Consumes an inline-code span starting at a backtick run.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="offset">Offset of the leading backtick.</param>
    /// <returns>Exclusive end of the inline-code span; <paramref name="offset"/> + run-length when no matching close was found.</returns>
    public static int ConsumeInlineCode(ReadOnlySpan<byte> source, int offset)
    {
        var run = 0;
        while (offset + run < source.Length && source[offset + run] is (byte)'`')
        {
            run++;
        }

        var p = offset + run;
        while (p < source.Length)
        {
            if (source[p] is (byte)'`')
            {
                var closeRun = 0;
                while (p + closeRun < source.Length && source[p + closeRun] is (byte)'`')
                {
                    closeRun++;
                }

                if (closeRun == run)
                {
                    return p + closeRun;
                }

                p += closeRun;
                continue;
            }

            p++;
        }

        return offset + run;
    }

    /// <summary>Consumes a closed HTML comment starting at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source bytes.</param>
    /// <param name="offset">Candidate offset of the leading <c>&lt;</c>.</param>
    /// <param name="commentEnd">Exclusive end of the closed HTML comment on success; zero otherwise.</param>
    /// <returns>True when a closed HTML comment was consumed.</returns>
    public static bool TryConsumeHtmlComment(ReadOnlySpan<byte> source, int offset, out int commentEnd)
    {
        commentEnd = 0;
        if (offset + HtmlCommentOpen.Length + HtmlCommentClose.Length > source.Length
            || !source[offset..].StartsWith(HtmlCommentOpen))
        {
            return false;
        }

        var bodyStart = offset + HtmlCommentOpen.Length;
        var closeRelative = source[bodyStart..].IndexOf(HtmlCommentClose);
        if (closeRelative < 0)
        {
            return false;
        }

        commentEnd = bodyStart + closeRelative + HtmlCommentClose.Length;
        return true;
    }

    /// <summary>Tests whether a line ends a fence with the supplied marker and opening width.</summary>
    /// <param name="line">Candidate closing line, including any line terminator.</param>
    /// <param name="marker">The fence's three-byte marker.</param>
    /// <param name="openLength">The opening fence width.</param>
    /// <returns>True when the line closes the fence.</returns>
    private static bool IsClosingFence(ReadOnlySpan<byte> line, ReadOnlySpan<byte> marker, int openLength)
    {
        if (!line.StartsWith(marker))
        {
            return false;
        }

        var closeLength = marker.Length + AsciiByteHelpers.RunLength(line, marker.Length, marker[0]);
        return closeLength >= openLength && AsciiByteHelpers.TrimAsciiWhitespace(line[closeLength..]).IsEmpty;
    }
}
