// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;
using NuStreamDocs.Markdown.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.ReadingTime;

/// <summary>Counts the words in a Markdown source, ignoring frontmatter and fenced code blocks.</summary>
internal static class WordCounter
{
    /// <summary>Counts the readable words in <paramref name="source"/>.</summary>
    /// <param name="source">UTF-8 Markdown bytes, optionally starting with frontmatter.</param>
    /// <returns>The number of words.</returns>
    internal static int Count(ReadOnlySpan<byte> source)
    {
        var cursor = YamlByteScanner.TryFindFrontmatter(source, out _, out var bodyStart) ? bodyStart : 0;
        var words = 0;
        while (cursor < source.Length)
        {
            if (MarkdownCodeScanner.TryConsumeFence(source, cursor, out var fenceEnd))
            {
                cursor = fenceEnd;
                continue;
            }

            var lineEnd = Utf8LineSpan.LfLineEnd(source, cursor);
            words += CountLine(source[cursor..lineEnd]);
            cursor = lineEnd;
        }

        return words;
    }

    /// <summary>Counts whitespace-separated tokens on one line that contain a letter, digit or non-ASCII byte.</summary>
    /// <param name="line">UTF-8 line bytes.</param>
    /// <returns>The number of words on the line.</returns>
    private static int CountLine(ReadOnlySpan<byte> line)
    {
        var words = 0;
        var tokenCounted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var b = line[i];
            if (AsciiByteHelpers.IsAsciiWhitespace(b))
            {
                tokenCounted = false;
                continue;
            }

            if (tokenCounted || !(b >= 0x80 || char.IsAsciiLetterOrDigit((char)b)))
            {
                continue;
            }

            tokenCounted = true;
            words++;
        }

        return words;
    }
}
