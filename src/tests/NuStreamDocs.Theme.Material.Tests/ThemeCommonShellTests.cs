// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Templating;
using NuStreamDocs.Theme.Common;
using NuStreamDocs.Theme.Material.IconShortcode;

namespace NuStreamDocs.Theme.Material.Tests;

/// <summary>Tests the shared theme lifecycle and the values supplied to page templates.</summary>
public class ThemeCommonShellTests
{
    /// <summary>Fixture docs favicon path.</summary>
    private const string FaviconFileName = "favicon.svg";

    /// <summary>Fixture footer partial path.</summary>
    private const string FooterFileName = "footer.html";

    /// <summary>Fixture build status for themes without a shipped error page.</summary>
    private const string ErrorFileName = "404.md";

    /// <summary>Gets the normal local asset prefix.</summary>
    private static ReadOnlySpan<byte> LocalAssets => "/assets"u8;

    /// <summary>Gets the minimal shell used for lifecycle tests.</summary>
    private static ReadOnlySpan<byte> BodyTemplate => "{{body}}"u8;

    /// <summary>Social link copies retain their target and icon, and their individual titles reach the rendered template.</summary>
    /// <param name="cancellationToken">Cancels configuration of the generated theme shell.</param>
    /// <returns>The generated rendering checks.</returns>
    [Test]
    public async Task SocialLinksRenderInOrderWithTheirOwnTitles(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaximumLength = 20;
        await Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLength].SampleAsync(
            async label =>
            {
                var target = $"https://social.example/{label}";
                var link = new ThemeSocialLink(Encoding.UTF8.GetBytes(target), Encoding.UTF8.GetBytes(label), "<svg/>"u8.ToArray());
                var renamed = link with { Title = Encoding.UTF8.GetBytes($"next-{label}") };
                ShellOptions options = new([.. LocalAssets]) { SocialLinks = [link, renamed] };
                FixturePlugin plugin = new(options, [.. "{{#social}}{{social_url}}|{{social_title}}|{{{social_icon}}};{{/social}}"u8], []);
                await plugin.ConfigureAsync(new(default, default, [], new()), cancellationToken);
                var rendered = Render(plugin, "page.md", [], []);
                return rendered.Contains($"{target}|{label}|<svg/>;{target}|next-{label}|<svg/>;", StringComparison.Ordinal);
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>HTTP, frontmatter, and plugin inputs appear in the configured shell independently of the stock theme layout.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Render_UsesPageMetadataAndConfiguredShellValues()
    {
        using var tree = TempBuildTree.Create();
        const int logoWidth = 17;
        const int logoHeight = 21;
        await File.WriteAllTextAsync(Path.Combine(tree.Docs, "..", FooterFileName), "Footer", CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(tree.Docs, FaviconFileName), "icon", CancellationToken.None);
        ShellOptions options = new([.. LocalAssets])
        {
            Logo = [.. "/logo.svg"u8],
            LogoWidth = logoWidth,
            LogoHeight = logoHeight,
            SiteUrl = [.. "http://example.test/site/"u8],
            RepoUrl = [.. "https://git.example.test/team/repo/"u8],
            EditUri = [.. "HTTP://git.example.test/changes///"u8],
            Copyright = [.. "From {year} to {year}."u8],
            FooterPartialPath = [.. "footer.html"u8],
            EnableScrollToTop = true,
            EnableTocFollow = true,
            SocialLinks = [new([.. "https://social.example.test"u8], [.. "Social"u8], [.. "<svg/>"u8])],
        };
        var page = """
            {{{page_title}}}|{{description}}|{{author}}|{{asset_root}}|{{logo}}|{{logo_width}}x{{logo_height}}|{{favicon}}|
            {{canonical_url}}|{{edit_url}}|{{repo_label}}|{{copyright}}|{{footer_partial}}|
            {{#social}}{{social_url}}|{{social_title}}|{{{social_icon}}}{{/social}}|{{social_present}}|
            {{scroll_to_top}}|{{toc_follow}}|{{search_enabled}}|{{hide_navigation}}|{{hide_toc}}|
            {{{head_extras}}}{{{body}}}
            """u8;
        var plugin = new FixturePlugin(options, [.. page], []);
        BuildConfigureContext configure = new(tree.Docs, tree.Site, [new AuxiliaryPlugin(true)], new()) { UseDirectoryUrls = true, SiteAuthor = [.. "Fallback"u8] };
        await plugin.ConfigureAsync(configure, CancellationToken.None);

        var input = "---\ntitle: \"A & B\"\ndescription: 'Description'\nauthor: 'Alice'\nhide: [navigation, toc]\n---\n"u8;
        var rendered = Render(plugin, "/guide\\chapter.md", input, "<p>Body</p>"u8);
        var year = TimeProvider.System.GetUtcNow().Year.ToString(CultureInfo.InvariantCulture);

        await Assert.That(rendered).Contains("A &amp; B|Description|Alice|../../assets|../../logo.svg|17x21|../../favicon.svg|");
        await Assert.That(rendered).Contains("http://example.test/site/guide/chapter/|HTTP://git.example.test/changes/guide/chapter.md|team/repo|");
        await Assert.That(rendered).Contains($"From {year} to {year}.|Footer|");
        await Assert.That(rendered).Contains("https://social.example.test|Social|<svg/>|1|");
        await Assert.That(rendered).Contains("1|1|1|1|1|");
        await Assert.That(rendered).Contains("href=\"../../assets/one.css\"");
        await Assert.That(rendered).Contains("href='../../assets/two.css'");
        await Assert.That(rendered).Contains("url(/assets/unchanged.svg)");
        await Assert.That(rendered).EndsWith("<p>Body</p>");
    }

    /// <summary>Error pages keep their URL roots and only quote-matched assets are changed on ordinary pages.</summary>
    /// <param name="root">Configured asset root.</param>
    /// <param name="icon">Configured logo.</param>
    /// <param name="writeAssets">Whether the bundled fallback favicon is reachable.</param>
    /// <param name="expected">Expected asset, logo, and favicon template values.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("assets", "logo.svg", true, "/assets|/logo.svg|/assets/images/favicon.svg|")]
    [Arguments("/assets", "/logo.svg", false, "/assets|/logo.svg||")]
    [Arguments("https://cdn.example.test/assets", "https://cdn.example.test/logo.svg", false, "https://cdn.example.test/assets|https://cdn.example.test/logo.svg||")]
    public async Task Render_404AnchorsRelativeAssetReferences(string root, string icon, bool writeAssets, string expected)
    {
        ShellOptions options = new(Encoding.UTF8.GetBytes(root))
        {
            Logo = Encoding.UTF8.GetBytes(icon),
            WriteEmbeddedAssets = writeAssets,
            DefaultEmbeddedFaviconRelativeUrl = [.. "/images/favicon.svg"u8],
            SocialLinks = null!,
        };
        FixturePlugin plugin = new(options, [.. "{{asset_root}}|{{logo}}|{{favicon}}|{{{head_extras}}}"u8], []);
        await plugin.ConfigureAsync(new(default, default, [new AuxiliaryPlugin(true)], new()), CancellationToken.None);

        var rendered = Render(plugin, ErrorFileName, [], []);

        await Assert.That(rendered).StartsWith(expected);
        await Assert.That(rendered).Contains("href=\"/assets/one.css\"");
    }

    /// <summary>Relative assets on a root page have exactly one leading slash removed.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Render_RootPageKeepsUnrootedAssetUrls()
    {
        ShellOptions options = new([.. "assets"u8]) { Logo = [.. "logo.svg"u8], Favicon = [.. "custom.ico"u8], RepoUrl = [.. "https://git.example.test"u8] };
        FixturePlugin plugin = new(options, [.. "{{asset_root}}|{{logo}}|{{favicon}}|{{repo_label}}|{{page_title}}|{{author}}"u8], []);
        var configuration = new BuildConfigureContext(default, default, [], new()) { SiteAuthor = [.. "Site Author"u8] };
        await plugin.ConfigureAsync(configuration, CancellationToken.None);

        var rendered = Render(plugin, "/index.md", [], []);

        await Assert.That(rendered).IsEqualTo("assets|logo.svg|custom.ico|https://git.example.test||Site Author");
    }

    /// <summary>An absolute footer override works independently of the input directory.</summary>
    /// <param name="missing">Whether the override file should be missing.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Configure_AbsoluteFooterPath_UsesOnlyAnExistingFile(bool missing)
    {
        using var tree = TempBuildTree.Create();
        var path = Path.Combine(tree.Docs, FooterFileName);
        if (!missing)
        {
            await File.WriteAllTextAsync(path, "Override", CancellationToken.None);
        }

        ShellOptions options = new([.. LocalAssets]) { FooterPartialPath = Encoding.UTF8.GetBytes(path), Logo = [.. "/logo.svg"u8] };
        FixturePlugin plugin = new(options, [.. "{{footer_partial}}|{{logo}}"u8], []);
        DirectoryPath inputRoot = missing ? Path.GetPathRoot(tree.Docs) : default(DirectoryPath);
        await plugin.ConfigureAsync(new(inputRoot, default, [], new()), CancellationToken.None);

        await Assert.That(Render(plugin, "about.md", [], [])).IsEqualTo(missing ? "|logo.svg" : "Override|logo.svg");
    }

    /// <summary>Finalization before configuration uses the supplied output directory.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Finalize_WithFallbackRoot_WritesEmbeddedAssets()
    {
        using var tree = TempBuildTree.Create();
        FixturePlugin plugin = new(new([.. LocalAssets]), [.. BodyTemplate], [("assets/test.css", [.. "body{}"u8])]);
        await plugin.FinalizeAsync(new(default, []), CancellationToken.None);
        await plugin.FinalizeAsync(new(tree.Site, []), CancellationToken.None);

        var css = await File.ReadAllTextAsync(Path.Combine(tree.Site, "assets", "test.css"), CancellationToken.None);
        await Assert.That(css).IsEqualTo("body{}");
        await Assert.That(plugin.FinalizePriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>Discovery leaves a custom error page intact and skips absent inputs or templates.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Discover_WithoutBundledErrorPage_DoesNotWrite()
    {
        using var tree = TempBuildTree.Create();
        FixturePlugin plugin = new(new([.. LocalAssets]), [.. BodyTemplate], []);
        BuildDiscoverContext context = new(tree.Docs, tree.Site, [], new());
        var errorPage = Path.Combine(tree.Docs, ErrorFileName);
        await plugin.DiscoverAsync(context with { InputRoot = default }, CancellationToken.None);
        await plugin.DiscoverAsync(context with { InputRoot = Path.Combine(tree.Docs, "missing") }, CancellationToken.None);
        await plugin.DiscoverAsync(context, CancellationToken.None);
        await Assert.That(File.Exists(errorPage)).IsFalse();

        await File.WriteAllTextAsync(errorPage, "Custom 404", CancellationToken.None);
        await plugin.DiscoverAsync(context, CancellationToken.None);

        await Assert.That(await File.ReadAllTextAsync(errorPage, CancellationToken.None)).IsEqualTo("Custom 404");
        await Assert.That(plugin.DiscoverPriority.Band).IsEqualTo(PluginBand.Latest);
    }

    /// <summary>Malformed absolute URLs and edit paths fail before rendering.</summary>
    /// <param name="site">Configured site URL.</param>
    /// <param name="repo">Configured repository URL.</param>
    /// <param name="edit">Configured edit path.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("not-a-url", "", "")]
    [Arguments("", "//repo.example.test", "")]
    [Arguments("", "", "edit?")]
    [Arguments("", "", "edit#")]
    public async Task Configure_InvalidUrlOptions_RejectsBuild(string site, string repo, string edit)
    {
        ShellOptions options = new([.. LocalAssets]) { SiteUrl = Encoding.UTF8.GetBytes(site), RepoUrl = Encoding.UTF8.GetBytes(repo), EditUri = Encoding.UTF8.GetBytes(edit) };
        FixturePlugin plugin = new(options, [.. BodyTemplate], []);

        await Assert.That(async () => await plugin.ConfigureAsync(new(default, default, [], new()), CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Default interface values do not add a logo size or stylesheet to a custom theme.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultShellOptions_OmitOptionalStylesheetAndLogoSize()
    {
        IThemeShellOptions options = MaterialThemeOptions.Default;
        await Assert.That(options.LogoHeight).IsEqualTo(0);
        await Assert.That(options.PrimaryStylesheetRelativeUrl).IsEmpty();
        await Assert.That(new IconShortcodePlugin().PreRenderPriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>Empty paths keep the site URL and non-Markdown paths keep their original extension.</summary>
    /// <param name="path">Relative or empty page path.</param>
    /// <param name="copyright">Optional copyright text.</param>
    /// <param name="expected">Expected suffix after the configured site URL.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("", null, "")]
    [Arguments("manual.html", "Unchanged", "manual.html")]
    [Arguments("manual.xml", "{year}", "manual.xml")]
    public async Task Render_EmptyAndNonMarkdownPaths_UseTheConfiguredSiteUrl(string path, string? copyright, string expected)
    {
        ShellOptions options = new([.. LocalAssets])
        { SiteUrl = [.. "https://example.test/docs"u8], FooterPartialPath = null!, Copyright = copyright is null ? null! : Encoding.UTF8.GetBytes(copyright) };
        FixturePlugin plugin = new(options, [.. "{{canonical_url}}|{{copyright}}|{{{head_extras}}}"u8], []);
        await plugin.ConfigureAsync(new(default, default, [new AuxiliaryPlugin(false)], new()), CancellationToken.None);

        var rendered = Render(plugin, path, [], []);
        var year = TimeProvider.System.GetUtcNow().Year.ToString(CultureInfo.InvariantCulture);
        var renderedCopyright = copyright?.Replace("{year}", year, StringComparison.Ordinal) ?? string.Empty;

        await Assert.That(rendered).IsEqualTo($"https://example.test/docs/{expected}|{renderedCopyright}|general");
    }

    /// <summary>Partial repository labels remain legible when both path segments are not present.</summary>
    /// <param name="source">Repository string.</param>
    /// <param name="expected">Display label.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("///", "///")]
    [Arguments("single", "single")]
    [Arguments("owner/project///", "owner/project")]
    public async Task BuildRepoLabel_UsesTheAvailableSegments(string source, string expected) =>
        await Assert.That(Encoding.UTF8.GetString(ThemeUrlFormatter.BuildRepoLabel(Encoding.UTF8.GetBytes(source)))).IsEqualTo(expected);

    /// <summary>Generated UTF-8 page and folder names follow the configured served URL shape.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Render_GeneratedCanonicalAndEditPathsMatchThePage()
    {
        const int nameLimit = 14;
        const int samples = 200;
        ShellOptions options = new([.. LocalAssets])
        { SiteUrl = [.. "https://example.test/docs/"u8], RepoUrl = [.. "https://git.example.test/owner/repo"u8], EditUri = [.. "edit"u8] };
        var template = "{{canonical_url}}|{{edit_url}}"u8;
        FixturePlugin flat = new(options, [.. template], []);
        FixturePlugin directories = new(options, [.. template], []);
        var configure = new BuildConfigureContext(default, default, [], new());
        await flat.ConfigureAsync(configure, CancellationToken.None);
        await directories.ConfigureAsync(configure with { UseDirectoryUrls = true }, CancellationToken.None);

        var word = Gen.String[Gen.Char['α', 'ω'], 1, nameLimit];
        Gen.Select(word, word, Gen.Bool, Gen.Bool).Sample(
            sample =>
            {
                var (folder, name, pretty, backslash) = sample;
                var plugin = pretty ? directories : flat;
                var source = backslash ? $"{folder}\\{name}index.md" : $"{folder}/{name}index.md";
                var slug = pretty ? $"{folder}/{name}index/" : $"{folder}/{name}index.html";
                var expected = $"https://example.test/docs/{slug}|https://git.example.test/owner/repo/edit/{folder}/{name}index.md";
                return Render(plugin, source, [], []) == expected;
            },
            iter: samples);
    }

    /// <summary>Direct concurrent rendering retries a failed provider, then publishes its output once.</summary>
    /// <param name="cancellationToken">Cancels configuration and concurrent page renders.</param>
    /// <returns>The head fragment publication checks.</returns>
    [Test]
    public async Task HeadFragmentsRetryAndPublishOnce(CancellationToken cancellationToken)
    {
        const int PageCount = 16;
        const int ExpectedAttempts = 2;
        CountingHeadProvider provider = new();
        FixturePlugin plugin = new(new([.. LocalAssets]), [.. "{{{head_extras}}}"u8], []);
        await plugin.ConfigureAsync(new(default, default, [provider], new()), cancellationToken);
        await Assert.That(() => Render(plugin, "index.md", [], [])).Throws<InvalidOperationException>();
        var pages = new Task<string>[PageCount];
        for (var i = 0; i < pages.Length; i++)
        {
            pages[i] = Task.Run(() => Render(plugin, "index.md", [], []), cancellationToken);
        }

        foreach (var page in await Task.WhenAll(pages))
        {
            await Assert.That(page).Contains("published");
        }

        await Assert.That(provider.Calls).IsEqualTo(ExpectedAttempts);
    }

    /// <summary>Runs the public page hook on a prepared shell.</summary>
    /// <param name="plugin">Configured shared theme plugin.</param>
    /// <param name="path">Relative source path.</param>
    /// <param name="source">Original Markdown and frontmatter.</param>
    /// <param name="body">Pre-rendered body HTML.</param>
    /// <returns>Rendered shell bytes decoded for assertions.</returns>
    private static string Render(FixturePlugin plugin, FilePath path, ReadOnlySpan<byte> source, ReadOnlySpan<byte> body)
    {
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new(path, source, body, output);
        plugin.PostRender(context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    /// <summary>Options for testing the public shell interface independently of a specific theme.</summary>
    /// <param name="AssetRoot">Configured URL prefix for static assets.</param>
    private readonly record struct ShellOptions(byte[] AssetRoot) : IThemeShellOptions
    {
        /// <inheritdoc/>
        public byte[] SiteName { get; init; } = [];

        /// <inheritdoc/>
        public byte[] Logo { get; init; } = [];

        /// <inheritdoc/>
        public int LogoWidth { get; init; }

        /// <inheritdoc/>
        public int LogoHeight { get; init; }

        /// <inheritdoc/>
        public byte[] SiteUrl { get; init; } = [];

        /// <inheritdoc/>
        public byte[] Language { get; init; } = [];

        /// <inheritdoc/>
        public byte[] Copyright { get; init; } = [];

        /// <inheritdoc/>
        public ThemeSocialLink[] SocialLinks { get; init; } = [];

        /// <inheritdoc/>
        public byte[] FooterPartialPath { get; init; } = [];

        /// <inheritdoc/>
        public byte[] RepoUrl { get; init; } = [];

        /// <inheritdoc/>
        public byte[] EditUri { get; init; } = [];

        /// <inheritdoc/>
        public byte[] Favicon { get; init; } = [];

        /// <inheritdoc/>
        public byte[] DefaultEmbeddedFaviconRelativeUrl { get; init; } = [];

        /// <inheritdoc/>
        public bool EnableScrollToTop { get; init; }

        /// <inheritdoc/>
        public bool EnableTocFollow { get; init; }

        /// <inheritdoc/>
        public bool EnableNavigationFooter { get; init; }

        /// <inheritdoc/>
        public bool SectionScopedFooter { get; init; }

        /// <inheritdoc/>
        public bool WriteEmbeddedAssets { get; init; } = true;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ReadOnlySpan<byte> ResolveAssetRoot() => AssetRoot;
    }

    /// <summary>Theme plugin with caller-provided templates and assets.</summary>
    /// <param name="options">Theme options for the test.</param>
    /// <param name="page">Mustache template bytes.</param>
    /// <param name="assets">Static assets to emit.</param>
    private sealed class FixturePlugin(ShellOptions options, byte[] page, (FilePath RelativePath, byte[] Bytes)[] assets) : ThemePluginBase<FixturePackage, ShellOptions>(options, new(page, assets))
    {
        /// <inheritdoc/>
        public override ReadOnlySpan<byte> Name => "fixture-theme"u8;
    }

    /// <summary>Supplies a minimal package to the normal shared theme pipeline.</summary>
    /// <param name="page">Mustache template bytes.</param>
    /// <param name="assets">Static assets to emit.</param>
    private sealed class FixturePackage(byte[] page, (FilePath RelativePath, byte[] Bytes)[] assets) : IThemePackage
    {
        /// <inheritdoc/>
        public Template Page { get; } = Template.Compile(page);

        /// <inheritdoc/>
        public Dictionary<byte[], Template> Partials { get; } = [with(ByteArrayComparer.Instance)];

        /// <inheritdoc/>
        public (FilePath RelativePath, byte[] Bytes)[] StaticAssetEntries { get; } = assets;
    }

    /// <summary>Models a head provider that succeeds on retry.</summary>
    private sealed class CountingHeadProvider : IPlugin, IHeadExtraProvider
    {
        /// <summary>Number of composition attempts.</summary>
        private int _calls;

        /// <summary>Gets the total number of composition attempts.</summary>
        public int Calls => Volatile.Read(ref _calls);

        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "head-provider"u8;

        /// <inheritdoc/>
        /// <exception cref="InvalidOperationException">The provider is invoked for the first time.</exception>
        public void WriteHeadExtra(IBufferWriter<byte> writer)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                throw new InvalidOperationException("First attempt");
            }

            writer.Write("published"u8);
        }
    }

    /// <summary>Provides search capability and head-extra content.</summary>
    /// <param name="includeAssets">Whether to supply asset hrefs for rewriting.</param>
    private sealed class AuxiliaryPlugin(bool includeAssets) : ISearchUiProvider, IHeadExtraProvider
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "fixture-companion"u8;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteHeadExtra(IBufferWriter<byte> writer) => writer.Write(includeAssets ? """
            /assets/plain
            <link href="/assets/one.css">
            <link href='/assets/two.css'>
            <style>url(/assets/unchanged.svg)</style>
            """u8 : "general"u8);
    }
}
