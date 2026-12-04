// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using System.Xml.Linq;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Sitemap;
using NuStreamDocs.Theme.Material3;

namespace NuStreamDocs.I18n.Tests;

/// <summary>End-to-end and lifecycle tests for <see cref="I18nPlugin"/> and <see cref="DocBuilderI18nExtensions"/>.</summary>
public sealed class I18nIntegrationTests
{
    /// <summary>English locale code.</summary>
    private const string EnLocale = "en";

    /// <summary>French locale code.</summary>
    private const string FrLocale = "fr";

    /// <summary>Japanese locale code.</summary>
    private const string JaLocale = "ja";

    /// <summary>Shared index Markdown filename.</summary>
    private const string IndexFile = "index.md";

    /// <summary>Name of the site's XML sitemap.</summary>
    private const string SitemapFile = "sitemap.xml";

    /// <summary>Shared normalized test site URL.</summary>
    private const string SampleSiteUrl = "https://x.test/";

    /// <summary>Gets the UTF-8 bytes of <see cref="SampleSiteUrl"/>.</summary>
    private static ReadOnlySpan<byte> SampleSiteUrlBytes => "https://x.test/"u8;

    /// <summary>Gets the display label for French translations.</summary>
    private static ReadOnlySpan<byte> FrenchLabel => "Français"u8;

