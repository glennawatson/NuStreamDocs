// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

namespace NuStreamDocs.Html;

/// <summary>UTF-8 HTML escaper for text content and attribute values.</summary>
public static class HtmlEscape
{
    /// <summary>Bytes that require an HTML entity replacement in text content.</summary>
    private static readonly SearchValues<byte> EscapeBytes =
        SearchValues.Create("&<>\""u8);

    /// <summary>Bytes that require an HTML entity replacement inside a double-quoted attribute value.</summary>
    /// <remarks>Only <c>&amp;</c> and <c>"</c> need escaping; <c>&lt;</c> and <c>&gt;</c> are literal in attribute values.</remarks>
    private static readonly SearchValues<byte> AttributeEscapeBytes =
        SearchValues.Create("&\""u8);

    /// <summary>Chars that require an HTML entity replacement in text content (UTF-16 form of <see cref="EscapeBytes"/>).</summary>
    private static readonly SearchValues<char> EscapeChars =
        SearchValues.Create("&<>\"");

    /// <summary>Gets the escaped ampersand bytes.</summary>
    private static ReadOnlySpan<byte> AmpersandEntity => "&amp;"u8;

    /// <summary>Gets the escaped quotation mark bytes.</summary>
    private static ReadOnlySpan<byte> QuoteEntity => "&quot;"u8;

    /// <summary>Gets the escaped opening angle bracket bytes.</summary>
    private static ReadOnlySpan<byte> LessThanEntity => "&lt;"u8;

    /// <summary>
    /// Writes <paramref name="source"/> to <paramref name="writer"/>, replacing <c>&amp;</c>,
    /// <c>&lt;</c>, <c>&gt;</c>, and <c>&quot;</c> with their named HTML entities. Pre-formed entity
    /// references in the input are passed through verbatim.
    /// </summary>
    /// <param name="source">UTF-8 input span.</param>
    /// <param name="writer">UTF-8 sink.</param>
    public static void EscapeText(ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        if (source.IsEmpty)
        {
            return;
        }

        // When this run is larger than the whole buffer, reserving only
        // the input size can force several copies while expanding entities.
        if (writer is ArrayBufferWriter<byte> buffer && source.Length > buffer.Capacity)
        {
            EscapeLargeText(source, buffer, Array.MaxLength - buffer.WrittenCount);
            return;
        }

        EscapeTextStreaming(source, writer);
    }

    /// <summary>
    /// UTF-16 overload that writes the escaped, UTF-8-encoded form of
    /// <paramref name="source"/> straight into <paramref name="writer"/>. Same entity
    /// replacements as the byte overload.
    /// </summary>
    /// <param name="source">UTF-16 input span.</param>
    /// <param name="writer">UTF-8 sink.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EscapeText(in ReadOnlySpan<char> source, IBufferWriter<byte> writer) =>
        WriteEscapedChars(source, writer, preserveEntities: true);

    /// <summary>Writes <paramref name="source"/> to <paramref name="writer"/>, escaping only <c>&amp;</c> and <c>"</c> for use inside a double-quoted HTML attribute value.</summary>
    /// <param name="source">UTF-8 input span.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <remarks><c>&lt;</c> and <c>&gt;</c> are literal inside attribute values; escaping them can corrupt values that carry markup-like content.</remarks>
    public static void EscapeAttribute(ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        if (source.IsEmpty)
        {
            return;
        }

        var cursor = source;
        while (!cursor.IsEmpty)
        {
            var idx = cursor.IndexOfAny(AttributeEscapeBytes);
            switch (idx)
            {
                case < 0:
                    {
                        CopyTo(cursor, writer);
                        return;
                    }

                case > 0:
                    {
                        CopyTo(cursor[..idx], writer);
                        break;
                    }
            }

            CopyTo(cursor[idx] is (byte)'&' ? AmpersandEntity : QuoteEntity, writer);
            cursor = cursor[(idx + 1)..];
        }
    }

    /// <summary>
    /// Writes <paramref name="source"/> to <paramref name="writer"/> as literal code text, replacing
    /// <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c>, and <c>&quot;</c> with their named HTML entities.
    /// Character references in the input are escaped like any other text.
    /// </summary>
    /// <param name="source">UTF-8 input span.</param>
    /// <param name="writer">UTF-8 sink.</param>
    public static void EscapeCode(ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        var cursor = source;
        while (!cursor.IsEmpty)
        {
            var idx = cursor.IndexOfAny(EscapeBytes);
            if (idx < 0)
            {
                CopyTo(cursor, writer);
                return;
            }

            if (idx > 0)
            {
                CopyTo(cursor[..idx], writer);
            }

            WriteEntity(cursor[idx], writer);
            cursor = cursor[(idx + 1)..];
        }
    }

