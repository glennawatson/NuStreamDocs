// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Xml.Linq;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Sitemap.Tests;

/// <summary>Lifecycle tests for <c>SitemapPlugin</c>, <c>NotFoundPlugin</c>, and <c>RedirectsPlugin</c> registrations.</summary>
public class SitemapPluginTests
{
    /// <summary>Filename of the emitted sitemap.</summary>
    private const string SitemapFileName = "sitemap.xml";

    /// <summary>Both files use the same base URL and sitemap locations follow the configured route shape.</summary>
    /// <param name="cancellationToken">Cancellation for generated paths and file reads.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task Finalize_GeneratedRoutes_WritesSortedLocationsAndRobots(CancellationToken cancellationToken)
    {
        const int Samples = 64;
        const int MaxLabelLength = 12;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength];
        var padding = Gen.OneOf(string.Empty, " ", "\t", "\t \t");
        await Gen.Select(labels, padding, Gen.Bool, Gen.Bool).SampleAsync(
            async (label, outer, trailingSlash, directoryUrls) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var temp = new SitemapTempDir();
                var plugin = new SitemapPlugin();
                var canonical = $"https://docs.example.test/{label}";
                var configured = trailingSlash ? $"{canonical}/" : canonical;
                BuildConfigureContext context = new(temp.Root, temp.Root, [], new()) { SiteUrl = Encoding.UTF8.GetBytes($"{outer}{configured}{outer}"), UseDirectoryUrls = directoryUrls };
                await plugin.ConfigureAsync(context, cancellationToken);
                ScanPage(plugin, $"topics\\{label}&details.md");
                ScanPage(plugin, "topics/index.md");
                ScanPage(plugin, "index.md");
                await plugin.FinalizeAsync(new(temp.Root, []), cancellationToken);

                string[] routes = directoryUrls
                    ? ["./", "topics/", $"topics/{label}&details/"]
                    : ["index.html", $"topics/{label}&details.html", "topics/index.html"];
                Array.Sort(routes, StringComparer.Ordinal);
                for (var index = 0; index < routes.Length; index++)
                {
                    routes[index] = $"{canonical}/{routes[index]}";
                }

                var actual = await ReadLocationsAsync(temp.Root, cancellationToken);
                await Assert.That(string.Join('\n', actual)).IsEqualTo(string.Join('\n', routes));
                var robots = await File.ReadAllTextAsync(Path.Combine(temp.Root, "robots.txt"), cancellationToken);
                await Assert.That(robots).IsEqualTo($"User-agent: *\nAllow: /\n\nSitemap: {canonical}/sitemap.xml\n");
            },
            iter: Samples);
    }

    /// <summary>Reconfiguring the same plugin for a later build drops the preceding build's scanned pages.</summary>
    /// <param name="cancellationToken">Cancellation for generated builds and sitemap reads.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task Configure_GeneratedRebuild_DoesNotPublishOldPages(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaxLabelLength = 12;
        const string Site = "https://rebuild.example.test/";
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength];
        await Gen.Select(labels, Gen.Bool).SampleAsync(
            async (label, previousHadSiteUrl) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var first = new SitemapTempDir();
                using var second = new SitemapTempDir();
                var plugin = new SitemapPlugin();
                byte[] baseUrl = [.. "https://rebuild.example.test/"u8];
                await plugin.ConfigureAsync(new(first.Root, first.Root, [], new()) { SiteUrl = previousHadSiteUrl ? baseUrl : [] }, cancellationToken);
                ScanPage(plugin, $"older-{label}.md");
                await plugin.FinalizeAsync(new(first.Root, []), cancellationToken);

                await plugin.ConfigureAsync(new(second.Root, second.Root, [], new()) { SiteUrl = baseUrl }, cancellationToken);
                ScanPage(plugin, $"current-{label}.md");
                await plugin.FinalizeAsync(new(second.Root, []), cancellationToken);
                var locations = await ReadLocationsAsync(second.Root, cancellationToken);
                await Assert.That(locations).HasSingleItem();
                await Assert.That(locations[0]).IsEqualTo($"{Site}current-{label}.html");
            },
            iter: Samples);
    }

    /// <summary>The fallback 404 is non-indexable and never overwrites a site's own page.</summary>
    /// <param name="cancellationToken">Cancellation for generated site files.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task NotFound_GeneratedOutput_PreservesCustomPageAndIsIdempotent(CancellationToken cancellationToken)
    {
        const int Samples = 24;
        const int MaxLabelLength = 12;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength];
        await Gen.Select(labels, Gen.Bool).SampleAsync(
            async (label, custom) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var temp = new SitemapTempDir();
                var path = Path.Combine(temp.Root, "404.html");
                var sitePage = $"<!doctype html><title>Missing: {label} Ω</title>";
                if (custom)
                {
                    await File.WriteAllTextAsync(path, sitePage, cancellationToken);
                }

                var plugin = new NotFoundPlugin();
                await plugin.FinalizeAsync(new(temp.Root, []), cancellationToken);
                var first = await File.ReadAllTextAsync(path, cancellationToken);
                if (custom)
                {
                    await Assert.That(first).IsEqualTo(sitePage);
                }
                else
                {
                    await Assert.That(first).Contains("<meta name=\"robots\" content=\"noindex\">");
                    await Assert.That(first).Contains("<a href=\"/\">");
                }

                await plugin.FinalizeAsync(new(temp.Root, []), cancellationToken);
                await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo(first);
            },
            iter: Samples);
    }

    /// <summary>End-to-end finalize emits sitemap.xml + robots.txt when SiteUrl is configured.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SitemapEmitsBothFiles()
    {
        using SitemapTempDir temp = new();
        SitemapPlugin plugin = new();
        BuildConfigureContext ctx = new("/in", temp.Root, [], new()) { SiteUrl = [.. "https://docs.test"u8] };
        await plugin.ConfigureAsync(ctx, CancellationToken.None);

        ScanPage(plugin, "guide/intro.md");
        ScanPage(plugin, "index.md");
        await plugin.FinalizeAsync(new(temp.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(temp.Root, SitemapFileName))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(temp.Root, "robots.txt"))).IsTrue();
    }

    /// <summary>Without a SiteUrl the plugin no-ops at finalize.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SitemapNoOpsWithoutSiteUrl()
    {
        using SitemapTempDir temp = new();
        SitemapPlugin plugin = new();
        BuildConfigureContext ctx = new("/in", temp.Root, [], new());
        await plugin.ConfigureAsync(ctx, CancellationToken.None);

        ScanPage(plugin, "any.md");
        await plugin.FinalizeAsync(new(temp.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(temp.Root, SitemapFileName))).IsFalse();
    }

    /// <summary>Pages whose relative path produces an empty URL are skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SitemapSkipsEmptyUrl()
    {
        using SitemapTempDir temp = new();
        SitemapPlugin plugin = new();
        BuildConfigureContext ctx = new("/in", temp.Root, [], new()) { SiteUrl = [.. "https://docs.test/"u8] };
        await plugin.ConfigureAsync(ctx, CancellationToken.None);

        ScanPage(plugin, string.Empty);
        await plugin.FinalizeAsync(new(temp.Root, []), CancellationToken.None);

        // No entries → no sitemap written.
        await Assert.That(File.Exists(Path.Combine(temp.Root, SitemapFileName))).IsFalse();
    }

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() => await Assert.That(new SitemapPlugin().Name.SequenceEqual("sitemap"u8)).IsTrue();

    /// <summary>Configuration, URL collection, and writing use the normal plugin band.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Priorities_DefaultPlugin_UsesNormalBand()
    {
        var plugin = new SitemapPlugin();
        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.ScanPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.FinalizePriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>UseSitemap registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseSitemapRegisters() =>
        await Assert.That(new DocBuilder().UseSitemap()).IsTypeOf<DocBuilder>();

    /// <summary>UseNotFoundPage registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseNotFoundPageRegisters() =>
        await Assert.That(new DocBuilder().UseNotFoundPage()).IsTypeOf<DocBuilder>();

    /// <summary>UseRedirects with entries registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseRedirectsWithEntries() =>
        await Assert.That(new DocBuilder().UseRedirects(("old.html", "/new.html"))).IsTypeOf<DocBuilder>();

    /// <summary>UseRedirects with options + entries registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseRedirectsWithOptions() =>
        await Assert.That(new DocBuilder().UseRedirects(RedirectsOptions.Default, ("old.html", "/new.html")))
            .IsTypeOf<DocBuilder>();

    /// <summary>Drives one Scan call against the plugin for the supplied relative path.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="relativePath">Source-relative markdown path.</param>
    private static void ScanPage(SitemapPlugin plugin, string relativePath)
    {
        PageScanContext ctx = new(relativePath, default, default);
        plugin.Scan(in ctx);
    }

    /// <summary>Reads the XML locations in their emitted order.</summary>
    /// <param name="root">Output directory for the generated sitemap.</param>
    /// <param name="cancellationToken">Cancellation for the XML read.</param>
    /// <returns>Decoded location text.</returns>
    private static async Task<string[]> ReadLocationsAsync(string root, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(Path.Combine(root, SitemapFileName));
        var xml = await XDocument.LoadAsync(stream, LoadOptions.None, cancellationToken);
        XNamespace sitemap = "http://www.sitemaps.org/schemas/sitemap/0.9";
        List<string> locations = [];
        foreach (var location in xml.Descendants(sitemap + "loc"))
        {
            locations.Add(location.Value);
        }

        return [.. locations];
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class SitemapTempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="SitemapTempDir"/> class.</summary>
        public SitemapTempDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-sm-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path to the scratch directory.</summary>
        public string Root { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // already gone
            }
        }
    }
}
