// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace NuStreamDocs.Highlight;

/// <summary>
/// Parses the per-block fence-info string the markdown emitter passes
/// through as <c>data-info</c>. Recognizes the mkdocs-material /
/// pymdownx-superfences shape — space-separated <c>key="value"</c>
/// pairs (quoted) or bare <c>key=value</c> tokens.
/// </summary>
internal static class FenceAttrParser
{
    /// <summary>Combined byte length of an opening and closing quote pair.</summary>
    private const int QuotePairStep = 2;

    /// <summary>Bytes that may start a recognized attribute or a quoted value.</summary>
    private static readonly SearchValues<byte> AttrStarts = SearchValues.Create("htl\"'"u8);

    /// <summary>Tries to find a <c>title</c> attribute value in <paramref name="info"/>.</summary>
    /// <param name="info">UTF-8 fence-info bytes (already HTML-decoded by the caller).</param>
    /// <param name="value">Resolved title value bytes on success.</param>
    /// <returns>True when a title attribute was located.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetTitle(ReadOnlySpan<byte> info, out ReadOnlySpan<byte> value) =>
        TryGet(info, "title="u8, out value);

    /// <summary>Tries to find a <c>linenums</c> attribute value (the start line number, e.g. <c>"1"</c>).</summary>
    /// <param name="info">UTF-8 fence-info bytes.</param>
    /// <param name="value">Resolved value bytes on success.</param>
    /// <returns>True when found.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetLineNums(ReadOnlySpan<byte> info, out ReadOnlySpan<byte> value) =>
        TryGet(info, "linenums="u8, out value);

    /// <summary>Tries to find a <c>hl_lines</c> attribute value (e.g. <c>"2 4-6"</c>).</summary>
    /// <param name="info">UTF-8 fence-info bytes.</param>
    /// <param name="value">Resolved value bytes on success.</param>
    /// <returns>True when found.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetHighlightLines(ReadOnlySpan<byte> info, out ReadOnlySpan<byte> value) =>
        TryGet(info, "hl_lines="u8, out value);

    /// <summary>Tries to find a brace-enclosed highlight range token such as <c>{2,4-6}</c> outside quoted attribute values.</summary>
    /// <param name="info">UTF-8 fence-info bytes.</param>
    /// <param name="value">Inner range specification bytes on success.</param>
    /// <returns>True when a non-empty unquoted <c>{...}</c> block is present.</returns>
    internal static bool TryGetBraceHighlightLines(ReadOnlySpan<byte> info, out ReadOnlySpan<byte> value)
    {
        var cursor = 0;
        while (cursor < info.Length)
        {
            var current = info[cursor];
            if (current is (byte)'"' or (byte)'\'')
            {
                var closeQuote = info[(cursor + 1)..].IndexOf(current);
                if (closeQuote < 0)
                {
                    break;
                }

                cursor += closeQuote + QuotePairStep;
                continue;
            }

            if (current == (byte)'{')
            {
                var closeBrace = info[(cursor + 1)..].IndexOf((byte)'}');
                if (closeBrace > 0)
                {
                    value = info.Slice(cursor + 1, closeBrace);
                    return true;
                }
            }

            cursor++;
        }

        value = default;
        return false;
    }

    /// <summary>Generic <c>key=...</c> lookup against <paramref name="info"/>.</summary>
    /// <param name="info">UTF-8 fence-info bytes.</param>
    /// <param name="key">Attribute name followed by an equals sign.</param>
    /// <param name="value">Resolved value bytes on success.</param>
    /// <returns>True when the attribute was found.</returns>
    private static bool TryGet(ReadOnlySpan<byte> info, ReadOnlySpan<byte> key, out ReadOnlySpan<byte> value)
    {
        value = default;
        var p = 0;
        while (p < info.Length)
        {
            // Fast first-letter filter — most fence-info bytes aren't a key prefix.
            var rel = info[p..].IndexOfAny(AttrStarts);
            if (rel < 0)
            {
                return false;
            }

            var start = p + rel;
            var candidate = info[start];
            if (candidate is (byte)'"' or (byte)'\'' && start > 0 && info[start - 1] is (byte)'=')
            {
                var close = info[(start + 1)..].IndexOf(candidate);
                if (close < 0)
                {
                    return false;
                }

                p = start + close + QuotePairStep;
                continue;
            }

            if (TryReadAttribute(info, start, key, out value))
            {
                return true;
            }

            p = start + 1;
        }

        return false;
    }

    /// <summary>Tries to read a single <c>key=value</c> attribute starting at <paramref name="start"/>.</summary>
    /// <param name="info">Source bytes.</param>
    /// <param name="start">Candidate offset.</param>
    /// <param name="key">Expected attribute name followed by an equals sign.</param>
    /// <param name="value">Captured value on success.</param>
    /// <returns>True on a successful key match.</returns>
    private static bool TryReadAttribute(
        ReadOnlySpan<byte> info,
        int start,
        ReadOnlySpan<byte> key,
        out ReadOnlySpan<byte> value)
    {
        value = default;
        if (start > 0 && info[start - 1] is not (byte)' ' and not (byte)'\t')
        {
            return false;
        }

        var attr = info[start..];
        if (attr.Length <= key.Length || !attr.StartsWith(key))
        {
            return false;
        }

        var remaining = attr[key.Length..];
        var first = remaining[0];
        if (first is (byte)'"' or (byte)'\'')
        {
            var end = remaining[1..].IndexOf(first);
            if (end < 0)
            {
                return false;
            }

            value = remaining.Slice(1, end);
            return true;
        }

        var separator = remaining.IndexOfAny(TokenMatchers.AsciiInlineWhitespace);
        value = separator < 0 ? remaining : remaining[..separator];
        return true;
    }
}
