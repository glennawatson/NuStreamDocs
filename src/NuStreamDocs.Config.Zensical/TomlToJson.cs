// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Text.Json;
using NuStreamDocs.Common;

namespace NuStreamDocs.Config.Zensical;

/// <summary>Minimal TOML to UTF-8 JSON converter targeting Zensical's config shape.</summary>
/// <remarks>
/// Recognized: top-level <c>key = value</c> entries (string, int, bool),
/// <c>[table]</c> and <c>[table.subtable]</c> headers, and <c>#</c> comments.
/// Consecutive table declarations share their common path prefix. A closed
/// table must not be reopened later.
/// Arrays-of-tables, inline tables, arrays, multi-line strings, and dates
/// are not supported.
/// </remarks>
public static class TomlToJson
{
    /// <summary>Tab byte.</summary>
    private const byte Tab = (byte)'\t';

    /// <summary>Space byte.</summary>
    private const byte Sp = (byte)' ';

    /// <summary>Hash byte (comment marker).</summary>
    private const byte Hash = (byte)'#';

    /// <summary>Equals byte (key/value separator).</summary>
    private const byte Eq = (byte)'=';

    /// <summary>Dot byte (table-name separator).</summary>
    private const byte Dot = (byte)'.';

    /// <summary>Open-bracket byte (table header start).</summary>
    private const byte OpenBracket = (byte)'[';

    /// <summary>Close-bracket byte (table header end).</summary>
    private const byte CloseBracket = (byte)']';

    /// <summary>Double-quote byte.</summary>
    private const byte DQuote = (byte)'"';

    /// <summary>Single-quote byte.</summary>
    private const byte SQuote = (byte)'\'';

    /// <summary>Escape byte inside a basic TOML string.</summary>
    private const byte Backslash = (byte)'\\';

    /// <summary>Carriage-return byte.</summary>
    private const byte Cr = (byte)'\r';

    /// <summary>Line-feed byte.</summary>
    private const byte Lf = (byte)'\n';

    /// <summary>Converts <paramref name="toml"/> to JSON written through <paramref name="json"/>.</summary>
    /// <param name="toml">UTF-8 TOML source bytes.</param>
    /// <param name="json">UTF-8 JSON sink.</param>
    public static void Convert(ReadOnlySpan<byte> toml, Utf8JsonWriter json)
    {
        json.WriteStartObject();
        var openTables = 0;
        ReadOnlySpan<byte> openPath = [];

        var pos = 0;
        while (pos < toml.Length)
        {
            ReadLine(toml, pos, out var contentEnd, out var nextLine);
            if (ProcessLine(toml[pos..contentEnd], json, openPath, ref openTables, out var nextPath))
            {
                openPath = nextPath;
            }

            pos = nextLine;
        }

        Finalize(json, openTables);
    }

    /// <summary>Streaming variant: converts <paramref name="utf8Stream"/> to JSON without buffering the whole file in memory.</summary>
    /// <param name="utf8Stream">UTF-8 TOML source stream.</param>
    /// <param name="json">UTF-8 JSON sink.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the stream is fully consumed.</returns>
    public static async Task ConvertAsync(Stream utf8Stream, Utf8JsonWriter json, CancellationToken cancellationToken)
    {
        json.WriteStartObject();
        var openTables = 0;
        using Utf8LineReader reader = new(utf8Stream, true);
        PageBuilderRental openPath = default;
        try
        {
            var read = await reader.TryReadLineAsync(cancellationToken).ConfigureAwait(false);
            while (read.HasLine)
            {
                ProcessStreamLine(read.Line.Span, json, ref openTables, ref openPath);
                read = await reader.TryReadLineAsync(cancellationToken).ConfigureAwait(false);
            }

            Finalize(json, openTables);
        }
        finally
        {
            openPath.Dispose();
        }
    }

    /// <summary>Closes any tables left open and writes the root close.</summary>
    /// <param name="json">JSON sink.</param>
    /// <param name="openTables">Number of currently-open table objects.</param>
    private static void Finalize(Utf8JsonWriter json, int openTables)
    {
        for (var i = 0; i < openTables; i++)
        {
            json.WriteEndObject();
        }

        json.WriteEndObject();
    }

    /// <summary>Reads one line's content end and the start of the next line.</summary>
    /// <param name="toml">Source buffer.</param>
    /// <param name="pos">Current position.</param>
    /// <param name="contentEnd">Byte after the line content (excludes CR/LF).</param>
    /// <param name="nextLine">Byte after the line terminator.</param>
    private static void ReadLine(ReadOnlySpan<byte> toml, int pos, out int contentEnd, out int nextLine)
    {
        var lf = toml[pos..].IndexOf(Lf);
        if (lf < 0)
        {
            contentEnd = toml.Length;
            nextLine = toml.Length;
            return;
        }

        var lineFeedOffset = pos + lf;
        nextLine = lineFeedOffset + 1;
        contentEnd = lf > 0 && toml[lineFeedOffset - 1] == Cr ? lineFeedOffset - 1 : lineFeedOffset;
    }

