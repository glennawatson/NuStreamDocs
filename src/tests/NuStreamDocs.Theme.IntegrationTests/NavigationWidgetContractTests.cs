// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using CsCheck;
using NuStreamDocs.Announcement;
using NuStreamDocs.Building;
using NuStreamDocs.Comments;
using NuStreamDocs.Feedback;
using NuStreamDocs.Fonts;
using NuStreamDocs.Lightbox;
using NuStreamDocs.Links;
using NuStreamDocs.TableSort;
using NuStreamDocs.Theme.Material3;
using NuStreamDocs.Transitions;

namespace NuStreamDocs.Theme.IntegrationTests;

/// <summary>Checks the configuration and page content a browser receives before and after navigation.</summary>
public class NavigationWidgetContractTests
{
    /// <summary>Builds two independent navigation targets with different page-local controls and shared site settings.</summary>
    /// <param name="cancellationToken">Cancels document writes and the build.</param>
    /// <returns>The generated page checks.</returns>
    [Test]
    public async Task GeneratedNavigationPagesCarryTheirOwnWidgetInputs(CancellationToken cancellationToken)
    {
        const int Samples = 16;
        const int MaximumName = 15;
        await Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaximumName], Gen.Bool, Gen.Bool).SampleAsync(
            async (name, pretty, dismissible) =>
            {
                using var fixture = TempBuildTree.Create();
                var category = Encoding.UTF8.GetBytes($"cat-{name}");
                var comments = CommentsOptions.Create("owner/docs"u8, "repo-id"u8, category, "cat-id"u8) with
                {
                    Theme = Encoding.UTF8.GetBytes($"light-{name}"),
                    DarkTheme = Encoding.UTF8.GetBytes($"dark-{name}"),
                };
                var linkTemplate = $"/answer/{name}?from={{url}}";
                var feedback = FeedbackOptions.Default with { NotHelpfulLinkTemplate = Encoding.UTF8.GetBytes(linkTemplate) };
                var wrap = $"picture-{name}";
                var sort = $"sort-{name}";
                var lightbox = LightboxOptions.Default with { Selector = Encoding.UTF8.GetBytes(wrap) };
                var tables = TableSortOptions.OptIn with { SortableClass = Encoding.UTF8.GetBytes(sort) };
                var chapter = $"---\ncomments: false\nfeedback: false\n---\n# Chapter {name}\n\n[Home](index.md)";
                await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "index.md"), LandingMarkdown(sort), cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "chapter.md"), chapter, cancellationToken);
                var builder = new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site).UseDirectoryUrls(pretty)
                    .UseMarkdownLinks().UseMaterial3Theme().UseFonts(FontsOptions.Default.WithOffline(true))
                    .UseAnnouncement(new(Encoding.UTF8.GetBytes(name), [.. "Site notice"u8], dismissible))
                    .UseFeedback(feedback).UseGiscus(comments).UseLightbox(lightbox).UseTableSort(tables).UseTransitions();
                _ = await builder.BuildAsync(cancellationToken);
                var landing = await File.ReadAllTextAsync(Path.Combine(fixture.Site, "index.html"), cancellationToken);
                var chapterPath = pretty ? Path.Combine("chapter", "index.html") : "chapter.html";
                var destination = await File.ReadAllTextAsync(Path.Combine(fixture.Site, chapterPath), cancellationToken);
                await Assert.That(landing).Contains($"data-category=\"cat-{name}\"");
                await Assert.That(landing).Contains($"data-nd-theme=\"light-{name}\"");
                await Assert.That(landing).Contains($"data-nd-dark-theme=\"dark-{name}\"");
                await Assert.That(landing).Contains($"data-link-template=\"{linkTemplate}\"");
                await Assert.That(landing).Contains("data-nd-feedback-value=\"0\"");
                await Assert.That(landing).Contains("data-nd-feedback-value=\"1\"");
                await Assert.That(landing).Contains($"class=\"{wrap}\"");
                await Assert.That(landing).Contains($"selector:'.{wrap}'");
                await Assert.That(landing).Contains($"data-sortable-class=\"{sort}\"");
                await Assert.That(landing).Contains($"<table class=\"{sort}\">");
                await Assert.That(destination.Contains("data-nd-comments", StringComparison.Ordinal)).IsFalse();
                await Assert.That(destination.Contains("data-nd-feedback-value", StringComparison.Ordinal)).IsFalse();
                foreach (var page in new[] { landing, destination })
                {
                    await Assert.That(page.Contains($"nd-announce:{name}\"", StringComparison.Ordinal)).IsEqualTo(dismissible);
                    await Assert.That(page).Contains("data-md-component=\"content\"");
                    await Assert.That(page).Contains("name=\"nstd:router\"");
                    await Assert.That(page).Contains("assets/javascripts/nstd-router.js");
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Creates the article containing the sortable table, linked chapter, and photo.</summary>
    /// <param name="sort">Configured opt-in table class.</param>
    /// <returns>The landing page Markdown.</returns>
    private static string LandingMarkdown(string sort) => $"""
        # Landing

        [Go to Chapter](chapter.md)

        <table class="{sort}"><thead><tr><th>Label</th></tr></thead><tbody><tr><td>B</td></tr><tr><td>A</td></tr></tbody></table>

        ![photo](photo.png)
        """;
}