    /// <summary>Prefix and suffix translations share canonical alternate URLs in both HTML and escaped sitemap XML.</summary>
    /// <param name="cancellationToken">Cancellation for generated locale trees, discovery, and sitemap reads.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task GeneratedLocaleRoutes_SitemapAndHtmlAgreeOnAlternates(CancellationToken cancellationToken)
    {
        const int Samples = 48;
        const int MaxWordLength = 14;
        const string FallbackNotice = "> Translation pending.";
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        await Gen.Select(labels, Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            async (label, includeAmpersand, useDirectoryUrls, hasTranslation) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var root = new DirectoryPath(Path.Combine(Path.GetTempPath(), $"nd-i18n-model-{Guid.NewGuid():N}")).Create();
                try
                {
                    var stem = includeAmpersand ? $"café-{label}&examples" : $"café-{label}";
                    var englishFile = $"{EnLocale}/{stem}.md";
                    var frenchStem = hasTranslation ? $"{stem}.{FrLocale}" : $"{FrLocale}/{stem}";
                    var frenchFile = $"{frenchStem}.md";
                    var english = (root / EnLocale).Create();
                    var source = Encoding.UTF8.GetBytes($"---\ntitle: Guide {label}\n---\n# Guide {label}\n");
                    await english.File($"{stem}.md").WriteAllBytesAsync(source, cancellationToken);
                    if (hasTranslation)
                    {
                        await root.File(frenchFile).WriteAllBytesAsync(source, cancellationToken);
                    }

                    var options = I18nOptions.Default.AddLocale(FrLocale, FrenchLabel).WithUntranslatedNotice("> Translation pending."u8);
                    var plugin = new I18nPlugin(options);
                    var sitemap = new SitemapPlugin();
                    BuildConfigureContext context = new(root, root, [], new()) { SiteUrl = SampleSiteUrlBytes.ToArray(), UseDirectoryUrls = useDirectoryUrls };
                    await plugin.ConfigureAsync(context, cancellationToken);
                    await sitemap.ConfigureAsync(context, cancellationToken);
                    var synthetic = new SyntheticPageSink();
                    await plugin.DiscoverAsync(new(root, root, [], synthetic), cancellationToken);
                    await AssertFallbackAsync(synthetic, hasTranslation, frenchFile, label, FallbackNotice);
                    sitemap.Scan(new(englishFile, default, default));
                    sitemap.Scan(new(frenchFile, default, default));
                    await sitemap.FinalizeAsync(new(root, []), cancellationToken);
                    await plugin.FinalizeAsync(new(root, []), cancellationToken);

                    var suffix = useDirectoryUrls ? "/" : ".html";
                    var englishUrl = $"{SampleSiteUrl}{EnLocale}/{stem}{suffix}";
                    var frenchUrl = $"{SampleSiteUrl}{frenchStem}{suffix}";
                    var htmlWriter = new ArrayBufferWriter<byte>();
                    plugin.PostRender(new(frenchFile, default, "<html><head></head><body>Guide</body></html>"u8, htmlWriter));
                    var html = Encoding.UTF8.GetString(htmlWriter.WrittenSpan);
                    await Assert.That(html).Contains("<html lang=\"fr\">");
                    await Assert.That(html).Contains($"hreflang=\"fr\" href=\"{frenchUrl.Replace("&", "&amp;", StringComparison.Ordinal)}\"");
                    await CheckSitemapAlternatesAsync(root, englishUrl, frenchUrl, cancellationToken);
                }
                finally
                {
                    root.DeleteRecursive(true);
                }
            },
            iter: Samples);
    }

    /// <summary>Verifies multi-locale build synthesizes missing translations, rewrites <c>&lt;html lang&gt;</c>, injects switcher and <c>hreflang</c>, and enriches <c>sitemap.xml</c>.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DocBuilder_UseI18n_SynthesizesFallbackSwitcherHreflangAndSitemap(CancellationToken cancellationToken)
    {
        var tempRoot = new DirectoryPath(Path.Combine(Path.GetTempPath(), $"nd-i18n-{Guid.NewGuid():N}"));
        try
        {
            var inputDir = (tempRoot / "docs").Create();
            var englishDir = (inputDir / EnLocale).Create();
            var frenchDir = (inputDir / FrLocale).Create();
            var hiddenDir = (inputDir / ".hidden").Create();
            var outputDir = tempRoot / "site";

            await inputDir.File(".dotfile.md").WriteAllBytesAsync("# Ignored"u8.ToArray(), cancellationToken);
            await hiddenDir.File("secret.md").WriteAllBytesAsync("# Ignored"u8.ToArray(), cancellationToken);
            await englishDir.File(IndexFile).WriteAllBytesAsync("# Welcome\n\nEnglish home."u8.ToArray(), cancellationToken);
            await englishDir.File("setup.md").WriteAllBytesAsync("# Setup\n\nEnglish setup."u8.ToArray(), cancellationToken);
            await frenchDir.File(IndexFile).WriteAllBytesAsync("# Bienvenue\n\nAccueil français."u8.ToArray(), cancellationToken);
            await frenchDir.File("only-fr.md").WriteAllBytesAsync("# Seulement FR"u8.ToArray(), cancellationToken);

            await new DocBuilder()
                .WithInput(inputDir)
                .WithOutput(outputDir)
                .WithSiteName("I18n Docs"u8)
                .WithSiteUrl("https://docs.example.com"u8)
                .UseDirectoryUrls()
                .UseMaterial3Theme()
                .UseSitemap()
                .UseI18n(static opts => opts
                    .AddLocale(EnLocale, "English"u8)
                    .AddLocale(FrLocale, FrenchLabel)
                    .AddLocale(JaLocale, "日本語"u8)
                    .WithUntranslatedNotice("> Fallback translation."u8))
                .BuildAsync(cancellationToken);

            var frenchIndexHtml = Encoding.UTF8.GetString(await (outputDir / FrLocale).File("index.html").ReadAllBytesAsync(cancellationToken));
            await Assert.That(frenchIndexHtml).Contains("lang=\"fr\"");
            await Assert.That(frenchIndexHtml).Contains("hreflang=\"en\" href=\"https://docs.example.com/en/\"");
            await Assert.That(frenchIndexHtml).Contains("hreflang=\"fr\" href=\"https://docs.example.com/fr/\"");
            await Assert.That(frenchIndexHtml).Contains("hreflang=\"ja\" href=\"https://docs.example.com/ja/\"");
            await Assert.That(frenchIndexHtml).Contains("hreflang=\"x-default\" href=\"https://docs.example.com/en/\"");
            await Assert.That(frenchIndexHtml).Contains("class=\"nd-lang-switcher\"");
            await Assert.That(frenchIndexHtml).Contains("aria-current=\"page\">Français</a>");

            var japaneseSetupHtml = Encoding.UTF8.GetString(await (outputDir / JaLocale / "setup").File("index.html").ReadAllBytesAsync(cancellationToken));
            await Assert.That(japaneseSetupHtml).Contains("Fallback translation.");
            await Assert.That(japaneseSetupHtml).Contains("lang=\"ja\"");

            var sitemapXml = Encoding.UTF8.GetString(await outputDir.File(SitemapFile).ReadAllBytesAsync(cancellationToken));
            await Assert.That(sitemapXml).Contains("xmlns:xhtml=\"http://www.w3.org/1999/xhtml\"");
            await Assert.That(sitemapXml).Contains("<xhtml:link rel=\"alternate\" hreflang=\"ja\" href=\"https://docs.example.com/ja/\"/>");
        }
        finally
        {
            if (tempRoot.Exists())
            {
                tempRoot.DeleteRecursive(true);
            }
        }
    }

    /// <summary>Checks that an unprefixed home page receives the same language links as its translation.</summary>
    /// <param name="cancellationToken">Cancellation for the build and sitemap read.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DocBuilder_UseI18n_EnrichesUnprefixedHomePage(CancellationToken cancellationToken)
    {
        var root = new DirectoryPath(Path.Combine(Path.GetTempPath(), $"nd-i18n-home-{Guid.NewGuid():N}")).Create();
        try
        {
            var input = (root / "docs").Create();
            var output = root / "site";
            await input.File(IndexFile).WriteAllBytesAsync("# Home"u8.ToArray(), cancellationToken);
            await (input / FrLocale).Create().File(IndexFile).WriteAllBytesAsync("# Accueil"u8.ToArray(), cancellationToken);

            await new DocBuilder()
                .WithInput(input)
                .WithOutput(output)
                .WithSiteUrl(SampleSiteUrlBytes)
                .UseDirectoryUrls()
                .UseSitemap()
                .UseI18n(static options => options.AddLocale(FrLocale, FrenchLabel))
                .BuildAsync(cancellationToken);

            await CheckSitemapAlternatesAsync(output, SampleSiteUrl, $"{SampleSiteUrl}{FrLocale}/", cancellationToken);
        }
        finally
        {
            root.DeleteRecursive(true);
        }
    }

    /// <summary>Verifies <see cref="I18nPlugin"/> guard paths, disabled state, single-locale behavior, and <see cref="DocBuilderI18nExtensions"/> overloads.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PluginGuardsAndBuilderOverloads_CoverDisabledAndMissingFileBranches(CancellationToken cancellationToken)
    {
        var builder = new DocBuilder().UseI18n().UseI18n(I18nOptions.Default);
        await Assert.That(builder).IsNotNull();

        Func<I18nOptions, I18nOptions>? nullConfigure = null;
        await Assert.That(() => new DocBuilder().UseI18n(nullConfigure!)).Throws<ArgumentNullException>();

        var defaultPlugin = new I18nPlugin();
        var nameMatches = defaultPlugin.Name.SequenceEqual("i18n"u8);
        await Assert.That(nameMatches).IsTrue();
        await Assert.That(defaultPlugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(defaultPlugin.DiscoverPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(defaultPlugin.PostRenderPriority.Band).IsEqualTo(PluginBand.Latest);
        await Assert.That(defaultPlugin.FinalizePriority.Band).IsEqualTo(PluginBand.Late);
        await Assert.That(defaultPlugin.StaticAssets.Length).IsEqualTo(1);
        await Assert.That(defaultPlugin.NeedsRewrite("<html></html>"u8)).IsTrue();
        await Assert.That(defaultPlugin.NeedsRewrite("<head></head>"u8)).IsTrue();
        await Assert.That(defaultPlugin.NeedsRewrite("<p>plain</p>"u8)).IsFalse();

        await Assert.That(I18nPlugin.NormalizeBaseUrl("   "u8).Length).IsEqualTo(0);
        await Assert.That(Encoding.UTF8.GetString(I18nPlugin.NormalizeBaseUrl(SampleSiteUrlBytes))).IsEqualTo(SampleSiteUrl);
        await Assert.That(Encoding.UTF8.GetString(I18nPlugin.NormalizeBaseUrl("https://x.test"u8))).IsEqualTo(SampleSiteUrl);

        var disabled = new I18nPlugin(I18nOptions.Default.Disable());
        await Assert.That(disabled.StaticAssets.Length).IsEqualTo(0);
        await Assert.That(disabled.NeedsRewrite("<html></html>"u8)).IsFalse();

        var disabledHead = new ArrayBufferWriter<byte>();
        disabled.WriteHeadExtra(disabledHead);
        await Assert.That(disabledHead.WrittenCount).IsEqualTo(0);

        var enabledHead = new ArrayBufferWriter<byte>();
        defaultPlugin.WriteHeadExtra(enabledHead);
        await Assert.That(enabledHead.WrittenCount).IsGreaterThan(0);

        var disabledOut = new ArrayBufferWriter<byte>();
        disabled.PostRender(new(IndexFile, default, "<p>x</p>"u8, disabledOut));
        await Assert.That(Encoding.UTF8.GetString(disabledOut.WrittenSpan)).IsEqualTo("<p>x</p>");

        var sink = new SyntheticPageSink();
        await disabled.DiscoverAsync(new(default, default, [], sink), cancellationToken);
        await defaultPlugin.DiscoverAsync(new("/nonexistent/nd-i18n-missing", default, [], sink), cancellationToken);
        await disabled.FinalizeAsync(new(default, []), cancellationToken);

        var tempDir = new DirectoryPath(Path.Combine(Path.GetTempPath(), $"nd-i18n-guard-{Guid.NewGuid():N}")).Create();
        try
        {
            await tempDir.File(IndexFile).WriteAllBytesAsync("# Solo"u8.ToArray(), cancellationToken);
            await defaultPlugin.ConfigureAsync(new(tempDir, tempDir, [], new()) { SiteUrl = SampleSiteUrlBytes.ToArray() }, cancellationToken);
            await defaultPlugin.DiscoverAsync(new(tempDir, tempDir, [], sink), cancellationToken);
            await defaultPlugin.FinalizeAsync(new(tempDir, []), cancellationToken);

            var noFallbackPlugin = new I18nPlugin(I18nOptions.Default.AddLocale(FrLocale, "FR"u8).WithoutFallback());
            await noFallbackPlugin.DiscoverAsync(new(tempDir, tempDir, [], sink), cancellationToken);

            await tempDir.File(SitemapFile).WriteAllBytesAsync("<urlset></urlset>"u8.ToArray(), cancellationToken);
            await defaultPlugin.FinalizeAsync(new(tempDir, []), cancellationToken);
        }
        finally
        {
            if (tempDir.Exists())
            {
                tempDir.DeleteRecursive(true);
            }
        }
    }

    /// <summary>Checks that discovery publishes fallback Markdown only when the translation is missing.</summary>
    /// <param name="synthetic">Discovery sink.</param>
    /// <param name="hasTranslation">Whether an actual translation exists.</param>
    /// <param name="frenchFile">Path of the French page.</param>
    /// <param name="label">Text used in the generated Markdown.</param>
    /// <param name="notice">Fallback notice.</param>
    /// <returns>The asynchronous assertions.</returns>
    private static async Task AssertFallbackAsync(SyntheticPageSink synthetic, bool hasTranslation, string frenchFile, string label, string notice)
    {
        if (hasTranslation)
        {
            await Assert.That(synthetic.Count).IsEqualTo(0);
            return;
        }

        var pages = synthetic.Snapshot();
        await Assert.That(pages).HasSingleItem();
        await Assert.That(pages[0].RelativePath.Value).IsEqualTo(frenchFile);
        await Assert.That(Encoding.UTF8.GetString(pages[0].MarkdownBytes)).IsEqualTo($"---\ntitle: Guide {label}\n---\n\n{notice}\n\n# Guide {label}\n");
    }

    /// <summary>Checks every sitemap row for the full set of language links.</summary>
    /// <param name="root">Build output root.</param>
    /// <param name="englishUrl">Expected English URL.</param>
    /// <param name="frenchUrl">Expected French URL.</param>
    /// <param name="cancellationToken">Cancellation for the sitemap read.</param>
    /// <returns>The asynchronous assertions.</returns>
    private static async Task CheckSitemapAlternatesAsync(DirectoryPath root, string englishUrl, string frenchUrl, CancellationToken cancellationToken)
    {
        const int UrlCount = 2;
        const int LanguageLinkCount = 3;
        XNamespace site = "http://www.sitemaps.org/schemas/sitemap/0.9";
        XNamespace xhtml = "http://www.w3.org/1999/xhtml";
        var xml = XDocument.Parse(await File.ReadAllTextAsync(root.File(SitemapFile), cancellationToken));
        XElement[] rows = [.. xml.Root!.Elements(site + "url")];
        await Assert.That(rows.Length).IsEqualTo(UrlCount);
        foreach (var row in rows)
        {
            XElement[] links = [.. row.Elements(xhtml + "link")];
            await Assert.That(links.Length).IsEqualTo(LanguageLinkCount);
            var values = Array.ConvertAll(links, static link => $"{link.Attribute("hreflang")!.Value}={link.Attribute("href")!.Value}");
            await Assert.That(string.Join('\n', values)).IsEqualTo($"en={englishUrl}\nfr={frenchUrl}\nx-default={englishUrl}");
        }
    }
}
