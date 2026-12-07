// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Tags;

/// <summary>
/// Reads the <c>tags:</c> field from a page's YAML frontmatter.
/// Recognizes both inline (<c>tags: [a, b]</c>) and block-list
/// (<c>tags:\n  - a\n  - b</c>) shapes; returns an empty array
/// when no frontmatter or no tag field is present.
/// </summary>
internal static class TagsFrontmatterReader
{
    /// <summary>Maximum number of tag ranges stored on the stack.</summary>
    private const int StackTagLimit = 512;

    /// <summary>Additional stack ranges reserved only after filling the initial buffer.</summary>
    private const int AdditionalStackTagLimit = 1024;

    /// <summary>Minimum list bytes consumed by a nonempty token and its separator.</summary>
    private const int MinimumTokenBytes = 2;

    /// <summary>Gets the UTF-8 bytes of the <c>tags:</c> key prefix.</summary>
    private static ReadOnlySpan<byte> TagsKey => "tags:"u8;

    /// <summary>Reads tags and locates the Markdown body after the frontmatter.</summary>
    /// <param name="source">UTF-8 markdown source bytes.</param>
    /// <param name="bodyStart">First byte of the Markdown body.</param>
    /// <returns>A possibly empty array of UTF-8 tag byte arrays.</returns>
    internal static byte[][] Read(ReadOnlySpan<byte> source, out int bodyStart)
    {
        if (!YamlByteScanner.TryFindFrontmatter(source, out _, out bodyStart))
        {
            return [];
        }

        var frontmatter = source[..bodyStart];
        var tagsLineStart = FindTagsLine(frontmatter);
        return tagsLineStart < 0 ? [] : ParseTagsValue(frontmatter, tagsLineStart);
    }

    /// <summary>Finds the offset of a top-level <c>tags:</c> key in the frontmatter span.</summary>
    /// <param name="frontmatter">UTF-8 frontmatter bytes (between and including the delimiters).</param>
    /// <returns>Offset of the byte immediately after the colon, or -1 when absent.</returns>
    private static int FindTagsLine(ReadOnlySpan<byte> frontmatter)
    {
        var cursor = 0;
        while (cursor < frontmatter.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(frontmatter, cursor);
            var line = frontmatter[cursor..lineEnd];
            var trimmed = YamlByteScanner.TrimLeading(line);
            var indent = line.Length - trimmed.Length;
            if (indent is 0 && trimmed.StartsWith(TagsKey))
            {
                return cursor + indent + TagsKey.Length;
            }

            cursor = lineEnd;
        }

        return -1;
    }

    /// <summary>Decodes a YAML value attached to the <c>tags:</c> key (inline list or block list).</summary>
    /// <param name="frontmatter">UTF-8 frontmatter bytes.</param>
    /// <param name="valueStart">Offset just past the colon.</param>
    /// <returns>Parsed UTF-8 tag arrays, or empty when the value is malformed.</returns>
    private static byte[][] ParseTagsValue(ReadOnlySpan<byte> frontmatter, int valueStart)
    {
        var lineEnd = Utf8LineSpan.LfLineEnd(frontmatter, valueStart);
        var inline = YamlByteScanner.TrimWhitespace(frontmatter[valueStart..lineEnd]);
        if (inline is [(byte)'[', .., (byte)']'])
        {
            return ParseList(inline[1..^1], blockList: false);
        }

        return inline.IsEmpty ? ParseList(frontmatter[lineEnd..], blockList: true) : ParseList(inline, blockList: false);
    }

    /// <summary>Returns owned tag arrays, buffering ordinary lists on the stack.</summary>
    /// <param name="source">List contents after the tag key.</param>
    /// <param name="blockList">Whether items are on separate YAML lines.</param>
    /// <returns>Exactly one byte array for each nonempty tag.</returns>
    private static byte[][] ParseList(ReadOnlySpan<byte> source, bool blockList)
    {
        var cursor = 0;
        var first = ReadNextTag(source, blockList, ref cursor);
        if (first.IsEmpty)
        {
            return [];
        }

        var tag = ReadNextTag(source, blockList, ref cursor);
        if (tag.IsEmpty)
        {
            return [first.ToArray()];
        }

        var maximumTagCount = (source.Length / MinimumTokenBytes) + 1;
        Span<(int Start, int Length)> ranges = maximumTagCount <= StackTagLimit
            ? stackalloc (int, int)[maximumTagCount]
            : stackalloc (int, int)[StackTagLimit];
        ranges[0] = TagBounds(source, first);
        var count = 1;
        do
        {
            if (count == ranges.Length)
            {
                return ParseLongList(source, blockList, cursor, tag, ranges);
            }

            ranges[count] = TagBounds(source, tag);
            count++;
            tag = ReadNextTag(source, blockList, ref cursor);
        }
        while (!tag.IsEmpty);

        var tags = new byte[count][];
        CopyTags(source, ranges[..count], tags);
        return tags;
    }

