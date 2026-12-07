// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Checks default plugin behavior and ordering across the build barrier.</summary>
public class PluginContractTests
{
    /// <summary>Each build-wide phase receives the configured roots and every plugin in registration order, regardless of its execution priority.</summary>
    /// <param name="cancellationToken">Test cancellation.</param>
    /// <returns>The asynchronous builds and assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task BuildAsync_PhaseContextsPreserveRootsAndRegistrations(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[-8, 8].Array[1, 5], Gen.Bool).SampleAsync(
            async (priorities, directoryUrls) =>
            {
                using var fixture = TempBuildFixture.Create();
                var registrations = new IPlugin[priorities.Length + 1];
                registrations[0] = new MarkerAppendPlugin([], PluginPriority.Normal);
                var probes = new PhaseProbe[priorities.Length];
                for (var i = 0; i < priorities.Length; i++)
                {
                    probes[i] = new(new(PluginBand.Normal, priorities[i]), PluginPriority.Normal);
                    registrations[i + 1] = probes[i];
                }

                var builder = new DocBuilder().WithInput(fixture.Input).WithOutput(fixture.Output)
                    .UseDirectoryUrls(directoryUrls).UseRocketLoaderOptOut(false).UsePlugins(registrations);
                _ = await builder.BuildAsync(cancellationToken);

                foreach (var probe in probes)
                {
                    await Assert.That(probe.Discovery.InputRoot.Value).IsEqualTo(fixture.Input);
                    await Assert.That(probe.Discovery.OutputRoot.Value).IsEqualTo(fixture.Output);
                    await Assert.That(probe.Discovery.UseDirectoryUrls).IsEqualTo(directoryUrls);
                    await Assert.That(probe.Resolution.OutputRoot.Value).IsEqualTo(fixture.Output);
                    await Assert.That(probe.Finalization.OutputRoot.Value).IsEqualTo(fixture.Output);
                    await Assert.That(probe.Discovery.Plugins.AsSpan().SequenceEqual<IPlugin>(registrations, ReferenceEqualityComparer.Instance)).IsTrue();
                    await Assert.That(probe.Resolution.Plugins.AsSpan().SequenceEqual<IPlugin>(registrations, ReferenceEqualityComparer.Instance)).IsTrue();
                    await Assert.That(probe.Finalization.Plugins.AsSpan().SequenceEqual<IPlugin>(registrations, ReferenceEqualityComparer.Instance)).IsTrue();
                }
            },
            seed: "0000007mYRGG",
            iter: 32,
            threads: 1);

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
        /// <summary>Gets the context received during discovery.</summary>
        public BuildDiscoverContext Discovery { get; private set; }

        /// <summary>Gets the context received during resolution.</summary>
        public BuildResolveContext Resolution { get; private set; }

        /// <summary>Gets the context received during finalization.</summary>
        public BuildFinalizeContext Finalization { get; private set; }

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
        public ValueTask DiscoverAsync(BuildDiscoverContext context, CancellationToken cancellationToken)
        {
            Discovery = context;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public void Scan(in PageScanContext context)
        {
            // This fixture participates only to supply an ordering bid.
        }

        /// <inheritdoc/>
        public ValueTask ResolveAsync(BuildResolveContext context, CancellationToken cancellationToken)
        {
            Resolution = context;
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NeedsRewrite(ReadOnlySpan<byte> html) => false;

        /// <inheritdoc/>
        public void Rewrite(in PagePostResolveContext context)
        {
            // This fixture participates only to supply an ordering bid.
        }

        /// <inheritdoc/>
        public ValueTask FinalizeAsync(BuildFinalizeContext context, CancellationToken cancellationToken)
        {
            Finalization = context;
            return ValueTask.CompletedTask;
        }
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
