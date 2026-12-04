// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Optimize;

/// <summary>Shrinks JavaScript by removing indentation, blank lines and whole-line comments, keeping every line break.</summary>
/// <remarks>
/// Keeping line breaks leaves automatic semicolon insertion unchanged. Indentation is only meaningful inside
/// template literals and strings continued with a backslash, so a file whose code has a backtick is left as it is,
/// and a line after a trailing backslash is copied unchanged.
/// </remarks>
internal static class JsLineMinifier
{
    /// <summary>Length of a comment opener or closer.</summary>
    private const int CommentMarkerLength = 2;

    /// <summary>Gets the bytes that open a block comment.</summary>
    private static ReadOnlySpan<byte> BlockOpen => "/*"u8;

    /// <summary>Gets the bytes that close a block comment.</summary>
    private static ReadOnlySpan<byte> BlockClose => "*/"u8;

    /// <summary>Minifies <paramref name="js"/> into <paramref name="writer"/>.</summary>
    /// <param name="js">UTF-8 JavaScript.</param>
    /// <param name="writer">Destination; left untouched when this returns false.</param>
    /// <returns>False when the file's code uses template literals, so it is safer left as it is.</returns>
    internal static bool TryMinify(ReadOnlySpan<byte> js, ArrayBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var inComment = false;
        var keepNextLine = false;
        var p = 0;
        while (p < js.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(js, p);
            var line = js[p..lineEnd];
            p = lineEnd;
            if (keepNextLine)
            {
                writer.Write(line);
                keepNextLine = EndsWithBackslash(line);
                continue;
            }

            var code = StripComments(line, ref inComment);
            if (code.IndexOf((byte)'`') >= 0)
            {
                writer.ResetWrittenCount();
                return false;
            }

            if (code is [])
            {
                continue;
            }

            writer.Write(code);
            writer.Write("\n"u8);
            keepNextLine = EndsWithBackslash(code);
        }

        return true;
    }

    /// <summary>Returns the line's code, trimmed, without a whole-line comment or a block comment that starts the line.</summary>
    /// <param name="line">One line.</param>
    /// <param name="inComment">Whether a block comment is open; updated.</param>
    /// <returns>The code to keep, possibly empty.</returns>
    private static ReadOnlySpan<byte> StripComments(ReadOnlySpan<byte> line, ref bool inComment)
    {
        var code = AsciiByteHelpers.TrimAsciiWhitespace(line);
        while (true)
        {
            if (inComment)
            {
                var close = code.IndexOf(BlockClose);
                if (close < 0)
                {
                    return default;
                }

                inComment = false;
                code = AsciiByteHelpers.TrimAsciiWhitespace(code[(close + CommentMarkerLength)..]);
                continue;
            }

            if (code is [(byte)'/', (byte)'/', ..])
            {
                return default;
            }

            if (!code.StartsWith(BlockOpen) || code is [_, _, (byte)'!', ..])
            {
                return code;
            }

            inComment = true;
            code = code[CommentMarkerLength..];
        }
    }

    /// <summary>Returns true when <paramref name="line"/> ends with a backslash that continues a string.</summary>
    /// <param name="line">One line.</param>
    /// <returns>True for a continued line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool EndsWithBackslash(ReadOnlySpan<byte> line) =>
        AsciiByteHelpers.TrimAsciiWhitespace(line).EndsWith("\\"u8);
}
