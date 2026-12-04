// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Behavior tests for <c>CssUrlRewriter</c>.</summary>
public class CssUrlRewriterTests
{
    /// <summary>Gets the asset directory used by the test cases.</summary>
    private static ReadOnlySpan<byte> AssetDirectory => "assets/external"u8;

    /// <summary>An absolute http(s) URL inside <c>url()</c> is registered and rewritten to the local path.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RewritesAbsoluteUrl()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        var output = Rewrite(
            "@font-face { src: url(https://fonts.example/x.woff2) }",
            "https://example.com/fonts.css",
            registry);
        await Assert.That(output).Contains("url(/assets/external/");
        await Assert.That(output).DoesNotContain("https://fonts.example/x.woff2");
    }

    /// <summary>A relative URL inside <c>url()</c> is resolved against the CSS file's own URL.</summary>
    /// <param name="scheme">Scheme of the stylesheet URL.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("http")]
    [Arguments("https")]
    public async Task ResolvesRelativeUrlAgainstBase(string scheme)
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        var output = Rewrite("body { background: url(./bg.png) }", $"{scheme}://example.com/styles/main.css", registry);
        await Assert.That(output).Contains("url(/assets/external/");

        var entries = registry.EntriesSnapshot();
        await Assert.That(entries).HasSingleItem();
        await Assert.That(Encoding.UTF8.GetString(entries[0].Url)).IsEqualTo($"{scheme}://example.com/styles/bg.png");
    }

    /// <summary>A <c>data:</c> URL is left alone.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LeavesDataUrlsAlone()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        var output = Rewrite("a { background: url(data:image/png;base64,AAA) }", "https://example.com/x.css", registry);
        await Assert.That(output).Contains("url(data:image/png");
    }

    /// <summary>Quoted <c>url("...")</c> tokens preserve the quote style on output.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PreservesQuoteStyle()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        var output = Rewrite("a { src: url(\"https://x.test/a.woff2\") }", "https://x.test/", registry);
        await Assert.That(output).Contains("url(\"/assets/external/");
    }

    /// <summary>Leaves incomplete CSS tokens and non-downloadable URLs untouched.</summary>
    /// <param name="css">A token that should not register an external asset.</param>
    /// <param name="baseUrl">Stylesheet URL used to resolve relative values.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("url(", "https://x.test/base.css")]
    [Arguments("url( ", "https://x.test/base.css")]
    [Arguments("url(unclosed.png", "https://x.test/base.css")]
    [Arguments("url('unclosed.png", "https://x.test/base.css")]
    [Arguments("url('closed.png'", "https://x.test/base.css")]
    [Arguments("url('closed.png' !)", "https://x.test/base.css")]
    [Arguments("url()", "https://x.test/base.css")]
    [Arguments("url(ftp://x.test/asset.png)", "https://x.test/base.css")]
    [Arguments("url(http://[)", "https://x.test/base.css")]
    [Arguments("url(relative.png)", "file:///base.css")]
    public async Task Rewrite_InvalidOrUnsupportedToken_KeepsOriginal(string css, string baseUrl)
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);

        await Assert.That(Rewrite(css, baseUrl, registry)).IsEqualTo(css);
        await Assert.That(registry.Count).IsEqualTo(0);
    }

    /// <summary>Skips filtered URLs while resolving the next valid token against the same stylesheet.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_SkippedHostAndRelativeUrl_RegistersOnlyAcceptedAsset()
    {
        ExternalAssetRegistry registry = new([.. AssetDirectory]);
        HostFilter filter = new(PrivacyTestHelpers.Utf8("skip.test"), null);
        byte[] css = [.. "url(https://skip.test/image.png) URl( 'é.png' )"u8];
        var output = Encoding.UTF8.GetString(CssUrlRewriter.Rewrite(css, new("https://x.test/css/main.css"), registry, filter));

        await Assert.That(output).StartsWith("url(https://skip.test/image.png) url('/assets/external/");
        await Assert.That(registry.Count).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(registry.UrlsSnapshot()[0])).IsEqualTo("https://x.test/css/%C3%A9.png");
    }

    /// <summary>Helper that runs the rewriter against the given base URL.</summary>
    /// <param name="css">CSS source.</param>
    /// <param name="baseUrl">Base URL the CSS file came from.</param>
    /// <param name="registry">URL registry.</param>
    /// <returns>Rewritten CSS.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Rewrite(string css, string baseUrl, ExternalAssetRegistry registry) =>
        Encoding.UTF8.GetString(
            CssUrlRewriter.Rewrite(Encoding.UTF8.GetBytes(css), new(baseUrl), registry, new(null, null)));
}