    /// <summary>Routes one TOML line to a header or key/value handler.</summary>
    /// <param name="line">Line bytes.</param>
    /// <param name="json">JSON sink.</param>
    /// <param name="openPath">Path of the currently open tables.</param>
    /// <param name="openTables">Number of currently-open table objects.</param>
    /// <param name="nextPath">New open path when this line is a table header.</param>
    /// <returns>True when the line changes the table path.</returns>
    private static bool ProcessLine(ReadOnlySpan<byte> line, Utf8JsonWriter json, ReadOnlySpan<byte> openPath, scoped ref int openTables, out ReadOnlySpan<byte> nextPath)
    {
        var trimmed = TrimLeading(line);
        nextPath = default;
        if (trimmed.IsEmpty || trimmed[0] == Hash)
        {
            return false;
        }

        if (trimmed[0] is not OpenBracket)
        {
            HandleKeyValue(trimmed, json);
            return false;
        }

        var close = trimmed.IndexOf(CloseBracket);
        if (close < 0)
        {
            return false;
        }

        nextPath = trimmed[1..close];
        openTables = WriteTablePath(json, openPath, nextPath, openTables);
        return true;
    }

    /// <summary>Processes a stream line and preserves the next table path across line reads.</summary>
    /// <param name="line">Line bytes.</param>
    /// <param name="json">JSON sink.</param>
    /// <param name="openTables">Number of currently open table objects.</param>
    /// <param name="openPath">Rental holding the current table path, if there is one.</param>
    private static void ProcessStreamLine(ReadOnlySpan<byte> line, Utf8JsonWriter json, ref int openTables, ref PageBuilderRental openPath)
    {
        var previous = openPath.Writer;
        if (!ProcessLine(line, json, previous is null ? [] : previous.WrittenSpan, ref openTables, out var nextPath))
        {
            return;
        }

        if (previous is null)
        {
            openPath = PageBuilderPool.Rent(Math.Max(1, nextPath.Length));
            previous = openPath.Writer;
        }

        previous.ResetWrittenCount();
        Utf8StringWriter.Write(previous, nextPath);
    }

    /// <summary>Closes tables outside the next path and opens only the path segments that changed.</summary>
    /// <param name="json">JSON sink.</param>
    /// <param name="previous">Previous table path.</param>
    /// <param name="next">New table path.</param>
    /// <param name="openTables">Number of currently open table objects.</param>
    /// <returns>The new number of open table objects.</returns>
    private static int WriteTablePath(Utf8JsonWriter json, ReadOnlySpan<byte> previous, ReadOnlySpan<byte> next, int openTables)
    {
        var previousOffset = 0;
        var nextOffset = 0;
        var shared = 0;
        for (; shared < openTables; shared++)
        {
            var savedOffset = nextOffset;
            var prior = ReadTableSegment(previous, ref previousOffset);
            var candidate = ReadTableSegment(next, ref nextOffset);
            if (prior.SequenceEqual(candidate))
            {
                continue;
            }

            nextOffset = savedOffset;
            break;
        }

        for (var i = shared; i < openTables; i++)
        {
            json.WriteEndObject();
        }

        var depth = shared;
        for (var name = ReadTableSegment(next, ref nextOffset); !name.IsEmpty; name = ReadTableSegment(next, ref nextOffset))
        {
            json.WritePropertyName(name);
            json.WriteStartObject();
            depth++;
        }

        return depth;
    }

    /// <summary>Reads the next nonempty, dot-separated part of a table path.</summary>
    /// <param name="path">Table path bytes.</param>
    /// <param name="offset">Offset, updated to the next part.</param>
    /// <returns>Next table name, or an empty span at the end.</returns>
    private static ReadOnlySpan<byte> ReadTableSegment(ReadOnlySpan<byte> path, scoped ref int offset)
    {
        while (offset < path.Length)
        {
            var remaining = path[offset..];
            var dot = remaining.IndexOf(Dot);
            var segment = Trim(dot < 0 ? remaining : remaining[..dot]);
            offset = dot < 0 ? path.Length : offset + dot + 1;
            if (!segment.IsEmpty)
            {
                return segment;
            }
        }

        return [];
    }

    /// <summary>Handles a <c>key = value</c> entry.</summary>
    /// <param name="line">Trimmed line.</param>
    /// <param name="json">JSON sink.</param>
    private static void HandleKeyValue(ReadOnlySpan<byte> line, Utf8JsonWriter json)
    {
        var eq = line.IndexOf(Eq);
        if (eq < 0)
        {
            return;
        }

        var key = TrimQuotes(Trim(line[..eq]));
        var value = StripTrailingComment(Trim(line[(eq + 1)..]));

        json.WritePropertyName(key);
        WriteScalar(json, value);
    }