    /// <summary>Buffers a second set of ranges only after the initial buffer fills.</summary>
    /// <param name="source">List contents.</param>
    /// <param name="blockList">Whether items are on separate YAML lines.</param>
    /// <param name="cursor">Offset after the first token that did not fit.</param>
    /// <param name="tag">First token that did not fit.</param>
    /// <param name="prefix">Ranges of all tags that fit on the stack.</param>
    /// <returns>Owned arrays containing the tags.</returns>
    private static byte[][] ParseLongList(
        ReadOnlySpan<byte> source,
        bool blockList,
        int cursor,
        ReadOnlySpan<byte> tag,
        ReadOnlySpan<(int Start, int Length)> prefix)
    {
        Span<(int Start, int Length)> extra = stackalloc (int, int)[AdditionalStackTagLimit];
        for (var index = 0; index < extra.Length; index++)
        {
            extra[index] = TagBounds(source, tag);
            tag = ReadNextTag(source, blockList, ref cursor);
            if (!tag.IsEmpty)
            {
                continue;
            }

            var filled = index + 1;
            var tags = new byte[prefix.Length + filled][];
            CopyTags(source, prefix, tags);
            CopyTags(source, extra[..filled], tags.AsSpan(prefix.Length));
            return tags;
        }

        return ParseUnbufferedTail(source, blockList, cursor, tag, prefix, extra);
    }

    /// <summary>Reads only the unbuffered tail twice so an oversized list needs no heap scratch.</summary>
    /// <param name="source">List contents.</param>
    /// <param name="blockList">Whether items are on separate YAML lines.</param>
    /// <param name="cursor">Offset after the first unbuffered token.</param>
    /// <param name="tag">First unbuffered token.</param>
    /// <param name="prefix">Ranges from the first buffer.</param>
    /// <param name="extra">Ranges from the second buffer.</param>
    /// <returns>Owned arrays containing the tags.</returns>
    private static byte[][] ParseUnbufferedTail(
        ReadOnlySpan<byte> source,
        bool blockList,
        int cursor,
        ReadOnlySpan<byte> tag,
        ReadOnlySpan<(int Start, int Length)> prefix,
        ReadOnlySpan<(int Start, int Length)> extra)
    {
        var tail = cursor;
        var bufferedCount = prefix.Length + extra.Length;
        var count = bufferedCount + 1;
        while (!ReadNextTag(source, blockList, ref tail).IsEmpty)
        {
            count++;
        }

        var tags = new byte[count][];
        CopyTags(source, prefix, tags);
        CopyTags(source, extra, tags.AsSpan(prefix.Length));
        tags[bufferedCount] = tag.ToArray();
        for (var index = bufferedCount + 1; index < tags.Length; index++)
        {
            tags[index] = ReadNextTag(source, blockList, ref cursor).ToArray();
        }

        return tags;
    }

    /// <summary>Finds the source range of a token borrowed from the list.</summary>
    /// <param name="source">List contents.</param>
    /// <param name="tag">A nonempty slice of the list.</param>
    /// <returns>The exact token range.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (int Start, int Length) TagBounds(ReadOnlySpan<byte> source, ReadOnlySpan<byte> tag)
    {
        _ = source.Overlaps(tag, out var start);
        return (start, tag.Length);
    }

    /// <summary>Copies only the selected token bytes into the result.</summary>
    /// <param name="source">List contents.</param>
    /// <param name="ranges">Ranges of nonempty tags in input order.</param>
    /// <param name="tags">Result receiving one owned array per range.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyTags(ReadOnlySpan<byte> source, ReadOnlySpan<(int Start, int Length)> ranges, Span<byte[]> tags)
    {
        for (var i = 0; i < ranges.Length; i++)
        {
            var (start, length) = ranges[i];
            tags[i] = source.Slice(start, length).ToArray();
        }
    }

