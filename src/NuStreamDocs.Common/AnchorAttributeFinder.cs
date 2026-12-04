// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Common;

/// <summary>Locates a quoted attribute by name within a tag-body span (case-insensitive, whitespace tolerant around <c>=</c>).</summary>
public static class AnchorAttributeFinder
{
    /// <summary>Locates the first occurrence of the named quoted attribute in <paramref name="attrs"/>.</summary>
    /// <param name="attrs">Tag body span (between <c>&lt;a</c> and the closing <c>&gt;</c>).</param>
    /// <param name="name">Lowercase ASCII attribute name to match.</param>
    /// <returns>Range of the matched attribute, or <see cref="NamedAttribute.None"/> when no match exists.</returns>
    public static NamedAttribute Find(ReadOnlySpan<byte> attrs, ReadOnlySpan<byte> name)
    {
        for (var p = 0; p < attrs.Length; p++)
        {
            var current = attrs[p];
            if (current is (byte)'"' or (byte)'\'')
            {
                var end = attrs[(p + 1)..].IndexOf(current);
                if (end < 0)
                {
                    return NamedAttribute.None;
                }

                p += end + 1;
                continue;
            }

            var match = TryMatchAt(attrs, p, name);
            if (match.Found)
            {
                return match;
            }
        }

        return NamedAttribute.None;
    }

    /// <summary>Tries to match the named attribute starting exactly at <paramref name="p"/>.</summary>
    /// <param name="attrs">Tag body span.</param>
    /// <param name="p">Candidate offset.</param>
    /// <param name="name">Lowercase attribute name.</param>
    /// <returns>The match, or <see cref="NamedAttribute.None"/>.</returns>
    private static NamedAttribute TryMatchAt(ReadOnlySpan<byte> attrs, int p, ReadOnlySpan<byte> name)
    {
        var startsAttribute = p is 0 || IsAttributeWhitespace(attrs[p - 1]);
        if (!startsAttribute || !AsciiByteHelpers.StartsWithIgnoreAsciiCase(attrs, p, name))
        {
            return NamedAttribute.None;
        }

        var afterWs = SkipAttributeWhitespace(attrs, p + name.Length);
        if (afterWs >= attrs.Length || attrs[afterWs] is not (byte)'=')
        {
            return NamedAttribute.None;
        }

        var afterEq = SkipAttributeWhitespace(attrs, afterWs + 1);
        if (afterEq >= attrs.Length || attrs[afterEq] is not ((byte)'"' or (byte)'\''))
        {
            return NamedAttribute.None;
        }

        var quote = attrs[afterEq];
        var valStart = afterEq + 1;
        var endQuoteRel = attrs[valStart..].IndexOf(quote);
        return endQuoteRel < 0 ? NamedAttribute.None : new(p, valStart, valStart + endQuoteRel);
    }

    /// <summary>Finds the next non-whitespace byte in an HTML tag.</summary>
    /// <param name="attrs">Tag body.</param>
    /// <param name="position">First byte to check.</param>
    /// <returns>The next content position or the end of the tag body.</returns>
    private static int SkipAttributeWhitespace(ReadOnlySpan<byte> attrs, int position)
    {
        while (position < attrs.Length && IsAttributeWhitespace(attrs[position]))
        {
            position++;
        }

        return position;
    }

    /// <summary>Checks for HTML attribute whitespace, including form feed.</summary>
    /// <param name="value">Byte to check.</param>
    /// <returns>True when the byte separates attributes or pads an equals sign.</returns>
    private static bool IsAttributeWhitespace(byte value) =>
        value is (byte)'\f' || AsciiByteHelpers.IsAsciiWhitespace(value);
}
