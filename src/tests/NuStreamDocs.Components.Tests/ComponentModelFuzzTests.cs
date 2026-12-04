// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Components.Tests;

/// <summary>Models component block dispatch, nested rendering, inline options, and stylesheet use.</summary>
public class ComponentModelFuzzTests
{
    /// <summary>Fixed starting PCG seed.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Generated examples per model.</summary>
    private const int Samples = 128;

    /// <summary>Maximum generated text length.</summary>
    private const int MaximumWordLength = 16;

    /// <summary>Maximum number of generated children.</summary>
    private const int MaximumItems = 6;

    /// <summary>Largest tested gallery column hint, including unsupported values.</summary>
    private const int MaximumColumns = 6;

    /// <summary>First valid numeric column hint.</summary>
    private const int MinimumGridColumns = 2;

    /// <summary>Last valid numeric column hint.</summary>
    private const int MaximumGridColumns = 4;

    /// <summary>Largest generated image dimension.</summary>
    private const int MaximumImageDimension = 2048;

    /// <summary>Smallest supported fence run.</summary>
    private const int MinimumFenceLength = 3;

    /// <summary>Largest generated integer rating.</summary>
    private const int MaximumRating = 12;

    /// <summary>Path published by the components plugin.</summary>
    private const string Stylesheet = "assets/extensions/components.css";

