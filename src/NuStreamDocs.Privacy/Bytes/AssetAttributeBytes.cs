// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Privacy.Bytes;

/// <summary>Rewrites or audits <c>src=</c> attributes, and the <c>href=</c> of resource-loading <c>&lt;link&gt;</c> elements, whose value is an absolute http(s) URL.</summary>
internal static class AssetAttributeBytes
{
    /// <summary>Bytes that may start a <c>src</c> or <c>href</c> attribute name (case-insensitive).</summary>
    private static readonly SearchValues<byte> AttrStart = SearchValues.Create("sShH"u8);

    /// <summary>Bytes that terminate a URL value scan (whitespace + reserved structural bytes).</summary>
    private static readonly SearchValues<byte> UrlTerminators = SearchValues.Create(" \t\r\n>\"'"u8);

    /// <summary>The <c>rel</c> tokens whose <c>&lt;link href&gt;</c> loads a resource into the page.</summary>
    private static readonly byte[][] AssetRelTokens =
    [
        [.. "stylesheet"u8],
        [.. "icon"u8],
        [.. "apple-touch-icon"u8],
        [.. "mask-icon"u8],
        [.. "preload"u8],
        [.. "modulepreload"u8],
        [.. "manifest"u8],
    ];

    /// <summary>Gets the lowercase <c>link</c> element name.</summary>
    private static ReadOnlySpan<byte> LinkElement => "link"u8;

    /// <summary>Gets the lowercase <c>rel</c> attribute name.</summary>
    private static ReadOnlySpan<byte> Rel => "rel"u8;

    /// <summary>Gets the lowercase <c>src</c> attribute name.</summary>
    private static ReadOnlySpan<byte> Src => "src"u8;

    /// <summary>Gets the lowercase <c>href</c> attribute name.</summary>
    private static ReadOnlySpan<byte> Href => "href"u8;

    /// <summary>Gets the lowercase <c>http://</c> scheme.</summary>
    private static ReadOnlySpan<byte> HttpScheme => "http://"u8;

    /// <summary>Gets the lowercase <c>https://</c> scheme.</summary>
    private static ReadOnlySpan<byte> HttpsScheme => "https://"u8;

    /// <summary>Walks <paramref name="html"/>, copying through verbatim, but rewriting every <c>src</c>/<c>href</c> URL the registry localizes.</summary>
    /// <param name="html">UTF-8 page HTML.</param>
    /// <param name="ctx">URL-rewrite context (filter + registry).</param>
    /// <param name="sink">UTF-8 sink the rewritten output lands in.</param>
    /// <returns>True when at least one URL was rewritten; false when the input passed through unchanged.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool RewriteInto(ReadOnlySpan<byte> html, in UrlRewriteContext ctx, IBufferWriter<byte> sink) =>
        UrlScanLoop.Run(html, AttrStart, sink, ctx, TryRewriteAt);

    /// <summary>Walks <paramref name="html"/> in audit mode, recording matched URLs in <paramref name="audit"/> without modifying the page.</summary>
    /// <param name="html">UTF-8 page HTML.</param>
    /// <param name="audit">Audit collector.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void AuditInto(ReadOnlySpan<byte> html, UrlAuditContext audit) =>
        UrlScanLoop.RunAudit(html, AttrStart, audit, TryAuditAt);

    /// <summary>Attempts to rewrite an asset-attribute URL at <paramref name="p"/>; emits prefix + rewritten URL into <paramref name="sink"/> when localized.</summary>
    /// <param name="html">UTF-8 source.</param>
    /// <param name="p">Candidate offset.</param>
    /// <param name="ctx">URL-rewrite context.</param>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="lastEmit">Offset up to which the source has been emitted.</param>
    /// <param name="advanceTo">Offset to resume scanning from.</param>
    /// <returns>True when a URL was rewritten.</returns>
    internal static bool TryRewriteAt(
        ReadOnlySpan<byte> html,
        int p,
        in UrlRewriteContext ctx,
        IBufferWriter<byte> sink,
        ref int lastEmit,
        out int advanceTo)
    {
        if (!TryMatchHeader(html, p, out var urlStart, out var urlEnd, out var quote, out var isHref))
        {
            advanceTo = p + 1;
            return false;
        }

        // Canonical / OpenGraph / Twitter URLs point AT the canonical site by design — never localize.
        // An href elsewhere (an <a> link, a rel="alternate" feed) is a page to visit, not an asset to download.
        if ((isHref && !IsResourceLinkHref(html, p)) || IsCanonicalOrSocialMetadataContext(html, p))
        {
            advanceTo = urlEnd;
            return false;
        }

        var urlBytes = html[urlStart..urlEnd];
        if (!ctx.Filter.ShouldLocalize(urlBytes))
        {
            advanceTo = urlEnd;
            return false;
        }

        var localBytes = ctx.Registry.GetOrAdd(urlBytes);
        sink.Write(html[lastEmit..urlStart]);
        var dst = sink.GetSpan(1);
        dst[0] = (byte)'/';
        sink.Advance(1);
        sink.Write(localBytes);
        lastEmit = urlEnd;
        advanceTo = urlEnd;
        _ = quote;
        return true;
    }

