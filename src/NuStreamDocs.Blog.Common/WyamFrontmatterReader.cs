// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Blog.Common;

/// <summary>
/// Reads Wyam-style YAML frontmatter (simple <c>key: value</c> form) from
/// a UTF-8 markdown source. Recognized keys: <c>Title</c>, <c>Lead</c>,
/// <c>Description</c>, <c>Author</c>, <c>Published</c>, <c>Tags</c>,
/// <c>IsBlog</c>. Text fields accept optional matching quotes. <c>Tags</c>
/// accepts a single value or a comma-separated list.
/// </summary>
public static class WyamFrontmatterReader
{
    /// <summary>Parses frontmatter from the head of <paramref name="markdown"/>.</summary>
    /// <param name="markdown">Full UTF-8 markdown source.</param>
    /// <returns>The parsed frontmatter values plus the byte offset where the body begins.</returns>
    public static FrontmatterResult Parse(ReadOnlySpan<byte> markdown)
    {
        _ = TryLocateHeader(markdown, true, out var header, out var bodyStart);
        return ParseHeader(markdown[header], bodyStart);
    }

    /// <summary>Locates the header and body without allocating any parsed fields.</summary>
    /// <param name="markdown">Source bytes available so far.</param>
    /// <param name="endOfInput">Whether there are no further bytes.</param>
    /// <param name="header">Complete header lines, excluding the fences.</param>
    /// <param name="bodyStart">Body offset, or zero when the source has no complete header.</param>
    /// <returns>Whether the header and body boundary are known.</returns>
    internal static bool TryLocateHeader(ReadOnlySpan<byte> markdown, bool endOfInput, out Range header, out int bodyStart)
    {
        header = default;
        bodyStart = 0;
        if (!markdown.StartsWith("---"u8))
        {
            return endOfInput || !"---"u8.StartsWith(markdown);
        }

        var headerStart = markdown.IndexOf((byte)'\n') + 1;
        if (headerStart is 0)
        {
            return endOfInput;
        }

        for (var cursor = headerStart; cursor < markdown.Length;)
        {
            var rest = markdown[cursor..];
            var lineEnd = rest.IndexOf((byte)'\n');
            if (lineEnd < 0 && !endOfInput)
            {
                return false;
            }

            var nextLine = cursor + (lineEnd < 0 ? rest.Length : lineEnd + 1);
            if (rest.StartsWith("---"u8))
            {
                header = headerStart..cursor;
                bodyStart = nextLine;
                return true;
            }

            cursor = nextLine;
        }

        return endOfInput;
    }

    /// <summary>Parses fields from the complete lines between the frontmatter fences.</summary>
    /// <param name="header">Header lines returned by <see cref="TryLocateHeader"/>.</param>
    /// <param name="bodyStart">Byte offset of the body in the source.</param>
    /// <returns>The parsed fields and body offset.</returns>
    internal static FrontmatterResult ParseHeader(ReadOnlySpan<byte> header, int bodyStart)
    {
        if (header.IsEmpty)
        {
            return new([], [], [], [], default, [], false, bodyStart);
        }

        var state = new ParseState { Title = [], Lead = [], Description = [], Author = [], };

        // A single tag field can fill the final array without revisiting any header lines.
        var firstTagValue = ReadOnlySpan<byte>.Empty;
        var laterTagLines = ReadOnlySpan<byte>.Empty;
        var tagCount = 0;
        while (!header.IsEmpty)
        {
            var value = ParseLine(ReadLine(ref header), ref state);
            if (value.IsEmpty)
            {
                continue;
            }

            if (tagCount is 0)
            {
                firstTagValue = value;
                laterTagLines = header;
            }

            tagCount += ReadTags(value, default);
        }

        return new(state.Title, state.Lead, state.Description, state.Author, state.Published, BuildTags(firstTagValue, laterTagLines, tagCount), state.IsBlog, bodyStart);
    }

    /// <summary>Consumes one complete header line.</summary>
    /// <param name="header">Remaining header lines, updated to skip the current line.</param>
    /// <returns>The line without its terminator.</returns>
    private static ReadOnlySpan<byte> ReadLine(scoped ref ReadOnlySpan<byte> header)
    {
        var lineEnd = header.IndexOf((byte)'\n');
        var line = header[..lineEnd].TrimEnd((byte)'\r');
        header = header[(lineEnd + 1)..];
        return line;
    }

    /// <summary>Reads the key and value of a frontmatter field.</summary>
    /// <param name="line">Header line.</param>
    /// <param name="key">Field key without surrounding whitespace.</param>
    /// <param name="value">Field value without surrounding whitespace.</param>
    /// <returns>Whether the line has a field separator after its first byte.</returns>
    private static bool TrySplitField(ReadOnlySpan<byte> line, out ReadOnlySpan<byte> key, out ReadOnlySpan<byte> value)
    {
        var separator = line.IndexOf((byte)':');
        if (separator <= 0)
        {
            key = default;
            value = default;
            return false;
        }

        key = AsciiByteHelpers.TrimAsciiWhitespace(line[..separator]);
        value = AsciiByteHelpers.TrimAsciiWhitespace(line[(separator + 1)..]);
        return true;
    }

