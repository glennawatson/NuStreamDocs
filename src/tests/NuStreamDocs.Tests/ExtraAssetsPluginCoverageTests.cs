// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Plugins.ExtraAssets;

namespace NuStreamDocs.Tests;

/// <summary>Coverage for the ExtraAssetsPlugin name accessor.</summary>
public class ExtraAssetsPluginCoverageTests
{
    /// <summary>Extra assets use the default configuration order.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ConfigurePriorityUsesNormalBand()
    {
        ExtraAssetsPlugin plugin = new();
        await Assert.That(plugin.ConfigurePriority).IsEqualTo(NuStreamDocs.Plugins.PluginPriority.Normal);
    }

    /// <summary>An empty file path cannot define a source.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task FileSourceRejectsAnEmptyPath() =>
        await Assert.That(static () => ExtraAssetSource.File(default)).Throws<ArgumentException>();

    /// <summary>Name returns "extra-assets".</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameAccessor()
    {
        ExtraAssetsPlugin plugin = new();
        await Assert.That(plugin.Name.SequenceEqual("extra-assets"u8)).IsTrue();
    }
}
