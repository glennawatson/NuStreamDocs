// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Announcement;
using NuStreamDocs.Building;
using NuStreamDocs.Comments;
using NuStreamDocs.Components;
using NuStreamDocs.Fonts;
using NuStreamDocs.Plugins;
using NuStreamDocs.Theme.Material;
using NuStreamDocs.Theme.Material3;

namespace NuStreamDocs.Theme.IntegrationTests;

/// <summary>Models per-page plugins through complete two-page builds under both themes.</summary>
public sealed class ThemeBuildModelFuzzTests
{
    /// <summary>Fixed seed for independent page options.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Generated two-page builds per theme.</summary>
    private const int Samples = 16;

    /// <summary>Maximum generated route and body label length.</summary>
    private const int MaxLabelLength = 20;

    /// <summary>File emitted for the local font fixture page.</summary>
    private const string FontPage = "fonts.html";

    /// <summary>Markup present only when the announcement bar is visible.</summary>
    private const string BannerMarker = "class=\"nd-announce\"";

    /// <summary>Markup present only when comments are visible.</summary>
    private const string CommentsMarker = "data-nd-comments";

    /// <summary>Path of the optional component stylesheet.</summary>
    private const string ComponentStylesheet = "extensions/components.css";

    /// <summary>Default banner text of the generated site.</summary>
    private const string DefaultBanner = "Site-wide release notes";

