// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Components.Tests;

/// <summary>Tests component syntax, optional content, and malformed input.</summary>
public partial class ComponentRewriterTests
{
    /// <summary>Slash lines without a complete, syntactically valid component are left untouched.</summary>
    /// <param name="markdown">Input that must remain Markdown.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("// card\nbody\n//\n")]
    [Arguments("///")]
    [Arguments("/// Card\nbody\n///\n")]
    [Arguments("/// car{\nbody\n///\n")]
    [Arguments("/// card7\nbody\n///\n")]
    [Arguments("/// card | No following lines")]
    [Arguments("/// card\n    attributes: .extra")]
    public async Task InvalidSlashBlocks_PreserveInput(string markdown) =>
        await Assert.That(Rewrite(markdown)).IsEqualTo(markdown);

    /// <summary>Tab-indented options are consumed, but slash lines inside fenced code are not closers.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TabIndentedOption_AndFencedBody_ArePreservedInTheirRoles()
    {
        const string FencedBody = "```text\n///\n```\n";
        var html = Rewrite($"/// card | Example\n\tmeta: example\n\n{FencedBody}///\n");

        await Assert.That(html).Contains(FencedBody);
        await Assert.That(html).Contains("<p class=\"nd-card__meta\">example</p>");
    }

    /// <summary>Grids add a column class only for the supported hints.</summary>
    /// <param name="component">Name of the grid component.</param>
    /// <param name="columns">Column hint.</param>
    /// <param name="expectedClass">Exact class attribute value.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("cards", "2", "nd-cards nd-cards--2")]
    [Arguments("cards", "4", "nd-cards nd-cards--4")]
    [Arguments("cards", "7", "nd-cards")]
    [Arguments("gallery", "2", "nd-gallery nd-gallery--2")]
    [Arguments("gallery", "3", "nd-gallery nd-gallery--3")]
    [Arguments("gallery", "4", "nd-gallery nd-gallery--4")]
    [Arguments("gallery", "7", "nd-gallery")]
    public async Task GridColumnHint_SelectsSupportedClass(string component, string columns, string expectedClass) =>
        await Assert.That(Rewrite($"/// {component} | {columns}\nbody\n///\n")).StartsWith($"<div class=\"{expectedClass}\">");

    /// <summary>An omitted or nonnumeric size still produces a lazy image without misleading dimensions.</summary>
    /// <param name="size">The configured size, or empty when unspecified.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("auto")]
    public async Task CardImage_WithoutPixelSize_OmitsDimensions(string size)
    {
        var html = Rewrite($"/// card\n    image: '/photo.webp'\n    image-size: {size}\n    links: inline-value\n///\n");

        await Assert.That(html).Contains("src=\"/photo.webp\" alt=\"\" loading=\"lazy\"");
        await Assert.That(html).DoesNotContain("width=");
        await Assert.That(html).DoesNotContain("nd-card__links");
    }

    /// <summary>Attached inline attributes merge classes and allow safe ids and keys, while incomplete tokens are ignored.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InlineAttributes_RenderSafeClassIdAndKeys()
    {
        var html = Rewrite("/// card | [Topic]{ .first . .second #summary # hidden data_mode=on data:kind='a b' title=\"Jane's note\" =ignored bad?=no }\n///\n");

        await Assert.That(html).Contains("<span class=\"first second\" id=\"summary\" hidden=\"\" data_mode=\"on\" data:kind=\"a b\" title=\"");
        await Assert.That(html).Contains(" note\">Topic</span>");
        await Assert.That(html).DoesNotContain("ignored");
        await Assert.That(html).DoesNotContain("bad?");
    }

    /// <summary>Incomplete spans and text that resembles an icon without naming one stay literal.</summary>
    /// <param name="title">Input title.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("no close [")]
    [Arguments("[unfinished]{ .class")]
    [Arguments(":plain:")]
    [Arguments(":q:")]
    [Arguments(":-star:")]
    [Arguments(":icon_thing:")]
    [Arguments(":Z-icon:")]
    [Arguments(":icon{star:")]
    [Arguments(":icon.star:")]
    [Arguments("::")]
    public async Task InvalidInlineMarkup_StaysLiteral(string title) =>
        await Assert.That(Rewrite($"/// card | {title}\n///\n")).Contains($">{title}</h3>");

