// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Yaml;

/// <summary>Byte-level helper that extracts top-level frontmatter scalar / inline-list / block-list values into an <see cref="IBufferWriter{T}"/> sink.</summary>
public static class FrontmatterValueExtractor
{
    /// <summary>Returns true when the top-level list under <paramref name="listKey"/> contains <paramref name="entry"/>.</summary>
    /// <param name="source">UTF-8 markdown source bytes (frontmatter + body).</param>
    /// <param name="listKey">UTF-8 list-key bytes (e.g. <c>"hide"u8</c>).</param>
    /// <param name="entry">UTF-8 entry bytes to look for (e.g. <c>"navigation"u8</c>).</param>
    /// <returns>True when the entry is present in the inline or block list.</returns>
    public static bool ListContains(ReadOnlySpan<byte> source, ReadOnlySpan<byte> listKey, ReadOnlySpan<byte> entry)
    {
        if (listKey.IsEmpty || entry.IsEmpty || !TryGetFrontmatterAndKeyLine(
            source,
            listKey,
            out var frontmatter,
            out var lineEnd,
            out var lineIndent,
            out var afterColon))
        {
            return false;
        }

        return FlowListContains(afterColon, entry) || BlockListContains(frontmatter, lineEnd, lineIndent, entry);
    }

    /// <summary>Returns the trimmed inline scalar value bytes for the top-level key <paramref name="keyBytes"/>, or empty when absent / non-scalar.</summary>
    /// <param name="source">UTF-8 markdown source bytes (frontmatter + body).</param>
    /// <param name="keyBytes">UTF-8 key bytes (e.g. <c>"title"u8</c>).</param>
    /// <returns>Trimmed inline scalar slice into <paramref name="source"/>, or empty when no scalar value follows the key.</returns>
    public static ReadOnlySpan<byte> GetScalar(ReadOnlySpan<byte> source, ReadOnlySpan<byte> keyBytes) =>
        keyBytes.IsEmpty || !TryGetFrontmatterAndKeyLine(source, keyBytes, out _, out _, out _, out var afterColon)
            ? []
            : YamlByteScanner.TrimWhitespace(afterColon);

    /// <summary>Reads the frontmatter values for every key in <paramref name="keys"/> and appends each (separated by a single space) to <paramref name="sink"/>.</summary>
    /// <param name="source">UTF-8 markdown source bytes (frontmatter + body).</param>
    /// <param name="keys">Top-level UTF-8 key bytes to extract.</param>
    /// <param name="sink">UTF-8 sink the matched values are appended into.</param>
    public static void AppendKeysTo(ReadOnlySpan<byte> source, byte[][] keys, IBufferWriter<byte> sink)
    {
        if (keys.Length is 0 || !YamlByteScanner.TryFindFrontmatter(source, out var closerStart, out _))
        {
            return;
        }

        // closerStart points at the closing `---` line so the block-list /
        // continuation walker doesn't pick it up as another value row.
        var frontmatter = source[..closerStart];
        for (var k = 0; k < keys.Length; k++)
        {
            var keyBytes = keys[k];
            if (keyBytes is null or [])
            {
                continue;
            }

            AppendValueIfPresent(frontmatter, keyBytes, sink);
        }
    }

    /// <summary>Locates the first top-level line whose key equals <paramref name="keyBytes"/>; yields the frontmatter slice, the cursor past the key line, and the bytes after the colon.</summary>
    /// <param name="source">UTF-8 markdown source bytes.</param>
    /// <param name="keyBytes">UTF-8 key bytes.</param>
    /// <param name="frontmatter">Frontmatter slice on success.</param>
    /// <param name="lineEnd">Offset just past the matched key line on success.</param>
    /// <param name="lineIndent">Indentation of the matched key line on success.</param>
    /// <param name="afterColon">Bytes after the colon on the matched line on success.</param>
    /// <returns>True when the key line was found.</returns>
    private static bool TryGetFrontmatterAndKeyLine(
        ReadOnlySpan<byte> source,
        ReadOnlySpan<byte> keyBytes,
        out ReadOnlySpan<byte> frontmatter,
        out int lineEnd,
        out int lineIndent,
        out ReadOnlySpan<byte> afterColon)
    {
        afterColon = default;
        lineEnd = 0;
        lineIndent = 0;
        frontmatter = default;
        if (!YamlByteScanner.TryFindFrontmatter(source, out var closerStart, out _))
        {
            return false;
        }

        frontmatter = source[..closerStart];
        return TryFindTopLevelKey(frontmatter, keyBytes, out lineEnd, out lineIndent, out afterColon);
    }