    /// <summary>Reads the next nonempty tag, skipping entries that normalize to empty.</summary>
    /// <param name="source">List contents.</param>
    /// <param name="blockList">Whether items are on separate YAML lines.</param>
    /// <param name="cursor">Offset to resume at after the token.</param>
    /// <returns>Tag bytes borrowed from the source, or empty at the end.</returns>
    private static ReadOnlySpan<byte> ReadNextTag(ReadOnlySpan<byte> source, bool blockList, scoped ref int cursor)
    {
        while (cursor < source.Length)
        {
            var token = blockList ? ReadBlockToken(source, ref cursor) : ReadInlineToken(source, ref cursor);
            var tag = YamlByteScanner.Unquote(YamlByteScanner.TrimWhitespace(token));
            if (!tag.IsEmpty)
            {
                return tag;
            }
        }

        return [];
    }

    /// <summary>Reads one inline token and advances past its separator.</summary>
    /// <param name="source">Inline list contents.</param>
    /// <param name="cursor">Offset to resume at after the token.</param>
    /// <returns>The token bytes.</returns>
    private static ReadOnlySpan<byte> ReadInlineToken(ReadOnlySpan<byte> source, scoped ref int cursor)
    {
        var remaining = source[cursor..];
        var separator = FindInlineSeparator(remaining);
        if (separator < 0)
        {
            cursor = source.Length;
            return remaining;
        }

        cursor += separator + 1;
        return remaining[..separator];
    }

    /// <summary>Finds the next separator outside a leading quoted tag.</summary>
    /// <param name="value">Remaining inline tag content.</param>
    /// <returns>Separator offset, or -1 for the last tag.</returns>
    private static int FindInlineSeparator(ReadOnlySpan<byte> value)
    {
        var comma = value.IndexOf((byte)',');
        if (comma < 0)
        {
            return -1;
        }

        // The comma guarantees a non-whitespace byte before the end of the span.
        var start = AsciiByteHelpers.SkipWhitespace(value, 0);
        if (value[start] is (byte)'\'' or (byte)'"')
        {
            var afterQuote = SkipQuotedTag(value, start);
            if (afterQuote > comma)
            {
                var separator = value[afterQuote..].IndexOf((byte)',');
                return separator < 0 ? -1 : afterQuote + separator;
            }
        }

        return comma;
    }

    /// <summary>Returns the position after the matching quote, honoring YAML quote escapes.</summary>
    /// <param name="value">Remaining inline tag content.</param>
    /// <param name="start">Opening quote offset.</param>
    /// <returns>Offset after the quote, or -1 for an unclosed value.</returns>
    private static int SkipQuotedTag(ReadOnlySpan<byte> value, int start)
    {
        var quote = value[start];
        for (var index = start + 1; index < value.Length; index++)
        {
            if (quote is (byte)'"' && value[index] is (byte)'\\')
            {
                index++;
                continue;
            }

            if (value[index] != quote)
            {
                continue;
            }

            if (quote is (byte)'\'' && index + 1 < value.Length && value[index + 1] == quote)
            {
                index++;
                continue;
            }

            return index + 1;
        }

        return -1;
    }

    /// <summary>Reads one block token or stops at the first line that is not a list item.</summary>
    /// <param name="source">Block list and remaining frontmatter.</param>
    /// <param name="cursor">Offset to resume at after the token.</param>
    /// <returns>The token bytes, or empty at the end of the list.</returns>
    private static ReadOnlySpan<byte> ReadBlockToken(ReadOnlySpan<byte> source, scoped ref int cursor)
    {
        var lineEnd = Utf8LineSpan.LfLineEnd(source, cursor);
        var line = YamlByteScanner.TrimLeading(source[cursor..lineEnd]);

        // Every line in this slice ends in LF or is the closing delimiter itself.
        if (line[0] is not (byte)'-' || line.StartsWith(YamlByteScanner.FrontmatterDelimiter))
        {
            cursor = source.Length;
            return [];
        }

        cursor = lineEnd;
        return line[1..];
    }
}
