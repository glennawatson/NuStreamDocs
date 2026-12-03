// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Components.Tests;

/// <summary>Tests for <see cref="ComponentRewriter"/>.</summary>
public class ComponentRewriterTests
{
    /// <summary>A card grid with a linked card writes the grid, image, linked title, Markdown body, pills and footer.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CardGridWritesLinkedCard()
    {
        const string Source = """
                              //// cards | 3
                              /// card | Refit
                                  href: https://github.com/reactiveui/refit
                                  image: /images/refit.webp
                                  image-size: 40
                                  meta: May 2026
                                  pills:
                                    - :material-download: **213.5M**{ data-stat="nuget:Refit" }
                                    - Native AOT
                              Turns a REST API into a C# interface.
                              ///
                              ////
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).Contains("<div class=\"nd-cards nd-cards--3\">");
        await Assert.That(html).Contains("<div class=\"nd-card\">");
        await Assert.That(html).Contains("<img class=\"nd-card__image\" src=\"/images/refit.webp\" alt=\"\" width=\"40\" height=\"40\" loading=\"lazy\" decoding=\"async\">");
        await Assert.That(html).Contains("<h3 class=\"nd-card__title\"><a class=\"nd-card__link\" href=\"https://github.com/reactiveui/refit\">Refit</a></h3>");
        await Assert.That(html).Contains("\nTurns a REST API into a C# interface.\n");
        await Assert.That(html).Contains("<li><span class=\"nd-pill\"><i class=\"nd-glyph\">:material-download:</i><b data-stat=\"nuget:Refit\">213.5M</b></span></li>");
        await Assert.That(html).Contains("<li><span class=\"nd-pill\">Native AOT</span></li>");
        await Assert.That(html).Contains("<p class=\"nd-card__meta\">May 2026</p>");
        await Assert.That(html).DoesNotContain("///");
    }

    /// <summary>A card without a link has a plain title, and a text icon is marked as text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CardWithoutLinkAndTextIcon()
    {
        const string Source = """
                              /// card | Financial crime
                                  icon: AI
                                  attributes: .feature
                              Body.
                              ///
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).Contains("<div class=\"nd-card feature\">");
        await Assert.That(html).Contains("<span class=\"nd-card__icon\" data-text>AI</span>");
        await Assert.That(html).Contains("<h3 class=\"nd-card__title\">Financial crime</h3>");
    }

    /// <summary>Pills support links, icon classes, spans inside values and pill-level attributes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PillsWriteLinksIconsAndSpans()
    {
        const string Source = """
                              /// pills
                              - [:material-cube:{ .nuget } NuGet **[570M+]{ data-stat=nuget-total } downloads**](https://www.nuget.org/profiles/x)
                              - :material-map-marker: Melbourne, Australia { .quiet title="Home" }
                              ///
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).Contains("<li><a class=\"nd-pill\" href=\"https://www.nuget.org/profiles/x\"><i class=\"nd-glyph nuget\">:material-cube:</i> NuGet");
        await Assert.That(html).Contains("NuGet<b><span data-stat=\"nuget-total\">570M+</span> downloads</b></a></li>");
        await Assert.That(html).Contains(
            "<li><span class=\"nd-pill quiet\" title=\"Home\"><i class=\"nd-glyph\">:material-map-marker:</i> Melbourne, Australia</span></li>");
    }

    /// <summary>A stats row writes the bold value with its attributes, then the caption.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StatsWriteValueAndCaption()
    {
        const string Source = """
                              /// stats
                              - **570M+**{ data-stat=nuget-total } NuGet downloads
                              - **2019** Microsoft MVP every year since
                              ///
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).Contains("<div class=\"nd-stats\">");
        await Assert.That(html).Contains("<div class=\"nd-stat\"><b data-stat=\"nuget-total\">570M+</b><span>NuGet downloads</span></div>");
        await Assert.That(html).Contains("<div class=\"nd-stat\"><b>2019</b><span>Microsoft MVP every year since</span></div>");
    }

    /// <summary>A timeline writes each entry's logo, title, date line and Markdown body.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TimelineWritesEntries()
    {
        const string Source = """
                              //// timeline
                              /// entry | Amazon Web Services
                                  logo: ":material-aws:{ .aws }"
                                  when: 2018 to 2019
                              Built a content tool.

                              - Bullet one.
                              ///
                              ////
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).Contains("<ol class=\"nd-timeline\">");
        await Assert.That(html).Contains("<li class=\"nd-timeline__entry\">");
        await Assert.That(html).Contains("<span class=\"nd-timeline__logo\"><i class=\"nd-glyph aws\">:material-aws:</i></span>");
        await Assert.That(html).Contains("<h3 class=\"nd-timeline__title\">Amazon Web Services</h3>");
        await Assert.That(html).Contains("<p class=\"nd-timeline__when\">2018 to 2019</p>");
        await Assert.That(html).Contains("\nBuilt a content tool.\n\n- Bullet one.\n");
    }

    /// <summary>A card's <c>links</c> option writes a row of links after the body.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CardWritesLinkRow()
    {
        const string Source = """
                              /// card | ReactiveUI
                                  href: reactiveui/index.md
                                  links:
                                    - [:material-arrow-right: Docs](reactiveui/index.md)
                                    - [:fontawesome-brands-github: GitHub](https://github.com/reactiveui/ReactiveUI)
                              An MVVM framework.
                              ///
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).Contains(
            "<p class=\"nd-card__links\"><a href=\"reactiveui/index.md\"><i class=\"nd-glyph\">:material-arrow-right:</i> Docs</a> "
            + "<a href=\"https://github.com/reactiveui/ReactiveUI\"><i class=\"nd-glyph\">:fontawesome-brands-github:</i> GitHub</a></p>");
    }

    /// <summary>A hero keeps its Markdown body, so the page heading still renders, and writes its actions as buttons.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HeroWritesBodyAndButtons()
    {
        const string Source = """
                              /// hero
                                  actions:
                                    - [:material-rocket-launch: Get started](getting-started/index.md)
                                    - [GitHub](https://github.com/reactiveui){ .quiet }
                              # ReactiveUI

                              A family of .NET libraries.
                              ///
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).StartsWith("<div class=\"nd-hero\">\n\n# ReactiveUI\n\nA family of .NET libraries.\n");
        await Assert.That(html).Contains(
            "<p class=\"nd-buttons\"><a class=\"nd-button nd-button--primary\" href=\"getting-started/index.md\">"
            + "<i class=\"nd-glyph\">:material-rocket-launch:</i> Get started</a> "
            + "<a class=\"nd-button quiet\" href=\"https://github.com/reactiveui\">GitHub</a></p>\n</div>");
    }

    /// <summary>A buttons block highlights only its first button.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ButtonsHighlightFirst()
    {
        const string Source = """
                              /// buttons
                              - [Start](a.md)
                              - [Install](b.md)
                              ///
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).IsEqualTo(
            "<p class=\"nd-buttons\"><a class=\"nd-button nd-button--primary\" href=\"a.md\">Start</a> <a class=\"nd-button\" href=\"b.md\">Install</a></p>\n\n");
    }

    /// <summary>A quote writes its Markdown body in a blockquote, and links the date to the source.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task QuoteWritesBodyAndCaption()
    {
        const string Source = """
                              /// quote | Geoffrey Huntley (@GeoffreyHuntley)
                                  when: May 7, 2018
                                  source: https://twitter.com/GeoffreyHuntley/status/1
                              I'm **extremely** excited.
                              ///
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).StartsWith("<figure class=\"nd-quote\">\n<blockquote>\n\nI'm **extremely** excited.\n");
        await Assert.That(html).Contains("\n\n</blockquote>\n");
        await Assert.That(html).Contains(
            "<figcaption class=\"nd-quote__caption\"><cite>Geoffrey Huntley (@GeoffreyHuntley)</cite> · "
            + "<a href=\"https://twitter.com/GeoffreyHuntley/status/1\"><span>May 7, 2018</span></a></figcaption>\n</figure>");
    }

    /// <summary>Without a date, the quote's source links the author.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task QuoteLinksAuthorWithoutDate()
    {
        const string Source = """
                              /// quote | Ana
                                  source: https://example.com/post
                              Hi.
                              ///
                              """;

        await Assert.That(Rewrite(Source)).Contains(
            "<figcaption class=\"nd-quote__caption\"><a href=\"https://example.com/post\"><cite>Ana</cite></a></figcaption>");
    }

    /// <summary>Unknown names, unclosed blocks, fenced code and plain slashes are left as they are.</summary>
    /// <param name="source">Markdown that holds no component.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("/// unknown\nbody\n///\n")]
    [Arguments("/// card | Never closed\nbody\n")]
    [Arguments("```\n/// card | In code\n///\n```\n")]
    [Arguments("A path like ///server/share stays.\n")]
    [Arguments("///card | No space after the slashes\n///\n")]
    public async Task LeavesOtherTextAlone(string source) =>
        await Assert.That(Rewrite(source)).IsEqualTo(source);

    /// <summary>Text and attribute values are escaped, and event-handler attributes are dropped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EscapesTextAndDropsEventHandlers()
    {
        const string Source = """
                              /// pills
                              - <b>bold</b> & more { onclick="alert(1)" data-x="a&quot;b" }
                              ///
                              """;

        var html = Rewrite(Source);

        await Assert.That(html).Contains("&lt;b&gt;bold&lt;/b&gt; &amp; more");
        await Assert.That(html).DoesNotContain("onclick");
        await Assert.That(html).Contains("data-x=\"a&amp;quot;b\"");
    }

    /// <summary>Runs the rewriter over <paramref name="source"/>.</summary>
    /// <param name="source">Markdown.</param>
    /// <returns>The rewritten Markdown.</returns>
    private static string Rewrite(string source)
    {
        var output = new ArrayBufferWriter<byte>();
        ComponentRewriter.Rewrite(Encoding.UTF8.GetBytes(source), output);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
