// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Export.Tests;

/// <summary>Checks chapter extraction and print output through the normal local build hooks.</summary>
public class ExportFuzzTests
{
    /// <summary>Maximum length of a generated route or title component.</summary>
    private const int NameLength = 18;

    /// <summary>Number of generated chapter extraction fixtures.</summary>
    private const int ExtractSamples = 128;

    /// <summary>Number of generated builds writing a print file.</summary>
    private const int PrintSamples = 24;

    /// <summary>Number of chapters in the large export case.</summary>
    private const int LargeChapterCount = 300;

    /// <summary>Longer than the stack path buffer.</summary>
    private const int LongPathLength = 1200;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Long mixed and non-ASCII paths produce the same ASCII anchors as short paths.</summary>
    /// <returns>The normalized anchor assertions.</returns>
    [Test]
    public async Task LongSectionNamesPreserveWordsAndRootFallback()
    {
        var longWord = new string('A', LongPathLength);
        var allDelimiters = new string('雪', LongPathLength);
        await Assert.That(Encoding.ASCII.GetString(ExportHtmlExtractor.BuildSectionId($"{longWord}__9.MD")))
            .IsEqualTo($"nd-page-{longWord.ToLowerInvariant()}-9");
        await Assert.That(Encoding.ASCII.GetString(ExportHtmlExtractor.BuildSectionId(allDelimiters))).IsEqualTo("nd-page-root");
        var html = Encoding.UTF8.GetBytes($"<article><h1> <em>{longWord}</em> ¶ </h1></article>");
        var chapter = ExportHtmlExtractor.Extract("page.md", [.. "page.html"u8], html);
        await Assert.That(Encoding.UTF8.GetString(chapter.Title)).IsEqualTo(longWord);
    }

