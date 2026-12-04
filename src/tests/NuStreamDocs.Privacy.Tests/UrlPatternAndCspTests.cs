// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Behavior tests for <c>UrlPatternMatcher</c>, URL-level filter rules, and <c>CspHashCollector</c>.</summary>
public class UrlPatternAndCspTests
{
    /// <summary><c>*</c> matches any sequence of characters and <c>?</c> matches one.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GlobWildcardsMatchExpectedUrls()
    {
        UrlPatternMatcher matcher = new([[.. "https://fonts.googleapis.com/css*"u8]]);
        await Assert.That(matcher.IsMatch("https://fonts.googleapis.com/css"u8)).IsTrue();
        await Assert.That(matcher.IsMatch("https://fonts.googleapis.com/css?family=Roboto"u8)).IsTrue();
        await Assert.That(matcher.IsMatch("https://fonts.googleapis.com/recaptcha/foo"u8)).IsFalse();
    }

    /// <summary>Rejects null or empty entries without treating an empty set as an invalid filter.</summary>
    /// <param name="nullEntry">Whether the invalid entry is null rather than empty.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Constructor_InvalidPatternEntry_Throws(bool nullEntry)
    {
        var invalid = nullEntry ? new byte[1][] : [[]];

        await Assert.That(() => new UrlPatternMatcher(invalid)).Throws<ArgumentException>();
        await Assert.That(new UrlPatternMatcher([]).HasPatterns).IsFalse();
    }

    /// <summary>An include pattern broadens the allow set even when the host isn't on <c>HostsAllowed</c>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IncludePatternBroadensAllowSet()
    {
        HostFilter filter = new(
            null,
            PrivacyTestHelpers.Utf8("allowed.example"),
            PrivacyTestHelpers.Utf8("https://other.example/css*"),
            null);
        await Assert.That(filter.ShouldLocalize("https://allowed.example/x.png"u8)).IsTrue();
        await Assert.That(filter.ShouldLocalize("https://other.example/css/main.css"u8)).IsTrue();
        await Assert.That(filter.ShouldLocalize("https://other.example/recaptcha/x"u8)).IsFalse();
    }

    /// <summary>An exclude pattern wins over a host that would otherwise pass.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExcludePatternBlocksAllowedHost()
    {
        HostFilter filter = new(
            null,
            null,
            null,
            PrivacyTestHelpers.Utf8("https://*.googleapis.com/recaptcha/*"));
        await Assert.That(filter.ShouldLocalize("https://fonts.googleapis.com/css"u8)).IsTrue();
        await Assert.That(filter.ShouldLocalize("https://fonts.googleapis.com/recaptcha/x"u8)).IsFalse();
    }

    /// <summary>Inline <c>&lt;style&gt;</c> bodies produce stable SHA-256 hashes formatted for CSP.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CspHashCollectorEmitsStableSha256()
    {
        ConcurrentDictionary<byte[], byte> styles = new(ByteArrayComparer.Instance);
        ConcurrentDictionary<byte[], byte> scripts = new(ByteArrayComparer.Instance);
        var htmlBytes = (byte[])[.. "<style>body{color:red}</style><script>alert(1)</script>"u8];
        CspHashCollector.Collect(htmlBytes, styles, scripts);

        await Assert.That(styles).HasSingleItem();
        await Assert.That(scripts).HasSingleItem();
        byte[][] styleHashes = [.. styles.Keys];
        await Assert.That(Encoding.UTF8.GetString(styleHashes[0])).StartsWith("'sha256-");

        // Idempotent: re-running the same input doesn't grow the set.
        CspHashCollector.Collect(htmlBytes, styles, scripts);
        await Assert.That(styles).HasSingleItem();
    }

    /// <summary>Empty bodies (e.g. <c>&lt;script src="..."&gt;</c>) are skipped.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CspHashCollectorSkipsEmptyBodies()
    {
        ConcurrentDictionary<byte[], byte> styles = new(ByteArrayComparer.Instance);
        ConcurrentDictionary<byte[], byte> scripts = new(ByteArrayComparer.Instance);
        CspHashCollector.Collect([.. "<script src=\"/x.js\"></script>"u8], styles, scripts);
        await Assert.That(scripts).IsEmpty();
    }

    /// <summary>End-to-end: PrivacyPlugin.Rewrite feeds the CSP collector and FinalizeAsync emits the manifest.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PrivacyPluginEmitsCspManifest()
    {
        var outputRoot = Path.Combine(
            Path.GetTempPath(),
            $"smkd-csp-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        _ = Directory.CreateDirectory(outputRoot);
        try
        {
            PrivacyPlugin plugin = new(PrivacyOptions.Default with { GenerateCspManifest = true });
            BuildConfigureContext configure = new("/in", outputRoot, [], new());
            await plugin.ConfigureAsync(configure, CancellationToken.None);

            RunRewrite(plugin, "<style>body{color:red}</style><script>alert(1)</script>"u8);

            BuildFinalizeContext finalize = new(outputRoot, []);
            await plugin.FinalizeAsync(finalize, CancellationToken.None);

            var manifest = await File.ReadAllTextAsync(Path.Combine(outputRoot, "csp-hashes.json"));
            await Assert.That(manifest).Contains("\"styleSrc\"");
            await Assert.That(manifest).Contains("\"scriptSrc\"");
            await Assert.That(manifest).Contains("sha256-");
        }
        finally
        {
            try
            {
                Directory.Delete(outputRoot, true);
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }

    /// <summary>Verifies a hash describes the emitted style body after its image URL is localized.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Finalize_RewrittenStyle_HashesEmittedBody(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            byte[] source = [.. "<style>x{background:url(http://127.0.0.1:1/image.png);}</style>"u8];
            var cache = Path.Combine(directory.FullName, "cache");
            var options = PrivacyOptions.Default.WithCacheDirectory(cache) with { GenerateCspManifest = true };
            PrivacyPlugin plugin = new(options);
            ExternalAssetRegistry registry = new(options.AssetDirectory);
            var local = Encoding.UTF8.GetString(registry.GetOrAdd("http://127.0.0.1:1/image.png"u8));
            var asset = Path.Combine(cache, local);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(asset)!);
            await File.WriteAllBytesAsync(asset, "image"u8.ToArray(), cancellationToken);

            ArrayBufferWriter<byte> output = new();
            plugin.PostRender(new("page.md", default, source, output));
            await plugin.FinalizeAsync(new(directory.FullName, []), cancellationToken);
            var expectedBody = Encoding.UTF8.GetBytes($"x{{background:url(/{local});}}");
            var expectedHash = $"'sha256-{Convert.ToBase64String(SHA256.HashData(expectedBody))}'";
            var manifest = Path.Combine(directory.FullName, "csp-hashes.json");
            using var hashes = JsonDocument.Parse(await File.ReadAllTextAsync(manifest, cancellationToken));

            await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).Contains($"url(/{local})");
            await Assert.That(hashes.RootElement.GetProperty("styleSrc")[0].GetString()).IsEqualTo(expectedHash);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Drives one PostRender call against a fresh sink.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Input HTML bytes.</param>
    private static void RunRewrite(PrivacyPlugin plugin, ReadOnlySpan<byte> html)
    {
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext ctx = new("page.md", default, html, output);
        plugin.PostRender(in ctx);
    }
}
