// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.Optimize;

/// <summary>Minifies CSS: drops comments, collapses whitespace, removes it where it has no meaning, and drops each block's last semicolon.</summary>
/// <remarks>
/// Strings and <c>/*!</c> license comments are kept as they are. A space is kept before <c>:</c>, because
/// <c>.a :hover</c> and <c>.a:hover</c> select different elements, and around <c>+</c> and <c>-</c>, which
/// <c>calc()</c> needs.
/// </remarks>
internal static class CssMinifier
{
    /// <summary>Length of a comment opener or closer.</summary>
    private const int CommentMarkerLength = 2;

    /// <summary>Bytes after which a space is never needed.</summary>
    private static readonly SearchValues<byte> NoSpaceAfter = SearchValues.Create("{};:,>("u8);

    /// <summary>Bytes before which a space is never needed.</summary>
    private static readonly SearchValues<byte> NoSpaceBefore = SearchValues.Create("{};,>)!"u8);

    /// <summary>Minifies <paramref name="css"/> into <paramref name="writer"/>.</summary>
    /// <param name="css">UTF-8 CSS.</param>
    /// <param name="writer">Destination.</param>
    internal static void Minify(ReadOnlySpan<byte> css, IBufferWriter<byte> writer)
    {
        State state = default;
        var i = 0;
        while (i < css.Length)
        {
            i = Step(css, i, writer, ref state);
        }
    }

    /// <summary>Handles the construct at <paramref name="i"/> and returns the next offset.</summary>
    /// <param name="css">UTF-8 CSS.</param>
    /// <param name="i">Offset.</param>
    /// <param name="writer">Destination.</param>
    /// <param name="state">Pending space and semicolon state.</param>
    /// <returns>The next offset.</returns>
    private static int Step(ReadOnlySpan<byte> css, int i, IBufferWriter<byte> writer, ref State state)
    {
        var b = css[i];
        if (b is (byte)'/' && i + 1 < css.Length && css[i + 1] is (byte)'*')
        {
            return SkipComment(css, i, writer, ref state);
        }

        if (AsciiByteHelpers.IsAsciiWhitespace(b))
        {
            state.PendingSpace = state.Last is not 0;
            return i + 1;
        }

        if (b is (byte)';')
        {
            state.PendingSpace = false;
            state.PendingSemicolon = true;
            return i + 1;
        }

        Emit(writer, b, ref state);
        return b is (byte)'"' or (byte)'\'' ? CopyString(css, i, writer, ref state) : i + 1;
    }

    /// <summary>Writes <paramref name="b"/> after any pending semicolon and space it needs.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="b">Significant byte.</param>
    /// <param name="state">Pending state.</param>
    private static void Emit(IBufferWriter<byte> writer, byte b, ref State state)
    {
        if (state.PendingSemicolon && b is not (byte)'}')
        {
            WriteByte(writer, (byte)';');
            state.Last = (byte)';';
            state.PendingSpace = false;
        }

        if (state.PendingSpace && !NoSpaceAfter.Contains(state.Last) && !NoSpaceBefore.Contains(b))
        {
            WriteByte(writer, (byte)' ');
        }

        state.PendingSemicolon = false;
        state.PendingSpace = false;
        WriteByte(writer, b);
        state.Last = b;
    }

    /// <summary>Copies a quoted string whose opening quote was already written.</summary>
    /// <param name="css">UTF-8 CSS.</param>
    /// <param name="open">Offset of the opening quote.</param>
    /// <param name="writer">Destination.</param>
    /// <param name="state">Pending state.</param>
    /// <returns>Offset after the closing quote.</returns>
    private static int CopyString(ReadOnlySpan<byte> css, int open, IBufferWriter<byte> writer, ref State state)
    {
        var quote = css[open];
        var i = open + 1;
        while (i < css.Length && css[i] != quote)
        {
            i += css[i] is (byte)'\\' && i + 1 < css.Length ? CommentMarkerLength : 1;
        }

        var end = Math.Min(i + 1, css.Length);
        writer.Write(css[(open + 1)..end]);
        state.Last = quote;
        return end;
    }

    /// <summary>Skips a comment, keeping <c>/*!</c> license comments.</summary>
    /// <param name="css">UTF-8 CSS.</param>
    /// <param name="open">Offset of <c>/*</c>.</param>
    /// <param name="writer">Destination.</param>
    /// <param name="state">Pending state.</param>
    /// <returns>Offset after the comment.</returns>
    private static int SkipComment(ReadOnlySpan<byte> css, int open, IBufferWriter<byte> writer, ref State state)
    {
        var close = css[(open + CommentMarkerLength)..].IndexOf("*/"u8);
        var end = close < 0 ? css.Length : open + CommentMarkerLength + close + CommentMarkerLength;
        if (open + CommentMarkerLength < css.Length && css[open + CommentMarkerLength] is (byte)'!')
        {
            writer.Write(css[open..end]);

            // A comment ends a token like a semicolon does, so no space is needed after it.
            state.Last = (byte)';';
        }

        return end;
    }

    /// <summary>Writes one byte.</summary>
    /// <param name="writer">Destination.</param>
    /// <param name="b">Byte.</param>
    private static void WriteByte(IBufferWriter<byte> writer, byte b)
    {
        var span = writer.GetSpan(1);
        span[0] = b;
        writer.Advance(1);
    }

    /// <summary>What has been read but not yet written.</summary>
    private struct State
    {
        /// <summary>Gets or sets the last byte written, or 0 at the start.</summary>
        public byte Last { get; set; }

        /// <summary>Gets or sets a value indicating whether whitespace was read since the last byte written.</summary>
        public bool PendingSpace { get; set; }

        /// <summary>Gets or sets a value indicating whether a semicolon was read and not yet written.</summary>
        public bool PendingSemicolon { get; set; }
    }
}
