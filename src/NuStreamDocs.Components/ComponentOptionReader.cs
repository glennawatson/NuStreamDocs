// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Reads <c>key: value</c> options and <c>key:</c> lists from a block's indented option lines.</summary>
internal static class ComponentOptionReader
{
    /// <summary>Returns the value of <paramref name="key"/> with surrounding quotes removed, or an empty span.</summary>
    /// <param name="options">Option lines.</param>
    /// <param name="key">Option name.</param>
    /// <returns>The value.</returns>
    internal static ReadOnlySpan<byte> GetValue(ReadOnlySpan<byte> options, ReadOnlySpan<byte> key) =>
        TryFindKey(options, key, out var value, out _) ? Unquote(value) : default;

    /// <summary>Returns the <c>- item</c> lines listed under <c>key:</c>, or an empty span.</summary>
    /// <param name="options">Option lines.</param>
    /// <param name="key">Option name.</param>
    /// <returns>The list lines.</returns>
    internal static ReadOnlySpan<byte> GetList(ReadOnlySpan<byte> options, ReadOnlySpan<byte> key)
    {
        if (!TryFindKey(options, key, out var value, out var listStart) || value is [_, ..])
        {
            return default;
        }

        var p = listStart;
        while (p < options.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(options, p);
            if (AsciiByteHelpers.TrimAsciiWhitespace(options[p..lineEnd]) is not [(byte)'-', ..])
            {
                break;
            }

            p = lineEnd;
        }

        return options[listStart..p];
    }

    /// <summary>Removes one pair of matching single or double quotes.</summary>
    /// <param name="value">Option value.</param>
    /// <returns>The unquoted value.</returns>
    internal static ReadOnlySpan<byte> Unquote(ReadOnlySpan<byte> value) =>
        value is [(byte)'"', .., (byte)'"'] or [(byte)'\'', .., (byte)'\''] && value.Length > 1 ? value[1..^1] : value;

    /// <summary>Finds the line <c>key: value</c>.</summary>
    /// <param name="options">Option lines.</param>
    /// <param name="key">Option name.</param>
    /// <param name="value">Trimmed text after the colon.</param>
    /// <param name="nextLine">Offset of the line after the key.</param>
    /// <returns>True when the key is present.</returns>
    private static bool TryFindKey(ReadOnlySpan<byte> options, ReadOnlySpan<byte> key, out ReadOnlySpan<byte> value, out int nextLine)
    {
        var p = 0;
        while (p < options.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(options, p);
            var line = AsciiByteHelpers.TrimAsciiWhitespace(options[p..lineEnd]);
            if (line.Length > key.Length && line.StartsWith(key) && line[key.Length] is (byte)':')
            {
                value = AsciiByteHelpers.TrimAsciiWhitespace(line[(key.Length + 1)..]);
                nextLine = lineEnd;
                return true;
            }

            p = lineEnd;
        }

        value = default;
        nextLine = 0;
        return false;
    }
}
