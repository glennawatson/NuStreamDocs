// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Toc.Tests;

/// <summary>Checks UTF-8 heading ranges and the TOC plugin's option-controlled rendering.</summary>
public class TocFuzzTests
{
    /// <summary>Maximum generated heading name length.</summary>
    private const int NameLength = 20;

    /// <summary>Number of generated cases per property.</summary>
    private const int Samples = 128;

    /// <summary>Largest supported heading level.</summary>
    private const int LastLevel = 6;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Theme placeholder for the rendered TOC.</summary>
    private const string Marker = "<!--@@toc@@-->";

    /// <summary>Only real anchor boundaries and the real heading end affect a page's navigation.</summary>
    /// <param name="kind">HTML construct that owns the markup-looking bytes.</param>
    [Test]
    [Arguments("comment")]
    [Arguments("attribute")]
    [Arguments("script")]
    [Arguments("style")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EmbeddedMarkupCannotChangeNavigation(string kind) =>
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, NameLength], Gen.Int[1, LastLevel], Gen.Bool)
            .Sample(
                sample =>
                {
                    var (name, level, upper) = sample;
                    var tag = (upper ? "H" : "h") + level;
                    var card = $"<a href='outer'><a href='inner'>{MarkupExample(kind, "</a></a>")}<h2>Card</h2></a></a>";
                    var prefix = $"<p>café</p>{card}{MarkupExample(kind, "<a href=x>")}";
                    var inner = $"One {MarkupExample(kind, $"</{tag}><a>")}<em>{name}</em>";
                    var source = $"{Marker}{prefix}<{tag}>{inner}</{tag}><h2>Last</h2>";
                    var html = Encoding.UTF8.GetBytes(source);
                    var output = new ArrayBufferWriter<byte>();
                    var context = new PagePostRenderContext("navigation.md", default, html, output);
                    new TocPlugin(TocOptions.Default with { MinLevel = 1 }).PostRender(in context);
                    var rendered = Encoding.UTF8.GetString(output.WrittenSpan);
                    return rendered.Contains($"class=\"md-nav__link\" href=\"#one-{name}\">One {name}</a>", StringComparison.Ordinal)
                        && rendered.Contains("class=\"md-nav__link\" href=\"#last\">Last</a>", StringComparison.Ordinal)
                        && rendered.Contains($"{prefix}<{tag} id=\"one-{name}\">{inner}<a class=\"headerlink\"", StringComparison.Ordinal)
                        && !rendered.Contains("href=\"#card\"", StringComparison.Ordinal);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>A quoted greater-than sign in nested markup does not enter the heading's decoded text or slug.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void NestedAttributesDoNotLeakIntoHeadingText() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Int[1, LastLevel], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, level, singleQuote) = sample;
                    var quote = singleQuote ? '\'' : '"';
                    const string Prefix = "<p>café 🌿</p>";
                    var title = $"Section {name}";
                    var inner = $"<span title={quote}before > after{quote}>{title}</span>";
                    var html = Encoding.UTF8.GetBytes($"{Prefix}<h{level}>{inner}</h{level}>");
                    if (HeadingScanner.Scan(html) is not [var heading] || heading.Level != level
                        || heading.OpenTagStart != Encoding.UTF8.GetByteCount(Prefix)
                        || Encoding.UTF8.GetString(html.AsSpan(heading.TextStart..heading.TextEnd)) != inner)
                    {
                        return false;
                    }

                    var output = new ArrayBufferWriter<byte>();
                    HeadingScanner.DecodeTextInto(html, in heading, output);
                    var (slugged, collisions) = HeadingSlugifier.AssignSlugs(html, [heading]);
                    var fragment = new ArrayBufferWriter<byte>();
                    TocFragmentRenderer.Render(html, slugged, TocOptions.Default with { MinLevel = 1 }, fragment);
                    return collisions == 0
                        && Encoding.UTF8.GetString(output.WrittenSpan) == title
                        && Encoding.UTF8.GetString(slugged[0].Slug) == $"section-{name.ToLowerInvariant()}"
                        && Encoding.UTF8.GetString(fragment.WrittenSpan)
                            .Contains($"href=\"#section-{name.ToLowerInvariant()}\">{title}</a>", StringComparison.Ordinal);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Level filters preserve permalink targets and render identically into a fitted writer.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OptionsFilterFragmentButKeepHeadingIds() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Int[1, LastLevel], Gen.Int[1, LastLevel], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, level, min, substitute, existingId) = sample;
                    var id = existingId ? $"existing-{name}" : $"title-{name.ToLowerInvariant()}";
                    var attribute = existingId ? $" id=\"{id}\"" : string.Empty;
                    var glyph = $"¶ {name}";
                    var html = Encoding.UTF8.GetBytes($"<aside>{Marker}</aside><h{level}{attribute}>Title {name}</h{level}>");
                    var options = new TocOptions(min, LastLevel, glyph, substitute);
                    var output = new ArrayBufferWriter<byte>();
                    var context = new PagePostRenderContext("contents.md", default, html, output);
                    var plugin = new TocPlugin(options);
                    plugin.PostRender(in context);
                    var fitted = new ArrayBufferWriter<byte>(output.WrittenCount);
                    var fittedContext = new PagePostRenderContext("contents.md", default, html, fitted);
                    plugin.PostRender(in fittedContext);
                    var rendered = Encoding.UTF8.GetString(output.WrittenSpan);
                    var inFragment = substitute && level >= min;
                    return fitted.Capacity == output.WrittenCount
                        && fitted.WrittenSpan.SequenceEqual(output.WrittenSpan)
                        && rendered.Contains($"<h{level} id=\"{id}\">", StringComparison.Ordinal)
                        && rendered.Contains($"class=\"headerlink\" href=\"#{id}\"", StringComparison.Ordinal)
                        && rendered.Contains($">{glyph}</a>", StringComparison.Ordinal)
                        && rendered.Contains($"class=\"md-nav__link\" href=\"#{id}\">Title {name}</a>", StringComparison.Ordinal) == inFragment
                        && rendered.Contains(Marker, StringComparison.Ordinal) != substitute;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Embeds a tag-shaped literal in an HTML construct where it is not markup.</summary>
    /// <param name="kind">Form of the literal.</param>
    /// <param name="literal">The misleading heading or anchor bytes.</param>
    /// <returns>The authored element or comment.</returns>
    private static string MarkupExample(string kind, string literal) => kind switch
    {
        "comment" => $"<!-- a > {literal} -->",
        "attribute" => $"<span title='a > {literal}'></span>",
        _ => $"<{kind}>example = '{literal}';</{kind}>",
    };
}