    /// <summary>Audit-mode counterpart of <see cref="TryRewriteAt"/> — records the URL when the filter accepts it.</summary>
    /// <param name="html">UTF-8 source.</param>
    /// <param name="p">Candidate offset.</param>
    /// <param name="audit">Audit collector.</param>
    /// <param name="advanceTo">Offset to resume scanning from.</param>
    /// <returns>True when a URL was recorded (always advances scan past the URL).</returns>
    private static bool TryAuditAt(ReadOnlySpan<byte> html, int p, UrlAuditContext audit, out int advanceTo)
    {
        if (!TryMatchHeader(html, p, out var urlStart, out var urlEnd, out _, out var isHref))
        {
            advanceTo = p + 1;
            return false;
        }

        if ((isHref && !IsResourceLinkHref(html, p)) || IsCanonicalOrSocialMetadataContext(html, p))
        {
            advanceTo = urlEnd;
            return true;
        }

        var urlBytes = html[urlStart..urlEnd];
        if (audit.Filter.ShouldLocalize(urlBytes))
        {
            _ = audit.Set.TryAdd(urlBytes.ToArray(), 0);
        }

        advanceTo = urlEnd;
        return true;
    }

    /// <summary>True when the candidate URL sits inside a canonical / OpenGraph / Twitter URL tag (<c>&lt;link rel="canonical"&gt;</c>, <c>og:url</c>, <c>twitter:url</c>).</summary>
    /// <param name="html">UTF-8 source.</param>
    /// <param name="attrOffset">Offset of the candidate attribute name byte.</param>
    /// <returns>True when the URL should be left untouched by the rewriter.</returns>
    private static bool IsCanonicalOrSocialMetadataContext(ReadOnlySpan<byte> html, int attrOffset)
    {
        const int MaxBackscan = 256;
        var lower = Math.Max(0, attrOffset - MaxBackscan);
        var slice = html[lower..attrOffset];
        var openIdx = slice.LastIndexOf((byte)'<');
        if (openIdx < 0)
        {
            return false;
        }

        var tagBytes = slice[(openIdx + 1)..];
        return ContainsAttributeIgnoreCase(tagBytes, "rel=\"canonical\""u8)
               || ContainsAttributeIgnoreCase(tagBytes, "rel='canonical'"u8)
               || ContainsAttributeIgnoreCase(tagBytes, "property=\"og:url\""u8)
               || ContainsAttributeIgnoreCase(tagBytes, "property='og:url'"u8)
               || ContainsAttributeIgnoreCase(tagBytes, "name=\"twitter:url\""u8)
               || ContainsAttributeIgnoreCase(tagBytes, "name='twitter:url'"u8);
    }

    /// <summary>True when the <c>href</c> at <paramref name="attrOffset"/> belongs to a <c>&lt;link&gt;</c> that loads a stylesheet, icon, preload or manifest.</summary>
    /// <param name="html">UTF-8 source.</param>
    /// <param name="attrOffset">Offset of the <c>href</c> attribute name.</param>
    /// <returns>True when the URL is a page asset.</returns>
    private static bool IsResourceLinkHref(ReadOnlySpan<byte> html, int attrOffset)
    {
        var openIdx = html[..attrOffset].LastIndexOf((byte)'<');
        var afterName = openIdx + 1 + LinkElement.Length;
        if (openIdx < 0
            || afterName >= attrOffset
            || !AsciiByteHelpers.StartsWithIgnoreAsciiCase(html, openIdx + 1, LinkElement)
            || !AsciiByteHelpers.IsAsciiWhitespace(html[afterName]))
        {
            return false;
        }

        // rel may sit before or after href, so read the whole open tag.
        var close = html[attrOffset..].IndexOf((byte)'>');
        if (close < 0)
        {
            return false;
        }

        var tagBody = html[afterName..(attrOffset + close)];
        var rel = AnchorAttributeFinder.Find(tagBody, Rel);
        return rel.Found && HasAssetRelToken(tagBody[rel.ValueStart..rel.ValueEnd]);
    }