    /// <summary>Encodes UTF-16 text directly to UTF-8, optionally preserving existing entity references.</summary>
    /// <param name="source">Characters to encode.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="preserveEntities">False for raw values such as filenames, whose ampersands are always literal.</param>
    internal static void WriteEscapedChars(in ReadOnlySpan<char> source, IBufferWriter<byte> writer, bool preserveEntities)
    {
        var cursor = source;
        while (!cursor.IsEmpty)
        {
            var idx = cursor.IndexOfAny(EscapeChars);
            if (idx < 0)
            {
                EncodeUtf8(cursor, writer);
                return;
            }

            if (preserveEntities && cursor[idx] == '&' && IsEntityReference(cursor[idx..], out var length))
            {
                var end = idx + length;
                EncodeUtf8(cursor[..end], writer);
                cursor = cursor[end..];
                continue;
            }

            if (idx > 0)
            {
                EncodeUtf8(cursor[..idx], writer);
            }

            WriteEntity((byte)cursor[idx], writer);
            cursor = cursor[(idx + 1)..];
        }
    }

    /// <summary>Writes escaped text in a single reservation when it fits the capacity limit.</summary>
    /// <param name="source">UTF-8 input span.</param>
    /// <param name="writer">Contiguous UTF-8 sink.</param>
    /// <param name="capacityLimit">Maximum number of additional bytes that can fit in the sink.</param>
    internal static void EscapeLargeText(ReadOnlySpan<byte> source, ArrayBufferWriter<byte> writer, int capacityLimit)
    {
        var length = GetEscapedTextLength(source);
        if (length > capacityLimit)
        {
            EscapeTextStreaming(source, writer);
            return;
        }

        if (length == source.Length)
        {
            CopyTo(source, writer);
            return;
        }

        var destination = writer.GetSpan((int)length);
        var cursor = source;
        while (!cursor.IsEmpty)
        {
            var candidate = cursor.IndexOfAny(EscapeBytes);
            if (candidate < 0)
            {
                cursor.CopyTo(destination);
                break;
            }

            cursor[..candidate].CopyTo(destination);
            cursor = cursor[candidate..];
            var entity = GetEscapedTextEntity(cursor, out var consumed);
            entity.CopyTo(destination[candidate..]);
            destination = destination[(candidate + entity.Length)..];
            cursor = cursor[consumed..];
        }

        writer.Advance((int)length);
    }

    /// <summary>Escapes text without requiring a contiguous reservation for the whole result.</summary>
    /// <param name="source">UTF-8 input span.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void EscapeTextStreaming(ReadOnlySpan<byte> source, IBufferWriter<byte> writer)
    {
        _ = writer.GetSpan(source.Length);
        var cursor = source;
        while (!cursor.IsEmpty)
        {
            var idx = cursor.IndexOfAny(EscapeBytes);
            switch (idx)
            {
                case < 0:
                    {
                        CopyTo(cursor, writer);
                        return;
                    }

                case > 0:
                    {
                        CopyTo(cursor[..idx], writer);
                        break;
                    }
            }

            CopyTo(GetEscapedTextEntity(cursor[idx..], out var consumed), writer);
            cursor = cursor[(idx + consumed)..];
        }
    }

    /// <summary>Counts the output bytes after preserving existing HTML entities.</summary>
    /// <param name="source">UTF-8 input span.</param>
    /// <returns>Escaped byte count.</returns>
    private static long GetEscapedTextLength(ReadOnlySpan<byte> source)
    {
        var first = source.IndexOfAny(EscapeBytes);
        if (first < 0)
        {
            return source.Length;
        }

        var cursor = source[first..];
        var angleCount = (long)cursor.Count((byte)'<') + cursor.Count((byte)'>');
        var angleBytes = angleCount * (LessThanEntity.Length - 1);
        var quoteBytes = (long)cursor.Count((byte)'"') * (QuoteEntity.Length - 1);
        var byteCount = source.Length + angleBytes + quoteBytes;
        while (!cursor.IsEmpty)
        {
            var ampersand = cursor.IndexOf((byte)'&');
            if (ampersand < 0)
            {
                break;
            }

            cursor = cursor[ampersand..];

            // Only the last ampersand in a run can start an existing entity.
            if (cursor.StartsWith("&&"u8))
            {
                var runLength = cursor.IndexOfAnyExcept((byte)'&');
                if (runLength < 0)
                {
                    return byteCount + ((long)cursor.Length * (AmpersandEntity.Length - 1));
                }

                var unpaired = runLength - 1;
                byteCount += (long)unpaired * (AmpersandEntity.Length - 1);
                cursor = cursor[unpaired..];
            }

            if (IsEntityReference(cursor, out var entityLength))
            {
                cursor = cursor[entityLength..];
                continue;
            }

            byteCount += AmpersandEntity.Length - 1;
            cursor = cursor[1..];
        }

        return byteCount;
    }

    /// <summary>Returns a recognized entity unchanged or the escaped form of its first byte.</summary>
    /// <param name="cursor">Source beginning at a byte in the escape set.</param>
    /// <param name="consumed">Number of input bytes used.</param>
    /// <returns>Entity bytes to write.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<byte> GetEscapedTextEntity(ReadOnlySpan<byte> cursor, out int consumed)
    {
        if (cursor[0] is (byte)'&' && IsEntityReference(cursor, out consumed))
        {
            return cursor[..consumed];
        }

        consumed = 1;
        return GetEntity(cursor[0]);
    }