    /// <summary>A large guide keeps its first and last chapter names through the export.</summary>
    /// <param name="cancellationToken">Cancellation for writing the complete guide.</param>
    /// <returns>The output assertions.</returns>
    [Test]
    public async Task LargeGuideKeepsChapterAnchors(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory("nstd-export-large-");
        try
        {
            var plugin = new ExportPlugin();
            await plugin.ConfigureAsync(new(default, directory.FullName, [], new()), cancellationToken);
            for (var i = 1; i <= LargeChapterCount; i++)
            {
                Scan(plugin, $"manual/{i}.md", $"<article><h1>Chapter {i}</h1></article>");
            }

            await plugin.FinalizeAsync(new(directory.FullName, []), cancellationToken);
            var text = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "print.html"), cancellationToken);
            await Assert.That(text).Contains("id=\"nd-page-manual-1\">\n<h1>Chapter 1</h1>");
            await Assert.That(text).Contains($"id=\"nd-page-manual-{LargeChapterCount}\">\n<h1>Chapter {LargeChapterCount}</h1>");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Distinct chapter routes with the same normalized text keep distinct, stable link targets.</summary>
    /// <param name="cancellationToken">Cancellation for the export.</param>
    /// <returns>The generated print documents and link assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task CollidingChapterAnchorsKeepBothRoutes(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Bool, Gen.Bool).SampleAsync(
            async (name, nestedFirst, directoryUrls) =>
            {
                var directory = Directory.CreateTempSubdirectory("nstd-export-links-");
                try
                {
                    var plugin = new ExportPlugin();
                    await plugin.ConfigureAsync(new(default, directory.FullName, [], new()) { UseDirectoryUrls = directoryUrls }, cancellationToken);
                    var flat = $"guide-{name}";
                    var nested = $"guide/{name}";
                    if (nestedFirst)
                    {
                        Scan(plugin, $"{nested}.md", "<article><p>Nested</p></article>");
                    }

                    Scan(plugin, $"{flat}.md", "<article><p>Flat</p></article>");
                    if (!nestedFirst)
                    {
                        Scan(plugin, $"{nested}.md", "<article><p>Nested</p></article>");
                    }

                    var extension = directoryUrls ? "/" : ".html";
                    Scan(plugin, "index.md", $"<article><a href=\"{flat}{extension}\">Flat link</a><a href=\"{nested}{extension}\">Nested link</a></article>");
                    await plugin.FinalizeAsync(new(directory.FullName, []), cancellationToken);
                    var html = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "print.html"), cancellationToken);
                    var first = $"nd-page-{flat.ToLowerInvariant()}";
                    await Assert.That(html).Contains($"id=\"{first}\">\n<p>Flat</p>");
                    await Assert.That(html).Contains($"href=\"#{first}\">Flat link");
                    await Assert.That(html).Contains($"id=\"{first}--2\">\n<p>Nested</p>");
                    await Assert.That(html).Contains($"href=\"#{first}--2\">Nested link");
                }
                finally
                {
                    directory.Delete(true);
                }
            },
            seed: Seed,
            iter: PrintSamples,
            threads: 1);

    /// <summary>Article or body extraction starts after the real closing angle, not a quoted attribute value.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void QuotedAngleDoesNotLeakIntoChapter() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, article, singleQuote) = sample;
                    var tag = article ? "article" : "body";
                    var quote = singleQuote ? '\'' : '"';
                    var title = $"Chapter {name}";
                    var inner = $"<h1>{title}</h1><p>café {name}</p>";
                    var html = Encoding.UTF8.GetBytes($"<title>Fallback</title><{tag} title={quote}before > {name} after{quote}>\n{inner}\n</{tag}>");
                    var entry = ExportHtmlExtractor.Extract($"guide\\page-{name}.md", Encoding.UTF8.GetBytes($"/guide/page-{name}/"), html);
                    return entry.SortKey == $"guide/page-{name}.md"
                        && Encoding.UTF8.GetString(entry.SectionId) == $"nd-page-guide-page-{name.ToLowerInvariant()}"
                        && Encoding.UTF8.GetString(entry.Title) == title
                        && Encoding.UTF8.GetString(entry.BodyHtml) == inner;
                },
                seed: Seed,
                iter: ExtractSamples,
                threads: 1);

    /// <summary>A local print build sorts chapters, rewrites local routes, and follows the title and TOC options.</summary>
    /// <param name="cancellationToken">Cancellation for generating and verifying print files.</param>
    /// <returns>The asynchronous verification.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task PrintDocumentPreservesRoutesAndOptions(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Bool, Gen.Bool)
            .SampleAsync(
                sample => CheckPrintFileAsync(sample, cancellationToken),
                seed: Seed,
                iter: PrintSamples,
                threads: 1);

    /// <summary>Writes and verifies two local chapters through the generated export options.</summary>
    /// <param name="sample">Generated identifier and URL/output mode choices.</param>
    /// <param name="cancellationToken">Cancellation for local file I/O.</param>
    /// <returns>True when the print output preserves the selected behavior.</returns>
    private static async Task<bool> CheckPrintFileAsync(
        (string Name, bool DirectoryUrls, bool IncludeToc) sample,
        CancellationToken cancellationToken)
    {
        var (name, directoryUrls, toc) = sample;
        var directory = Directory.CreateTempSubdirectory("nstd-export-fuzz-");
        try
        {
            var options = new ExportOptions
            {
                OutputFileName = $"print-{name}.html",
                DocumentTitle = Encoding.UTF8.GetBytes($"Handbook & {name}"),
                Subtitle = toc ? Encoding.UTF8.GetBytes($"Version \"{name}\"") : [],
                IncludeTableOfContents = toc,
            };
            var plugin = new ExportPlugin(options);
            await plugin.ConfigureAsync(new(default, directory.FullName, [], new()) { UseDirectoryUrls = directoryUrls }, cancellationToken);
            var route = directoryUrls ? $"guide/page-{name}/" : $"guide/page-{name}.html";
            var section = $"nd-page-guide-page-{name.ToLowerInvariant()}";
            Scan(plugin, $"guide/page-{name}.md", $"<article><h1>Notes {name}</h1><p>café</p></article>");
            Scan(plugin, "index.md", $"<article><h1>Home</h1><a href=\"{route}#details\">Read</a><a href=\"#local\">Local</a></article>");
            await plugin.FinalizeAsync(new(directory.FullName, []), cancellationToken);
            var html = await File.ReadAllTextAsync(Path.Combine(directory.FullName, options.OutputFileName), cancellationToken);
            return CheckPrintContents(html, name, section, toc);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Checks generated chapter order, cover options, and link targets.</summary>
    /// <param name="html">The generated print document.</param>
    /// <param name="name">The identifier in the title and subtitle.</param>
    /// <param name="section">The destination chapter ID.</param>
    /// <param name="toc">Whether the TOC and subtitle were requested.</param>
    /// <returns>True when the emitted document matches the options.</returns>
    private static bool CheckPrintContents(string html, string name, string section, bool toc)
    {
        var root = html.IndexOf("id=\"nd-page-index\"", StringComparison.Ordinal);
        var destination = html.IndexOf($"id=\"{section}\"", StringComparison.Ordinal);
        return root >= 0 && destination > root
            && html.Contains($"<title>Handbook &amp; {name}</title>", StringComparison.Ordinal)
            && html.Contains($"href=\"#{section}\">Read</a>", StringComparison.Ordinal)
            && html.Contains("href=\"#local\">Local</a>", StringComparison.Ordinal)
            && html.Contains("class=\"nd-export-toc\"", StringComparison.Ordinal) == toc
            && html.Contains($"Version &quot;{name}&quot;", StringComparison.Ordinal) == toc;
    }

    /// <summary>Passes a generated page to the real scanner hook.</summary>
    /// <param name="plugin">The configured export plugin.</param>
    /// <param name="path">The source Markdown path.</param>
    /// <param name="html">The page's rendered HTML.</param>
    private static void Scan(ExportPlugin plugin, string path, string html)
    {
        var context = new PageScanContext(path, default, Encoding.UTF8.GetBytes(html));
        plugin.Scan(in context);
    }
}
