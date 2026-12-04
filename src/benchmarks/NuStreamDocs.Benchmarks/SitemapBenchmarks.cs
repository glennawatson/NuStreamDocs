// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Sitemap;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures collection, sorting, and sitemap output for a documentation site.</summary>
[DebuggerDisplay("SitemapBenchmarks: PageCount={PageCount}, HasSiteUrl={HasSiteUrl}")]
[ShortRunJob]
[MemoryDiagnoser]
public class SitemapBenchmarks
{
    /// <summary>Site URL without a trailing slash, as supplied by site configuration.</summary>
    private static readonly byte[] CanonicalSiteUrl = [.. "https://docs.example.test/product"u8];

    /// <summary>Source paths supplied in reverse order to represent unordered scan results.</summary>
    private FilePath[] _pages = [];

    /// <summary>Plugin with an empty collection at the start of each iteration.</summary>
    private SitemapPlugin _plugin = null!;

    /// <summary>Finalization context using this iteration's output directory.</summary>
    private BuildFinalizeContext _finalization;

    /// <summary>Gets or sets the number of pages supplied to the scan pass.</summary>
    [Params(1, 256)]
    public int PageCount { get; set; }

    /// <summary>Gets or sets whether finalization has a base URL and writes the output files.</summary>
    [Params(false, true)]
    public bool HasSiteUrl { get; set; }

    /// <summary>Prepares paths for the home page and nested guides.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _pages = new FilePath[PageCount];
        for (var index = 0; index < PageCount - 1; index++)
        {
            _pages[index] = new(StringCompose.ConcatInt("guide/page-", PageCount - index, ".md"));
        }

        _pages[^1] = new("index.md");
    }

    /// <summary>Configures a fresh plugin and prepares an empty build output directory.</summary>
    /// <returns>A task that completes when the plugin has been configured.</returns>
    [IterationSetup]
    public Task PrepareIteration()
    {
        DirectoryPath output = new(Path.Combine(
            Path.GetTempPath(),
            StringCompose.Concat("nstd-sitemap-bench-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture))));
        _ = output.Create();
        _plugin = new();
        IPlugin[] plugins = [_plugin];
        _finalization = new(output, plugins);
        var configuration = new BuildConfigureContext(default, output, plugins, new()) { SiteUrl = HasSiteUrl ? CanonicalSiteUrl : [], UseDirectoryUrls = true };
        return _plugin.ConfigureAsync(configuration, CancellationToken.None).AsTask();
    }

    /// <summary>Deletes the output directory used by the iteration.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [IterationCleanup]
    public void CleanIteration() => _finalization.OutputRoot.DeleteRecursive(true);

    /// <summary>Collects page URLs and emits the sitemap and robots files when configured.</summary>
    /// <returns>A task that completes when any output files have been written.</returns>
    [Benchmark]
    public ValueTask ScanAndFinalize()
    {
        for (var index = 0; index < _pages.Length; index++)
        {
            var page = new PageScanContext(_pages[index], default, default);
            _plugin.Scan(in page);
        }

        return _plugin.FinalizeAsync(_finalization, CancellationToken.None);
    }
}