    /// <summary>True when the whitespace-separated <paramref name="rel"/> list holds a token from <see cref="AssetRelTokens"/>, ignoring ASCII case.</summary>
    /// <param name="rel">UTF-8 <c>rel</c> attribute value.</param>
    /// <returns>True when the link loads a resource.</returns>
    private static bool HasAssetRelToken(ReadOnlySpan<byte> rel)
    {
        var start = 0;
        while (start < rel.Length)
        {
            start = AsciiByteHelpers.SkipWhitespace(rel, start);
            var end = start;
            while (end < rel.Length && !AsciiByteHelpers.IsAsciiWhitespace(rel[end]))
            {
                end++;
            }

            var token = rel[start..end];
            for (var i = 0; i < AssetRelTokens.Length; i++)
            {
                if (token.Length == AssetRelTokens[i].Length && AsciiByteHelpers.StartsWithIgnoreAsciiCase(token, 0, AssetRelTokens[i]))
                {
                    return true;
                }
            }

            start = end;
        }

        return false;
    }

    /// <summary>Case-insensitive contains-check for <paramref name="needle"/> over <paramref name="haystack"/> — small N, simple loop.</summary>
    /// <param name="haystack">Search target.</param>
    /// <param name="needle">Lowercase ASCII needle.</param>
    /// <returns>True when the needle appears in the haystack.</returns>
    private static bool ContainsAttributeIgnoreCase(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
    {
        if (needle.Length > haystack.Length)
        {
            return false;
        }

        for (var i = 0; i + needle.Length <= haystack.Length; i++)
        {
            if (AsciiByteHelpers.StartsWithIgnoreAsciiCase(haystack, i, needle))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Validates <c>(src|href)\s*=\s*("|')https?://[^"'\s>]+("|')</c> at <paramref name="p"/>, returning the URL byte range and quote byte on success.</summary>
    /// <param name="html">UTF-8 source.</param>
    /// <param name="p">Candidate offset.</param>
    /// <param name="urlStart">First URL byte offset on success.</param>
    /// <param name="urlEnd">Offset just past the last URL byte on success.</param>
    /// <param name="quote">Quote byte that terminates the value.</param>
    /// <param name="isHref">True when the attribute is <c>href</c> rather than <c>src</c>.</param>
    /// <returns>True on a successful match.</returns>
    private static bool TryMatchHeader(ReadOnlySpan<byte> html, int p, out int urlStart, out int urlEnd, out byte quote, out bool isHref)
    {
        urlStart = -1;
        urlEnd = -1;
        quote = 0;
        isHref = false;

        if (!AsciiByteHelpers.IsWordBoundary(html, p))
        {
            return false;
        }

        if (!TryAttrName(html, p, out var afterName))
        {
            return false;
        }

        isHref = afterName - p == Href.Length;

        var afterEq = AsciiByteHelpers.SkipWhitespace(html, afterName);
        if (afterEq >= html.Length || html[afterEq] is not (byte)'=')
        {
            return false;
        }

        var afterEq2 = AsciiByteHelpers.SkipWhitespace(html, afterEq + 1);
        if (afterEq2 >= html.Length || html[afterEq2] is not ((byte)'"' or (byte)'\''))
        {
            return false;
        }

        quote = html[afterEq2];
        urlStart = afterEq2 + 1;
        return TryScanUrl(html, urlStart, quote, out urlEnd);
    }

    /// <summary>Tries to match <c>src</c> or <c>href</c> at <paramref name="offset"/>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="offset">Candidate offset.</param>
    /// <param name="afterName">Offset past the matched name on success.</param>
    /// <returns>True when one of the two names matched.</returns>
    private static bool TryAttrName(ReadOnlySpan<byte> source, int offset, out int afterName)
    {
        if (AsciiByteHelpers.StartsWithIgnoreAsciiCase(source, offset, Src))
        {
            afterName = offset + Src.Length;
            return true;
        }

        if (AsciiByteHelpers.StartsWithIgnoreAsciiCase(source, offset, Href))
        {
            afterName = offset + Href.Length;
            return true;
        }

        afterName = -1;
        return false;
    }

    /// <summary>Scans an absolute http(s) URL bounded by <paramref name="quote"/>, whitespace, or <c>&gt;</c>.</summary>
    /// <param name="source">UTF-8 source.</param>
    /// <param name="urlStart">First candidate byte of the URL.</param>
    /// <param name="quote">Closing quote byte.</param>
    /// <param name="urlEnd">Offset just past the last URL byte on success.</param>
    /// <returns>True when the URL is well-formed and ends with <paramref name="quote"/>.</returns>
    private static bool TryScanUrl(ReadOnlySpan<byte> source, int urlStart, byte quote, out int urlEnd)
    {
        urlEnd = -1;
        if (!AsciiByteHelpers.StartsWithIgnoreAsciiCase(source, urlStart, HttpScheme)
            && !AsciiByteHelpers.StartsWithIgnoreAsciiCase(source, urlStart, HttpsScheme))
        {
            return false;
        }

        var rel = source[urlStart..].IndexOfAny(UrlTerminators);
        if (rel < 0)
        {
            return false;
        }

        var stopAt = urlStart + rel;
        if (source[stopAt] != quote)
        {
            return false;
        }

        urlEnd = stopAt;
        return true;
    }
}
