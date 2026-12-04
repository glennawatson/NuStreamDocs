// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Blog.Tests;

/// <summary>Lifecycle method coverage for <c>WyamBlogPlugin</c>.</summary>
public class WyamBlogPluginLifecycleTests
{
    /// <summary>Directory containing the generated post fixtures.</summary>
    private const string PostsDirectory = "posts";

    /// <summary>Synthetic page anchoring the blog section.</summary>
    private const string SectionPath = $"{PostsDirectory}/index.md";

    /// <summary>DiscoverAsync runs without error against an empty posts directory.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DiscoverAsync()
    {
        using ScratchDir temp = new();
        _ = Directory.CreateDirectory(Path.Combine(temp.Root, PostsDirectory));
        WyamBlogPlugin plugin = new(new(PostsDirectory, [.. "Blog"u8]));
        await plugin.DiscoverAsync(new(temp.Root, "/out", [], new()), CancellationToken.None);

        await Assert.That(plugin.DiscoverPriority.Band).IsEqualTo(PluginBand.Earliest);
    }

    /// <summary>Each discovery publishes only its own posts and leaves the prior navigation intact.</summary>
    /// <param name="cancellationToken">Cancels the fixture writes and discovery.</param>
    /// <returns>Generated discovery checks.</returns>
    [Test]
    public Task RediscoveryReplacesPostsButKeepsSection(CancellationToken cancellationToken)
    {
        const int MaximumPosts = 12;
        const int Samples = 24;
        return Gen.Select(Gen.Int[1, MaximumPosts], Gen.Bool).SampleAsync(
            (postCount, emitArchives) => CheckRediscoveryAsync(postCount, emitArchives, cancellationToken),
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>Verifies populated and empty discovery results from a single plugin instance.</summary>
    /// <param name="postCount">Number of dated posts written before the first discovery.</param>
    /// <param name="emitArchives">Whether the tag archive should be emitted.</param>
    /// <param name="cancellationToken">Cancels writes and discovery.</param>
    /// <returns>True when both results match the filesystem model.</returns>
    private static async Task<bool> CheckRediscoveryAsync(int postCount, bool emitArchives, CancellationToken cancellationToken)
    {
        const string FallbackArchivePath = $"{PostsDirectory}/tags/tag.md";
        const int FirstYear = 2024;
        using ScratchDir temp = new();
        var posts = Directory.CreateDirectory(Path.Combine(temp.Root, PostsDirectory));
        var names = new string[postCount];
        var firstDate = new DateOnly(FirstYear, 1, 1);
        for (var i = 0; i < postCount; i++)
        {
            var date = firstDate.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            names[i] = $"{date}-post.md";
            await File.WriteAllTextAsync(Path.Combine(posts.FullName, names[i]), "---\nTags: ☀\n---\n\nPost body.\n", cancellationToken);
        }

        WyamBlogPlugin plugin = new(new(PostsDirectory, [.. "Blog"u8], emitArchives));
        SyntheticPageSink pages = new();
        BuildDiscoverContext context = new(temp.Root, "/out", [], pages);
        await plugin.DiscoverAsync(context, cancellationToken);
        var previousNavigation = plugin.SyntheticNavEntries;
        var hasArchive = Array.Exists(pages.Snapshot(), static page => page.RelativePath.Value == FallbackArchivePath);
        if (hasArchive != emitArchives || !MatchesDatedNavigation(previousNavigation, names))
        {
            return false;
        }

        for (var i = 0; i < names.Length; i++)
        {
            File.Delete(Path.Combine(posts.FullName, names[i]));
        }

        SyntheticPageSink emptyPages = new();
        await plugin.DiscoverAsync(context with { SyntheticPages = emptyPages }, cancellationToken);
        return emptyPages.Count is 0
            && plugin.SyntheticNavEntries.Count is 1
            && plugin.SyntheticNavEntries[0].RelativePath.Value == SectionPath
            && MatchesDatedNavigation(previousNavigation, names);
    }

    /// <summary>Checks that path-only post entries follow the section in descending date order.</summary>
    /// <param name="navigation">The plugin's navigation snapshot.</param>
    /// <param name="names">Original filenames in ascending date order.</param>
    /// <returns>True when the section and all post paths are in order.</returns>
    private static bool MatchesDatedNavigation(IReadOnlyList<SyntheticNavEntry> navigation, string[] names)
    {
        if (navigation.Count != names.Length + 1 || navigation[0].RelativePath.Value != SectionPath)
        {
            return false;
        }

        for (var i = 0; i < names.Length; i++)
        {
            var post = navigation[i + 1];
            if (post.RelativePath.Value != $"{PostsDirectory}/{names[names.Length - i - 1]}" || post.Order != i || post.Title is not null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-wb-{Guid.NewGuid():N}");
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
