// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Analytics.Tests;

/// <summary>Checks generated analytics identifiers, script URLs, and provider markup without loading scripts.</summary>
public class AnalyticsFuzzTests
{
    /// <summary>Number of generated cases per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum length of generated identifiers.</summary>
    private const int IdentifierLength = 20;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Pinned scripts carry the full digest and only remote script URLs need an anonymous CORS request.</summary>
    /// <returns>The generated integrity checks.</returns>
    [Test]
    public async Task GeneratedPinnedScriptsPreserveDigestAndOriginPolicy()
    {
        const int Sha256Length = 32;
        const int Sha384Length = 48;
        const int Sha512Length = 64;
        await Gen.Select(Gen.Byte.Array[Sha512Length], Gen.OneOf(Sha256Length, Sha384Length, Sha512Length), Gen.Bool).SampleAsync(
            static async (bytes, length, remote) =>
            {
                var algorithm = length switch { Sha256Length => "sha256", Sha384Length => "sha384", _ => "sha512" };
                var integrity = $"{algorithm}-{Convert.ToBase64String(bytes, 0, length)}";
                var url = remote ? "https://assets.example.test/beacon-1.js" : "/assets/beacon-1.js";
                var options = new AnalyticsOptions(AnalyticsProvider.CloudflareWebAnalytics, [.. "fixture"u8], Encoding.UTF8.GetBytes(url)) { ScriptIntegrity = Encoding.UTF8.GetBytes(integrity) };
                var html = Render(options);
                await Assert.That(ReadScriptAddress(html)).IsEqualTo(url);
                await Assert.That(html).Contains($"integrity=\"{integrity}\"");
                await Assert.That(html.Contains("crossorigin=\"anonymous\"", StringComparison.Ordinal)).IsEqualTo(remote);
                await Assert.That(() => _ = new AnalyticsPlugin(options with { ScriptUrl = [] })).Throws<ArgumentException>();
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Generators span every supported provider and its distinct head output.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ProviderMarkupPreservesConfiguredId() =>
        Gen.Select(Gen.OneOf(Enum.GetValues<AnalyticsProvider>()), Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (provider, code, useProxy) = sample;
                    var id = provider is AnalyticsProvider.Plausible ? $"{code}.example,{code.ToLowerInvariant()}.test" : $"{code}-01_A";
                    var script = $"/assets/{code}.js";
                    var options = new AnalyticsOptions(provider, Encoding.UTF8.GetBytes(id), useProxy ? Encoding.UTF8.GetBytes(script) : []);
                    var html = Render(options);
                    var expectedUrl = ExpectedSource(provider, script, useProxy);
                    var expectedId = provider switch
                    {
                        AnalyticsProvider.CloudflareWebAnalytics => $"data-cf-beacon='{{\"token\": \"{id}\"}}'",
                        AnalyticsProvider.GoogleAnalytics => $"gtag('config','{id}')",
                        AnalyticsProvider.Plausible => $"data-domain=\"{id}\"",
                        AnalyticsProvider.Umami => $"data-website-id=\"{id}\"",
                        _ => $"data-site=\"{id}\"",
                    };
                    var expectedSource = provider is AnalyticsProvider.GoogleAnalytics ? $"{expectedUrl}?id={id}" : expectedUrl;
                    return ReadScriptAddress(html) == expectedSource && html.Contains(expectedId, StringComparison.Ordinal);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>A GA measurement ID goes in the proxy URL query, before any fragment and alongside other parameters.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void GoogleProxyKeepsQueryAndFragment() =>
        Gen.Select(
                Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength],
                Gen.OneOf(string.Empty, "?", "?preview=on", "?preview=on&"),
                Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (code, query, hasFragment) = sample;
                    var id = $"G-{code}";
                    var path = $"/scripts/{code}.js";
                    var fragment = hasFragment ? "#preview?tab=home" : string.Empty;
                    var options = new AnalyticsOptions(
                        AnalyticsProvider.GoogleAnalytics,
                        Encoding.UTF8.GetBytes(id),
                        Encoding.UTF8.GetBytes($"{path}{query}{fragment}"));
                    var separator = query switch
                    {
                        "" => "?",
                        "?" or "?preview=on&" => string.Empty,
                        _ => "&",
                    };
                    return ReadScriptAddress(Render(options)) == $"{path}{query}{separator}id={id}{fragment}";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Unsupported ID characters are rejected for every provider, even inside otherwise valid IDs.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RejectsInvalidSiteIdCharacters() =>
        Gen.Select(
                Gen.OneOf(Enum.GetValues<AnalyticsProvider>()),
                Gen.String[Gen.Char.AlphaNumeric, 1, IdentifierLength],
                Gen.OneOf(' ', '\t', '"', '\'', '&', '<', 'é'))
            .Sample(
                static sample =>
                {
                    var (provider, code, rejected) = sample;
                    try
                    {
                        _ = new AnalyticsPlugin(new(provider, Encoding.UTF8.GetBytes($"{code}{rejected}{code}")));
                        return false;
                    }
                    catch (ArgumentException exception)
                    {
                        return exception.ParamName == "options";
                    }
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Selects the expected public endpoint for a provider.</summary>
    /// <param name="provider">The analytics provider.</param>
    /// <param name="proxy">The configured proxy path.</param>
    /// <param name="useProxy">Whether the proxy replaces the service endpoint.</param>
    /// <returns>The expected script address before adding the measurement ID.</returns>
    private static string ExpectedSource(AnalyticsProvider provider, string proxy, bool useProxy) =>
        useProxy
            ? proxy
            : provider switch
            {
                AnalyticsProvider.CloudflareWebAnalytics => "https://static.cloudflareinsights.com/beacon.min.js",
                AnalyticsProvider.GoogleAnalytics => "https://www.googletagmanager.com/gtag/js",
                AnalyticsProvider.Plausible => "https://plausible.io/js/script.js",
                AnalyticsProvider.Umami => "https://cloud.umami.is/script.js",
                _ => "https://cdn.usefathom.com/script.js",
            };

    /// <summary>Reads the first generated script's decoded source attribute.</summary>
    /// <param name="html">The rendered head markup.</param>
    /// <returns>The decoded URL.</returns>
    private static string ReadScriptAddress(string html)
    {
        const string Attribute = " src=\"";
        var start = html.IndexOf(Attribute, StringComparison.Ordinal) + Attribute.Length;
        return WebUtility.HtmlDecode(html[start..html.IndexOf('"', start)]);
    }

    /// <summary>Writes the configured provider's markup to an in-memory head.</summary>
    /// <param name="options">The options to render.</param>
    /// <returns>The generated HTML.</returns>
    private static string Render(AnalyticsOptions options)
    {
        var output = new ArrayBufferWriter<byte>();
        new AnalyticsPlugin(options).WriteHeadExtra(output);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
