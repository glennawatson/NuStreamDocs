// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Components;

/// <summary>Splits item text of the form <c>label **value**{ attrs } rest</c>.</summary>
internal static class ComponentValueParser
{
    /// <summary>Gets the bold marker around a value.</summary>
    private static ReadOnlySpan<byte> Bold => "**"u8;

    /// <summary>Splits <paramref name="text"/> around its first <c>**value**</c>.</summary>
    /// <param name="text">Item text.</param>
    /// <param name="label">Text before the value, trimmed; all of <paramref name="text"/> when there is no value.</param>
    /// <param name="value">Text between the bold markers, or empty.</param>
    /// <param name="valueAttributes">Attribute list touching the closing marker, or empty.</param>
    /// <param name="rest">Text after the value and its attributes, trimmed.</param>
    /// <returns>True when a value was found.</returns>
    internal static bool TrySplit(
        ReadOnlySpan<byte> text,
        out ReadOnlySpan<byte> label,
        out ReadOnlySpan<byte> value,
        out ReadOnlySpan<byte> valueAttributes,
        out ReadOnlySpan<byte> rest)
    {
        label = text;
        value = default;
        valueAttributes = default;
        rest = default;
        var open = text.IndexOf(Bold);
        var afterOpen = open < 0 ? -1 : open + Bold.Length;
        var close = afterOpen < 0 ? -1 : text[afterOpen..].IndexOf(Bold);
        if (close < 0)
        {
            return false;
        }

        label = AsciiByteHelpers.TrimAsciiWhitespace(text[..open]);
        value = text.Slice(afterOpen, close);
        var after = text[(afterOpen + close + Bold.Length)..];
        if (after is [(byte)'{', ..] && after.IndexOf((byte)'}') is var brace and > 0)
        {
            valueAttributes = after[1..brace];
            after = after[(brace + 1)..];
        }

        rest = AsciiByteHelpers.TrimAsciiWhitespace(after);
        return true;
    }
}