    /// <summary>Walks <paramref name="frontmatter"/> line-by-line looking for a top-level <c>{key}:</c> match.</summary>
    /// <param name="frontmatter">Frontmatter bytes.</param>
    /// <param name="keyBytes">UTF-8 key bytes.</param>
    /// <param name="lineEnd">Offset just past the matched key line on success; otherwise <c>0</c>.</param>
    /// <param name="lineIndent">Indentation of the matched key line on success.</param>
    /// <param name="afterColon">Bytes after the colon on the matched line on success; otherwise empty.</param>
    /// <returns>True on match.</returns>
    private static bool TryFindTopLevelKey(
        ReadOnlySpan<byte> frontmatter,
        ReadOnlySpan<byte> keyBytes,
        out int lineEnd,
        out int lineIndent,
        out ReadOnlySpan<byte> afterColon)
    {
        lineEnd = 0;
        lineIndent = 0;
        afterColon = default;
        var cursor = Utf8LineSpan.LfLineEnd(frontmatter, 0);
        var rootIndent = -1;
        while (cursor < frontmatter.Length)
        {
            var thisLineEnd = Utf8LineSpan.LfLineEnd(frontmatter, cursor);
            var line = frontmatter[cursor..thisLineEnd];
            var trimmed = YamlByteScanner.TrimLeading(line);
            var indent = line.Length - trimmed.Length;

            // Frontmatter ends at the start of its closing delimiter, so every line here retains its LF.
            if (rootIndent < 0 && trimmed[0] is not ((byte)'#' or (byte)'\n'))
            {
                rootIndent = indent;
            }

            if (indent == rootIndent
                && trimmed.Length > keyBytes.Length
                && Ascii.EqualsIgnoreCase(trimmed[..keyBytes.Length], keyBytes)
                && trimmed[keyBytes.Length] is (byte)':')
            {
                lineEnd = thisLineEnd;
                lineIndent = indent;
                afterColon = trimmed[(keyBytes.Length + 1)..];
                return true;
            }

            cursor = thisLineEnd;
        }

        return false;
    }

    /// <summary>Appends the value bytes of the top-level <paramref name="keyBytes"/> in <paramref name="frontmatter"/> to <paramref name="sink"/> when present.</summary>
    /// <param name="frontmatter">Frontmatter bytes.</param>
    /// <param name="keyBytes">UTF-8 key bytes.</param>
    /// <param name="sink">Output sink.</param>
    /// <remarks>The appended value is preceded by a single space-byte delimiter.</remarks>
    private static void AppendValueIfPresent(
        ReadOnlySpan<byte> frontmatter,
        ReadOnlySpan<byte> keyBytes,
        IBufferWriter<byte> sink)
    {
        if (!TryFindTopLevelKey(frontmatter, keyBytes, out var lineEnd, out var lineIndent, out var afterColon))
        {
            return;
        }

        AppendInlineValue(afterColon, sink);
        AppendBlockChildren(frontmatter, lineEnd, lineIndent, sink);
    }

    /// <summary>Appends the inline portion of a value (everything after the colon, on the same line) to <paramref name="sink"/> with a leading space.</summary>
    /// <param name="span">Bytes after the colon, including any trailing newline.</param>
    /// <param name="sink">Output sink.</param>
    private static void AppendInlineValue(ReadOnlySpan<byte> span, IBufferWriter<byte> sink)
    {
        var trimmed = YamlByteScanner.TrimWhitespace(span);
        if (trimmed.IsEmpty)
        {
            return;
        }

        WriteWithSpace(sink, trimmed);
    }

