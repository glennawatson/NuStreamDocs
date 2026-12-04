// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Playgrounds;

/// <summary>Parses UTF-8 <c>http-request</c> fence payloads and decodes HTML entities when invoked from post-render HTML.</summary>
internal static class HttpRequestParser
{
    /// <summary>Length of <c>&amp;lt;</c> and <c>&amp;gt;</c> HTML entities.</summary>
    private const int ShortAngleEntityLength = 4;

    /// <summary>Length of <c>&amp;amp;</c> HTML entity.</summary>
    private const int AmpEntityLength = 5;

    /// <summary>Length of the <c>&amp;quot;</c> HTML entity.</summary>
    private const int QuoteEntityLength = 6;

    /// <summary>ASCII lowercase-to-uppercase offset.</summary>
    private const int AsciiUpperOffset = 'a' - 'A';

    /// <summary>Parses <paramref name="source"/> into an <see cref="HttpRequestSpec"/>.</summary>
    /// <param name="source">Decoded UTF-8 fence body.</param>
    /// <returns>Parsed HTTP request specification.</returns>
    internal static HttpRequestSpec Parse(ReadOnlySpan<byte> source)
    {
        var trimmed = source.Trim(" \t\r\n"u8);
        if (trimmed.IsEmpty)
        {
            return new("GET"u8, "/"u8, [], []);
        }

        var cursor = 0;
        var firstLine = ReadLine(trimmed, ref cursor);
        var methodEnd = firstLine.IndexOfAny((byte)' ', (byte)'\t');
        var method = methodEnd < 0 ? "GET"u8 : NormalizeMethod(firstLine[..methodEnd]);
        var url = methodEnd < 0 ? firstLine : firstLine[(methodEnd + 1)..].Trim(" \t"u8);

        var headerStart = cursor;
        var headerLength = 0;
        while (cursor < trimmed.Length)
        {
            if (ReadLine(trimmed, ref cursor).IsEmpty)
            {
                break;
            }

            headerLength = cursor - headerStart;
        }

        var body = trimmed[cursor..].Trim(" \t\r\n"u8);
        return new(method, url, trimmed.Slice(headerStart, headerLength), body);
    }

    /// <summary>Reads the next valid header, skipping lines without a name and colon.</summary>
    /// <param name="headers">UTF-8 header lines.</param>
    /// <param name="cursor">Read offset, advanced past the consumed lines.</param>
    /// <param name="name">Trimmed header name on success.</param>
    /// <param name="value">Trimmed header value on success.</param>
    /// <returns><c>true</c> when a header was found.</returns>
    internal static bool TryReadHeader(ReadOnlySpan<byte> headers, scoped ref int cursor, out ReadOnlySpan<byte> name, out ReadOnlySpan<byte> value)
    {
        while (cursor < headers.Length)
        {
            var line = ReadLine(headers, ref cursor);
            var colon = line.IndexOf((byte)':');
            if (colon <= 0)
            {
                continue;
            }

            name = line[..colon].Trim(" \t"u8);
            value = line[(colon + 1)..].Trim(" \t"u8);
            return true;
        }

        name = default;
        value = default;
        return false;
    }

    /// <summary>Decodes basic HTML entities (<c>&amp;lt;</c>, <c>&amp;gt;</c>, <c>&amp;quot;</c>, <c>&amp;#39;</c>, <c>&amp;amp;</c>) emitted inside <c>&lt;code&gt;</c> blocks.</summary>
    /// <param name="encoded">HTML-escaped UTF-8 bytes.</param>
    /// <param name="decoded">Destination with room for at least <paramref name="encoded"/>'s byte length.</param>
    /// <returns>Number of decoded UTF-8 bytes written.</returns>
    internal static int DecodeHtmlEntities(ReadOnlySpan<byte> encoded, Span<byte> decoded)
    {
        var idx = 0;
        var written = 0;
        while (idx < encoded.Length)
        {
            var value = encoded[idx];
            if (value is (byte)'&' && TryMatchEntity(encoded[idx..], out var replacement, out var consumed))
            {
                value = replacement;
                idx += consumed;
            }
            else
            {
                idx++;
            }

            decoded[written] = value;
            written++;
        }

        return written;
    }

    /// <summary>Matches one standard HTML character entity at the start of <paramref name="slice"/>.</summary>
    /// <param name="slice">Remaining UTF-8 bytes starting with <c>&amp;</c>.</param>
    /// <param name="decoded">Decoded ASCII byte.</param>
    /// <param name="consumed">Entity byte length.</param>
    /// <returns><c>true</c> when recognized.</returns>
    private static bool TryMatchEntity(ReadOnlySpan<byte> slice, out byte decoded, out int consumed)
    {
        if (slice.StartsWith("&lt;"u8))
        {
            decoded = (byte)'<';
            consumed = ShortAngleEntityLength;
            return true;
        }

        if (slice.StartsWith("&gt;"u8))
        {
            decoded = (byte)'>';
            consumed = ShortAngleEntityLength;
            return true;
        }

        if (slice.StartsWith("&amp;"u8))
        {
            decoded = (byte)'&';
            consumed = AmpEntityLength;
            return true;
        }

        if (slice.StartsWith("&quot;"u8))
        {
            decoded = (byte)'"';
            consumed = QuoteEntityLength;
            return true;
        }

        if (slice.StartsWith("&#39;"u8))
        {
            decoded = (byte)'\'';
            consumed = AmpEntityLength;
            return true;
        }

        decoded = 0;
        consumed = 0;
        return false;
    }

    /// <summary>Returns the method with its ASCII letters uppercased.</summary>
    /// <param name="rawMethod">Method bytes from the request line.</param>
    /// <returns>Normalized method bytes.</returns>
    private static ReadOnlySpan<byte> NormalizeMethod(ReadOnlySpan<byte> rawMethod)
    {
        if (rawMethod.IndexOfAnyInRange((byte)'a', (byte)'z') < 0)
        {
            return rawMethod;
        }

        var uppercase = new byte[rawMethod.Length];
        for (var i = 0; i < rawMethod.Length; i++)
        {
            var b = rawMethod[i];
            uppercase[i] = b is >= (byte)'a' and <= (byte)'z' ? (byte)(b - AsciiUpperOffset) : b;
        }

        return uppercase;
    }

    /// <summary>Reads one LF/CRLF line from <paramref name="source"/> and trims trailing CR/whitespace.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="cursor">Current offset.</param>
    /// <returns>Trimmed line slice.</returns>
    private static ReadOnlySpan<byte> ReadLine(ReadOnlySpan<byte> source, scoped ref int cursor)
    {
        var nl = source[cursor..].IndexOf((byte)'\n');
        if (nl < 0)
        {
            var rest = source[cursor..].Trim(" \t\r"u8);
            cursor = source.Length;
            return rest;
        }

        var line = source.Slice(cursor, nl).Trim(" \t\r"u8);
        cursor += nl + 1;
        return line;
    }
}
