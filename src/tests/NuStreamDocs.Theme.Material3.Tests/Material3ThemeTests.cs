// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;
using NuStreamDocs.Search.Pagefind;

namespace NuStreamDocs.Theme.Material3.Tests;

/// <summary>End-to-end tests for the Material 3 theme assembly.</summary>
public class Material3ThemeTests
{
    /// <summary>Value for the settings section title.</summary>
    private const string SettingsTitle = "Settings";

    /// <summary>Value for the fixture library name.</summary>
    private const string LibraryName = "Akavache";

    /// <summary>Value for the settings namespace.</summary>
    private const string SettingsNamespace = "Akavache.Settings";

    /// <summary>Value for the fixture site title.</summary>
    private const string SiteTitle = "MD3 Site";

    /// <summary>Value for the page content.</summary>
    private const string PageMarkdown = "# Page";

    /// <summary>Rendered directory-URL output file name.</summary>
    private const string IndexHtmlFileName = "index.html";

    /// <summary>Hex character count in a <c>?v=</c> asset hash token.</summary>
    private const int VersionHashHexLength = 8;

    /// <summary>Loading the theme should compile every shipped template and asset.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadCompilesAllTemplatesAndAssets()
    {
        var theme = Material3Theme.Load();

        await Assert.That(theme.Page.InstructionCount).IsGreaterThan(0);
        await Assert.That(theme.Partials.GetAlternateLookup<ReadOnlySpan<byte>>().ContainsKey("header"u8)).IsTrue();
        await Assert.That(theme.Partials.GetAlternateLookup<ReadOnlySpan<byte>>().ContainsKey("sidebar"u8)).IsTrue();
        await Assert.That(theme.StaticAssets.ContainsKey("assets/stylesheets/material3.css")).IsTrue();
        await Assert.That(theme.StaticAssets.ContainsKey("assets/javascripts/material3.js")).IsTrue();
        await Assert.That(theme.StaticAssets.ContainsKey("assets/images/favicon.svg")).IsTrue();
    }

