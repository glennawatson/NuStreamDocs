// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Html;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Analytics;

/// <summary>Validates analytics options and writes each provider's tracking tag.</summary>
internal static class AnalyticsScriptWriter
{
    /// <summary>Message for a provider value outside <see cref="AnalyticsProvider"/>.</summary>
    private const string UnknownProviderMessage = "Unknown analytics provider.";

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
    /// <exception cref="ArgumentException">The site ID is empty or has unsupported characters, or the script URL is not HTTPS or site-relative.</exception>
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

        if (options.ScriptUrl is [] || options.ScriptUrl.AsSpan().StartsWith("https://"u8) || options.ScriptUrl is [(byte)'/', not (byte)'/', ..])
        {
            return;
        }

        throw new ArgumentException("ScriptUrl must be an https:// address or a site-relative path starting with '/'.", nameof(options));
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
                HeadExtraWriter.WriteUtf8(writer, "\" data-cf-beacon='{\"token\": \""u8);
                HeadExtraWriter.WriteUtf8(writer, siteId);
                HeadExtraWriter.WriteUtf8(writer, "\"}'></script>\n"u8);
                break;
            }

            case AnalyticsProvider.GoogleAnalytics:
            {
                WriteScriptOpen(writer, "<script async src=\""u8, scriptUrl);
                HeadExtraWriter.WriteUtf8(writer, "?id="u8);
                HeadExtraWriter.WriteUtf8(writer, siteId);
                HeadExtraWriter.WriteUtf8(writer, "\"></script>\n"u8);
                HeadExtraWriter.WriteUtf8(writer, "<script>window.dataLayer=window.dataLayer||[];function gtag(){dataLayer.push(arguments);}gtag('js',new Date());gtag('config','"u8);
                HeadExtraWriter.WriteUtf8(writer, siteId);
                HeadExtraWriter.WriteUtf8(writer, "');</script>\n"u8);
                break;
            }

            case AnalyticsProvider.Plausible:
            {
                WriteTaggedScript(writer, scriptUrl, " data-domain=\""u8, siteId);
                break;
            }

            case AnalyticsProvider.Umami:
            {
                WriteTaggedScript(writer, scriptUrl, " data-website-id=\""u8, siteId);
                break;
            }

            case AnalyticsProvider.Fathom:
            {
                WriteTaggedScript(writer, scriptUrl, " data-site=\""u8, siteId);
                break;
            }

            default:
            {
                throw new ArgumentOutOfRangeException(nameof(options), options.Provider, UnknownProviderMessage);
            }
        }
    }

    /// <summary>Writes <c>&lt;script defer src="…" {attribute}{value}"&gt;&lt;/script&gt;</c>.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="scriptUrl">Script address.</param>
    /// <param name="attributePrefix">Attribute name with the leading space and <c>="</c>.</param>
    /// <param name="value">Validated attribute value.</param>
    private static void WriteTaggedScript(IBufferWriter<byte> writer, ReadOnlySpan<byte> scriptUrl, ReadOnlySpan<byte> attributePrefix, ReadOnlySpan<byte> value)
    {
        WriteScriptOpen(writer, "<script defer src=\""u8, scriptUrl);
        HeadExtraWriter.WriteUtf8(writer, "\""u8);
        HeadExtraWriter.AppendAttribute(writer, attributePrefix, value);
        HeadExtraWriter.WriteUtf8(writer, "></script>\n"u8);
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
