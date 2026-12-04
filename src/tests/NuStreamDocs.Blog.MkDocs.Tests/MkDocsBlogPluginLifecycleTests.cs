// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Plugins;

namespace NuStreamDocs.Blog.MkDocs.Tests;

/// <summary>Lifecycle method coverage for <c>MkDocsBlogPlugin</c>.</summary>
public class MkDocsBlogPluginLifecycleTests
{
    /// <summary>DiscoverAsync runs without error against an empty blog tree.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DiscoverAsync()
    {
        using ScratchDir temp = new();
        _ = Directory.CreateDirectory(Path.Combine(temp.Root, "blog", "posts"));
        MkDocsBlogPlugin plugin = new(new("blog", [.. "Blog"u8]));
        await plugin.DiscoverAsync(new(temp.Root, "/out", [], new()), CancellationToken.None);

        await Assert.That(plugin.DiscoverPriority.Band).IsEqualTo(PluginBand.Earliest);
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-mb-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path of the scratch directory.</summary>
        public string Root { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // already gone
            }
        }
    }
}