    /// <summary>Embedded mode should write the bundle and wrap pages in the MD3 shell.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmbeddedModeWritesAssetsAndWrapsPages()
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "intro.md"), "# Intro\n\nbody");

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseMaterial3Theme(static opts => opts.WithSiteName(SiteTitle))
            .BuildAsync();

        var cssPath = Path.Combine(fixture.Site, "assets", "stylesheets", "material3.css");
        await Assert.That(File.Exists(cssPath)).IsTrue();

        var pagePath = Path.Combine(fixture.Site, "intro.html");
        var html = await File.ReadAllTextAsync(pagePath);
        await Assert.That(html).Contains("<!doctype html>");
        await Assert.That(html).Contains(SiteTitle);
        await Assert.That(html).Contains("data-md-color-scheme=\"default\"");
        await Assert.That(html).Contains("href=\"assets/stylesheets/material3.css\"");
        await Assert.That(html).Contains("<h1>");
    }

    /// <summary>Search-enabled builds render the Material 3 search surface and richer repository badge scaffolding.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SearchAndRepoBadgeRenderInHeader()
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "page.md"), PageMarkdown);

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UsePagefindSearch()
            .UseMaterial3Theme(static opts => opts
                .WithSiteName(SiteTitle)
                .WithRepoUrl("https://github.com/owner/repo"))
            .BuildAsync();

        var pagePath = Path.Combine(fixture.Site, "page.html");
        var html = await File.ReadAllTextAsync(pagePath);
        await Assert.That(html).Contains("data-md-component=\"search\"");
        await Assert.That(html).Contains("data-md-component=\"search-results\"");
        await Assert.That(html).Contains("data-md-component=\"search-query\"");
        await Assert.That(html).Contains("data-md-component=\"search-close\"");
        await Assert.That(html).Contains("<input");

        // Pagefind ships its real WASM loader plus the bind glue via head-extras —
        // no nustreamdocs:search-index meta tag (the loader is imported directly).
        // The theme rewrites site-absolute /assets paths to page-relative paths, so
        // top-level pages see "assets/..." here while deeper pages would see "../assets/...".
        await Assert.That(html).Contains("/pagefind/pagefind.js");
        await Assert.That(html).Contains("pagefind-bind.js");
        await Assert.That(html).DoesNotContain("nustreamdocs:search-index");

        await Assert.That(html).Contains("https://github.com/owner/repo");
        await Assert.That(html).Contains("data-md-component=\"source-facts\"");
    }

    /// <summary>
    /// With <c>DocBuilder.UseDirectoryUrls()</c> on, a non-index page like
    /// <c>api/Akavache.Settings/Akavache/Settings/AkavacheBuilderAsyncExtensions.md</c> serves at
    /// <c>/api/Akavache.Settings/Akavache/Settings/AkavacheBuilderAsyncExtensions/</c>, so the
    /// document is one directory deeper than the source path implies. The page's relative
    /// asset references must therefore use one extra <c>../</c> to reach the site root, otherwise
    /// the page loads with no stylesheets, scripts, or icons.
    /// </summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DirectoryUrlNonIndexPagesUseExtraDoubleDotForAssets()
    {
        using var fixture = TempBuildTree.Create();
        var deepDir = Path.Combine(fixture.Docs, "api", SettingsNamespace, LibraryName, SettingsTitle);
        _ = Directory.CreateDirectory(deepDir);
        await File.WriteAllTextAsync(Path.Combine(deepDir, "AkavacheBuilderAsyncExtensions.md"), PageMarkdown);

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseDirectoryUrls()
            .UseMaterial3Theme(static opts => opts.WithSiteName(SiteTitle))
            .BuildAsync();

        var pagePath = Path.Combine(
            fixture.Site,
            "api",
            SettingsNamespace,
            LibraryName,
            SettingsTitle,
            "AkavacheBuilderAsyncExtensions",
            IndexHtmlFileName);
        var html = await File.ReadAllTextAsync(pagePath);

        // Source path has 4 slashes; with directory URLs the served page sits at depth 5,
        // so the CSS href must climb 5 levels — `../../../../../assets/...`. Anchor on the
        // `href="` prefix so the assertion can't accept a shorter (under-climbing) prefix as a
        // substring of the correct one.
        await Assert.That(html).Contains("href=\"../../../../../assets/stylesheets/material3.css\"");
        await Assert.That(html).DoesNotContain("href=\"../../../../assets/stylesheets/material3.css\"");
    }

    /// <summary>
    /// Without directory URLs, the served path matches the source path's depth — no extra
    /// <c>../</c> hop. Same deeply nested layout, asserting the directory-URL fix doesn't
    /// regress the non-directory-URL case.
    /// </summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NonDirectoryUrlPagesKeepDepthMatchingSourcePath()
    {
        using var fixture = TempBuildTree.Create();
        var deepDir = Path.Combine(fixture.Docs, "api", SettingsNamespace, LibraryName, SettingsTitle);
        _ = Directory.CreateDirectory(deepDir);
        await File.WriteAllTextAsync(Path.Combine(deepDir, "AkavacheBuilderAsyncExtensions.md"), PageMarkdown);

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseMaterial3Theme(static opts => opts.WithSiteName(SiteTitle))
            .BuildAsync();

        var pagePath = Path.Combine(
            fixture.Site,
            "api",
            SettingsNamespace,
            LibraryName,
            SettingsTitle,
            "AkavacheBuilderAsyncExtensions.html");
        var html = await File.ReadAllTextAsync(pagePath);

        // Source path has 4 slashes; without directory URLs the served page sits at depth 4,
        // so the CSS href climbs 4 levels — `../../../../assets/...`.
        await Assert.That(html).Contains("href=\"../../../../assets/stylesheets/material3.css\"");
        await Assert.That(html).DoesNotContain("href=\"../../../../../assets/stylesheets/material3.css\"");
    }

    /// <summary>
    /// Index pages (<c>foo/index.md</c>) under directory URLs serve at the parent directory's URL
    /// (<c>/foo/</c>), so depth is unchanged — only non-index pages get the extra <c>../</c> hop.
    /// </summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DirectoryUrlIndexPagesDoNotAddExtraDoubleDot()
    {
        using var fixture = TempBuildTree.Create();
        var apiDir = Path.Combine(fixture.Docs, "api");
        _ = Directory.CreateDirectory(apiDir);
        await File.WriteAllTextAsync(Path.Combine(apiDir, "index.md"), "# API");

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseDirectoryUrls()
            .UseMaterial3Theme(static opts => opts.WithSiteName(SiteTitle))
            .BuildAsync();

        var pagePath = Path.Combine(fixture.Site, "api", IndexHtmlFileName);
        var html = await File.ReadAllTextAsync(pagePath);

        // Source path has 1 slash and is an index page → served at /api/ → depth 1.
        await Assert.That(html).Contains("href=\"../assets/stylesheets/material3.css\"");
        await Assert.That(html).DoesNotContain("href=\"../../assets/stylesheets/material3.css\"");
    }

    /// <summary>CDN mode should skip the asset write and point at the configured CDN URL.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CdnModeSkipsAssetsAndPointsAtCdn()
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "page.md"), PageMarkdown);

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseMaterial3Theme(static opts => opts.WithCdnRoot("https://example.test/md3") with
            {
                AssetSource = Material3AssetSource.Cdn
            })
            .BuildAsync();

        var cssPath = Path.Combine(fixture.Site, "assets", "stylesheets", "material3.css");
        await Assert.That(File.Exists(cssPath)).IsFalse();

        var pagePath = Path.Combine(fixture.Site, "page.html");
        var html = await File.ReadAllTextAsync(pagePath);
        await Assert.That(html).Contains("https://example.test/md3/stylesheets/material3.css");
    }

    /// <summary>Material 3 pages rewrite cache-busted extra assets relative to directory-URL depth and place them after plugin stylesheets.</summary>
    /// <param name="cancellationToken">Cancels fixture I/O and build.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExtraAssetsEmitAfterPluginStylesheetsWithContentHashAndRelativeDepth(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildTree.Create();
        var cssPath = Path.Combine(fixture.Root, "extra.css");
        await File.WriteAllBytesAsync(cssPath, [.. ":root { --md-sys-color-primary: #1f6fb8; }"u8], cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "index.md"), "# Home", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "Book.md"), "# Book", cancellationToken);

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseDirectoryUrls()
            .AddExtraCss(cssPath)
            .UsePlugin(new PluginStylesheetProvider())
            .UseMaterial3Theme(static opts => opts.WithSiteName(SiteTitle))
            .BuildAsync(cancellationToken);

        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(":root { --md-sys-color-primary: #1f6fb8; }"u8))[..VersionHashHexLength];
        var rootHtml = await File.ReadAllTextAsync(Path.Combine(fixture.Site, IndexHtmlFileName), cancellationToken);
        var bookHtml = await File.ReadAllTextAsync(Path.Combine(fixture.Site, "Book", IndexHtmlFileName), cancellationToken);

        var rootPluginAt = rootHtml.IndexOf("href=\"assets/extensions/plugin.css\"", StringComparison.Ordinal);
        var rootExtraAt = rootHtml.IndexOf($"href=\"assets/extra/extra.css?v={expectedHash}\"", StringComparison.Ordinal);
        await Assert.That(rootPluginAt).IsGreaterThanOrEqualTo(0);
        await Assert.That(rootExtraAt).IsGreaterThan(rootPluginAt);

        var bookPluginAt = bookHtml.IndexOf("href=\"../assets/extensions/plugin.css\"", StringComparison.Ordinal);
        var bookExtraAt = bookHtml.IndexOf($"href=\"../assets/extra/extra.css?v={expectedHash}\"", StringComparison.Ordinal);
        await Assert.That(bookPluginAt).IsGreaterThanOrEqualTo(0);
        await Assert.That(bookExtraAt).IsGreaterThan(bookPluginAt);
    }

    /// <summary>Test head provider simulating an extension stylesheet registered after caller extra assets.</summary>
    private sealed class PluginStylesheetProvider : IPlugin, IHeadExtraProvider
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "plugin-stylesheet-test"u8;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteHeadExtra(IBufferWriter<byte> writer) =>
            writer.Write("<link rel=\"stylesheet\" href=\"/assets/extensions/plugin.css\">"u8);
    }
}