    /// <summary>Encodes a non-empty run of UTF-16 chars into <paramref name="writer"/> as UTF-8 with no intermediate buffer.</summary>
    /// <param name="chars">UTF-16 span (must be non-empty).</param>
    /// <param name="writer">UTF-8 sink.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EncodeUtf8(in ReadOnlySpan<char> chars, IBufferWriter<byte> writer)
    {
        if (writer is ArrayBufferWriter<byte> buffer && buffer.FreeCapacity >= chars.Length
            && Encoding.UTF8.TryGetBytes(chars, buffer.GetSpan(chars.Length), out var available))
        {
            buffer.Advance(available);
            return;
        }

        var dst = writer.GetSpan(Encoding.UTF8.GetByteCount(chars));
        var written = Encoding.UTF8.GetBytes(chars, dst);
        writer.Advance(written);
    }

    /// <summary>Bulk-copies <paramref name="src"/> into <paramref name="writer"/>.</summary>
    /// <param name="src">UTF-8 bytes to copy verbatim.</param>
    /// <param name="writer">UTF-8 sink.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyTo(ReadOnlySpan<byte> src, IBufferWriter<byte> writer)
    {
        var dst = writer.GetSpan(src.Length);
        src.CopyTo(dst);
        writer.Advance(src.Length);
    }

    /// <summary>Writes the entity replacement for <paramref name="ch"/>.</summary>
    /// <param name="ch">One of <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c>, <c>&quot;</c>.</param>
    /// <param name="writer">UTF-8 sink.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteEntity(byte ch, IBufferWriter<byte> writer) => CopyTo(GetEntity(ch), writer);

    /// <summary>Returns the replacement for a byte found in an escape set.</summary>
    /// <param name="ch">One of <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c>, <c>&quot;</c>.</param>
    /// <returns>The HTML entity bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<byte> GetEntity(byte ch) =>
        ch switch
        {
            (byte)'&' => AmpersandEntity,
            (byte)'<' => LessThanEntity,
            (byte)'>' => "&gt;"u8,
            _ => QuoteEntity,
        };

    /// <summary>Returns true when <paramref name="cursor"/> begins with a well-formed HTML entity reference.</summary>
    /// <typeparam name="T">Byte or UTF-16 character.</typeparam>
    /// <param name="cursor">Span starting at the candidate <c>&amp;</c>.</param>
    /// <param name="length">Length of the matched reference (including the trailing <c>;</c>) on success.</param>
    /// <returns>True when a reference shape was matched.</returns>
    private static bool IsEntityReference<T>(ReadOnlySpan<T> cursor, out int length)
        where T : unmanaged, IBinaryInteger<T>
    {
        length = 0;
        if (cursor.Length < 3)
        {
            return false;
        }

        var bodyEnd = cursor[1] == T.CreateTruncating('#')
            ? ScanNumericEntityBody(cursor)
            : ScanNamedEntityBody(cursor);
        if ((uint)bodyEnd >= (uint)cursor.Length || cursor[bodyEnd] != T.CreateTruncating(';'))
        {
            return false;
        }

        length = bodyEnd + 1;
        return true;
    }

    /// <summary>Scans the body of <c>&amp;#dddd</c> / <c>&amp;#xhhhh</c> and returns the end offset (position of the expected <c>;</c>) or -1 on no match.</summary>
    /// <typeparam name="T">Byte or UTF-16 character.</typeparam>
    /// <param name="cursor">Candidate starting with <c>&amp;#</c> and at least one more character.</param>
    /// <returns>End offset, or -1.</returns>
    private static int ScanNumericEntityBody<T>(ReadOnlySpan<T> cursor)
        where T : unmanaged, IBinaryInteger<T>
    {
        var i = 2;
        var hex = cursor[i] == T.CreateTruncating('x') || cursor[i] == T.CreateTruncating('X');
        if (hex)
        {
            i++;
        }

        var digitStart = i;
        while (i < cursor.Length)
        {
            var character = (char)ushort.CreateTruncating(cursor[i]);
            var isDigit = hex ? char.IsAsciiHexDigit(character) : char.IsAsciiDigit(character);
            if (!isDigit)
            {
                break;
            }

            i++;
        }

        return i == digitStart ? -1 : i;
    }

    /// <summary>Scans the body of <c>&amp;name</c> and returns the end offset (position of the expected <c>;</c>) or -1 on no match.</summary>
    /// <typeparam name="T">Byte or UTF-16 character.</typeparam>
    /// <param name="cursor">Span starting at <c>&amp;</c>; <c>cursor[1]</c> is the candidate name lead character.</param>
    /// <returns>End offset, or -1.</returns>
    private static int ScanNamedEntityBody<T>(ReadOnlySpan<T> cursor)
        where T : unmanaged, IBinaryInteger<T>
    {
        if (!char.IsAsciiLetter((char)ushort.CreateTruncating(cursor[1])))
        {
            return -1;
        }

        var i = 2;
        while (i < cursor.Length && char.IsAsciiLetterOrDigit((char)ushort.CreateTruncating(cursor[i])))
        {
            i++;
        }

        return i;
    }
}