    /// <summary>Applies one frontmatter line to the running parse state.</summary>
    /// <param name="line">Trimmed line.</param>
    /// <param name="state">Mutable accumulator bundle.</param>
    /// <returns>The value of a tag field, or an empty span for other fields.</returns>
    private static ReadOnlySpan<byte> ParseLine(ReadOnlySpan<byte> line, scoped ref ParseState state)
    {
        if (!TrySplitField(line, out var key, out var value))
        {
            return [];
        }

        if (AsciiByteHelpers.EqualsIgnoreAsciiCase(key, "title"u8))
        {
            state.Title = YamlByteScanner.Unquote(value).ToArray();
        }
        else if (AsciiByteHelpers.EqualsIgnoreAsciiCase(key, "lead"u8))
        {
            state.Lead = YamlByteScanner.Unquote(value).ToArray();
        }
        else if (AsciiByteHelpers.EqualsIgnoreAsciiCase(key, "description"u8))
        {
            state.Description = YamlByteScanner.Unquote(value).ToArray();
        }
        else if (AsciiByteHelpers.EqualsIgnoreAsciiCase(key, "author"u8))
        {
            state.Author = YamlByteScanner.Unquote(value).ToArray();
        }
        else if (AsciiByteHelpers.EqualsIgnoreAsciiCase(key, "published"u8))
        {
            if (TryParseDate(value, out var parsed))
            {
                state.Published = parsed;
            }
        }
        else if (AsciiByteHelpers.EqualsIgnoreAsciiCase(key, "tags"u8))
        {
            return value;
        }
        else if (AsciiByteHelpers.EqualsIgnoreAsciiCase(key, "isblog"u8))
        {
            state.IsBlog = AsciiByteHelpers.EqualsIgnoreAsciiCase(value, "true"u8);
        }

        return [];
    }

    /// <summary>Returns the tags in source order.</summary>
    /// <param name="firstValue">Value from the first nonempty tag field.</param>
    /// <param name="laterLines">Header lines after the first tag field.</param>
    /// <param name="count">Number of nonempty tags across all fields.</param>
    /// <returns>The owned tag array.</returns>
    private static byte[][] BuildTags(ReadOnlySpan<byte> firstValue, ReadOnlySpan<byte> laterLines, int count)
    {
        if (count is 0)
        {
            return [];
        }

        var tags = new byte[count][];
        var written = ReadTags(firstValue, tags);
        while (written < count)
        {
            var line = ReadLine(ref laterLines);
            if (TrySplitField(line, out var key, out var value) && AsciiByteHelpers.EqualsIgnoreAsciiCase(key, "tags"u8))
            {
                written += ReadTags(value, tags.AsSpan(written));
            }
        }

        return tags;
    }

    /// <summary>Counts nonempty comma-separated tags and optionally writes them to the destination.</summary>
    /// <param name="value">Value of a tag field.</param>
    /// <param name="tags">Destination for the owned tag values, or empty to count only.</param>
    /// <returns>The number of nonempty tags in the field.</returns>
    private static int ReadTags(ReadOnlySpan<byte> value, Span<byte[]> tags)
    {
        var count = 0;
        for (var cursor = 0; cursor < value.Length;)
        {
            var rest = value[cursor..];
            var next = rest.IndexOf((byte)',');
            var slice = next < 0 ? rest : rest[..next];
            var trimmed = AsciiByteHelpers.TrimAsciiWhitespace(slice);
            if (!trimmed.IsEmpty)
            {
                if (!tags.IsEmpty)
                {
                    tags[count] = trimmed.ToArray();
                }

                count++;
            }

            if (next < 0)
            {
                break;
            }

            cursor += next + 1;
        }

        return count;
    }

    /// <summary>Parses an ASCII <c>yyyy-MM-dd</c> span without going through a string allocation.</summary>
    /// <param name="value">UTF-8 candidate span.</param>
    /// <param name="parsed">The parsed date on success.</param>
    /// <returns>True when <paramref name="value"/> matches the format.</returns>
    private static bool TryParseDate(ReadOnlySpan<byte> value, out DateOnly parsed)
    {
        const int IsoDateLength = 10;
        if (value.Length != IsoDateLength)
        {
            parsed = default;
            return false;
        }

        Span<char> chars = stackalloc char[IsoDateLength];
        var written = Encoding.UTF8.GetChars(value, chars);
        return DateOnly.TryParseExact(
            chars[..written],
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out parsed);
    }

    /// <summary>Result of parsing.</summary>
    /// <param name="Title">Parsed title bytes (or empty).</param>
    /// <param name="Lead">Parsed lead bytes (or empty).</param>
    /// <param name="Description">Parsed description bytes (or empty).</param>
    /// <param name="Author">Parsed author bytes (or empty).</param>
    /// <param name="Published">Parsed publish date (or default).</param>
    /// <param name="Tags">Parsed tag list (possibly empty).</param>
    /// <param name="IsBlog">True when <c>IsBlog: true</c> was present.</param>
    /// <param name="BodyStartOffset">Byte offset within the original source where the markdown body starts.</param>
    [System.Diagnostics.DebuggerDisplay("FrontmatterResult: {ToString(),nq}")]
    public readonly record struct FrontmatterResult(
        byte[] Title,
        byte[] Lead,
        byte[] Description,
        byte[] Author,
        DateOnly Published,
        byte[][] Tags,
        bool IsBlog,
        int BodyStartOffset);

    /// <summary>Mutable accumulator bundle for frontmatter parse state.</summary>
    private record struct ParseState
    {
        /// <summary>Gets or sets the title accumulator.</summary>
        public byte[] Title { get; set; }

        /// <summary>Gets or sets the lead accumulator.</summary>
        public byte[] Lead { get; set; }

        /// <summary>Gets or sets the description accumulator.</summary>
        public byte[] Description { get; set; }

        /// <summary>Gets or sets the author accumulator.</summary>
        public byte[] Author { get; set; }

        /// <summary>Gets or sets the published-date accumulator.</summary>
        public DateOnly Published { get; set; }

        /// <summary>Gets or sets a value indicating whether <c>IsBlog: true</c> was seen.</summary>
        public bool IsBlog { get; set; }
    }
}