    /// <summary>Both themes preserve page-local options and write links to matching local assets.</summary>
    /// <param name="theme">Theme to use in each generated build.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material)]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material3)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task PerPagePluginsStayScopedUnderEitherTheme(PluginThemeIntegrationTests.ThemeKind theme, CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaxLabelLength], Gen.Bool, Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            (label, directory, banner, comments, card) => VerifySiteAsync(theme, new(label.ToLowerInvariant(), directory, banner, comments, card), cancellationToken),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>A site font override replaces the theme fonts in both published assets and the rendered head, with optional preloading.</summary>
    /// <param name="theme">Theme consuming the registered font provider.</param>
    /// <param name="cancellationToken">Cancels the generated builds.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material)]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material3)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedFontOverrideReachesTheThemeHead(PluginThemeIntegrationTests.ThemeKind theme, CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength], Gen.Bool).SampleAsync(
            async (family, preload) =>
            {
                using var fixture = TempBuildTree.Create();
                const string SourceName = "local.woff2";
                const string AssetDirectory = "assets/site-fonts";
                var bytes = Encoding.UTF8.GetBytes($"Font face without metrics: {family}");
                await File.WriteAllBytesAsync(Path.Combine(fixture.Docs, SourceName), bytes, cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "fonts.md"), "# Fonts", cancellationToken);
                var options = FontsOptions.Default.WithOffline(true).WithOutputSubdirectory(AssetDirectory)
                    .AddLocalFont(Encoding.UTF8.GetBytes(family), SourceName);
                var builder = new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site);
                _ = theme is PluginThemeIntegrationTests.ThemeKind.Material ? builder.UseMaterialTheme() : builder.UseMaterial3Theme();
                await builder.UseFonts(preload ? options : options.WithoutPreload()).BuildAsync(cancellationToken);

                var directory = Path.Combine(fixture.Site, AssetDirectory);
                var fontFiles = Directory.GetFiles(directory, "*.woff2");
                if (fontFiles is not [var fontPath])
                {
                    return false;
                }

                var shipped = await File.ReadAllBytesAsync(fontPath, cancellationToken);
                var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, FontPage), cancellationToken);
                var css = await File.ReadAllTextAsync(Path.Combine(directory, "fonts.css"), cancellationToken);
                var url = $"{AssetDirectory}/{Path.GetFileName(fontPath)}";
                return bytes.AsSpan().SequenceEqual(shipped) && css.Contains($"font-family:\"{family}\"", StringComparison.Ordinal)
                    && css.Contains($"/{url}", StringComparison.Ordinal)
                    && html.Contains($"href=\"{AssetDirectory}/fonts.css\"", StringComparison.Ordinal)
                    && html.Contains($"href=\"{url}\"", StringComparison.Ordinal) == preload;
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Replacing a previously used font configuration removes its assets and links from the next build.</summary>
    /// <param name="cancellationToken">Cancels the generated builds.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedFontReplacementDropsThePreviousBuildAssets(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength], Gen.Bool).SampleAsync(
            async (family, replaceWithFace) =>
            {
                using var fixture = TempBuildTree.Create();
                const string FacePath = "local.woff2";
                const string FirstDirectory = "assets/initial-fonts";
                const string NextDirectory = "assets/replacement-fonts";
                await File.WriteAllBytesAsync(Path.Combine(fixture.Docs, FacePath), Encoding.UTF8.GetBytes(family), cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "fonts.md"), "# Fonts", cancellationToken);
                var offline = FontsOptions.Default.WithOffline(true);
                var options = offline.WithOutputSubdirectory(FirstDirectory).AddLocalFont("First"u8, FacePath);
                var builder = new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site).UseMaterialTheme().UseFonts(options);
                await builder.BuildAsync(cancellationToken);
                var firstHtml = await File.ReadAllTextAsync(Path.Combine(fixture.Site, FontPage), cancellationToken);
                if (!firstHtml.Contains($"{FirstDirectory}/fonts.css", StringComparison.Ordinal))
                {
                    return false;
                }

                var replacement = replaceWithFace ? offline.WithOutputSubdirectory(NextDirectory).AddLocalFont(Encoding.UTF8.GetBytes(family), FacePath) : offline;
                var nextSite = Path.Combine(fixture.Site, "replacement");
                await builder.WithOutput(nextSite).UseFonts(replacement).BuildAsync(cancellationToken);
                var html = await File.ReadAllTextAsync(Path.Combine(nextSite, FontPage), cancellationToken);
                return !Directory.Exists(Path.Combine(nextSite, FirstDirectory))
                    && !html.Contains(FirstDirectory, StringComparison.Ordinal)
                    && html.Contains($"{NextDirectory}/fonts.css", StringComparison.Ordinal) == replaceWithFace
                    && File.Exists(Path.Combine(nextSite, NextDirectory, "fonts.css")) == replaceWithFace;
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Registered head fragments use fully configured provider state, even when priorities reverse registration order.</summary>
    /// <param name="cancellationToken">Cancels the generated builds.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedHeadFragmentsUseCompletedConfigurationInRegistrationOrder(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength], Gen.Bool).SampleAsync(
            async (label, reverse) =>
            {
                using var fixture = TempBuildTree.Create();
                await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "ordered.md"), "# Home", cancellationToken);
                var early = new ConfiguredFragment($"early-{label}", new(PluginBand.Earliest));
                var late = new ConfiguredFragment($"late-{label}", new(PluginBand.Latest, int.MaxValue));
                var (first, second) = reverse ? (late, early) : (early, late);
                var builder = new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site)
                    .UseMaterialTheme().UseFonts(FontsOptions.Default.WithOffline(true));
                await builder.UsePlugin(first).UsePlugin(second).BuildAsync(cancellationToken);

                var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, "ordered.html"), cancellationToken);
                var firstIndex = html.IndexOf(first.Tag, StringComparison.Ordinal);
                return firstIndex >= 0 && html.IndexOf(second.Tag, StringComparison.Ordinal) > firstIndex
                    && first.Emissions == 1 && second.Emissions == 1;
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Builds and checks a page and its unmodified sibling.</summary>
    /// <param name="theme">Theme configuration.</param>
    /// <param name="model">Generated site and page options.</param>
    /// <param name="token">Test cancellation token.</param>
    /// <returns>True when all generated options stay scoped to the intended page.</returns>
    private static async Task<bool> VerifySiteAsync(PluginThemeIntegrationTests.ThemeKind theme, SiteModel model, CancellationToken token)
    {
        using var fixture = TempBuildTree.Create();
        var sourceDirectory = Path.Combine(fixture.Docs, "guide");
        _ = Directory.CreateDirectory(sourceDirectory);
        await File.WriteAllTextAsync(Path.Combine(sourceDirectory, $"{model.Label}.md"), SourceFor(model), token);
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "index.md"), "# Front page", token);

        var builder = new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site).UseDirectoryUrls(model.Directory);
        _ = theme is PluginThemeIntegrationTests.ThemeKind.Material ? builder.UseMaterialTheme() : builder.UseMaterial3Theme();

        // An explicit empty offline font configuration prevents the theme's built-in font provider from running.
        _ = builder.UseFonts(FontsOptions.Default.WithOffline(true))
            .UseAnnouncement("release"u8, "Site-wide release notes"u8)
            .UseGiscus("owner/docs"u8, "repo-id"u8, "Doc examples"u8, "category-id"u8)
            .UseComponents();
        _ = await builder.BuildAsync(token);

        var guide = Path.Combine(fixture.Site, "guide");
        var page = model.Directory ? Path.Combine(guide, model.Label, "index.html") : Path.Combine(guide, $"{model.Label}.html");
        var html = await File.ReadAllTextAsync(page, token);
        var other = await File.ReadAllTextAsync(Path.Combine(fixture.Site, "index.html"), token);
        return MatchesPage(html, model) && MatchesSibling(other)
            && (!model.Card || File.Exists(Path.Combine(fixture.Site, "assets", "extensions", "components.css")));
    }

    /// <summary>Writes structured Markdown from independently generated page settings.</summary>
    /// <param name="model">Page options.</param>
    /// <returns>Page source with frontmatter and optional component syntax.</returns>
    private static string SourceFor(SiteModel model)
    {
        var banner = model.Banner ? $"'News {model.Label} **today**'" : "false";
        var source = new StringBuilder($"---\nbanner: {banner}\ncomments: {(model.Comments ? "true" : "false")}\n---\n# Page {model.Label}\n");
        if (model.Card)
        {
            _ = source.Append("\n//// cards | 2\n/// card | Use this\n").Append("Try a **local** build.\n///\n////\n");
        }

        return source.ToString();
    }

    /// <summary>Checks expected body markup, its only required stylesheet, and relative asset depth.</summary>
    /// <param name="html">Rendered generated page.</param>
    /// <param name="model">Model for that page.</param>
    /// <returns>True when all configured page options are reflected in the markup.</returns>
    private static bool MatchesPage(string html, SiteModel model)
    {
        var stylesheet = model.Directory ? $"../../assets/{ComponentStylesheet}" : $"../assets/{ComponentStylesheet}";
        return html.Contains($"News {model.Label} <strong>today</strong>", StringComparison.Ordinal) == model.Banner
            && html.Contains(BannerMarker, StringComparison.Ordinal) == model.Banner
            && !html.Contains(DefaultBanner, StringComparison.Ordinal)
            && html.Contains(CommentsMarker, StringComparison.Ordinal) == model.Comments
            && html.Contains("nd-card", StringComparison.Ordinal) == model.Card
            && html.Contains($"href=\"{stylesheet}\"", StringComparison.Ordinal) == model.Card
            && html.Contains("Try a <strong>local</strong> build.", StringComparison.Ordinal) == model.Card;
    }

    /// <summary>Checks that unrelated pages retain the defaults and don't link optional components.</summary>
    /// <param name="html">Rendered unmodified page.</param>
    /// <returns>True when the generated page did not leak state into its sibling.</returns>
    private static bool MatchesSibling(string html) =>
        html.Contains(DefaultBanner, StringComparison.Ordinal)
        && html.Contains(CommentsMarker, StringComparison.Ordinal)
        && !html.Contains(ComponentStylesheet, StringComparison.Ordinal);

    /// <summary>Options generated for the site and for the page within it.</summary>
    /// <param name="Label">Route and content label.</param>
    /// <param name="Directory">Whether to emit directory URLs.</param>
    /// <param name="Banner">Whether the page contains a custom banner.</param>
    /// <param name="Comments">Whether the page shows giscus comments.</param>
    /// <param name="Card">Whether the page has a component card.</param>
    private readonly record struct SiteModel(string Label, bool Directory, bool Banner, bool Comments, bool Card);

    /// <summary>Writes a configured fragment and counts the theme's requests for it.</summary>
    /// <param name="name">Unique name for the emitted metadata.</param>
    /// <param name="priority">Order in the configuration phase.</param>
    private sealed class ConfiguredFragment(string name, PluginPriority priority) : IBuildConfigurePlugin, IHeadExtraProvider
    {
        /// <summary>Bytes published by configuration.</summary>
        private byte[] _configured = [];

        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "head-fragment"u8;

        /// <inheritdoc/>
        public PluginPriority ConfigurePriority => priority;

        /// <summary>Gets the number of times the theme requested this fragment.</summary>
        public int Emissions { get; private set; }

        /// <summary>Gets the metadata expected on the page after configuration.</summary>
        public string Tag { get; } = $"<meta name=\"{name}\">";

        /// <inheritdoc/>
        public ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _configured = Encoding.UTF8.GetBytes(Tag);
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public void WriteHeadExtra(IBufferWriter<byte> writer)
        {
            Emissions++;
            writer.Write(_configured);
        }
    }
}