    /// <summary>Reads one indented continuation / block-list child line; returns false when the next line is no longer a child.</summary>
    /// <param name="frontmatter">Frontmatter bytes.</param>
    /// <param name="cursor">Cursor positioned at the candidate child line; advanced past the consumed line on success.</param>
    /// <param name="parentIndent">Indentation of the parent key.</param>
    /// <param name="value">Trimmed child value on success; empty otherwise.</param>
    /// <returns>True when a child line was consumed; false at end-of-block.</returns>
    private static bool TryReadBlockChild(ReadOnlySpan<byte> frontmatter, ref int cursor, int parentIndent, out ReadOnlySpan<byte> value)
    {
        value = default;
        if (cursor >= frontmatter.Length)
        {
            return false;
        }

        var lineEnd = Utf8LineSpan.LfLineEnd(frontmatter, cursor);
        var line = frontmatter[cursor..lineEnd];
        var trimmed = YamlByteScanner.TrimLeading(line);
        var indent = line.Length - trimmed.Length;
        var listItem = trimmed[0] is (byte)'-';
        if (indent < parentIndent || (indent == parentIndent && !listItem))
        {
            return false;
        }

        if (listItem)
        {
            trimmed = YamlByteScanner.TrimLeading(trimmed[1..]);
        }

        value = YamlByteScanner.TrimWhitespace(trimmed);
        cursor = lineEnd;
        return true;
    }

    /// <summary>Appends every indented continuation / block-list line that follows <paramref name="cursor"/> to <paramref name="sink"/> (each preceded by a single space).</summary>
    /// <param name="frontmatter">Frontmatter bytes.</param>
    /// <param name="cursor">Cursor positioned at the first child line.</param>
    /// <param name="parentIndent">Indentation of the parent key.</param>
    /// <param name="sink">Output sink.</param>
    private static void AppendBlockChildren(ReadOnlySpan<byte> frontmatter, int cursor, int parentIndent, IBufferWriter<byte> sink)
    {
        while (TryReadBlockChild(frontmatter, ref cursor, parentIndent, out var value))
        {
            if (!value.IsEmpty)
            {
                WriteWithSpace(sink, value);
            }
        }
    }

    /// <summary>Returns true when the inline flow-style list (e.g. <c>[toc, navigation]</c>) contains <paramref name="entry"/>.</summary>
    /// <param name="afterColon">Bytes after the colon on the key line.</param>
    /// <param name="entry">Entry to search for.</param>
    /// <returns>True when the flow list contains the entry.</returns>
    private static bool FlowListContains(ReadOnlySpan<byte> afterColon, ReadOnlySpan<byte> entry)
    {
        var trimmed = YamlByteScanner.TrimWhitespace(afterColon);
        if (trimmed is not [(byte)'[', .., (byte)']'])
        {
            return false;
        }

        var inner = trimmed[1..^1];
        for (var cursor = 0; cursor < inner.Length;)
        {
            var rest = inner[cursor..];
            var commaIdx = rest.IndexOf((byte)',');
            var slice = commaIdx < 0 ? rest : rest[..commaIdx];
            var item = YamlByteScanner.Unquote(YamlByteScanner.TrimWhitespace(slice));
            if (item.SequenceEqual(entry))
            {
                return true;
            }

            if (commaIdx < 0)
            {
                break;
            }

            cursor += commaIdx + 1;
        }

        return false;
    }

    /// <summary>Probes the indented block-list children that follow <paramref name="cursor"/> for an item that equals <paramref name="entry"/>.</summary>
    /// <param name="frontmatter">Frontmatter bytes.</param>
    /// <param name="cursor">Cursor positioned at the first child line.</param>
    /// <param name="parentIndent">Indentation of the parent key.</param>
    /// <param name="entry">Entry bytes to match.</param>
    /// <returns>True on match.</returns>
    private static bool BlockListContains(ReadOnlySpan<byte> frontmatter, int cursor, int parentIndent, ReadOnlySpan<byte> entry)
    {
        while (TryReadBlockChild(frontmatter, ref cursor, parentIndent, out var value))
        {
            if (YamlByteScanner.Unquote(value).SequenceEqual(entry))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Writes a leading space byte then <paramref name="value"/> into <paramref name="sink"/> in one allocation.</summary>
    /// <param name="sink">Output sink.</param>
    /// <param name="value">Value bytes to append (must be non-empty).</param>
    private static void WriteWithSpace(IBufferWriter<byte> sink, ReadOnlySpan<byte> value)
    {
        var dst = sink.GetSpan(value.Length + 1);
        dst[0] = (byte)' ';
        value.CopyTo(dst[1..]);
        sink.Advance(value.Length + 1);
    }
}
