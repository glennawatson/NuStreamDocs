// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Fonts;
using NuStreamDocs.Search.Lunr;
using NuStreamDocs.Search.Sqlite;

namespace NuStreamDocs.Theme.Material3.Tests;

/// <summary>Checks that a deployed search shell describes the published database and runtime assets.</summary>
public class SearchDeploymentContractTests
{
    /// <summary>Both bind scripts publish a site-root reference that resolves the index from a root or nested page.</summary>
    /// <param name="cancellationToken">Cancels site builds and file reads.</param>
    /// <returns>The generated site checks.</returns>
    [Test]
    public async Task GeneratedSearchShellsResolveTheirPublishedFiles(CancellationToken cancellationToken)
    {
        const int Samples = 20;
        const int MaxName = 18;
        await Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxName], Gen.Bool, Gen.Bool).SampleAsync(
            async (name, sqlite, pretty) =>
            {
                using var fixture = TempBuildTree.Create();
                var prefix = new Uri($"https://example.test/projects/{name}/");
                var nested = Directory.CreateDirectory(Path.Combine(fixture.Docs, "guide"));
                await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "index.md"), "# Home", cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(nested.FullName, "chapter.md"), $"# Chapter {name}", cancellationToken);
                var builder = new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site).UseDirectoryUrls(pretty)
                    .UseMaterial3Theme().UseFonts(FontsOptions.Default.WithOffline(true));
                var indexFolder = $"search-{name}";
                _ = sqlite
                    ? builder.UseSqliteSearch(options => options with { OutputSubdirectory = indexFolder })
                    : builder.UseLunrSearch(options => options with { OutputSubdirectory = indexFolder });
                _ = await builder.BuildAsync(cancellationToken);
                var engine = sqlite ? "sqlite" : "lunr";
                var indexName = sqlite ? "search.db" : "search_index.json";
                var indexRoute = $"{indexFolder}/{indexName}";
                await Assert.That(File.Exists(Path.Combine(fixture.Site, indexFolder, indexName))).IsTrue();
                var chapter = pretty ? "guide/chapter/index.html" : "guide/chapter.html";
                foreach (var path in new[] { "index.html", chapter })
                {
                    var page = new Uri(prefix, path);
                    var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, path), cancellationToken);
                    var bindName = $"{engine}-bind.js";
                    var bind = html.IndexOf(bindName, StringComparison.Ordinal);
                    await Assert.That(bind).IsGreaterThan(0);
                    var start = html.LastIndexOf("<script", bind, StringComparison.Ordinal);
                    var tag = html.AsSpan(start, html.IndexOf('>', bind) - start).ToString();
                    var script = new Uri(page, Attribute(tag, "src=\""));
                    var site = new Uri(script, Attribute(tag, "data-search-root=\""));
                    var manifest = Attribute(html, "name=\"nustreamdocs:search-index\" content=\"");
                    await Assert.That(script).IsEqualTo(new(prefix, $"assets/javascripts/{bindName}"));
                    await Assert.That(site).IsEqualTo(prefix);
                    await Assert.That(new Uri(site, manifest.TrimStart('/'))).IsEqualTo(new(prefix, indexRoute));
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Extracts the first quoted attribute immediately after a known marker.</summary>
    /// <param name="markup">HTML emitted by the theme.</param>
    /// <param name="marker">Attribute prefix ending in a quotation mark.</param>
    /// <returns>The emitted attribute value.</returns>
    private static string Attribute(string markup, string marker)
    {
        var start = markup.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        start += marker.Length;
        return markup[start..markup.IndexOf('"', start)];
    }
}
