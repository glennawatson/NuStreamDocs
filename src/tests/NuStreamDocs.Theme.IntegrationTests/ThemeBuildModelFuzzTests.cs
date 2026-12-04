// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Announcement;
using NuStreamDocs.Building;
using NuStreamDocs.Comments;
using NuStreamDocs.Components;
using NuStreamDocs.Fonts;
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
}
