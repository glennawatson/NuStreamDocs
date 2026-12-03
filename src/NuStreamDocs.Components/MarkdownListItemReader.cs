// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Reads one-line <c>- item</c> or <c>* item</c> list entries.</summary>
internal static class MarkdownListItemReader
{
    /// <summary>Length of the list marker and the space after it.</summary>
    private const int MarkerLength = 2;

    /// <summary>Reads the next list item at or after <paramref name="cursor"/>, skipping lines that are not items.</summary>
    /// <param name="lines">UTF-8 lines.</param>
    /// <param name="cursor">Read position; moved past the item's line.</param>
    /// <param name="item">Item text after the marker, trimmed.</param>
    /// <returns>True when an item was read.</returns>
    internal static bool TryReadNext(ReadOnlySpan<byte> lines, ref int cursor, out ReadOnlySpan<byte> item)
    {
        while (cursor < lines.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(lines, cursor);
            var line = AsciiByteHelpers.TrimAsciiWhitespace(lines[cursor..lineEnd]);
            cursor = lineEnd;
            if (line is not [(byte)'-' or (byte)'*', (byte)' ', ..])
            {
                continue;
            }

            item = AsciiByteHelpers.TrimAsciiWhitespace(line[MarkerLength..]);
            return true;
        }

        item = default;
        return false;
    }
}
