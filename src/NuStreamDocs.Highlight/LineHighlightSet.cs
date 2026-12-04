// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Highlight;

/// <summary>Parses 1-based line numbers and <c>start-end</c> ranges from <c>hl_lines</c> and <c>{...}</c> fence attributes.</summary>
internal static class LineHighlightSet
{
    /// <summary>Maximum bitmap size needed for supported line numbers.</summary>
    internal const int MaxWordCount = ((MaxExpandedLine - 1) / BitsPerWord) + 1;

    /// <summary>Upper bound on expanded range spans to guard against pathological inputs.</summary>
    private const int MaxExpandedLine = 10_000;

    /// <summary>Number of line flags held in each word.</summary>
    private const int BitsPerWord = 64;

    /// <summary>Gets the storage needed to track lines that the emitter can reach.</summary>
    /// <param name="body">Code body before decoding the fence's HTML entities.</param>
    /// <param name="highlightSpec">Range list from the <c>hl_lines</c> attribute.</param>
    /// <param name="braceSpec">Range list from the brace attribute.</param>
    /// <returns>Number of words needed, or zero if no ranges were specified.</returns>
    internal static int GetRequiredWordCount(ReadOnlySpan<byte> body, ReadOnlySpan<byte> highlightSpec, ReadOnlySpan<byte> braceSpec)
    {
        if (highlightSpec.IsEmpty && braceSpec.IsEmpty)
        {
            return 0;
        }

        // Fence entity decoding preserves LF boundaries. Even an empty fence can emit one line.
        var lastIndex = body.Count((byte)'\n');
        return (lastIndex / BitsPerWord) + 1;
    }

    /// <summary>Initializes the union of highlights from both fence attributes.</summary>
    /// <param name="highlightSpec">Range list from the <c>hl_lines</c> attribute.</param>
    /// <param name="braceSpec">Range list from the brace attribute.</param>
    /// <param name="lines">Destination for the combined flags.</param>
    /// <returns>True if either spec contained a valid line number.</returns>
    internal static bool ParseSpecs(ReadOnlySpan<byte> highlightSpec, ReadOnlySpan<byte> braceSpec, Span<ulong> lines)
    {
        lines.Clear();
        var hasNamedRanges = ParseInto(highlightSpec, lines);
        var hasBraceRanges = ParseInto(braceSpec, lines);
        return hasNamedRanges || hasBraceRanges;
    }

    /// <summary>Parses space- or comma-separated line numbers and ranges from <paramref name="spec"/> into <paramref name="lines"/>.</summary>
    /// <param name="spec">UTF-8 range specification (for example <c>"2 4-6"</c> or <c>"1,3-5"</c>).</param>
    /// <param name="lines">Destination flags; existing highlights are preserved across calls.</param>
    /// <returns>True if the spec contained any valid line, even one outside the body.</returns>
    internal static bool ParseInto(ReadOnlySpan<byte> spec, Span<ulong> lines)
    {
        var found = false;
        var cursor = 0;
        while (cursor < spec.Length)
        {
            if (IsSeparator(spec[cursor]))
            {
                cursor++;
                continue;
            }

            var tokenStart = cursor;
            while (cursor < spec.Length && !IsSeparator(spec[cursor]))
            {
                cursor++;
            }

            found |= AddToken(spec[tokenStart..cursor], lines);
        }

        return found;
    }

    /// <summary>Checks whether a rendered line has a highlight flag.</summary>
    /// <param name="lines">Line flags.</param>
    /// <param name="lineNumber">One-based line offset in the fence.</param>
    /// <returns>True when the line is highlighted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Contains(ReadOnlySpan<ulong> lines, int lineNumber)
    {
        var index = (uint)(lineNumber - 1);
        var word = index / BitsPerWord;
        return word < (uint)lines.Length && (lines[(int)word] & (1UL << (int)(index % BitsPerWord))) != 0;
    }

    /// <summary>Parses a positive 1-based starting line number from a <c>linenums</c> fence value.</summary>
    /// <param name="value">UTF-8 value bytes (for example <c>"1"</c> or <c>"10"</c>).</param>
    /// <returns>Parsed positive start line, or <c>1</c> when non-numeric or non-positive.</returns>
    internal static int ParseStartLine(ReadOnlySpan<byte> value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed >= 1
            ? Math.Min(parsed, MaxExpandedLine)
            : 1;

    /// <summary>Checks whether <paramref name="b"/> separates range tokens.</summary>
    /// <param name="b">Candidate byte.</param>
    /// <returns><c>true</c> for spaces, tabs, or commas.</returns>
    private static bool IsSeparator(byte b) =>
        b is (byte)' ' or (byte)'\t' or (byte)',';

    /// <summary>Parses a single number or <c>start-end</c> token and records matching 1-based line numbers.</summary>
    /// <param name="token">Single range token.</param>
    /// <param name="lines">Destination line flags.</param>
    /// <returns>True when the token is valid, even if its lines are not rendered.</returns>
    private static bool AddToken(ReadOnlySpan<byte> token, Span<ulong> lines)
    {
        var dash = token.IndexOf((byte)'-');
        if (dash < 0)
        {
            if (!TryParseLineNumber(token, out var single))
            {
                return false;
            }

            AddRange(lines, single, single);
            return true;
        }

        if (!TryParseLineNumber(token[..dash], out var start)
            || !TryParseLineNumber(token[(dash + 1)..], out var end)
            || end < start)
        {
            return false;
        }

        AddRange(lines, start, end);
        return true;
    }

    /// <summary>Marks the intersection of a valid range with the stored flags.</summary>
    /// <param name="lines">Destination line flags.</param>
    /// <param name="start">First highlighted line, one-based.</param>
    /// <param name="end">Last highlighted line, inclusive.</param>
    private static void AddRange(Span<ulong> lines, int start, int end)
    {
        var firstIndex = start - 1;
        var firstWord = firstIndex / BitsPerWord;
        if (firstWord >= lines.Length)
        {
            return;
        }

        var lastIndex = Math.Min(end, lines.Length * BitsPerWord) - 1;
        var lastWord = lastIndex / BitsPerWord;
        var fromStart = ulong.MaxValue << (firstIndex % BitsPerWord);
        var throughEnd = ulong.MaxValue >> (BitsPerWord - 1 - (lastIndex % BitsPerWord));
        if (firstWord == lastWord)
        {
            lines[firstWord] |= fromStart & throughEnd;
            return;
        }

        lines[firstWord] |= fromStart;
        lines[(firstWord + 1)..lastWord].Fill(ulong.MaxValue);
        lines[lastWord] |= throughEnd;
    }

    /// <summary>Parses a bounded 1-based line number.</summary>
    /// <param name="bytes">ASCII digit span.</param>
    /// <param name="lineNumber">Parsed line number.</param>
    /// <returns><c>true</c> when within <c>1..MaxExpandedLine</c>.</returns>
    private static bool TryParseLineNumber(ReadOnlySpan<byte> bytes, out int lineNumber)
    {
        if (int.TryParse(bytes, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            && value is >= 1 and <= MaxExpandedLine)
        {
            lineNumber = value;
            return true;
        }

        lineNumber = 0;
        return false;
    }
}