    /// <summary>Gets safe labels and URL path components.</summary>
    private static Gen<string> Words => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength];

    /// <summary>Fence contents round-trip, even when they look exactly like a supported component.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void FencedBlocksAreNotRewritten() =>
        Gen.Select(Words, Gen.Bool, Gen.Int[MinimumFenceLength, MaximumItems]).Sample(VerifyFence, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Nested cards or timeline entries render in source order with their own attributes.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void NestedChildrenKeepTheirOrder() =>
        Gen.Select(Words.Array[1, MaximumItems], Gen.Bool).Sample(VerifyChildren, seed: Seed, iter: Samples, threads: 1);

    /// <summary>List markup preserves labels and link destinations in all inline-list renderers.</summary>
    /// <param name="component">The component form.</param>
    [Test]
    [Arguments("buttons")]
    [Arguments("pills")]
    [Arguments("stats")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void InlineListsKeepTheirValues(string component) =>
        Gen.Select(Words, Gen.Bool).Sample(
            (word, withLink) => VerifyInlineList(component, word, withLink),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Gallery and steps wrappers leave inner Markdown for the next renderer.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkdownWrappersKeepTheirBody() =>
        Gen.Select(Words, Gen.Int[1, MaximumColumns], Gen.Bool).Sample(VerifyWrapper, seed: Seed, iter: Samples, threads: 1);

    /// <summary>An image size or a rating is reflected by its typed HTML attributes.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void TypedOptionsControlImageSizeAndRating() =>
        Gen.Select(Words, Gen.Int[1, MaximumImageDimension], Gen.Int[0, MaximumRating]).Sample(
            VerifyTypedOptions,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Quote captions link the date when present and the author otherwise.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void QuoteLinksTheVisibleCitation() =>
        Gen.Select(Words, Gen.Bool).Sample(VerifyQuote, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Spec panels omit empty values and retain literal colons in populated values.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SpecsKeepOnlyPopulatedRows() =>
        Gen.Select(Words, Gen.Bool).Sample(VerifySpecs, seed: Seed, iter: Samples, threads: 1);

    /// <summary>A tree closes generated nested folders before emitting a root sibling.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void FileTreeReturnsToTheRootLevel() =>
        Gen.Select(Words, Gen.Int[1, MaximumItems]).Sample(VerifyTree, seed: Seed, iter: Samples, threads: 1);

    /// <summary>The plugin keeps the stylesheet only when generated markup still uses a component.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void StylesheetPruningMatchesTheGeneratedPage() =>
        Gen.Select(Words, Gen.Bool).Sample(VerifyStylesheet, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Accessible and visible rating text agree with the clamped score.</summary>
    /// <param name="rating">Rating option source.</param>
    /// <param name="scoreText">Expected printed score.</param>
    /// <param name="scaleText">Expected printed scale.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("9", "5", "5")]
    [Arguments("9/4", "4", "4")]
    [Arguments("4.50/5", "4.50", "5")]
    public async Task RatingTextAgreesWithTheStars(string rating, string scoreText, string scaleText)
    {
        var html = Rewrite($"/// verdict\n    rating: {rating}\n///\n");
        await Assert.That(html).Contains($"aria-label=\"Rated {scoreText} out of {scaleText}\"");
        await Assert.That(html).Contains($"<b>{scoreText}</b>/{scaleText}");
    }

    /// <summary>The floating-point parser’s nonfinite tokens must not produce a review rating.</summary>
    /// <param name="rating">Nonfinite score as written.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("NaN")]
    [Arguments("Infinity")]
    public async Task RejectsNonfiniteRating(string rating)
    {
        var html = Rewrite($"/// verdict\n    rating: {rating}\n///\n");
        await Assert.That(html).IsEqualTo(string.Empty);
    }

    /// <summary>Models the byte-for-byte pass-through of a fenced component.</summary>
    /// <param name="word">Card title suffix.</param>
    /// <param name="tilde">Whether to use a tilde fence.</param>
    /// <param name="length">Fence delimiter length.</param>
    /// <returns>True when the source is unchanged.</returns>
    private static bool VerifyFence(string word, bool tilde, int length)
    {
        var marker = new string(tilde ? '~' : '\u0060', length);
        var markdown = $"{marker}markdown\n/// card | Café {word}\nbody\n///\n{marker}\n";
        return Rewrite(markdown) == markdown;
    }

    /// <summary>Checks nested child title order and the outer wrapper.</summary>
    /// <param name="names">Child title suffixes.</param>
    /// <param name="timeline">Whether to render a timeline rather than a grid.</param>
    /// <returns>True when all children appear in source order.</returns>
    private static bool VerifyChildren(string[] names, bool timeline)
    {
        var source = new StringBuilder(timeline ? "//// timeline\n" : "//// cards | 3\n");
        var kind = timeline ? "entry" : "card";
        for (var i = 0; i < names.Length; i++)
        {
            _ = source.Append($"/// {kind} | {i}: Café <{names[i]}>\n    attributes: .local data-id={i}\nBody {i}\n///\n");
        }

        _ = source.Append("////\n");
        var written = Rewrite(source.ToString());
        var wrapper = timeline ? "<ol class=\"nd-timeline\">" : "<div class=\"nd-cards nd-cards--3\">";
        return written.StartsWith(wrapper, StringComparison.Ordinal) && HasChildrenInOrder(written, names, timeline);
    }

    /// <summary>Checks escaped titles and attached attributes in each child.</summary>
    /// <param name="written">Rewritten component output.</param>
    /// <param name="names">Ordered title suffixes.</param>
    /// <param name="timeline">Whether the child is a timeline entry.</param>
    /// <returns>True when each child follows its predecessor.</returns>
    private static bool HasChildrenInOrder(string written, string[] names, bool timeline)
    {
        var cursor = 0;
        var titleClass = timeline ? "nd-timeline__title" : "nd-card__title";
        for (var i = 0; i < names.Length; i++)
        {
            var attribute = $" local\" data-id=\"{i}\"";
            var title = $"<h3 class=\"{titleClass}\">{i}: Café &lt;{names[i]}&gt;</h3>";
            var attributeAt = written.IndexOf(attribute, cursor, StringComparison.Ordinal);
            if (attributeAt < 0)
            {
                return false;
            }

            var titleAt = written.IndexOf(title, attributeAt + attribute.Length, StringComparison.Ordinal);
            if (titleAt < 0)
            {
                return false;
            }

            cursor = titleAt + title.Length;
        }

        return !written.Contains("///", StringComparison.Ordinal);
    }

    /// <summary>Checks escaped list labels and typed row values against expected HTML.</summary>
    /// <param name="component">Name of the component.</param>
    /// <param name="word">Generated label and URL suffix.</param>
    /// <param name="withLink">Whether to emit a link in a link-capable list.</param>
    /// <returns>True when the item markup agrees with the model.</returns>
    private static bool VerifyInlineList(string component, string word, bool withLink)
    {
        var label = $"Café & {word}";
        var escaped = $"Café &amp; {word}";
        var href = $"docs/{word}.md";
        var linkedItem = withLink ? $"[{label}]({href})" : label;
        var item = component == "stats" ? $"**{word}** {label}" : linkedItem;
        var expected = component switch
        {
            "stats" => $"<div class=\"nd-stat\"><b>{word}</b><span>{escaped}</span></div>",
            "pills" => withLink ? $"<a class=\"nd-pill\" href=\"{href}\">{escaped}</a>" : $"<span class=\"nd-pill\">{escaped}</span>",
            _ => withLink ? $"<a class=\"nd-button nd-button--primary\" href=\"{href}\">{escaped}</a>" : $"<span class=\"nd-button nd-button--primary\">{escaped}</span>"
        };
        return Rewrite($"/// {component}\n- {item}\n///\n").Contains(expected, StringComparison.Ordinal);
    }

    /// <summary>Checks that column classes do not change inner Markdown.</summary>
    /// <param name="word">Generated image label or instruction.</param>
    /// <param name="columns">Gallery column hint, valid or unsupported.</param>
    /// <param name="gallery">Whether to use a gallery rather than steps.</param>
    /// <returns>True when the wrapper and inner Markdown agree.</returns>
    private static bool VerifyWrapper(string word, int columns, bool gallery)
    {
        var marker = gallery ? $"gallery | {columns}" : "steps";
        var markdown = gallery ? $"- ![{word}]({word}.webp)" : $"1. **{word}**";
        var galleryClass = columns is >= MinimumGridColumns and <= MaximumGridColumns ? $"nd-gallery nd-gallery--{columns}" : "nd-gallery";
        var classes = gallery ? galleryClass : "nd-steps";
        return Rewrite($"/// {marker}\n{markdown}\n///\n") == $"<div class=\"{classes}\">\n\n{markdown}\n\n\n</div>\n\n";
    }

    /// <summary>Checks generated image sizes and clamped ratings in their actual blocks.</summary>
    /// <param name="word">Generated image URL suffix.</param>
    /// <param name="width">Image width and height.</param>
    /// <param name="rating">Review score before clamping.</param>
    /// <returns>True when the numeric attributes agree with the model.</returns>
    private static bool VerifyTypedOptions(string word, int width, int rating)
    {
        const int scale = 5;
        var source = string.Create(CultureInfo.InvariantCulture, $"/// hero\n    image: /{word}.png\n    image-size: {width}\n# Title\n///\n/// verdict\n    rating: {rating}/{scale}\n///\n");
        var html = Rewrite(source);
        return html.Contains(string.Create(CultureInfo.InvariantCulture, $"src=\"/{word}.png\" alt=\"\" width=\"{width}\" height=\"{width}\""), StringComparison.Ordinal)
            && html.Contains(string.Create(CultureInfo.InvariantCulture, $"aria-label=\"Rated {Math.Min(rating, scale)} out of {scale}\""), StringComparison.Ordinal);
    }

    /// <summary>Checks caption selection and escaped text.</summary>
    /// <param name="word">Author suffix and source document slug.</param>
    /// <param name="withDate">Whether the quote specifies a date.</param>
    /// <returns>True when only the intended text is linked.</returns>
    private static bool VerifyQuote(string word, bool withDate)
    {
        var source = $"docs/{word}.md";
        var options = withDate ? "    when: 2026\n" : string.Empty;
        var cite = $"<cite>Writer &amp; {word}</cite>";
        var expected = withDate
            ? $"{cite} · <a href=\"{source}\"><span>2026</span></a>"
            : $"<a href=\"{source}\">{cite}</a>";
        var html = Rewrite($"/// quote | Writer & {word}\n    source: {source}\n{options}Quoted {word}.\n///\n");
        return html.Contains($"<figcaption class=\"nd-quote__caption\">{expected}</figcaption>", StringComparison.Ordinal)
            && html.Contains($"Quoted {word}.", StringComparison.Ordinal);
    }

    /// <summary>Checks that only populated definition pairs produce a spec panel.</summary>
    /// <param name="word">Generated value text.</param>
    /// <param name="present">Whether one row has a value.</param>
    /// <returns>True when the output represents only the populated row.</returns>
    private static bool VerifySpecs(string word, bool present)
    {
        var value = present ? $" {word}:v2" : string.Empty;
        var html = Rewrite($"/// specs\n- Missing:\n- Item:{value}\n///\n");
        return html == (present ? $"<aside class=\"nd-specs\"><dl><dt>Item</dt><dd>{word}:v2</dd></dl></aside>\n\n" : string.Empty);
    }

    /// <summary>Checks the output nesting for a generated chain of folders.</summary>
    /// <param name="word">Folder and file suffix.</param>
    /// <param name="depth">Number of folders before the inner file.</param>
    /// <returns>True when the root sibling follows all folder closes.</returns>
    private static bool VerifyTree(string word, int depth)
    {
        const int spacesPerLevel = 2;
        var source = new StringBuilder("/// file-tree\n");
        for (var i = 0; i < depth; i++)
        {
            _ = source.Append($"{new string(' ', i * spacesPerLevel)}- {word}{i}/\n");
        }

        _ = source.Append($"{new string(' ', depth * spacesPerLevel)}- Inside.md\n- Outside.md\n///\n");
        var closeFolders = new StringBuilder();
        for (var i = 0; i < depth; i++)
        {
            _ = closeFolders.Append("</ul></details></li>");
        }

        var end = $"{closeFolders}<li class=\"nd-file-tree__file\"><span class=\"nd-file-tree__name\">Outside.md</span></li></ul></div>\n\n";
        var html = Rewrite(source.ToString());
        return html.EndsWith(end, StringComparison.Ordinal) && html.Contains(">Inside.md</span>", StringComparison.Ordinal);
    }

    /// <summary>Checks generated pages through the public post-render plugin hooks.</summary>
    /// <param name="word">Page body text.</param>
    /// <param name="used">Whether the page uses component styles.</param>
    /// <returns>True when the linked stylesheet matches the page.</returns>
    private static bool VerifyStylesheet(string word, bool used)
    {
        const string link = $"<link rel=\"stylesheet\" href=\"../{Stylesheet}\">";
        var markup = used ? $"<p class=\"nd-pill\">{word}</p>" : $"<p>{word}</p>";
        var html = $"<head>{link}</head><body>{markup}</body>";
        var bytes = Encoding.UTF8.GetBytes(html);
        IPagePostRenderPlugin plugin = new ComponentsPlugin();
        if (!plugin.NeedsRewrite(bytes))
        {
            return used;
        }

        ArrayBufferWriter<byte> sink = new();
        PagePostRenderContext context = new("guide.md", default, bytes, sink);
        plugin.PostRender(in context);
        return !used && Encoding.UTF8.GetString(sink.WrittenSpan) == $"<head></head><body>{markup}</body>";
    }

    /// <summary>Runs the public component pre-render hook over Markdown.</summary>
    /// <param name="markdown">Input Markdown.</param>
    /// <returns>Rewritten Markdown and HTML.</returns>
    private static string Rewrite(string markdown)
    {
        var bytes = Encoding.UTF8.GetBytes(markdown);
        ArrayBufferWriter<byte> sink = new();
        PagePreRenderContext context = new("guide.md", bytes, sink);
        new ComponentsPlugin().PreRender(in context);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
