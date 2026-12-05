// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Fonts;
using NuStreamDocs.Links;
using NuStreamDocs.Theme.Material3;

namespace NuStreamDocs.Export.Tests;

/// <summary>Checks that each link in the print edition reaches its original chapter.</summary>
public sealed class ExportRelativeRouteTests
{
    /// <summary>Seed shared by both target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Number of generated sites.</summary>
    private const int Samples = 16;

    /// <summary>Maximum number of generated letters in a route.</summary>
    private const int NameLength = 16;

    /// <summary>Depth of a generated API tree whose full paths exceed a single filename.</summary>
    private const int ApiTreeDepth = 32;

    /// <summary>Links from within a folder distinguish a sibling from a same-named page at the site root.</summary>
    /// <param name="cancellationToken">Cancels the generated builds.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedChapterLinksResolveFromTheirOriginalPage(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, NameLength], Gen.Bool, Gen.Bool).SampleAsync(
            async (label, directoryUrls, rewriteMarkdown) =>
            {
                var directory = Directory.CreateTempSubdirectory("nstd-print-routes-");
                try
                {
                    var docs = directory.CreateSubdirectory("docs");
                    var nested = docs.CreateSubdirectory("guide");
                    var page = $"p-{label}";
                    await File.WriteAllTextAsync(Path.Combine(docs.FullName, $"{page}.md"), "# Root chapter", cancellationToken);
                    await File.WriteAllTextAsync(Path.Combine(nested.FullName, $"{page}.md"), "# Sibling chapter", cancellationToken);
                    await File.WriteAllTextAsync(Path.Combine(nested.FullName, "read.md"), $"# Reader\n\n[Sibling]({page}.md) and [Root](../{page}.md)", cancellationToken);
                    var site = Path.Combine(directory.FullName, "site");
                    var builder = new DocBuilder().WithInput(docs.FullName).WithOutput(site).UseDirectoryUrls(directoryUrls)
                        .UseMaterial3Theme().UseFonts(FontsOptions.Default.WithOffline(true)).UseExport();
                    if (rewriteMarkdown)
                    {
                        _ = builder.UseMarkdownLinks();
                    }

                    await builder.BuildAsync(cancellationToken);

                    var html = await File.ReadAllTextAsync(Path.Combine(site, "print.html"), cancellationToken);
                    return html.Contains($"href=\"#nd-page-guide-{page}\">Sibling</a>", StringComparison.Ordinal)
                        && html.Contains($"href=\"#nd-page-{page}\">Root</a>", StringComparison.Ordinal);
                }
                finally
                {
                    directory.Delete(true);
                }
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Exact case-sensitive routes remain distinct, while a differently cased spelling resolves only if unambiguous.</summary>
    /// <param name="cancellationToken">Cancels writing and reading the print edition.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedRouteCaseVariantsKeepTheirOwnTargets(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, NameLength], Gen.Bool).SampleAsync(
            async (label, directoryUrls) =>
            {
                var directory = Directory.CreateTempSubdirectory("nstd-print-case-");
                try
                {
                    ExportPlugin plugin = new();
                    await plugin.ConfigureAsync(new(default, directory.FullName, [], new()) { UseDirectoryUrls = directoryUrls }, cancellationToken);
                    var lower = $"ab-{label}";
                    var upper = lower.ToUpperInvariant();
                    var mixed = $"Ab-{label}";
                    var suffix = directoryUrls ? "/" : ".html";
                    var nested = string.Concat(Enumerable.Repeat($"section-{label}/", ApiTreeDepth));
                    plugin.Scan(new($"{lower}.md", [], "<article><p>Lower</p></article>"u8));
                    plugin.Scan(new($"{upper}.md", [], "<article><p>Upper</p></article>"u8));
                    plugin.Scan(new($"{nested}Only.md", [], "<article><p>Unique</p></article>"u8));
                    var links = $"<a href=\"{lower}{suffix}\">Lower</a><a href=\"{upper}{suffix}\">Upper</a><a href=\"{mixed}{suffix}\">Ambiguous</a><a href=\"{nested}oNlY{suffix}\">Unique</a>";
                    plugin.Scan(new("index.md", [], Encoding.UTF8.GetBytes(links)));
                    await plugin.FinalizeAsync(new(directory.FullName, []), cancellationToken);

                    var html = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "print.html"), cancellationToken);
                    return html.Contains($"href=\"#nd-page-{lower}--2\">Lower</a>", StringComparison.Ordinal)
                        && html.Contains($"href=\"#nd-page-{lower}\">Upper</a>", StringComparison.Ordinal)
                        && html.Contains($"href=\"{mixed}{suffix}\">Ambiguous</a>", StringComparison.Ordinal)
                        && html.Contains($"href=\"#nd-page-{nested.Replace('/', '-')}only\">Unique</a>", StringComparison.Ordinal);
                }
                finally
                {
                    directory.Delete(true);
                }
            },
            seed: Seed,
            iter: Samples,
            threads: 1);
}
