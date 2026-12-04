// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Building;

namespace NuStreamDocs.Analytics.Tests;

/// <summary>Tests for the tags <see cref="AnalyticsPlugin"/> writes and the options it accepts.</summary>
public class AnalyticsPluginTests
{
    /// <summary>A SHA-256 integrity token used to test attribute emission.</summary>
    private const string ScriptIntegrity = "sha256-47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=";

    /// <summary>Gets the site domain used by the Plausible tests.</summary>
    private static ReadOnlySpan<byte> Domain => "example.com"u8;

    /// <summary>Gets a valid generic site identifier for tests not tied to one service.</summary>
    private static ReadOnlySpan<byte> SiteId => "site-id"u8;

    /// <summary>Only absolute script URLs get a CORS attribute with integrity.</summary>
    /// <param name="url">Explicit script URL.</param>
    /// <param name="integrity">Integrity metadata to emit.</param>
    /// <param name="expectedCors">Expected attributes following integrity.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("https://stats.example.com/beacon-1.js", ScriptIntegrity, " crossorigin=\"anonymous\"")]
    [Arguments("/js/beacon-1.js", ScriptIntegrity, "")]
    public async Task PinnedBeaconWritesIntegrity(string url, string integrity, string expectedCors)
    {
        var html = Render(new(AnalyticsProvider.CloudflareWebAnalytics, [.. "pinned"u8], Encoding.UTF8.GetBytes(url)) { ScriptIntegrity = Encoding.UTF8.GetBytes(integrity) });

        await Assert.That(html).IsEqualTo(
            $"<script defer src=\"{url}\" integrity=\"{integrity}\"{expectedCors} data-cf-beacon='{{\"token\": \"pinned\"}}'></script>\n");
    }

    /// <summary>A pinned Google script retains its query and fragment when the measurement ID is added.</summary>
    /// <param name="integrity">Integrity token for the tracking script.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(ScriptIntegrity)]
    public async Task PinnedGoogleScriptPreservesQueryAndFragment(string integrity)
    {
        var options = new AnalyticsOptions(AnalyticsProvider.GoogleAnalytics, [.. "G-PINNED"u8], [.. "https://stats.example.com/gtag.js?v=1#tracking"u8])
        {
            ScriptIntegrity = Encoding.UTF8.GetBytes(integrity),
        };
        await Assert.That(Render(options)).Contains(
            $"src=\"https://stats.example.com/gtag.js?v=1&amp;id=G-PINNED#tracking\" integrity=\"{integrity}\" crossorigin=\"anonymous\"");
    }

    /// <summary>Complete digests are accepted for all supported SHA-2 algorithms.</summary>
    /// <param name="algorithm">Integrity algorithm name.</param>
    /// <param name="bytes">Byte count of the digest before Base64 encoding.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("sha384", 48)]
    [Arguments("sha512", 64)]
    public async Task PinnedBeaconAcceptsFullDigest(string algorithm, int bytes)
    {
        var integrity = $"{algorithm}-{Convert.ToBase64String(new byte[bytes])}";
        var options = new AnalyticsOptions(AnalyticsProvider.CloudflareWebAnalytics, [.. "pinned"u8], [.. "/beacon.js"u8]) { ScriptIntegrity = Encoding.UTF8.GetBytes(integrity) };
        await Assert.That(Render(options)).Contains($" integrity=\"{integrity}\"");
    }

    /// <summary>Rejects integrity options that do not identify an immutable URL and a complete digest.</summary>
    /// <param name="url">Configured script URL.</param>
    /// <param name="integrity">Integrity metadata to validate.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("", ScriptIntegrity)]
    [Arguments("/js/beacon-1.js", "sha256-YWJj")]
    [Arguments("/js/beacon-1.js", "sha256YWJj")]
    [Arguments("/js/beacon-1.js", "sha256-%%%")]
    [Arguments("/js/beacon-1.js", "md5-YWJj")]
    public async Task RejectsInvalidIntegrity(string url, string integrity) =>
        await Assert.That(() => new AnalyticsPlugin(
            new(AnalyticsProvider.CloudflareWebAnalytics, [.. "abc123"u8], Encoding.UTF8.GetBytes(url)) { ScriptIntegrity = Encoding.UTF8.GetBytes(integrity) })).Throws<ArgumentException>();

