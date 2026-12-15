// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Plugins;

namespace NuStreamDocs.Building;

/// <summary>Per-phase plugin arrays sorted by priority bid; computed once at build start by <see cref="Partition"/>.</summary>
internal sealed class PluginPhases
{
    /// <summary>Gets the sorted configure-phase participants.</summary>
    public IBuildConfigurePlugin[] Configures { get; init; } = [];

    /// <summary>Gets the sorted discover-phase participants.</summary>
    public IBuildDiscoverPlugin[] Discovers { get; init; } = [];

    /// <summary>Gets the sorted pre-render-phase participants.</summary>
    public IPagePreRenderPlugin[] PreRenders { get; init; } = [];

    /// <summary>Gets the sorted post-render-phase participants.</summary>
    public IPagePostRenderPlugin[] PostRenders { get; init; } = [];

    /// <summary>Gets the sorted scan-phase participants.</summary>
    public IPageScanPlugin[] Scans { get; init; } = [];

    /// <summary>Gets the sorted resolve-phase participants.</summary>
    public IBuildResolvePlugin[] Resolves { get; init; } = [];

    /// <summary>Gets the sorted post-resolve-phase participants.</summary>
    public IPagePostResolvePlugin[] PostResolves { get; init; } = [];

    /// <summary>Gets the sorted finalize-phase participants.</summary>
    public IBuildFinalizePlugin[] Finalizes { get; init; } = [];

    /// <summary>Gets a value indicating whether the build needs to buffer rendered pages until the cross-page barrier completes.</summary>
    public bool NeedsCrossPageBarrier => Resolves.Length > 0 || PostResolves.Length > 0;

    /// <summary>Partitions a flat plugin list into per-phase sorted arrays.</summary>
    /// <param name="plugins">Registered plugins.</param>
    /// <returns>The per-phase plugin arrays.</returns>
    internal static PluginPhases Partition(IPlugin[] plugins) =>
        new()
        {
            Configures = Collect<IBuildConfigurePlugin>(plugins, static (a, b) => a.ConfigurePriority.CompareTo(b.ConfigurePriority)),
            Discovers = Collect<IBuildDiscoverPlugin>(plugins, static (a, b) => a.DiscoverPriority.CompareTo(b.DiscoverPriority)),
            PreRenders = Collect<IPagePreRenderPlugin>(plugins, static (a, b) => a.PreRenderPriority.CompareTo(b.PreRenderPriority)),
            PostRenders = Collect<IPagePostRenderPlugin>(plugins, static (a, b) => a.PostRenderPriority.CompareTo(b.PostRenderPriority)),
            Scans = Collect<IPageScanPlugin>(plugins, static (a, b) => a.ScanPriority.CompareTo(b.ScanPriority)),
            Resolves = Collect<IBuildResolvePlugin>(plugins, static (a, b) => a.ResolvePriority.CompareTo(b.ResolvePriority)),
            PostResolves = Collect<IPagePostResolvePlugin>(plugins, static (a, b) => a.PostResolvePriority.CompareTo(b.PostResolvePriority)),
            Finalizes = Collect<IBuildFinalizePlugin>(plugins, static (a, b) => a.FinalizePriority.CompareTo(b.FinalizePriority)),
        };

    /// <summary>Selects every <typeparamref name="T"/>-implementing plugin and sorts by the supplied priority projection.</summary>
    /// <typeparam name="T">Phase-specific interface.</typeparam>
    /// <param name="plugins">Registered plugins.</param>
    /// <param name="compare">Orders plugins by priority within this phase.</param>
    /// <returns>Sorted phase-participant array.</returns>
    private static T[] Collect<T>(IPlugin[] plugins, Comparison<T> compare)
        where T : class, IPlugin
    {
        var count = 0;
        for (var i = 0; i < plugins.Length; i++)
        {
            if (plugins[i] is T)
            {
                count++;
            }
        }

        if (count is 0)
        {
            return [];
        }

        var matches = new T[count];
        var position = 0;
        for (var i = 0; i < plugins.Length; i++)
        {
            if (plugins[i] is not T match)
            {
                continue;
            }

            matches[position] = match;
            position++;
        }

        InsertionSort(matches, compare);
        return matches;
    }

    /// <summary>Sorts <paramref name="items"/> in place while preserving registration order for equal priorities.</summary>
    /// <typeparam name="T">Phase-specific interface.</typeparam>
    /// <param name="items">Items to sort.</param>
    /// <param name="compare">Orders plugins by priority within this phase.</param>
    private static void InsertionSort<T>(T[] items, Comparison<T> compare)
    {
        for (var i = 1; i < items.Length; i++)
        {
            var current = items[i];
            var j = i - 1;
            while (j >= 0 && compare(items[j], current) > 0)
            {
                items[j + 1] = items[j];
                j--;
            }

            items[j + 1] = current;
        }
    }
}
