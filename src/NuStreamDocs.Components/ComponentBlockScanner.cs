// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.Components;

/// <summary>Finds <c>/// name | argument</c> blocks, closed by a line with the same number of slashes.</summary>
/// <remarks>
/// The syntax follows pymdownx.blocks: a block nested inside another uses fewer slashes than its parent, so
/// <c>//// cards</c> can hold several <c>/// card</c> blocks.
/// </remarks>
internal static class ComponentBlockScanner
{
    /// <summary>The fewest slashes that open a block.</summary>
    private const int MinimumFence = 3;

    /// <summary>Indent that marks an option line under the opener.</summary>
    private const int OptionIndent = 4;

    /// <summary>Tries to read a block whose opener line starts at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="offset">Line-start offset.</param>
    /// <param name="block">The block on success.</param>
    /// <returns>True when a complete block starts at <paramref name="offset"/>.</returns>
    internal static bool TryRead(ReadOnlySpan<byte> source, int offset, out ComponentBlock block)
    {
        block = default;
        var fence = CountSlashes(source, offset);
        var headerEnd = Utf8LineSpan.LfLineEnd(source, offset);
        if (fence < MinimumFence || !TryParseHeader(source[(offset + fence)..headerEnd], out var name, out var argument))
        {
            return false;
        }

        var optionsEnd = ConsumeOptions(source, headerEnd);
        if (!TryFindCloser(source, optionsEnd, fence, out var closerStart, out var end))
        {
            return false;
        }

        block = new(name, argument, source[headerEnd..optionsEnd], source[optionsEnd..closerStart], end);
        return true;
    }

    /// <summary>Returns true when <paramref name="source"/> may contain a block opener.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <returns>True when a three-slash run is present.</returns>
    internal static bool MayContainBlocks(ReadOnlySpan<byte> source) => source.IndexOf("///"u8) >= 0;

    /// <summary>Counts the slashes at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="offset">Line-start offset.</param>
    /// <returns>The run length.</returns>
    private static int CountSlashes(ReadOnlySpan<byte> source, int offset)
    {
        var rest = source[offset..];
        var run = rest.IndexOfAnyExcept((byte)'/');
        return run < 0 ? rest.Length : run;
    }

    /// <summary>Parses <c> name | argument</c> after the slashes.</summary>
    /// <param name="header">Opener line after the slashes.</param>
    /// <param name="name">Component name.</param>
    /// <param name="argument">Argument, or empty.</param>
    /// <returns>True when the line names a component.</returns>
    private static bool TryParseHeader(ReadOnlySpan<byte> header, out ReadOnlySpan<byte> name, out ReadOnlySpan<byte> argument)
    {
        argument = default;
        var trimmed = AsciiByteHelpers.TrimAsciiWhitespace(header);
        var bar = trimmed.IndexOf((byte)'|');
        name = AsciiByteHelpers.TrimAsciiWhitespace(bar < 0 ? trimmed : trimmed[..bar]);
        if (bar >= 0)
        {
            argument = AsciiByteHelpers.TrimAsciiWhitespace(trimmed[(bar + 1)..]);
        }

        return header is [(byte)' ', ..] && name is [_, ..] && IsName(name);
    }

    /// <summary>Returns true when <paramref name="name"/> holds only lower-case letters and dashes.</summary>
    /// <param name="name">Candidate name.</param>
    /// <returns>True for a valid component name.</returns>
    private static bool IsName(ReadOnlySpan<byte> name)
    {
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] is not ((>= (byte)'a' and <= (byte)'z') or (byte)'-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Consumes the indented option lines straight after the opener.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="offset">Offset just past the opener line.</param>
    /// <returns>Offset just past the last option line.</returns>
    private static int ConsumeOptions(ReadOnlySpan<byte> source, int offset)
    {
        var p = offset;
        while (p < source.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(source, p);
            var line = source[p..lineEnd];
            if (AsciiByteHelpers.IsAllAsciiWhitespace(line) || !IsIndented(line))
            {
                break;
            }

            p = lineEnd;
        }

        return p;
    }

    /// <summary>Returns true when <paramref name="line"/> starts with a tab or at least four spaces.</summary>
    /// <param name="line">One nonempty line.</param>
    /// <returns>True for an option line.</returns>
    private static bool IsIndented(ReadOnlySpan<byte> line)
    {
        if (line[0] is (byte)'\t')
        {
            return true;
        }

        var spaces = line.IndexOfAnyExcept((byte)' ');
        return spaces >= OptionIndent;
    }

    /// <summary>Finds the closing line of exactly <paramref name="fence"/> slashes, skipping fenced code.</summary>
    /// <param name="source">UTF-8 Markdown.</param>
    /// <param name="offset">Offset where the body starts.</param>
    /// <param name="fence">Slash count of the opener.</param>
    /// <param name="closerStart">Offset of the closing line.</param>
    /// <param name="end">Offset just past the closing line.</param>
    /// <returns>True when the block is closed.</returns>
    private static bool TryFindCloser(ReadOnlySpan<byte> source, int offset, int fence, out int closerStart, out int end)
    {
        var p = offset;
        while (p < source.Length)
        {
            if (MarkdownCodeScanner.TryConsumeFence(source, p, out var fenceEnd))
            {
                p = fenceEnd;
                continue;
            }

            var lineEnd = Utf8LineSpan.LfLineEnd(source, p);
            if (IsCloser(source[p..lineEnd], fence))
            {
                closerStart = p;
                end = lineEnd;
                return true;
            }

            p = lineEnd;
        }

        closerStart = 0;
        end = 0;
        return false;
    }

    /// <summary>Returns true when <paramref name="line"/> is exactly <paramref name="fence"/> slashes.</summary>
    /// <param name="line">One line.</param>
    /// <param name="fence">Slash count of the opener.</param>
    /// <returns>True for the matching closer.</returns>
    private static bool IsCloser(ReadOnlySpan<byte> line, int fence)
    {
        var trimmed = AsciiByteHelpers.TrimAsciiWhitespace(line);
        return trimmed.Length == fence && line is [(byte)'/', ..] && trimmed.IndexOfAnyExcept((byte)'/') < 0;
    }
}
