// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Announcement;
using NuStreamDocs.Building;
using NuStreamDocs.Csp;
using NuStreamDocs.Theme.Material;
using NuStreamDocs.Theme.Material3;

namespace NuStreamDocs.Theme.IntegrationTests;

/// <summary>End-to-end tests that the announcement bar lands in the themed page on both Material 2 and Material 3.</summary>
public class AnnouncementThemeIntegrationTests
{
    /// <summary>Text of the site-wide bar registered by <c>UseSiteBar</c>.</summary>
    private const string SiteText = "Site wide";

    /// <summary>Markdown of an index page with no frontmatter.</summary>
    private const string PlainHome = "# Home\n";

    /// <summary>Opening marker of the bar element.</summary>
    private const string BarMarker = "class=\"nd-announce\"";

    /// <summary>Path of the stylesheet the plugin links.</summary>
    private const string StylesheetPath = "extensions/announcement.css";

    /// <summary>The site-wide bar is the first thing inside the body, before the theme's own markup.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material)]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material3)]
    public async Task SiteBarSitsRightAfterTheBodyTag(PluginThemeIntegrationTests.ThemeKind theme)
    {
        var pages = await BuildAsync(theme, PlainHome, static b => b.UseAnnouncement("v2"u8, "New: [read the notes](/blog/)"u8));

        var html = pages.Index;
        var bodyOpen = html.IndexOf("<body", StringComparison.Ordinal);
        var bodyTagEnd = html.IndexOf('>', bodyOpen) + 1;
        await Assert.That(html[bodyTagEnd..].TrimStart().StartsWith($"<div {BarMarker}", StringComparison.Ordinal)).IsTrue();
        await Assert.That(html).Contains("role=\"region\"");
        await Assert.That(html).Contains("aria-label=\"Announcement\"");
        await Assert.That(html).Contains("<a href=\"/blog/\">read the notes</a>");
        await Assert.That(html).Contains("<button type=\"button\" class=\"nd-announce__close\" aria-label=\"Dismiss announcement\">");
        await Assert.That(html).Contains("localStorage.getItem(k)");
        await Assert.That(html).Contains("k=\"nd-announce:v2\"");
        await Assert.That(html).Contains(StylesheetPath);
        await Assert.That(pages.Other).Contains(BarMarker);
    }

    /// <summary>A page's <c>banner:</c> frontmatter replaces the site bar on that page only and cannot be dismissed.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material)]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material3)]
    public async Task FrontmatterBannerOverridesTheSiteBar(PluginThemeIntegrationTests.ThemeKind theme)
    {
        const string Home = "---\nbanner: \"Beta **docs**\"\n---\n# Home\n";
        var pages = await BuildAsync(theme, Home, static b => UseSiteBar(b));

        await Assert.That(pages.Index).Contains("Beta <strong>docs</strong>");
        await Assert.That(pages.Index).DoesNotContain(SiteText);
        await Assert.That(pages.Index).DoesNotContain("nd-announce__close");
        await Assert.That(pages.Other).Contains(SiteText);
    }

    /// <summary><c>banner: false</c> hides the site bar and drops the stylesheet link from that page.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material)]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material3)]
    public async Task BannerFalseHidesTheSiteBar(PluginThemeIntegrationTests.ThemeKind theme)
    {
        const string Home = "---\nbanner: false\n---\n# Home\n";
        var pages = await BuildAsync(theme, Home, static b => UseSiteBar(b));

        await Assert.That(pages.Index).DoesNotContain(BarMarker);
        await Assert.That(pages.Index).DoesNotContain(StylesheetPath);
        await Assert.That(pages.Other).Contains(BarMarker);
    }

    /// <summary>With the CSP plugin registered, the dismissal script is hashed into the page's policy.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material)]
    [Arguments(PluginThemeIntegrationTests.ThemeKind.Material3)]
    public async Task DismissScriptIsHashedByTheCspPlugin(PluginThemeIntegrationTests.ThemeKind theme)
    {
        var withBar = await BuildAsync(theme, PlainHome, static b => UseSiteBar(b).UseCsp());
        var withoutBar = await BuildAsync(theme, PlainHome, static b => b.UseCsp());

        await Assert.That(withBar.Index).Contains("Content-Security-Policy");
        await Assert.That(CountOccurrences(withBar.Index, "'sha256-"))
            .IsGreaterThan(CountOccurrences(withoutBar.Index, "'sha256-"));
    }

    /// <summary>Registers the site-wide bar used by most tests.</summary>
    /// <param name="builder">Builder to configure.</param>
    /// <returns>The builder for chaining.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static DocBuilder UseSiteBar(DocBuilder builder) => builder.UseAnnouncement("v2"u8, "Site wide"u8);

    /// <summary>Builds two pages (<c>index.md</c> and a plain <c>other.md</c>) with the chosen theme and returns their output HTML.</summary>
    /// <param name="theme">Theme variant.</param>
    /// <param name="indexSource">Markdown of the index page.</param>
    /// <param name="configure">Extra builder configuration.</param>
    /// <returns>The two pages' HTML.</returns>
    private static async Task<(string Index, string Other)> BuildAsync(
        PluginThemeIntegrationTests.ThemeKind theme,
        string indexSource,
        Action<DocBuilder> configure)
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "index.md"), indexSource);
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "other.md"), "# Other\n");

        var builder = new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site);
        _ = theme is PluginThemeIntegrationTests.ThemeKind.Material ? builder.UseMaterialTheme() : builder.UseMaterial3Theme();
        configure(builder);
        await builder.BuildAsync();

        var index = await File.ReadAllTextAsync(Path.Combine(fixture.Site, "index.html"));
        var otherPath = File.Exists(Path.Combine(fixture.Site, "other.html"))
            ? Path.Combine(fixture.Site, "other.html")
            : Path.Combine(fixture.Site, "other", "index.html");
        return (index, await File.ReadAllTextAsync(otherPath));
    }

    /// <summary>Counts the ordinal occurrences of <paramref name="value"/> inside <paramref name="text"/>.</summary>
    /// <param name="text">Source text.</param>
    /// <param name="value">Substring to count.</param>
    /// <returns>The number of matches.</returns>
    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var at = text.IndexOf(value, StringComparison.Ordinal);
        while (at >= 0)
        {
            count++;
            at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal);
        }

        return count;
    }
}