    /// <summary>Rejects pins on the Cloudflare-managed manual beacon, even when specified explicitly.</summary>
    /// <param name="url">An address for the mutable beacon.</param>
    /// <param name="integrity">An otherwise valid integrity hash.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("https://static.cloudflareinsights.com/beacon.min.js", ScriptIntegrity)]
    [Arguments("https://STATIC.CLOUDFLAREINSIGHTS.COM:443/beacon.min.js?token=test#beacon", ScriptIntegrity)]
    public async Task RejectsPinOnMutableCloudflareBeacon(string url, string integrity) =>
        await Assert.That(() => new AnalyticsPlugin(
            new(AnalyticsProvider.CloudflareWebAnalytics, [.. "mutable"u8], Encoding.UTF8.GetBytes(url)) { ScriptIntegrity = Encoding.UTF8.GetBytes(integrity) })).Throws<ArgumentException>();

    /// <summary>Cloudflare writes the beacon script with the token in its JSON settings.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CloudflareWritesBeacon()
    {
        var html = Render(new(AnalyticsProvider.CloudflareWebAnalytics, [.. "abc123"u8]));
        await Assert.That(html).IsEqualTo(
            "<script defer src=\"https://static.cloudflareinsights.com/beacon.min.js\" data-cf-beacon='{\"token\": \"abc123\"}'></script>\n");
    }

    /// <summary>Google Analytics loads gtag.js for the measurement ID and configures it.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GoogleAnalyticsWritesGtag()
    {
        var html = Render(new(AnalyticsProvider.GoogleAnalytics, [.. "G-ABC123"u8]));
        await Assert.That(html).Contains("<script async src=\"https://www.googletagmanager.com/gtag/js?id=G-ABC123\"></script>");
        await Assert.That(html).Contains("gtag('config','G-ABC123');");
    }

    /// <summary>Plausible writes the site domain, and several domains stay comma-separated.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PlausibleWritesDomains()
    {
        var html = Render(new(AnalyticsProvider.Plausible, [.. "example.com,docs.example.com"u8]));
        await Assert.That(html).IsEqualTo(
            "<script defer src=\"https://plausible.io/js/script.js\" data-domain=\"example.com,docs.example.com\"></script>\n");
    }

    /// <summary>A self-hosted script address replaces the service's own and is escaped for the attribute.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UmamiUsesSelfHostedScript()
    {
        var html = Render(new(AnalyticsProvider.Umami, [.. "1f2e-3d4c"u8], [.. "https://stats.example.com/script.js?a=1&b=2"u8]));
        await Assert.That(html).IsEqualTo(
            "<script defer src=\"https://stats.example.com/script.js?a=1&amp;b=2\" data-website-id=\"1f2e-3d4c\"></script>\n");
    }

    /// <summary>Without an override, Umami loads the service's hosted script.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UmamiUsesHostedScriptByDefault() =>
        await Assert.That(Render(new(AnalyticsProvider.Umami, [.. SiteId])))
            .IsEqualTo("<script defer src=\"https://cloud.umami.is/script.js\" data-website-id=\"site-id\"></script>\n");

    /// <summary>Fathom writes the site ID.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FathomWritesSiteId()
    {
        var html = Render(new(AnalyticsProvider.Fathom, [.. "ABCDEFG"u8]));
        await Assert.That(html).IsEqualTo("<script defer src=\"https://cdn.usefathom.com/script.js\" data-site=\"ABCDEFG\"></script>\n");
    }

