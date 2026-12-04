// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Plugins;

namespace NuStreamDocs.Versions.Tests;

/// <summary>Lifecycle method coverage for VersionsPlugin.</summary>
public class VersionsPluginLifecycleTests
{
    /// <summary>Name returns the registered string.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameAccessor()
    {
        VersionsPlugin plugin = new(new("1.0", "Stable"));
        await Assert.That(plugin.Name.SequenceEqual("versions"u8)).IsTrue();
    }

    /// <summary>Publishes the manifest in the latest build-finalization band.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FinalizePriority_DefaultOptions_UsesLatestBand()
    {
        VersionsPlugin plugin = new(new("1.0", "Stable"));

        await Assert.That(plugin.FinalizePriority).IsEqualTo(new(PluginBand.Latest));
    }
}