    /// <summary>Writes a TOML scalar as the appropriate JSON value.</summary>
    /// <param name="json">JSON sink.</param>
    /// <param name="raw">Trimmed value bytes.</param>
    private static void WriteScalar(Utf8JsonWriter json, ReadOnlySpan<byte> raw)
    {
        if (raw.IsEmpty)
        {
            json.WriteNullValue();
            return;
        }

        if (TryWriteQuoted(json, raw))
        {
            return;
        }

        if (raw.SequenceEqual("true"u8))
        {
            json.WriteBooleanValue(true);
            return;
        }

        if (raw.SequenceEqual("false"u8))
        {
            json.WriteBooleanValue(false);
            return;
        }

        if (TryWriteInteger(json, raw))
        {
            return;
        }

        json.WriteStringValue(raw);
    }

    /// <summary>Tries to write a quoted string verbatim.</summary>
    /// <param name="json">JSON sink.</param>
    /// <param name="raw">Value bytes.</param>
    /// <returns>True when handled.</returns>
    private static bool TryWriteQuoted(Utf8JsonWriter json, ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 2)
        {
            return false;
        }

        var quote = raw[0];
        if (quote is not DQuote and not SQuote || raw[^1] != quote)
        {
            return false;
        }

        json.WriteStringValue(raw[1..^1]);
        return true;
    }

    /// <summary>Tries to write a value as an integer.</summary>
    /// <param name="json">JSON sink.</param>
    /// <param name="raw">Value bytes.</param>
    /// <returns>True when handled.</returns>
    private static bool TryWriteInteger(Utf8JsonWriter json, ReadOnlySpan<byte> raw)
    {
        if (!Utf8Parser.TryParse(raw, out long value, out var consumed) || consumed != raw.Length)
        {
            return false;
        }

        json.WriteNumberValue(value);
        return true;
    }

    /// <summary>Strips a trailing unquoted <c># comment</c>.</summary>
    /// <param name="raw">Value bytes.</param>
    /// <returns>Bytes with any comment removed.</returns>
    private static ReadOnlySpan<byte> StripTrailingComment(ReadOnlySpan<byte> raw)
    {
        var hash = raw.IndexOf(Hash);
        if (hash < 0)
        {
            return raw;
        }

        var quote = raw[0];
        if (quote is not (DQuote or SQuote))
        {
            return Trim(raw[..hash]);
        }

        var close = FindQuotedScalarEnd(raw, quote);
        if (close < 0)
        {
            return raw;
        }

        var valueEnd = close + 1;
        var commentStart = AsciiByteHelpers.SkipWhitespace(raw, valueEnd);
        return commentStart < raw.Length && raw[commentStart] is Hash ? raw[..valueEnd] : raw;
    }

    /// <summary>Finds the end of a TOML string without mistaking an escaped basic-string quote for a closing quote.</summary>
    /// <param name="raw">Value bytes beginning with a quote.</param>
    /// <param name="quote">Opening quote.</param>
    /// <returns>Index of the closing quote, or -1.</returns>
    private static int FindQuotedScalarEnd(ReadOnlySpan<byte> raw, byte quote)
    {
        for (var i = 1; i < raw.Length; i++)
        {
            if (raw[i] == quote)
            {
                return i;
            }

            if (quote is DQuote && raw[i] is Backslash)
            {
                i++;
            }
        }

        return -1;
    }

    /// <summary>Removes wrapping quotes from a key span.</summary>
    /// <param name="key">Key bytes.</param>
    /// <returns>Unquoted bytes.</returns>
    private static ReadOnlySpan<byte> TrimQuotes(ReadOnlySpan<byte> key)
    {
        if (key.Length < 2)
        {
            return key;
        }

        var quote = key[0];
        return quote is DQuote or SQuote && key[^1] == quote ? key[1..^1] : key;
    }

    /// <summary>Trims leading whitespace.</summary>
    /// <param name="line">UTF-8 line bytes.</param>
    /// <returns>Trimmed bytes.</returns>
    private static ReadOnlySpan<byte> TrimLeading(ReadOnlySpan<byte> line)
    {
        var i = 0;
        while (i < line.Length && line[i] is Sp or Tab)
        {
            i++;
        }

        return line[i..];
    }

    /// <summary>Trims leading and trailing whitespace.</summary>
    /// <param name="value">UTF-8 bytes.</param>
    /// <returns>Trimmed bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<byte> Trim(ReadOnlySpan<byte> value) =>
        value.TrimStart(Sp).TrimStart(Tab).TrimEnd(Sp).TrimEnd(Tab);
}
