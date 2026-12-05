// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Plugins;
using NuStreamDocs.Search.Pagefind;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the managed finalization that prepares selected published pages for the external Pagefind indexer.</summary>
[DebuggerDisplay("PagefindSitePreparationBenchmarks")]
[ShortRunJob]
[MemoryDiagnoser]
public class PagefindSitePreparationBenchmarks
{
    /// <summary>Rendered source page, including a misleading body tag inside a comment.</summary>
    private const string Article = "<html><!-- <body> --><body class='guide'><h1>Guide</h1><p>Searchable contents</p></body></html>";

    /// <summary>Plugin that prepares the real site but does not time an external process.</summary>
    private readonly PagefindSearchPlugin _plugin = new(PagefindOptions.Default with { RunCli = false, ExcludePathPrefixes = [[.. "api/"u8]] });

    /// <summary>Benchmark-owned site tree.</summary>
    private DirectoryInfo _root = null!;

    /// <summary>Published page that must be marked as excluded.</summary>
    private string _excluded = string.Empty;

    /// <summary>Output root passed to search finalization.</summary>
    private BuildFinalizeContext _context;

    /// <summary>Creates a pair of real published pages and verifies only the excluded one is rewritten.</summary>
    /// <returns>The setup operation.</returns>
    /// <exception cref="InvalidDataException">The selected content no longer matches the configured prefixes.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Directory.CreateTempSubdirectory("nstd-pagefind-site-");
        _excluded = Path.Combine(_root.CreateSubdirectory("api").FullName, "index.html");
        var included = Path.Combine(_root.CreateSubdirectory("guide").FullName, "index.html");
        await File.WriteAllTextAsync(included, Article, CancellationToken.None).ConfigureAwait(false);
        _context = new(_root.FullName, []);
        foreach (var path in new[] { "api/index.md", "guide/index.md" })
        {
            PageScanContext page = new(path, [], "<h1>Guide</h1><p>Searchable contents</p>"u8);
            _plugin.Scan(in page);
        }

        await RestorePublishedPage().ConfigureAwait(false);
        await PrepareForIndexing().ConfigureAwait(false);
        var ignored = await File.ReadAllTextAsync(_excluded, CancellationToken.None).ConfigureAwait(false);
        var kept = await File.ReadAllTextAsync(included, CancellationToken.None).ConfigureAwait(false);
        if (kept != Article || !ignored.Contains("<body data-pagefind-ignore class='guide'>", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Pagefind did not distinguish excluded content from searchable content.");
        }
    }

    /// <summary>Restores the authored page so every measured iteration marks it anew.</summary>
    /// <returns>The page restoration.</returns>
    [IterationSetup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RestorePublishedPage() => File.WriteAllTextAsync(_excluded, Article, CancellationToken.None);

    /// <summary>Removes the published fixture tree.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.Delete(recursive: true);

    /// <summary>Runs the actual engine finalization, including directory selection and page exclusion.</summary>
    /// <returns>The build phase operation.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask PrepareForIndexing() => _plugin.FinalizeAsync(_context, CancellationToken.None);
}
