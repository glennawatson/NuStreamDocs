// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Checks default plugin behavior and ordering across the build barrier.</summary>
public class PluginContractTests
{
    /// <summary>Each build phase uses the associated plugin priority rather than input order or another phase's priority.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PartitionUsesThePriorityForEachPhase()
    {
        PluginPriority earlier = new(PluginBand.Earliest);
        PluginPriority later = new(PluginBand.Latest);
        var first = new PhaseProbe(earlier, later);
        var second = new PhaseProbe(later, earlier);

        var phases = PluginPhases.Partition([second, first]);

        await Assert.That(phases.Discovers[0]).IsSameReferenceAs(first);
        await Assert.That(phases.Scans[0]).IsSameReferenceAs(second);
        await Assert.That(phases.Resolves[0]).IsSameReferenceAs(first);
        await Assert.That(phases.PostResolves[0]).IsSameReferenceAs(second);
        await Assert.That(phases.Finalizes[0]).IsSameReferenceAs(first);
    }

    /// <summary>A basic provider leaves the primary sidebar visible and can return no adjacent pages.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NavigationProviderDefaultsKeepTheSidebarVisible()
    {
        FilePath path = "page.md";
        var provider = new EmptyNavigationProvider();

        await Assert.That(((INavNeighboursProvider)provider).ShouldHidePrimarySidebar(path)).IsFalse();
        await Assert.That(provider.GetNeighbours(path).PreviousPath.IsEmpty).IsTrue();
        await Assert.That(provider.GetSectionNeighbours(path).NextPath.IsEmpty).IsTrue();
    }

    /// <summary>Plugin with separate priorities for adjacent phases.</summary>
    /// <param name="forward">Priority for discovery, resolve, and finalize.</param>
    /// <param name="reverse">Priority for scan and post-resolve.</param>
    private sealed class PhaseProbe(PluginPriority forward, PluginPriority reverse) : IBuildDiscoverPlugin, IPageScanPlugin, IBuildResolvePlugin, IPagePostResolvePlugin, IBuildFinalizePlugin
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "phase-probe"u8;

        /// <inheritdoc/>
        public PluginPriority DiscoverPriority => forward;

        /// <inheritdoc/>
        public PluginPriority ScanPriority => reverse;

        /// <inheritdoc/>
        public PluginPriority ResolvePriority => forward;

        /// <inheritdoc/>
        public PluginPriority PostResolvePriority => reverse;

        /// <inheritdoc/>
        public PluginPriority FinalizePriority => forward;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ValueTask DiscoverAsync(BuildDiscoverContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        public void Scan(in PageScanContext context)
        {
            // This fixture participates only to supply an ordering bid.
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ValueTask ResolveAsync(BuildResolveContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NeedsRewrite(ReadOnlySpan<byte> html) => false;

        /// <inheritdoc/>
        public void Rewrite(in PagePostResolveContext context)
        {
            // This fixture participates only to supply an ordering bid.
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ValueTask FinalizeAsync(BuildFinalizeContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    /// <summary>Navigation provider with no registered destinations or sidebar override.</summary>
    private sealed class EmptyNavigationProvider : INavNeighboursProvider
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public NavNeighbours GetNeighbours(in FilePath relativePath) => NavNeighbours.None;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public NavNeighbours GetSectionNeighbours(in FilePath relativePath) => NavNeighbours.None;
    }
}
