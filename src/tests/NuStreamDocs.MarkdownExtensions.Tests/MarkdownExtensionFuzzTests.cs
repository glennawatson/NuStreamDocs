// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.MarkdownExtensions.Abbr;
using NuStreamDocs.MarkdownExtensions.Admonitions;
using NuStreamDocs.MarkdownExtensions.AttrList;
using NuStreamDocs.MarkdownExtensions.CaretTilde;
using NuStreamDocs.MarkdownExtensions.CheckList;
using NuStreamDocs.MarkdownExtensions.CriticMarkup;
using NuStreamDocs.MarkdownExtensions.DefList;
using NuStreamDocs.MarkdownExtensions.Details;
using NuStreamDocs.MarkdownExtensions.Footnotes;
using NuStreamDocs.MarkdownExtensions.InlineHilite;
using NuStreamDocs.MarkdownExtensions.Mark;
using NuStreamDocs.MarkdownExtensions.MdInHtml;
using NuStreamDocs.MarkdownExtensions.Snippets;
using NuStreamDocs.MarkdownExtensions.Tables;
using NuStreamDocs.MarkdownExtensions.Tabs;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Checks token boundaries, emitted HTML and page state using shrinkable Markdown inputs.</summary>
public class MarkdownExtensionFuzzTests
{
    /// <summary>Fixed seed shared by both target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Number of trials per property.</summary>
    private const int Samples = 256;

    /// <summary>Maximum length of a generated label.</summary>
    private const int MaximumLabelLength = 16;

    /// <summary>Maximum number of generated notes or tabs.</summary>
    private const int MaximumItems = 20;

    /// <summary>Supported unordered list bullet bytes.</summary>
    private const string BulletSymbols = "-+*";

    /// <summary>Rewrites input bytes into a caller-owned destination.</summary>
    /// <param name="source">Page input.</param>
    /// <param name="output">Output destination.</param>
    private delegate void RewriteInto(ReadOnlySpan<byte> source, IBufferWriter<byte> output);