    /// <summary>Digits are valid in icon names, and an unfinished adjacent attribute list remains ordinary text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IconWithDigits_AndUnfinishedAttributes_PreservesText() =>
        await Assert.That(Rewrite("/// card | :icon-5:{ unclosed\n///\n"))
            .Contains("<i class=\"nd-glyph\">:icon-5:</i>{ unclosed</h3>");

    /// <summary>Nonitems and malformed key-value items are skipped in specs; colons inside a key remain part of it.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Specs_SkipsMalformedEntriesAndKeepsInnerColons()
    {
        const string Source = "/// specs\nprose is ignored\n-x\n*x\n- no separator\n- : no key\n- no value:\n* Protocol:HTTP: v2\n///\n";

        await Assert.That(Rewrite(Source)).IsEqualTo("<aside class=\"nd-specs\"><dl><dt>Protocol:HTTP</dt><dd>v2</dd></dl></aside>\n\n");
    }

    /// <summary>File trees skip prose and support tab indentation, asterisk markers, and a literal unmatched highlight.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FileTree_SupportsMixedMarkersAndPlainFileNotes()
    {
        const string Source = "/// file-tree\nignored prose\n-bad\n*bad\n- parent/\n\t* child.txt A note\n- **unfinished\n///\n";
        var html = Rewrite(Source);

        await Assert.That(html).Contains("nd-file-tree__folder\"><details open><summary><span class=\"nd-file-tree__name\">parent</span>");
        await Assert.That(html).Contains("child.txt</span><span class=\"nd-file-tree__note\">A note</span>");
        await Assert.That(html).Contains("**unfinished</span>");
        await Assert.That(html).DoesNotContain("ignored prose");
    }

    /// <summary>A tree ending at its deepest child closes every outstanding folder and list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FileTree_LastItemIsNested_ClosesAllOpenFolders()
    {
        var html = Rewrite("/// file-tree\n- root/\n  - child/\n    - leaf.txt\n///\n");

        await Assert.That(html).EndsWith("leaf.txt</span></li></ul></details></li></ul></details></li></ul></div>\n\n");
    }

    /// <summary>Quote captions may contain a date alone or no text at all, without a dangling separator.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Quote_WithNoAuthor_OmitsSeparatorAndEmptyCaption()
    {
        var dateOnly = Rewrite("/// quote\n    when: 2025\nBody.\n///\n");
        var noCaption = Rewrite("/// quote\nBody.\n///\n");

        await Assert.That(dateOnly).Contains("<figcaption class=\"nd-quote__caption\"><span>2025</span></figcaption>");
        await Assert.That(noCaption).DoesNotContain("figcaption");
    }

    /// <summary>List-only stats and buttons can display a caption or label without inventing a value or URL.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StatsAndButtons_KeepPlainLabelsWithoutInventingValues()
    {
        var html = Rewrite("/// stats\n- Downloads pending\n///\n/// buttons\n- Coming soon\n///\n");

        await Assert.That(html).Contains("<div class=\"nd-stat\"><b></b><span>Downloads pending</span></div>");
        await Assert.That(html).Contains("<span class=\"nd-button nd-button--primary\">Coming soon</span>");
        await Assert.That(html).DoesNotContain("href=");
    }

    /// <summary>A verdict without a title can render a default rating scale and custom heading for its only populated list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Verdict_DefaultScaleAndCustomConsTitle_RenderWithoutTitle()
    {
        var html = Rewrite("/// verdict\n    rating: 4\n    cons-title: Caveats\n    cons:\n      - Limited availability\n///\n");

        await Assert.That(html).Contains("aria-label=\"Rated 4 out of 5\"");
        await Assert.That(html).Contains(">Caveats</p><ul><li>Limited availability</li></ul>");
        await Assert.That(html).DoesNotContain("nd-verdict__title");
        await Assert.That(html).DoesNotContain("nd-verdict__pros");
    }

    /// <summary>A rating without a summary or list does not render an empty list container.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Verdict_RatingOnly_DoesNotRenderEmptyLists()
    {
        var html = Rewrite("/// verdict\n    rating: 2\n///\n");

        await Assert.That(html).Contains("aria-label=\"Rated 2 out of 5\"");
        await Assert.That(html).DoesNotContain("nd-verdict__lists");
    }
}
