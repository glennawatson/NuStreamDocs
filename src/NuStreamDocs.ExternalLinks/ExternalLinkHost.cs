// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.ExternalLinks;

/// <summary>Reads the host out of absolute and protocol-relative URLs.</summary>
internal static class ExternalLinkHost
{
    /// <summary>Gets the prefix of a protocol-relative URL.</summary>
    private static ReadOnlySpan<byte> ProtocolRelativePrefix => "//"u8;

    /// <summary>Gets the lowercase <c>http://</c> prefix.</summary>
    private static ReadOnlySpan<byte> HttpPrefix => "http://"u8;

    /// <summary>Gets the lowercase <c>https://</c> prefix.</summary>
    private static ReadOnlySpan<byte> HttpsPrefix => "https://"u8;

    /// <summary>Gets the bytes that end the authority part of a URL.</summary>
    private static ReadOnlySpan<byte> AuthorityEnd => "/?#\\"u8;

    /// <summary>Gets the host of an <c>http</c>, <c>https</c> or protocol-relative URL.</summary>
    /// <param name="url">UTF-8 URL.</param>
    /// <param name="host">The host without user info or port; empty when the method returns false.</param>
    /// <returns>True when <paramref name="url"/> is absolute with a non-empty host.</returns>
    internal static bool TryGetHost(ReadOnlySpan<byte> url, out ReadOnlySpan<byte> host)
    {
        host = default;
        var start = PrefixLength(url);
        if (start < 0)
        {
            return false;
        }

        var rest = url[start..];
        var end = rest.IndexOfAny(AuthorityEnd);
        var authority = end < 0 ? rest : rest[..end];
        var at = authority.LastIndexOf((byte)'@');
        if (at >= 0)
        {
            authority = authority[(at + 1)..];
        }

        host = TrimPort(authority);
        return !host.IsEmpty;
    }

    /// <summary>Returns true when <paramref name="host"/> is the site host or one of <paramref name="internalHosts"/>.</summary>
    /// <param name="host">UTF-8 host to test.</param>
    /// <param name="siteHost">UTF-8 host of the site; empty when the site URL is not configured.</param>
    /// <param name="internalHosts">Extra hosts that count as internal.</param>
    /// <returns>True when the host is internal.</returns>
    internal static bool IsInternal(ReadOnlySpan<byte> host, ReadOnlySpan<byte> siteHost, byte[][] internalHosts)
    {
        if (!siteHost.IsEmpty && AsciiByteHelpers.EqualsIgnoreAsciiCase(host, siteHost))
        {
            return true;
        }

        for (var i = 0; i < internalHosts.Length; i++)
        {
            var internalHost = internalHosts[i];
            if (host.Length == internalHost.Length && AsciiByteHelpers.CompareIgnoreAsciiCase(host, internalHost) == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets the length of the scheme and slashes that start an absolute or protocol-relative URL.</summary>
    /// <param name="url">UTF-8 URL.</param>
    /// <returns>The prefix length, or <c>-1</c> when the URL is neither.</returns>
    private static int PrefixLength(ReadOnlySpan<byte> url) => url switch
    {
        _ when AsciiByteHelpers.StartsWithIgnoreAsciiCase(url, 0, HttpsPrefix) => HttpsPrefix.Length,
        _ when AsciiByteHelpers.StartsWithIgnoreAsciiCase(url, 0, HttpPrefix) => HttpPrefix.Length,
        _ when url.StartsWith(ProtocolRelativePrefix) => ProtocolRelativePrefix.Length,
        _ => -1,
    };

    /// <summary>Removes a trailing <c>:port</c> from <paramref name="authority"/>, keeping a bracketed IPv6 address whole.</summary>
    /// <param name="authority">UTF-8 authority without user info.</param>
    /// <returns>The host part.</returns>
    private static ReadOnlySpan<byte> TrimPort(ReadOnlySpan<byte> authority)
    {
        if (authority is [(byte)'[', ..])
        {
            var close = authority.IndexOf((byte)']');
            return close < 0 ? authority : authority[..(close + 1)];
        }

        var colon = authority.IndexOf((byte)':');
        return colon < 0 ? authority : authority[..colon];
    }
}
