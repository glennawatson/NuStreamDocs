// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Plugins;

namespace NuStreamDocs.Sitemap.Tests;

/// <summary>Lifecycle method coverage for NotFoundPlugin.</summary>
public class NotFoundPluginLifecycleTests
{
    /// <summary>Name returns "404".</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameAccessor()
    {
        NotFoundPlugin plugin = new();
        await Assert.That(plugin.Name.SequenceEqual("404"u8)).IsTrue();
    }

    /// <summary>The default page is registered in the normal finalization band.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FinalizePriority_DefaultPlugin_UsesNormalBand() =>
        await Assert.That(new NotFoundPlugin().FinalizePriority).IsEqualTo(PluginPriority.Normal);
}