    /// <summary>Each provider has its own stable plugin name.</summary>
    /// <param name="provider">Analytics service.</param>
    /// <param name="expected">Name used when registering the plugin.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(AnalyticsProvider.CloudflareWebAnalytics, "analytics-cloudflare")]
    [Arguments(AnalyticsProvider.GoogleAnalytics, "analytics-google")]
    [Arguments(AnalyticsProvider.Plausible, "analytics-plausible")]
    [Arguments(AnalyticsProvider.Umami, "analytics-umami")]
    [Arguments(AnalyticsProvider.Fathom, "analytics-fathom")]
    public async Task NamesDifferByProvider(AnalyticsProvider provider, string expected)
    {
        var plugin = new AnalyticsPlugin(new(provider, [.. SiteId]));

        await Assert.That(Encoding.UTF8.GetString(plugin.Name)).IsEqualTo(expected);
    }

    /// <summary>The plugin rejects configuration for a provider it does not know.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RejectsUnknownProvider() =>
        await Assert.That(static () => new AnalyticsPlugin(new((AnalyticsProvider)(-1), [.. SiteId])))
            .Throws<ArgumentOutOfRangeException>();

    /// <summary>The default script lookup rejects an unknown provider instead of selecting an unrelated service.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultScriptUrl_UnknownProvider_Throws() =>
        await Assert.That(static () => AnalyticsScriptWriter.DefaultScriptUrl((AnalyticsProvider)(-1)).Length)
            .Throws<ArgumentOutOfRangeException>();

    /// <summary>A script override cannot make an unsupported provider emit a tracking tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Write_UnknownProviderWithScriptOverride_ThrowsWithoutOutput()
    {
        var output = new ArrayBufferWriter<byte>();
        var options = new AnalyticsOptions((AnalyticsProvider)(-1), [.. SiteId], [.. "/script.js"u8]);

        await Assert.That(() => AnalyticsScriptWriter.Write(options, output)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(output.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Site IDs that could break out of an attribute or a script string are rejected.</summary>
    /// <param name="siteId">Site ID to try.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("G-1');alert(1);//")]
    [Arguments("a\"b")]
    [Arguments("a b")]
    [Arguments("<x>")]
    public async Task RejectsUnsafeSiteIds(string siteId) =>
        await Assert.That(() => new AnalyticsPlugin(new(AnalyticsProvider.GoogleAnalytics, Encoding.UTF8.GetBytes(siteId))))
            .Throws<ArgumentException>();

    /// <summary>Script addresses must be HTTPS or site-relative.</summary>
    /// <param name="scriptUrl">Script URL to try.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("http://stats.example.com/script.js")]
    [Arguments("javascript:alert(1)")]
    [Arguments("//stats.example.com/script.js")]
    [Arguments("script.js")]
    public async Task RejectsUnsafeScriptUrls(string scriptUrl) =>
        await Assert.That(() => new AnalyticsPlugin(new(AnalyticsProvider.Plausible, [.. Domain], Encoding.UTF8.GetBytes(scriptUrl))))
            .Throws<ArgumentException>();

    /// <summary>A site-relative script address is accepted, for a script proxied through the site.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AcceptsSiteRelativeScript()
    {
        var html = Render(new(AnalyticsProvider.Plausible, [.. Domain], [.. "/js/script.js"u8]));
        await Assert.That(html).Contains("src=\"/js/script.js\"");
    }

    /// <summary>The builder extensions register the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuilderExtensionsRegister()
    {
        var builder = new DocBuilder()
            .UseCloudflareWebAnalytics("abc"u8)
            .UseGoogleAnalytics("G-ABC"u8)
            .UsePlausible(Domain)
            .UsePlausible(Domain, "/js/script.js"u8)
            .UseUmami("abc"u8)
            .UseUmami("abc"u8, "https://stats.example.com/script.js"u8)
            .UseFathom("ABC"u8);
        await Assert.That(builder).IsTypeOf<DocBuilder>();
    }

    /// <summary>Renders the head tag for <paramref name="options"/>.</summary>
    /// <param name="options">Plugin options.</param>
    /// <returns>The written tag as text.</returns>
    private static string Render(AnalyticsOptions options)
    {
        var writer = new ArrayBufferWriter<byte>();
        new AnalyticsPlugin(options).WriteHeadExtra(writer);
        return Encoding.UTF8.GetString(writer.WrittenSpan);
    }
}
