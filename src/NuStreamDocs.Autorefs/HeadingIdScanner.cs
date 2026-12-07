// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Autorefs;

/// <summary>Scans rendered HTML for heading and anchor <c>id="..."</c> attributes and publishes them to an <see cref="AutorefsRegistry"/>.</summary>
public static class HeadingIdScanner
{
    /// <summary>Scans <paramref name="html"/> and registers every heading ID it finds.</summary>
    /// <param name="html">UTF-8 rendered HTML bytes.</param>
    /// <param name="pageUrlBytes">UTF-8 page URL bytes; the array reference is stored directly and must not be mutated after the call.</param>
    /// <param name="registry">Registry to publish into.</param>
    /// <exception cref="ArgumentException">Thrown when <c>pageUrlBytes.Length is 0</c>.</exception>
    public static void ScanAndRegister(ReadOnlySpan<byte> html, byte[] pageUrlBytes, AutorefsRegistry registry)
    {
        if (pageUrlBytes.Length is 0)
        {
            throw new ArgumentException("Page URL must be non-empty.", nameof(pageUrlBytes));
        }

        var firstId = html.IndexOf("id="u8);
        if (firstId < 0)
        {
            return;
        }

        if (CanRestartAtClosingAngles(html))
        {
            ScanIdCandidates(html, firstId, pageUrlBytes, registry);
            return;
        }

        var cursor = 0;
        while (Utf8HtmlScanner.TryReadNextTag(html, ref cursor, out var tagStart, out var tagEnd))
        {
            RegisterIdAttribute(html[tagStart..tagEnd], pageUrlBytes, registry);
        }
    }

    /// <summary>Checks that every closing angle can be used as a markup boundary.</summary>
    /// <param name="html">Rendered page bytes.</param>
    /// <returns>False if declarations, text-only elements or quoted markup require a continuous tag walk.</returns>
    private static bool CanRestartAtClosingAngles(ReadOnlySpan<byte> html)
    {
        if (ContainsOpaqueMarkup(html))
        {
            return false;
        }

        var cursor = 0;
        while (cursor < html.Length)
        {
            var opening = html[cursor..].IndexOfAny((byte)'"', (byte)'\'');
            if (opening < 0)
            {
                break;
            }

            opening += cursor;
            var quote = html[opening];
            var afterOpening = opening + 1;
            var next = html[afterOpening..].IndexOfAny(quote, (byte)'<', (byte)'>');
            if (next < 0)
            {
                break;
            }

            cursor = afterOpening + next + 1;
            if (html[cursor - 1] == quote)
            {
                continue;
            }

            // An apostrophe in prose does not start a quoted attribute. All earlier
            // angle brackets have already been shown to lie outside attribute values.
            var previous = html[..opening].LastIndexOfAny((byte)'<', (byte)'>');
            if (previous >= 0 && html[previous] == (byte)'<')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks for elements and declarations that can contain literal angle brackets.</summary>
    /// <param name="html">Rendered page bytes.</param>
    /// <returns>True when closing angles alone cannot delimit tags.</returns>
    private static bool ContainsOpaqueMarkup(ReadOnlySpan<byte> html) =>
        html.IndexOf("<!"u8) >= 0 || html.IndexOf("<?"u8) >= 0
        || ContainsTextOnlyTag(html, "<s"u8) || ContainsTextOnlyTag(html, "<S"u8)
        || ContainsTextOnlyTag(html, "<t"u8) || ContainsTextOnlyTag(html, "<T"u8);

    /// <summary>Checks tag names at matching prefixes without parsing ordinary formatting tags.</summary>
    /// <param name="html">Rendered page bytes.</param>
    /// <param name="prefix">Opening angle bracket and first letter of a possible text-only element.</param>
    /// <returns>True if the shared scanner treats a matching element as literal content.</returns>
    private static bool ContainsTextOnlyTag(ReadOnlySpan<byte> html, ReadOnlySpan<byte> prefix)
    {
        var match = html.IndexOf(prefix);
        while (match >= 0)
        {
            html = html[(match + 1)..];
            if (Utf8HtmlScanner.IsTextOnlyElement(Utf8HtmlScanner.ReadTagName(html)))
            {
                return true;
            }

            match = html.IndexOf(prefix);
        }

        return false;
    }

    /// <summary>Inspects only fragments containing a potential ID when closing angles are known markup boundaries.</summary>
    /// <param name="html">Rendered page bytes.</param>
    /// <param name="candidate">First candidate ID attribute offset.</param>
    /// <param name="pageUrlBytes">Page that owns each target.</param>
    /// <param name="registry">Destination for reference IDs.</param>
    private static void ScanIdCandidates(ReadOnlySpan<byte> html, int candidate, byte[] pageUrlBytes, AutorefsRegistry registry)
    {
        while (candidate >= 0)
        {
            var closing = html[candidate..].IndexOf((byte)'>');
            if (closing < 0)
            {
                return;
            }

            var end = candidate + closing;
            var start = html[..end].LastIndexOfAny((byte)'<', (byte)'>');
            if (start >= 0 && html[start] == (byte)'<')
            {
                RegisterIdAttribute(html[start..(end + 1)], pageUrlBytes, registry);
            }

            html = html[(end + 1)..];
            candidate = html.IndexOf("id="u8);
        }
    }

    /// <summary>Looks up the <c>id</c> attribute on <paramref name="openTag"/> and registers it when present.</summary>
    /// <param name="openTag">Bytes from <c>&lt;</c> through <c>&gt;</c> inclusive.</param>
    /// <param name="pageUrlBytes">Per-page URL byte array.</param>
    /// <param name="registry">Registry to publish into.</param>
    private static void RegisterIdAttribute(ReadOnlySpan<byte> openTag, byte[] pageUrlBytes, AutorefsRegistry registry)
    {
        var anchor = openTag[1] is (byte)'a' or (byte)'A'
            && (openTag[2] is (byte)'>' or (byte)'/' || AsciiByteHelpers.IsAsciiWhitespace(openTag[2]));
        if (!anchor && Utf8HtmlScanner.GetHeadingLevel(openTag) == 0)
        {
            return;
        }

        var (idLocalStart, idLength) = Utf8HtmlScanner.FindAttributeValue(openTag, "id"u8);
        if (idLength <= 0)
        {
            return;
        }

        var idSpan = openTag.Slice(idLocalStart, idLength);
        registry.Register(idSpan, pageUrlBytes, idSpan);
    }
}
