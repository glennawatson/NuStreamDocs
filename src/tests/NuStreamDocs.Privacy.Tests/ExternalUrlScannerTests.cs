// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Behavior tests for <c>ExternalUrlScanner</c>.</summary>
public class ExternalUrlScannerTests
{
    /// <summary>Image Url used by the test cases.</summary>
    private const string ImageUrl = "https://example.com/x.png";

    /// <summary>Filter that allows every host (no skip, no allow-list).</summary>
    private static readonly HostFilter EmptyHosts = new(null, null);

    /// <summary>Gets the asset directory used by the test cases.</summary>
    private static ReadOnlySpan<byte> AssetDirectory => "assets/external"u8;

    /// <summary>An <c>img src</c> with an absolute URL gets rewritten to the registry's local path.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RewritesAbsoluteImgSrc()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        var output = Rewrite("<img src=\"https://example.com/x.png\" alt=\"x\">", registry, EmptyHosts);
        await Assert.That(output).Contains("src=\"/assets/external/");
        await Assert.That(output).DoesNotContain(ImageUrl);
    }

    /// <summary>A <c>link href</c> stylesheet URL gets rewritten the same way.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RewritesAbsoluteLinkHref()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        var output = Rewrite("<link rel=\"stylesheet\" href=\"https://cdn.example/x.css\">", registry, EmptyHosts);
        await Assert.That(output).Contains("href=\"/assets/external/");
    }

    /// <summary>A relative <c>href</c> is left alone.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LeavesRelativeUrlsAlone()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        var output = Rewrite("<a href=\"/local/page.html\">x</a>", registry, EmptyHosts);
        await Assert.That(output).IsEqualTo("<a href=\"/local/page.html\">x</a>");
    }

    /// <summary>A URL whose host is on the skip list is left external.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SkipsHostsOnSkipList()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        HostFilter skip = new(PrivacyTestHelpers.Utf8("trusted.cdn.example"), null);
        var output = Rewrite("<img src=\"https://trusted.cdn.example/x.png\">", registry, skip);
        await Assert.That(output).IsEqualTo("<img src=\"https://trusted.cdn.example/x.png\">");
    }

    /// <summary>The same URL maps to the same local path across multiple calls.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SameUrlMapsToSameLocalPath()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        var first = registry.GetOrAdd("https://example.com/x.png"u8);
        var second = registry.GetOrAdd("https://example.com/x.png"u8);
        await Assert.That(first.AsSpan().SequenceEqual(second)).IsTrue();
    }

    /// <summary>The pre-filter declines HTML that has no <c>http</c> substring.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PreFilterRejectsHtmlWithNoUrls() =>
        await Assert.That(ExternalUrlScanner.MayHaveExternalUrls("<p>no urls here</p>"u8)).IsFalse();

    /// <summary>Verifies a truncated HTTP scheme at the end is not an external URL.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MayHaveExternalUrls_TruncatedScheme_Declines() =>
        await Assert.That(ExternalUrlScanner.MayHaveExternalUrls("end H"u8)).IsFalse();

    /// <summary>A <c>&lt;link rel="canonical"&gt;</c> URL is left untouched — canonical URLs point AT the canonical site by design.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeavesCanonicalLinkAlone()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        const string Source = "<link rel=\"canonical\" href=\"https://reactiveui.net/docs/\">";
        var output = Rewrite(Source, registry, EmptyHosts);
        await Assert.That(output).IsEqualTo(Source);
    }

    /// <summary>A <c>&lt;link rel="alternate"&gt;</c> hreflang variant points at another page, so it stays external.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeavesAlternateLinkHreflangVariantAlone()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        const string Source = "<link rel=\"alternate\" hreflang=\"de\" href=\"https://example.com/de/\">";
        var output = Rewrite(Source, registry, EmptyHosts);
        await Assert.That(output).IsEqualTo(Source);
    }

    /// <summary>An absolute <c>&lt;a href&gt;</c> is a link to visit, not an asset, so it stays external.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeavesExternalAnchorLinksAlone()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        const string Source = "<p>See <a href=\"https://example.com/docs/\">the docs</a>.</p>";
        var output = Rewrite(Source, registry, EmptyHosts);
        await Assert.That(output).IsEqualTo(Source);
    }

    /// <summary>A <c>&lt;link rel="preconnect"&gt;</c> names an origin, not a file, so it stays external.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeavesPreconnectLinkAlone()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        const string Source = "<link rel=\"preconnect\" href=\"https://fonts.example\">";
        var output = Rewrite(Source, registry, EmptyHosts);
        await Assert.That(output).IsEqualTo(Source);
    }

    /// <summary>Resource-loading <c>&lt;link&gt;</c> elements localize whatever the <c>rel</c> casing or position.</summary>
    /// <param name="source">HTML input.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<link href=\"https://cdn.example/x.css\" rel=\"stylesheet\">")]
    [Arguments("<link rel=\"Shortcut Icon\" href=\"https://cdn.example/favicon.ico\">")]
    [Arguments("<link rel=\"preload\" as=\"font\" href=\"https://cdn.example/f.woff2\">")]
    [Arguments("<LINK REL=\"modulepreload\" HREF=\"https://cdn.example/m.js\">")]
    [Arguments("<link rel=\"manifest\" href=\"https://cdn.example/site.webmanifest\">")]
    public async Task RewritesResourceLinkHref(string source)
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        var output = Rewrite(source, registry, EmptyHosts);
        await Assert.That(output).Contains("\"/assets/external/");
    }

    /// <summary>Helper that runs the scanner and returns the string result.</summary>
    /// <param name="source">HTML input.</param>
    /// <param name="registry">URL registry.</param>
    /// <param name="filter">Host filter.</param>
    /// <returns>Rewritten HTML.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Rewrite(string source, ExternalAssetRegistry registry, HostFilter filter) =>
        Encoding.UTF8.GetString(ExternalUrlScanner.Rewrite(Encoding.UTF8.GetBytes(source), registry, filter));
}
