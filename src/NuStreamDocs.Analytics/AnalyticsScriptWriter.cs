// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using NuStreamDocs.Html;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Analytics;

/// <summary>Validates analytics options and writes each provider's tracking tag.</summary>
internal static class AnalyticsScriptWriter
{
    /// <summary>Message for a provider value outside <see cref="AnalyticsProvider"/>.</summary>
    private const string UnknownProviderMessage = "Unknown analytics provider.";

    /// <summary>Cloudflare's unversioned manual beacon URL.</summary>
    private const string CloudflareBeaconUrl = "https://static.cloudflareinsights.com/beacon.min.js";

    /// <summary>Canonical beacon address for comparisons that ignore queries and fragments.</summary>
    private static readonly Uri CloudflareBeacon = new(CloudflareBeaconUrl);

    /// <summary>Bytes a site ID may contain: letters, digits, hyphens, underscores, dots, and commas.</summary>
    /// <remarks>
    /// The site ID is written into an HTML attribute and, for Google Analytics, into an inline script string,
    /// so anything that could close either is rejected up front rather than escaped. Commas allow Plausible's domain lists.
    /// </remarks>
    private static readonly SearchValues<byte> SiteIdBytes =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.,"u8);

    /// <summary>Gets the plugin name for <paramref name="provider"/>.</summary>
    /// <param name="provider">The analytics service.</param>
    /// <returns>A stable UTF-8 plugin name.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="provider"/> is not a defined value.</exception>
    internal static ReadOnlySpan<byte> PluginName(AnalyticsProvider provider) => provider switch
    {
        AnalyticsProvider.CloudflareWebAnalytics => "analytics-cloudflare"u8,
        AnalyticsProvider.GoogleAnalytics => "analytics-google"u8,
        AnalyticsProvider.Plausible => "analytics-plausible"u8,
        AnalyticsProvider.Umami => "analytics-umami"u8,
        AnalyticsProvider.Fathom => "analytics-fathom"u8,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, UnknownProviderMessage),
    };

    /// <summary>Gets the service's own script address for <paramref name="provider"/>.</summary>
    /// <param name="provider">The analytics service.</param>
    /// <returns>The UTF-8 script URL.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="provider"/> is not a defined value.</exception>
    internal static ReadOnlySpan<byte> DefaultScriptUrl(AnalyticsProvider provider) => provider switch
    {
        AnalyticsProvider.CloudflareWebAnalytics => "https://static.cloudflareinsights.com/beacon.min.js"u8,
        AnalyticsProvider.GoogleAnalytics => "https://www.googletagmanager.com/gtag/js"u8,
        AnalyticsProvider.Plausible => "https://plausible.io/js/script.js"u8,
        AnalyticsProvider.Umami => "https://cloud.umami.is/script.js"u8,
        AnalyticsProvider.Fathom => "https://cdn.usefathom.com/script.js"u8,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, UnknownProviderMessage),
    };

    /// <summary>Throws when <paramref name="options"/> could not produce a safe, working tag.</summary>
    /// <param name="options">Options to check.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The provider is not a defined value.</exception>
    /// <exception cref="ArgumentException">The site ID, script URL or integrity configuration is invalid.</exception>
    internal static void Validate(AnalyticsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ = PluginName(options.Provider);

        if (options.SiteId is [] || options.SiteId.AsSpan().IndexOfAnyExcept(SiteIdBytes) >= 0)
        {
            throw new ArgumentException(
                "SiteId must be non-empty and contain only letters, digits, '-', '_', '.' and ','.",
                nameof(options));
        }

        if (options.ScriptUrl is [_, ..]
            && !options.ScriptUrl.AsSpan().StartsWith("https://"u8)
            && options.ScriptUrl is not [(byte)'/', not (byte)'/', ..])
        {
            throw new ArgumentException("ScriptUrl must be an https:// address or a site-relative path starting with '/'.", nameof(options));
        }

        ValidateIntegrity(options);
    }

    /// <summary>Writes the tracking tag for <paramref name="options"/>.</summary>
    /// <param name="options">Validated options.</param>
    /// <param name="writer">UTF-8 sink for the page head.</param>
    /// <exception cref="ArgumentOutOfRangeException">The provider is not a defined value.</exception>
    internal static void Write(AnalyticsOptions options, IBufferWriter<byte> writer)
    {
        var scriptUrl = options.ScriptUrl is [_, ..] ? (ReadOnlySpan<byte>)options.ScriptUrl : DefaultScriptUrl(options.Provider);
        ReadOnlySpan<byte> siteId = options.SiteId;
        switch (options.Provider)
        {
            case AnalyticsProvider.CloudflareWebAnalytics:
            {
                WriteScriptOpen(writer, "<script defer src=\""u8, scriptUrl);
                WriteScriptAttributes(writer, scriptUrl, options.ScriptIntegrity);
                HeadExtraWriter.WriteUtf8(writer, " data-cf-beacon='{\"token\": \""u8);
                HeadExtraWriter.WriteUtf8(writer, siteId);
                HeadExtraWriter.WriteUtf8(writer, "\"}'></script>\n"u8);
                break;
            }

            case AnalyticsProvider.GoogleAnalytics:
            {
                WriteGoogleScriptUrl(writer, scriptUrl, siteId);
                WriteScriptAttributes(writer, scriptUrl, options.ScriptIntegrity);
                HeadExtraWriter.WriteUtf8(writer, "></script>\n"u8);
                HeadExtraWriter.WriteUtf8(writer, "<script>window.dataLayer=window.dataLayer||[];function gtag(){dataLayer.push(arguments);}gtag('js',new Date());gtag('config','"u8);
                HeadExtraWriter.WriteUtf8(writer, siteId);
                HeadExtraWriter.WriteUtf8(writer, "');</script>\n"u8);
                break;
            }

            case AnalyticsProvider.Plausible:
            {
                WriteTaggedScript(writer, scriptUrl, options.ScriptIntegrity, " data-domain=\""u8, siteId);
                break;
            }

            case AnalyticsProvider.Umami:
            {
                WriteTaggedScript(writer, scriptUrl, options.ScriptIntegrity, " data-website-id=\""u8, siteId);
                break;
            }

            case AnalyticsProvider.Fathom:
            {
                WriteTaggedScript(writer, scriptUrl, options.ScriptIntegrity, " data-site=\""u8, siteId);
                break;
            }

            default:
            {
                throw new ArgumentOutOfRangeException(nameof(options), options.Provider, UnknownProviderMessage);
            }
        }
    }

    /// <summary>Starts a Google Analytics script tag and adds the measurement ID to the script URL query.</summary>
    /// <param name="writer">UTF-8 sink for the page head.</param>
    /// <param name="scriptUrl">Tracking script address.</param>
    /// <param name="siteId">Validated Google Analytics measurement ID.</param>
    private static void WriteGoogleScriptUrl(IBufferWriter<byte> writer, ReadOnlySpan<byte> scriptUrl, ReadOnlySpan<byte> siteId)
    {
        var fragmentStart = scriptUrl.IndexOf((byte)'#');
        var address = fragmentStart < 0 ? scriptUrl : scriptUrl[..fragmentStart];
        WriteScriptOpen(writer, "<script async src=\""u8, address);
        var queryStart = address.IndexOf((byte)'?');
        var parameter = queryStart switch
        {
            < 0 => "?id="u8,
            _ when queryStart == address.Length - 1 || address[^1] is (byte)'&' => "id="u8,
            _ => "&amp;id="u8,
        };
        HeadExtraWriter.WriteUtf8(writer, parameter);
        HeadExtraWriter.WriteUtf8(writer, siteId);
        HtmlEscape.EscapeAttribute(scriptUrl[address.Length..], writer);
    }

    /// <summary>Validates a configured integrity hash and checks the script address.</summary>
    /// <param name="options">Analytics options.</param>
    /// <exception cref="ArgumentException">The integrity hash or the associated script URL is invalid.</exception>
    private static void ValidateIntegrity(AnalyticsOptions options)
    {
        var integrity = options.ScriptIntegrity.AsSpan();
        if (integrity.IsEmpty)
        {
            return;
        }

        if (options.ScriptUrl is [] || !IsIntegrityHash(integrity))
        {
            throw new ArgumentException(
                "ScriptIntegrity requires an explicit ScriptUrl and one Base64-encoded SHA-256, SHA-384 or SHA-512 integrity hash.",
                nameof(options));
        }

        if (options.Provider is AnalyticsProvider.CloudflareWebAnalytics
            && Uri.TryCreate(Encoding.UTF8.GetString(options.ScriptUrl), UriKind.Absolute, out var script)
            && Uri.Compare(script, CloudflareBeacon, UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.SafeUnescaped, StringComparison.Ordinal) is 0)
        {
            throw new ArgumentException(
                "ScriptIntegrity cannot pin Cloudflare's mutable beacon. Omit the hash or use Cloudflare's automatic injection.",
                nameof(options));
        }
    }

    /// <summary>Validates a single integrity metadata token.</summary>
    /// <param name="integrity">UTF-8 algorithm and Base64 digest.</param>
    /// <returns>True when the digest length matches a supported algorithm.</returns>
    private static bool IsIntegrityHash(ReadOnlySpan<byte> integrity)
    {
        var separator = integrity.IndexOf((byte)'-');
        if (separator < 0)
        {
            return false;
        }

        var expectedBytes = integrity[..separator] switch
        {
            var algorithm when algorithm.SequenceEqual("sha256"u8) => SHA256.HashSizeInBytes,
            var algorithm when algorithm.SequenceEqual("sha384"u8) => SHA384.HashSizeInBytes,
            var algorithm when algorithm.SequenceEqual("sha512"u8) => SHA512.HashSizeInBytes,
            _ => 0,
        };
        var digest = integrity[(separator + 1)..];
        return expectedBytes > 0
            && !digest.ContainsAny(" \t\r\n"u8)
            && Base64.IsValid(digest, out var actualBytes)
            && actualBytes == expectedBytes;
    }

    /// <summary>Writes <c>&lt;script defer src="…" {attribute}{value}"&gt;&lt;/script&gt;</c>.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="scriptUrl">Script address.</param>
    /// <param name="integrity">Optional integrity hash.</param>
    /// <param name="attributePrefix">Attribute name with the leading space and <c>="</c>.</param>
    /// <param name="value">Validated attribute value.</param>
    private static void WriteTaggedScript(
        IBufferWriter<byte> writer,
        ReadOnlySpan<byte> scriptUrl,
        ReadOnlySpan<byte> integrity,
        ReadOnlySpan<byte> attributePrefix,
        ReadOnlySpan<byte> value)
    {
        WriteScriptOpen(writer, "<script defer src=\""u8, scriptUrl);
        WriteScriptAttributes(writer, scriptUrl, integrity);
        HeadExtraWriter.AppendAttribute(writer, attributePrefix, value);
        HeadExtraWriter.WriteUtf8(writer, "></script>\n"u8);
    }

    /// <summary>Closes the script address and adds integrity and CORS attributes when configured.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="scriptUrl">Script address.</param>
    /// <param name="integrity">Optional integrity hash.</param>
    private static void WriteScriptAttributes(IBufferWriter<byte> writer, ReadOnlySpan<byte> scriptUrl, ReadOnlySpan<byte> integrity)
    {
        HeadExtraWriter.WriteUtf8(writer, "\""u8);
        if (integrity.IsEmpty)
        {
            return;
        }

        HeadExtraWriter.AppendAttribute(writer, " integrity=\""u8, integrity);
        if (scriptUrl.StartsWith("https://"u8))
        {
            HeadExtraWriter.WriteUtf8(writer, " crossorigin=\"anonymous\""u8);
        }
    }

    /// <summary>Writes the opening of a script tag and its escaped address, leaving the <c>src</c> attribute open.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="opening">Tag opening, ending in <c>src="</c>.</param>
    /// <param name="scriptUrl">Script address.</param>
    private static void WriteScriptOpen(IBufferWriter<byte> writer, ReadOnlySpan<byte> opening, ReadOnlySpan<byte> scriptUrl)
    {
        HeadExtraWriter.WriteUtf8(writer, opening);
        HtmlEscape.EscapeAttribute(scriptUrl, writer);
    }
}
