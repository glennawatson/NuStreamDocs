// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Building;
using NuStreamDocs.Comments;
using NuStreamDocs.Components;
using NuStreamDocs.Emoji;
using NuStreamDocs.Feedback;
using NuStreamDocs.Highlight;
using NuStreamDocs.Images;
using NuStreamDocs.Lightbox;
using NuStreamDocs.MarkdownExtensions;
using NuStreamDocs.Nav;
using NuStreamDocs.Theme.Material;
using NuStreamDocs.Theme.Material3;
using NuStreamDocs.Toc;
using NuStreamDocs.Videos;

namespace NuStreamDocs.Theme.IntegrationTests;

/// <summary>End-to-end render tests that confirm each plugin's output flows through both Material 2 and Material 3 page templates.</summary>
public class PluginThemeIntegrationTests
{
    /// <summary>Markdown for a page with only a title.</summary>
    private const string TitleOnlyPage = "# Index";

    /// <summary>Path of a second page that uses no component, so the build has a page the stylesheet is pruned from.</summary>
    private const string PlainPagePath = "plain.md";

    /// <summary>Markdown of the page at <see cref="PlainPagePath"/>.</summary>
    private const string PlainPageSource = "# Plain\n";

    /// <summary>A non-square SVG used by the media and badge tests.</summary>
    private const string WideSvg = """<svg xmlns="http://www.w3.org/2000/svg" width="80" height="32"></svg>""";

    /// <summary>Path of the image written into the test site.</summary>
    private const string LogoPath = "mark.svg";

    /// <summary>Theme variants the parameterized tests run against.</summary>
    public enum ThemeKind
    {
        /// <summary>Classic Material (mkdocs-material 9.x).</summary>
        Material = 0,

        /// <summary>Material 3.</summary>
        Material3 = 1,
    }

    /// <summary>Layout wrappers preserve heading IDs, nested component markup, and hero media.</summary>
    /// <param name="theme">Theme under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task LayoutWrapsMarkdownAndHeroMedia(ThemeKind theme)
    {
        const string Source = """
                              # Home

                              ///// container
                                  attributes: .landing
                              //// section
                                  attributes: .projects #featured
                              ## Featured work

                              - [Project](https://example.com)

                              /// hero
                                  image: mark.svg
                                  image-alt: Profile mark
                                  image-size: 80x32
                                  image-srcset: mark.svg 80w
                                  image-sizes: 80px
                                  actions:
                                    - [Read more](https://example.com)
                                  media-pills:
                                    - Melbourne
                              Nested hero.
                              ///
                              ////
                              /////
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseComponents().UseImages().UseToc(), [(LogoPath, WideSvg)]);
        await Assert.That(html).Contains("<div class=\"landing\">");
        await Assert.That(html).Contains("<section class=\"projects\" id=\"featured\">");
        await Assert.That(html).Contains("<h2 id=\"featured-work\">");
        await Assert.That(html).Contains("<li><a href=\"https://example.com\">Project</a></li>");
        await Assert.That(html).Contains("</div>\n<div class=\"nd-hero__media\">");
        await Assert.That(html).Contains("alt=\"Profile mark\" width=\"80\" height=\"32\" srcset=\"mark.svg 80w\" sizes=\"80px\"");
        await Assert.That(html).Contains("<span class=\"nd-pill\">Melbourne</span>");
    }

    /// <summary>Local badge images work alongside figure captions and do not get zoom links.</summary>
    /// <param name="theme">Theme under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task ComponentImageBadgesDoNotOpenLightbox(ThemeKind theme)
    {
        const string Source = """
                              # Home

                              ## Badges

                              //// timeline
                              /// entry | Studio
                                  logo-image: mark.svg
                                  logo-size: 42
                              Entry.
                              ///
                              ////

                              /// card | Project
                                  href: https://example.com
                                  icon-image: mark.svg
                                  icon-size: 48
                                  pills:
                                    - [![Project mark](mark.svg) Project](https://example.com)
                                    - ![Pride flag](mark.svg) { .quiet title="Pride" }
                              Card.
                              ///

                              ![Named photo](mark.svg "Caption")
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseComponents().UseImages().UseLightbox(), [(LogoPath, WideSvg)]);
        await Assert.That(html).Contains("<span class=\"nd-timeline__logo\" data-image><img class=\"nd-badge__image\" src=\"mark.svg\" alt=\"\" width=\"42\" height=\"42\"");
        await Assert.That(html).Contains("<span class=\"nd-card__icon\" data-image><img class=\"nd-badge__image\" src=\"mark.svg\" alt=\"\" width=\"48\" height=\"48\"");
        await Assert.That(html).Contains("<a class=\"nd-pill\" href=\"https://example.com\"><img class=\"nd-badge__image\" src=\"mark.svg\" alt=\"\"");
        await Assert.That(html).Contains("alt=\"Pride flag\" width=\"16\" height=\"16\" data-no-lightbox=\"\"");
        await Assert.That(html).Contains("<figure class=\"nd-figure\"><a href=\"mark.svg\" class=\"glightbox\"><img alt=\"Named photo\"");
        await Assert.That(CountOccurrences(html, "class=\"glightbox\"")).IsEqualTo(1);
    }