    /// <summary>Selective and bundled builder registrations only expand their own syntax outside code spans.</summary>
    /// <param name="cancellationToken">Cancels the build and page reads.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedSiteRespectsExtensionRegistration(CancellationToken cancellationToken)
    {
        const int BuildSamples = 24;
        return Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaximumLabelLength], Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            async (word, bundle, mark, superscript) =>
            {
                var directory = Directory.CreateTempSubdirectory();
                try
                {
                    var input = directory.CreateSubdirectory("docs");
                    var output = Path.Combine(directory.FullName, "site");
                    var builder = new DocBuilder().WithInput(input.FullName).WithOutput(output);
                    if (bundle)
                    {
                        _ = builder.UseCommonMarkdownExtensions();
                    }
                    else
                    {
                        if (mark)
                        {
                            _ = builder.UseMark();
                        }

                        if (superscript)
                        {
                            _ = builder.UseCaretTilde();
                        }
                    }

                    var literal = $"=={word}== ^{word}^";
                    var source = $"Outside =={word}== and ^{word}^.\n\nInside `{literal}`.";
                    await File.WriteAllTextAsync(Path.Combine(input.FullName, "index.md"), source, cancellationToken);
                    await builder.BuildAsync(cancellationToken);
                    var html = await File.ReadAllTextAsync(Path.Combine(output, "index.html"), cancellationToken);
                    var first = bundle || mark ? $"<mark>{word}</mark>" : $"=={word}==";
                    var second = bundle || superscript ? $"<sup>{word}</sup>" : $"^{word}^";
                    return html.Contains($"Outside {first} and {second}.", StringComparison.Ordinal)
                        && html.Contains($"Inside <code>{literal}</code>.", StringComparison.Ordinal);
                }
                finally
                {
                    directory.Delete(true);
                }
            },
            seed: Seed,
            iter: BuildSamples,
            threads: 1);
    }

    /// <summary>Checks that all quote spellings preserve surrounding text and decode only in attribute lists.</summary>
    /// <param name="cancellationToken">Cancellation for the generated cases.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AttrList_QuoteEntities_PreserveOutsideTextAndRewriteHeading(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.OneOf("&quot;", "&#34;", "&#x22;", "&#X22;"))
            .Sample(
                sample =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (label, quote) = sample;
                    var html = $"<p>{quote}visible{quote}</p><h1>Heading {{: #item title={quote}{label}{quote} }}</h1>{{";
                    var expected = $"prefix:<p>{quote}visible{quote}</p><h1 id=\"item\" title=\"{label}\">Heading</h1>{{";
                    ArrayBufferWriter<byte> sink = new();
                    sink.Write("prefix:"u8);
                    AttrListRewriter.RewriteInto(Encoding.UTF8.GetBytes(html), sink);
                    return Encoding.UTF8.GetString(sink.WrittenSpan) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Checks that attributed spans preserve Markdown content, links, escapes and code.</summary>
    /// <param name="cancellationToken">Cancellation for the generated cases.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AttrList_AttributedSpans_RewriteOnlyStandaloneProse(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool)
            .Sample(
                sample =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (label, attribute, emphasis) = sample;
                    var content = emphasis ? $"*{label}*" : label;
                    var literal = $"[{content}]{{ .item data-kind={attribute} }}";
                    var unchanged = $" \\{literal} `{literal}` [{label}](guide.md)";
                    var expected = $"<span class=\"item\" data-kind=\"{attribute}\">{content}</span>{unchanged}";
                    return Rewrite(literal + unchanged, SpanAttrListRewriter.Rewrite) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Checks that the last definition supplies an attribute-safe title without changing inline code.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Abbreviations_RepeatedDefinitionAndSpecialTitle_PreserveValidMarkup() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, quote) = sample;
                    var title = quote ? "\" &" : " &";
                    var escaped = quote ? "&quot; &amp;" : " &amp;";
                    var markdown = $"*[{label}]: first\n {label} `{label}`\n*[{label}]: meaning{title}\n";
                    var expected = $" <abbr title=\"meaning{escaped}\">{label}</abbr> `{label}`\n";
                    return Rewrite(markdown, AbbrRewriter.Rewrite) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Checks that repeated forward references target one nonempty definition and one backlink anchor.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Footnotes_GeneratedForwardReferences_HaveSingleTargetAndBacklink() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Int[1, MaximumItems])
            .Sample(
                static sample => HasUniqueNote(sample.Item1, sample.Item2),
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies tab IDs start within this page regardless of which tab sets were previously rendered.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Tabs_GeneratedPage_UsesPairedAndDeterministicIds() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Int[1, MaximumItems], Gen.Bool)
            .Sample(
                static sample => HasPageLocalTabIds(sample.Item1, sample.Item2, sample.Item3),
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies inline markers inside generated fenced or inline code blocks are not rewritten.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void InlineMarkup_MarkersAndVerbatimRegions_OnlyRewriteProse() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, tildeFence) = sample;
                    var fence = tildeFence ? "~~~" : "```";
                    var code = $"`=={label}== {{++{label}++}}`\n{fence}\n=={label}== {{++{label}++}}\n{fence}\n";
                    var marked = $"{code}=={label}==";
                    var plugin = new MarkPlugin();
                    return !plugin.NeedsRewrite(Encoding.UTF8.GetBytes(code))
                        && plugin.NeedsRewrite(Encoding.UTF8.GetBytes(marked))
                        && Rewrite(marked, MarkRewriter.Rewrite) == $"{code}<mark>{label}</mark>"
                        && Rewrite($"{code}{{++{label}++}}", CriticMarkupRewriter.Rewrite) == $"{code}<ins>{label}</ins>";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies generated table rows retain the same data and alignment with either line terminator.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Tables_GeneratedLabelsAndLineEndings_PreserveAlignedCells() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, windowsNewline) = sample;
                    var nl = windowsNewline ? "\r\n" : "\n";
                    var table = $"| {label} | data |{nl}| :--- | ---: |{nl}| *{label}* | value |{nl}";
                    var prose = $"{nl}{label} | not a table{nl}There is no separator here.{nl}";
                    var output = Rewrite($"{prose}{table}{prose}{table}{prose}", TablesRewriter.Rewrite);
                    var header = $"<th style=\"text-align:left\">{label}</th><th style=\"text-align:right\">data</th>";
                    var body = $"<td style=\"text-align:left\"><em>{label}</em></td><td style=\"text-align:right\">value</td>";
                    var rendered = $"\n<table>\n<thead>\n<tr>{header}</tr>\n</thead>\n<tbody>\n<tr>{body}</tr>\n</tbody>\n</table>\n\n";
                    return output == $"{prose}{rendered}{prose}{rendered}{prose}";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies generated checkbox markers keep indentation, body bytes, and checked state.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CheckList_GeneratedBulletsAndIndentation_PreserveTokenMeaning() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Int[0, BulletSymbols.Length - 1], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, bullet, check, indent) = sample;
                    var prefix = $"{(indent ? "  " : string.Empty)}{BulletSymbols[bullet]} ";
                    var markdown = $"{prefix}[{(check ? 'X' : ' ')}] {label}\n";
                    var checkedAttribute = check ? " checked" : string.Empty;
                    var expected = $"{prefix}<input type=\"checkbox\"{checkedAttribute} disabled>{label}\n";
                    return Rewrite(markdown, CheckListRewriter.Rewrite) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies a generated label and classes are merged into valid opening markup.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AttrList_GeneratedIdAndClasses_PreserveExistingAttributes() =>
        Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength]
            .Sample(
                static name =>
                {
                    var html = $"<h2 class=\"existing\" title=\"value\">Heading {{: #x{name} .class{name} }}</h2>";
                    var output = Rewrite(html, AttrListRewriter.RewriteInto);
                    return output.Contains($"id=\"x{name}\"", StringComparison.Ordinal)
                        && output.Contains($"class=\"existing class{name}\"", StringComparison.Ordinal)
                        && output.Contains("title=\"value\"", StringComparison.Ordinal)
                        && output.EndsWith(">Heading</h2>", StringComparison.Ordinal);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies generated option copies control native alert rendering and tab script assets independently.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Options_GeneratedToggles_OnlyEnableTheirOwnFeature() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool, Gen.Bool)
            .Sample(
                static sample => VerifyFeatureOptions(sample.Item1, sample.Item2, sample.Item3),
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies paired marker width selects the tag while the same markup in inline code stays literal.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CaretTilde_GeneratedMarkerWidths_OnlyRenderOutsideCode() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, caret, doubled) = sample;
                    var (marker, tag) = (caret, doubled) switch
                    {
                        (true, true) => ("^^", "ins"),
                        (true, false) => ("^", "sup"),
                        (false, true) => ("~~", "del"),
                        _ => ("~", "sub")
                    };
                    var token = $"{marker}{label}{marker}";
                    return Rewrite($"`{token}` {token}", CaretTildeRewriter.Rewrite) == $"`{token}` <{tag}>{label}</{tag}>";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies generated definition groups escape text and leave lines beyond the group untouched.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void DefinitionList_GeneratedTermsAndDefinitions_KeepTheirOrder() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, windowsNewline) = sample;
                    var nl = windowsNewline ? "\r\n" : "\n";
                    var source = $"term {label} &{nl}: first <{label}>{nl}: second {label}{nl}{nl}after";
                    var expected = $"\n<dl>\n<dt>term {label} &amp;</dt>\n<dd>first &lt;{label}&gt;</dd>\n<dd>second {label}</dd>\n</dl>\n\n{nl}after";
                    return Rewrite(source, DefListRewriter.Rewrite) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies the details marker controls open state and byte escaping independently of the body.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Details_GeneratedTitles_PreserveOpenStateAndFollowingText() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (title, openByDefault) = sample;
                    var marker = openByDefault ? "???+" : "???";
                    var open = openByDefault ? " open" : string.Empty;
                    var output = Rewrite($"{marker} note \"{title} & <\"\n    text\n\nfollowing\n", DetailsRewriter.Rewrite);
                    return output.Contains($"<details class=\"note\"{open}>\n<summary>{title} &amp; &lt;</summary>", StringComparison.Ordinal)
                        && output.EndsWith("following\n", StringComparison.Ordinal);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies valid language names and code containing HTML specials at either inline delimiter width.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void InlineHighlight_GeneratedLanguageNames_KeepCodeLiteral() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (language, doubled) = sample;
                    var delimiter = doubled ? "``" : "`";
                    var body = doubled ? "a`<&" : "a<&";
                    var expected = doubled ? "a`&lt;&amp;" : "a&lt;&amp;";
                    var source = $"before {delimiter}#!lang-{language}_2 {body}{delimiter} after";
                    return Rewrite(source, InlineHiliteRewriter.Rewrite) == $"before <code class=\"highlight language-lang-{language}_2\">{expected}</code> after";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies Markdown inside a generated tag detaches only from the matching outer wrapper.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkdownInHtml_GeneratedTagAndMode_PreserveNestedTags() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (label, block) = sample;
                    var tag = $"x-{label}";
                    var mode = block ? "block" : "span";
                    var body = $"<{tag} id=\"inner\">**{label}**</{tag}>";
                    var source = $"<{tag} class=\"outer\" markdown=\"{mode}\">{body}</{tag}>";
                    return Rewrite(source, MdInHtmlRewriter.Rewrite) == $"<{tag} class=\"outer\">\n\n{body}\n\n</{tag}>";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Verifies resolved snippets replace only their own line, regardless of line ending or neighboring misses.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Snippets_GeneratedNeighbors_KeepOnlyMissingDirectives(CancellationToken cancellationToken)
    {
        const string Included = "chosen\n";
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "chosen.md"), Included, cancellationToken);
            DirectoryPath[] roots = [directory.FullName];
            Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, MaximumLabelLength], Gen.Bool)
                .Sample(
                    sample =>
                    {
                        var (name, windowsNewline) = sample;
                        var nl = windowsNewline ? "\r\n" : "\n";
                        var missing = $"--8<-- \"missing-{name}.md\"{nl}";
                        var source = $"start{nl} --8<-- \"chosen.md\" {nl}{missing}end";
                        ArrayBufferWriter<byte> output = new();
                        SnippetsRewriter.Rewrite(Encoding.UTF8.GetBytes(source), output, roots);
                        return Encoding.UTF8.GetString(output.WrittenSpan) == $"start{nl}{Included}{missing}end";
                    },
                    seed: Seed,
                    iter: Samples,
                    threads: 1);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Rewrites a generated page from UTF-8 Markdown.</summary>
    /// <param name="source">Page source.</param>
    /// <param name="writer">Extension rewrite function.</param>
    /// <returns>The rewritten page text.</returns>
    private static string Rewrite(string source, RewriteInto writer)
    {
        ArrayBufferWriter<byte> output = new();
        writer(Encoding.UTF8.GetBytes(source), output);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    /// <summary>Checks the rendered target and the definition relationship independently of the parser.</summary>
    /// <param name="label">Footnote label.</param>
    /// <param name="references">Number of references to emit before the definition.</param>
    /// <returns>True when references are linked to a unique definition with its body.</returns>
    private static bool HasUniqueNote(string label, int references)
    {
        var reference = $"text[^{label}] ";
        StringBuilder input = new();
        _ = input.Insert(0, reference, references);
        _ = input.Append(CultureInfo.InvariantCulture, $"\n\n[^{label}]: **meaning**\n");
        var output = Rewrite(input.ToString(), FootnotesRewriter.Rewrite);
        var definition = $"<li id=\"fn-{label}\">";
        var backlink = $"<sup id=\"fnref-{label}\">";
        var href = $"<a href=\"#fn-{label}\">1</a>";
        return output.Contains($"{definition}<strong>meaning</strong>", StringComparison.Ordinal)
            && output.IndexOf(definition, StringComparison.Ordinal) == output.LastIndexOf(definition, StringComparison.Ordinal)
            && output.IndexOf(backlink, StringComparison.Ordinal) == output.LastIndexOf(backlink, StringComparison.Ordinal)
            && output.Split(href).Length - 1 == references;
    }

    /// <summary>Checks that first-tab selection and input-label pairing hold on each generated page.</summary>
    /// <param name="label">Common prefix for generated titles.</param>
    /// <param name="count">Number of tabs to generate in one group.</param>
    /// <param name="blankLine">Whether to place a blank separator between tabs.</param>
    /// <returns>True when the paired controls and option state are deterministic.</returns>
    private static bool HasPageLocalTabIds(string label, int count, bool blankLine)
    {
        StringBuilder input = new();
        for (var i = 0; i < count; i++)
        {
            _ = input.Append(CultureInfo.InvariantCulture, $"=== \"{label}{i}\"\n    body {i}\n");
            if (blankLine)
            {
                _ = input.Append('\n');
            }
        }

        var markdown = input.ToString();
        var output = Rewrite(markdown, TabsRewriter.Rewrite);
        _ = Rewrite("=== \"Another page\"\n    body\n", TabsRewriter.Rewrite);
        if (output != Rewrite(markdown, TabsRewriter.Rewrite) || output.Split(" checked").Length != 2)
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            if (!output.Contains($"id=\"__tabbed_1_{i}\"", StringComparison.Ordinal)
                || !output.Contains($"for=\"__tabbed_1_{i}\">{label}{i}</label>", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks that option changes remain local to the selected plugin.</summary>
    /// <param name="label">Markdown body text for the alert.</param>
    /// <param name="alerts">Whether GitHub alerts should be rewritten.</param>
    /// <param name="linkedTabs">Whether tabs share state across pages.</param>
    /// <returns>True when the two options retain independent behavior.</returns>
    private static bool VerifyFeatureOptions(string label, bool alerts, bool linkedTabs)
    {
        var markdown = $"> [!NOTE]\n> {label}\n";
        var admonition = new AdmonitionPlugin(AdmonitionOptions.Default with { GitHubAlerts = alerts });
        var tabs = new TabsPlugin(TabsOptions.Default with { LinkTabs = linkedTabs });
        ArrayBufferWriter<byte> output = new();
        PagePreRenderContext context = new("page.md", Encoding.UTF8.GetBytes(markdown), output);
        admonition.PreRender(context);
        var result = Encoding.UTF8.GetString(output.WrittenSpan);
        var hasLinkScript = Array.Exists(tabs.StaticAssets, static asset => asset.Path.Value.EndsWith("tabs-link.js", StringComparison.Ordinal));
        return hasLinkScript == linkedTabs
            && (alerts ? result.Contains("admonition note", StringComparison.Ordinal) && result.Contains(label, StringComparison.Ordinal) : result == markdown)
            && AdmonitionOptions.Default.GitHubAlerts && !TabsOptions.Default.LinkTabs;
    }
}
