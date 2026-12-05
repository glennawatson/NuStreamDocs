// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Nav;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures discovery when the plugin can reuse its existing navigation tree.</summary>
[DebuggerDisplay("Unchanged navigation: {Pages} pages")]
[ShortRunJob]
[MemoryDiagnoser]
public class NavRefreshBenchmarks
{
    /// <summary>Number of sibling directories in every fixture.</summary>
    private const int Sections = 8;

    /// <summary>Root for this instance's documents.</summary>
    private DirectoryPath _root;

    /// <summary>Plugin retaining the tree built in setup.</summary>
    private NavPlugin _plugin = null!;

    /// <summary>Unchanged discovery input for all measured operations.</summary>
    private BuildDiscoverContext _context;

    /// <summary>Gets or sets the number of source Markdown files.</summary>
    [Params(50, 500)]
    public int Pages { get; set; }

    /// <summary>Writes a site and populates the navigation cache before measurement.</summary>
    /// <returns>The asynchronous discovery.</returns>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Directory.CreateTempSubdirectory("nstd-nav-refresh-").FullName;
        await WriteSiteAsync(_root, Pages, CancellationToken.None).ConfigureAwait(false);
        _context = new(_root, _root / "_site", [], new());
        _plugin = new(NavOptions.Default);
        await Refresh().ConfigureAwait(false);
    }

    /// <summary>Deletes this instance's fixture.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Checks the snapshot and reuses the existing tree.</summary>
    /// <returns>The discovery operation.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask Refresh() => _plugin.DiscoverAsync(_context, CancellationToken.None);

    /// <summary>Seeds nested Markdown, section overrides and ignored assets.</summary>
    /// <param name="root">Temporary docs root.</param>
    /// <param name="pages">Number of Markdown files to write.</param>
    /// <param name="cancellationToken">Cancellation requested by the caller.</param>
    /// <returns>The fixture write operation.</returns>
    private static async Task WriteSiteAsync(DirectoryPath root, int pages, CancellationToken cancellationToken)
    {
        for (var section = 0; section < Sections; section++)
        {
            var name = section.ToString(CultureInfo.InvariantCulture);
            var directory = Directory.CreateDirectory(Path.Combine(root, name, "guide")).FullName;
            await File.WriteAllTextAsync(Path.Combine(directory, ".pages"), $"title: Section {name}", cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(directory, "asset.txt"), "Not Markdown.", cancellationToken).ConfigureAwait(false);
            for (var page = section; page < pages; page += Sections)
            {
                var number = page.ToString(CultureInfo.InvariantCulture);
                await File.WriteAllTextAsync(Path.Combine(directory, $"{number}.md"), $"# Page {number}\n", cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