    /// <summary>AttrList brackets scope attributes to inline Markdown without consuming Markdown links or code.</summary>
    /// <param name="theme">Theme under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task InlineSpansKeepMarkdownAndReferenceLinks(ThemeKind theme)
    {
        const string Source = """
                              # Home

                              Downloads: **[570 *million*]{ data-stat="nuget-total-words" }**.

                              [Inline](https://example.com){ .featured } and [ref]{ .shortcut } and ![mark](mark.svg).

                              [Link title](https://example.com "[literal]{ .x }").

                              \[escaped]{ .x }, `[code]{ .x }`, and [unterminated]{ data-x="bad }.

                              ```markdown
                              [example]{ .x }
                              ```

                              [ref]: https://example.com/reference
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseAttrList(), [(LogoPath, WideSvg)]);
        await Assert.That(html).Contains("<strong><span data-stat=\"nuget-total-words\">570 <em>million</em></span></strong>");
        await Assert.That(html).Contains("<a href=\"https://example.com\" class=\"featured\">Inline</a>");
        await Assert.That(html).Contains("<a href=\"https://example.com/reference\" class=\"shortcut\">ref</a>");
        await Assert.That(html).Contains("<img alt=\"mark\" src=\"mark.svg\"");
        await Assert.That(html).Contains("title=\"[literal]{ .x }\">Link title</a>");
        await Assert.That(html).Contains("[escaped]{ .x }");
        await Assert.That(html).Contains("<code>[code]{ .x }</code>");
        await Assert.That(html).Contains("[example]{ .x }");
        await Assert.That(html).Contains("[unterminated]{ data-x=");
    }

    /// <summary>A fenced csharp code block emits short-form CSS-class token spans plus the highlight wrapper, on both themes.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task HighlightFenceProducesTokenSpans(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              ```csharp
                              public class Foo { }
                              ```
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseHighlight());
        await Assert.That(html).Contains("class=\"highlight\"");
        await Assert.That(html).Contains("language-csharp");

        // Token spans emit short-form CSS classes — k = keyword, kd = keyword-declaration, kt = keyword-type.
        // The C# lexer classifies `public` / `class` as keyword-declaration (`kd`) rather than plain keyword.
        await Assert.That(html).Contains("<span class=\"k");
    }

    /// <summary>An admonition block emits the standard admonition wrapper on both themes.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task AdmonitionRendersWithStandardClasses(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              !!! note
                                  A note body.
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseAdmonitions());
        await Assert.That(html).Contains("class=\"admonition note\"");
        await Assert.That(html).Contains("admonition-title");
    }

    /// <summary>A page links only the extension stylesheets for markup it actually contains.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task LinksOnlyTheExtensionStylesheetsAPageUses(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              !!! note
                                  A note body.
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseCommonMarkdownExtensions());
        await Assert.That(html).Contains("extensions/admonition.css");
        await Assert.That(html).DoesNotContain("extensions/details.css");
        await Assert.That(html).DoesNotContain("extensions/tabs.css");
        await Assert.That(html).DoesNotContain("extensions/checklist.css");
    }

    /// <summary>A card's Markdown body renders inside the card, and the components stylesheet is linked only on pages that use it.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task ComponentCardRendersMarkdownBody(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              //// cards | 2
                              /// card | Refit
                                  href: https://example.com/refit
                              Turns a REST API into a **C# interface**.

                              - First point
                              ///
                              ////
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseComponents(), [(PlainPagePath, PlainPageSource)]);
        await Assert.That(html).Contains("<div class=\"nd-cards nd-cards--2\">");
        await Assert.That(html).Contains("<a class=\"nd-card__link\" href=\"https://example.com/refit\">Refit</a>");
        await Assert.That(html).Contains("<p>Turns a REST API into a <strong>C# interface</strong>.</p>");
        await Assert.That(html).Contains("<li>First point</li>");
        await Assert.That(html).Contains("extensions/components.css");
    }

    /// <summary>
    /// Icon shortcodes inside a component reach the theme's icon plugin unescaped, even though the theme registers
    /// that plugin before <c>UseComponents</c>.
    /// </summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task ComponentIconsRenderAfterThemeIconPlugin(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              /// buttons
                              - [:material-github: GitHub](https://github.com/x)
                              ///
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseComponents(), [(PlainPagePath, PlainPageSource)]);
        await Assert.That(html).Contains("href=\"https://github.com/x\"><i class=\"nd-glyph\">");
        await Assert.That(html).DoesNotContain(":material-github:");
        await Assert.That(html).DoesNotContain("&lt;");
    }

    /// <summary>A hero with an image keeps its Markdown heading and tagline inside the content column, next to the image.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task ComponentHeroImageRendersBesideContent(ThemeKind theme)
    {
        const string Source = """
                              /// hero
                                  image: https://example.com/me.webp
                                  image-alt: Portrait
                              # Welcome

                              A *short* tagline.
                              ///
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseComponents(), [(PlainPagePath, PlainPageSource)]);
        await Assert.That(html).Contains("<div class=\"nd-hero nd-hero--media\">");
        await Assert.That(html).Contains(">Welcome</h1>");
        await Assert.That(html).Contains("<p>A <em>short</em> tagline.</p>");
        await Assert.That(html).Contains("<img class=\"nd-hero__image\" src=\"https://example.com/me.webp\" alt=\"Portrait\"");
    }

    /// <summary>Steps, gallery, specs, file tree and verdict blocks render, with their Markdown bodies still rendered as Markdown.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task ComponentContentBlocksRender(ThemeKind theme)
    {
        const string Source = """
                              # Review

                              /// steps
                              1. Install *it*.
                              2. Run it.
                              ///

                              /// gallery | 2
                              - ![Front](https://example.com/front.webp)
                              - ![Back](https://example.com/back.webp)
                              ///

                              /// specs | At a glance
                              - Power: 165 kW
                              ///

                              /// file-tree
                              - src/
                                - Program.cs
                              ///

                              /// verdict | Would we buy it?
                                  rating: 4/5
                                  pros:
                                    - Quiet
                              Yes, *probably*.
                              ///
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseComponents(), [(PlainPagePath, PlainPageSource)]);
        await Assert.That(html).Contains("<div class=\"nd-steps\">");
        await Assert.That(html).Contains("<li>Install <em>it</em>.</li>");
        await Assert.That(html).Contains("<div class=\"nd-gallery nd-gallery--2\">");
        await Assert.That(html).Contains("src=\"https://example.com/front.webp\"");
        await Assert.That(html).Contains("<dt>Power</dt><dd>165 kW</dd>");
        await Assert.That(html).Contains("<span class=\"nd-file-tree__name\">Program.cs</span>");
        await Assert.That(html).Contains("aria-label=\"Rated 4 out of 5\"");
        await Assert.That(html).Contains("<p>Yes, <em>probably</em>.</p>");
        await Assert.That(html).Contains("<li>Quiet</li>");
        await Assert.That(html).Contains("components.css");
    }

    /// <summary>A hero's Markdown heading still renders as the page heading, and a quote's body renders as Markdown.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task ComponentHeroAndQuoteRenderMarkdown(ThemeKind theme)
    {
        const string Source = """
                              /// hero
                                  actions:
                                    - [Start](https://example.com/start)
                              # Welcome

                              A *short* tagline.
                              ///

                              /// quote | Ana
                                  when: May 2018
                              It **works**.
                              ///
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseComponents(), [(PlainPagePath, PlainPageSource)]);
        await Assert.That(html).Contains("<div class=\"nd-hero\">");
        await Assert.That(html).Contains(">Welcome</h1>");
        await Assert.That(html).Contains("<p>A <em>short</em> tagline.</p>");
        await Assert.That(html).Contains("<a class=\"nd-button nd-button--primary\" href=\"https://example.com/start\">Start</a>");
        await Assert.That(html).Contains("<p>It <strong>works</strong>.</p>");
        await Assert.That(html).Contains("<cite>Ana</cite> · <span>May 2018</span>");
    }

    /// <summary>A pymdownx-style tabbed block emits the <c>tabbed-set</c> wrapper on both themes.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task TabsRenderTabbedSet(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              === "First"
                                  first body

                              === "Second"
                                  second body
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseTabs());
        await Assert.That(html).Contains("tabbed-set");
        await Assert.That(html).Contains("First");
        await Assert.That(html).Contains("Second");
    }

    /// <summary>Linked tabs add the deferred sync script to a page with tabs on both themes.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task LinkedTabsAddSyncScript(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              === "C#"
                                  first body

                              === "F#"
                                  second body
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseTabs(static o => o with { LinkTabs = true }));
        await Assert.That(html).Contains("src=\"/assets/extensions/tabs-link.js\"");

        var plain = await BuildPageAsync(theme, Source, static b => b.UseTabs());
        await Assert.That(plain).DoesNotContain("tabs-link.js");
    }

    /// <summary>A bullet list emits <c>&lt;ul&gt;</c> + <c>&lt;li&gt;</c> on both themes (covers the recent emitter bug fix).</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task BulletListRenders(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              - first
                              - second
                              - third
                              """;

        var html = await BuildPageAsync(theme, Source, static _ => { });
        await Assert.That(html).Contains("<ul");
        await Assert.That(html).Contains("<li>first");
        await Assert.That(html).Contains("<li>third");
    }

    /// <summary>A top-level <c>---</c> emits an <c>&lt;hr /&gt;</c> on both themes (covers ThematicBreak emitter case).</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task ThematicBreakRendersHr(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              before

                              ---

                              after
                              """;

        var html = await BuildPageAsync(theme, Source, static _ => { });
        await Assert.That(html).Contains("<hr />");
    }

    /// <summary>The <c>navigation.tabs</c> shortcut produces an <c>md-tabs</c> bar in the page shell on both themes.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task NavTabsRenderInPageShell(ThemeKind theme)
    {
        const string Source = TitleOnlyPage;
        var html = await BuildPageAsync(
            theme,
            Source,
            static b => b.UseNav(static opts => opts with { Tabs = true }),
            [
                ("first.md", "# First"),
                ("second.md", "# Second")
            ]);

        await Assert.That(html).Contains("class=\"md-tabs\"");
        await Assert.That(html).Contains("md-tabs__list");
    }

    /// <summary>Material 3 renders inline SVG header controls and a palette toggle in the page shell.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Material3HeaderUsesSvgControls()
    {
        const string Source = TitleOnlyPage;
        var html = await BuildPageAsync(ThemeKind.Material3, Source, static _ => { });

        await Assert.That(html).Contains("data-md-component=\"palette-toggle\"");
        await Assert.That(html).Contains("<svg viewBox=\"0 0 24 24\"");
    }

    /// <summary>The Material 3 hamburger is a real button, so it needs no ARIA role or tabindex.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Material3HamburgerIsAButton()
    {
        var html = await BuildPageAsync(ThemeKind.Material3, TitleOnlyPage, static _ => { });

        await Assert.That(html).Contains("<button type=\"button\" class=\"md-header__button md-icon\" data-md-component=\"hamburger\"");
        await Assert.That(html).DoesNotContain("role=\"button\"");
    }

    /// <summary>Without a search plugin the page has no search box and no search toggle, so no unlabeled form control is left behind.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task OmitsSearchBoxWithoutSearchPlugin(ThemeKind theme)
    {
        var html = await BuildPageAsync(theme, TitleOnlyPage, static _ => { });

        await Assert.That(html).DoesNotContain("id=\"__search\"");
        await Assert.That(html).DoesNotContain("data-md-component=\"search\"");
    }

    /// <summary>A registered search plugin brings back the search box and its toggle.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task RendersSearchBoxWithSearchPlugin(ThemeKind theme)
    {
        var html = await BuildPageAsync(theme, TitleOnlyPage, static b => b.UsePlugin(new SearchUiProviderPlugin()));

        await Assert.That(html).Contains("data-md-toggle=\"search\"");
        await Assert.That(html).Contains("data-md-component=\"search\"");
        await Assert.That(CountOccurrences(html, "id=\"__search\"")).IsEqualTo(1);
    }

    /// <summary>An emoji shortcode expands to an inline span on both themes.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task EmojiShortcodeExpands(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              Hello :smile: world
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseEmoji());

        // The emoji plugin emits an inline span with the twemoji class family.
        await Assert.That(html).Contains("twemoji");
    }

    /// <summary>The page shell exposes a skip link, drawer toggle, primary sidebar, and footer regardless of plugin set, on both themes.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task PageShellExposesCoreScaffolding(ThemeKind theme)
    {
        const string Source = "# Hi";
        var html = await BuildPageAsync(theme, Source, static _ => { });

        await Assert.That(html).Contains("class=\"md-skip\"");
        await Assert.That(html).Contains("class=\"md-overlay\"");
        await Assert.That(html).Contains("md-header");
        await Assert.That(html).Contains("md-footer");
        await Assert.That(html).Contains("md-sidebar--primary");
    }

    /// <summary>The TOC shell renders a single secondary nav container and uses the on-page label on both themes.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task TocRendersSingleSecondaryNav(ThemeKind theme)
    {
        const string Source = """
                              # Hi

                              ## Alpha

                              body

                              ### Beta
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseToc());
        await Assert.That(CountOccurrences(html, "class=\"md-nav md-nav--secondary\"")).IsEqualTo(1);
        await Assert.That(html).Contains("aria-label=\"On this page\"");
    }

    /// <summary>Video embeds emit the responsive container, provider iframe, and head stylesheet link across both themes.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task VideosPluginRendersResponsiveIframeAndStylesheet(ThemeKind theme)
    {
        const string Source = """
                              # Demo Videos

                              https://vimeo.com/76979871

                              ![Azure Overview](https://www.videoindexer.ai/accounts/00000000-0000-0000-0000-000000000000/videos/a1b2c3d4e5)
                              """;

        var html = await BuildPageAsync(theme, Source, static b => b.UseVideos());
        await Assert.That(html).Contains("assets/extensions/video.css");
        await Assert.That(html).Contains("class=\"nd-video nd-video--vimeo\"");
        await Assert.That(html).Contains("https://player.vimeo.com/video/76979871?dnt=1");
        await Assert.That(html).Contains("https://www.videoindexer.ai/embed/player/00000000-0000-0000-0000-000000000000/a1b2c3d4e5/");
        await Assert.That(html).Contains("title=\"Azure Overview\"");
    }

    /// <summary>The feedback widget ends the article, links its assets, and is skipped by <c>feedback: false</c>.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task FeedbackWidgetEndsTheArticleUnlessHidden(ThemeKind theme)
    {
        var html = await BuildPageAsync(theme, TitleOnlyPage, static b => b.UseFeedback());
        await Assert.That(html).Contains("class=\"nd-feedback\"");
        await Assert.That(html).Contains("assets/extensions/feedback.js");
        await Assert.That(html.IndexOf("nd-feedback\"", StringComparison.Ordinal)).IsLessThan(html.IndexOf("</article>", StringComparison.Ordinal));

        var hidden = await BuildPageAsync(theme, "---\nfeedback: false\n---\n# Index\n", static b => b.UseFeedback());
        await Assert.That(hidden).DoesNotContain("class=\"nd-feedback\"");
    }

    /// <summary>The giscus section ends the article with its settings, and <c>comments: false</c> removes it.</summary>
    /// <param name="theme">Theme variant under test.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(ThemeKind.Material)]
    [Arguments(ThemeKind.Material3)]
    public async Task GiscusSectionEndsTheArticleUnlessHidden(ThemeKind theme)
    {
        var html = await BuildPageAsync(theme, TitleOnlyPage, static b => b.UseGiscus("o/r"u8, "R_1"u8, "General"u8, "DIC_1"u8));
        await Assert.That(html).Contains("data-repo=\"o/r\"");
        await Assert.That(html).Contains("assets/extensions/comments.js");
        await Assert.That(html.IndexOf("data-nd-comments", StringComparison.Ordinal)).IsLessThan(html.IndexOf("</article>", StringComparison.Ordinal));

        var hidden = await BuildPageAsync(
            theme,
            "---\ncomments: false\n---\n# Index\n",
            static b => b.UseGiscus("o/r"u8, "R_1"u8, "General"u8, "DIC_1"u8));
        await Assert.That(hidden).DoesNotContain("data-nd-comments");
    }

    /// <summary>Builds a single-page site through the chosen theme and returns the rendered HTML for <c>index.md</c>.</summary>
    /// <param name="theme">Theme variant.</param>
    /// <param name="source">Markdown body for <c>index.md</c>.</param>
    /// <param name="configure">Caller-supplied plugin registration (e.g. <c>b => b.UseHighlight()</c>).</param>
    /// <param name="extraPages">Optional extra pages dropped into the docs tree before the build runs.</param>
    /// <returns>The rendered HTML.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The theme variant is not supported.</exception>
    private static async Task<string> BuildPageAsync(
        ThemeKind theme,
        string source,
        Action<DocBuilder> configure,
        (string Path, string Source)[]? extraPages = null)
    {
        ArgumentNullException.ThrowIfNull(configure);

        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "index.md"), source);
        if (extraPages is not null)
        {
            for (var i = 0; i < extraPages.Length; i++)
            {
                var (path, body) = extraPages[i];
                var target = Path.Combine(fixture.Docs, path);
                _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllTextAsync(target, body);
            }
        }

        var builder = new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site);

        switch (theme)
        {
            case ThemeKind.Material:
                {
                    _ = builder.UseMaterialTheme();
                    break;
                }

            case ThemeKind.Material3:
                {
                    _ = builder.UseMaterial3Theme();
                    break;
                }

            default:
                {
                    throw new ArgumentOutOfRangeException(nameof(theme));
                }
        }

        configure(builder);
        await builder.BuildAsync();

        return await File.ReadAllTextAsync(Path.Combine(fixture.Site, "index.html"));
    }

    /// <summary>Counts the ordinal occurrences of <paramref name="value"/> inside <paramref name="text"/>.</summary>
    /// <param name="text">Source text.</param>
    /// <param name="value">Substring to count.</param>
    /// <returns>The number of matches.</returns>
    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while (true)
        {
            index = text.IndexOf(value, index, StringComparison.Ordinal);
            if (index < 0)
            {
                return count;
            }

            count++;
            index += value.Length;
        }
    }
}
