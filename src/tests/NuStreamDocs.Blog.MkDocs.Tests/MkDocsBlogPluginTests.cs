// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Blog.MkDocs.Tests;

/// <summary>End-to-end tests for <c>MkDocsBlogPlugin</c>.</summary>
public class MkDocsBlogPluginTests
{
    /// <summary>Directory containing source posts within the blog.</summary>
    private const string PostsDirectory = "posts";

    /// <summary>Discovery preserves date order and publishes category archives only when enabled.</summary>
    /// <param name="cancellationToken">Cancellation for post creation and discovery.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task DiscoverAsync_GeneratedPosts_KeepDateOrderAndArchivePolicy(CancellationToken cancellationToken)
    {
        const int Samples = 48;
        const int MaximumDayOffset = 365;
        const int PublicationYear = 2024;
        const int IndexAndArchiveCount = 2;
        const string Blog = "news";
        const string OlderFile = "2025-01-01-a-older.md";
        const string NewerFile = "2023-01-01-z-newer.md";
        const string OlderTitle = "Older report";
        const string IndexPath = $"{Blog}/index.md";
        var words = Gen.String[Gen.Char['a', 'z'], 1, 16];
        await Gen.Select(words, Gen.Int[1, MaximumDayOffset], Gen.Bool).SampleAsync(
            async (word, dayOffset, archives) =>
            {
                var root = new DirectoryPath(Path.Combine(Path.GetTempPath(), $"nd-mkblog-model-{Guid.NewGuid():N}")).Create();
                try
                {
                    var posts = (root / Blog / PostsDirectory).Create();
                    var firstDay = new DateOnly(PublicationYear, 1, 1);
                    var olderDate = firstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var newerDate = firstDay.AddDays(dayOffset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var newerTitle = $"Édition {word}";
                    await WritePostAsync(posts.File(OlderFile), OlderTitle, olderDate, cancellationToken);
                    await WritePostAsync(posts.File(NewerFile), newerTitle, newerDate, cancellationToken);
                    var plugin = new MkDocsBlogPlugin(new(Blog, "Project news"u8.ToArray(), archives, dayOffset));
                    var sink = new SyntheticPageSink();

                    await plugin.DiscoverAsync(new(root, root, [], sink), cancellationToken);

                    var pages = sink.Snapshot();
                    await Assert.That(pages.Length).IsEqualTo(archives ? IndexAndArchiveCount : 1);
                    var index = await ReadSinglePageAsync(pages, IndexPath);
                    await AssertPostOrderAsync(index, newerTitle, OlderTitle);
                    if (archives)
                    {
                        var archive = await ReadSinglePageAsync(pages, $"{Blog}/category/guides.md");
                        await Assert.That(archive).Contains("# Posts tagged \"Guides\"");
                        await AssertPostOrderAsync(archive, newerTitle, OlderTitle);
                    }

                    var navigation = plugin.SyntheticNavEntries;
                    var paths = new string[navigation.Count];
                    for (var i = 0; i < paths.Length; i++)
                    {
                        paths[i] = navigation[i].RelativePath.Value;
                    }

                    await Assert.That(string.Join(',', paths)).IsEqualTo($"{IndexPath},{Blog}/{PostsDirectory}/{NewerFile},{Blog}/{PostsDirectory}/{OlderFile}");
                    await Assert.That(navigation[0].Order).IsEqualTo(dayOffset);
                    await Assert.That((root / Blog).File("index.md").Exists()).IsFalse();
                }
                finally
                {
                    root.DeleteRecursive(true);
                }
            },
            iter: Samples);
    }

    /// <summary>The mkdocs variant pulls posts from <c>{blog}/posts/</c> and emits archives under <c>{blog}/category/</c>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task UsesPostsAndCategoryDirectories()
    {
        var docsRoot = Path.Combine(
            Path.GetTempPath(),
            $"smd-mkblog-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        var blogRoot = Path.Combine(docsRoot, "blog");
        var postsRoot = Path.Combine(blogRoot, PostsDirectory);
        _ = Directory.CreateDirectory(postsRoot);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(postsRoot, "2024-01-15-launch.md"),
                "---\nTitle: Launch\nAuthor: Team\nTags: Release\nPublished: 2024-01-15\n---\nLaunch announcement.");

            MkDocsBlogPlugin plugin = new(new("blog", [.. "Blog"u8]));
            SyntheticPageSink sink = new();
            BuildDiscoverContext ctx = new(docsRoot, "/out", [], sink);
            await plugin.DiscoverAsync(ctx, CancellationToken.None);

            // Source folder must remain untouched.
            await Assert.That(File.Exists(Path.Combine(blogRoot, "index.md"))).IsFalse();
            await Assert.That(Directory.Exists(Path.Combine(blogRoot, "category"))).IsFalse();

            var pages = sink.Snapshot();
            var index = await ReadSinglePageAsync(pages, "blog/index.md");
            await Assert.That(index.Contains("Launch", StringComparison.Ordinal)).IsTrue();

            var archive = await ReadSinglePageAsync(pages, "blog/category/release.md");
            await Assert.That(archive.Contains("Launch", StringComparison.Ordinal)).IsTrue();
        }
        finally
        {
            Directory.Delete(docsRoot, true);
        }
    }

    /// <summary><c>DiscoverAsync</c> publishes the blog index's nav metadata (path, title, order) so the nav plugin can title/order the section.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PublishesBlogIndexNavEntry()
    {
        const int ExpectedOrder = 5;
        var docsRoot = Path.Combine(
            Path.GetTempPath(),
            $"smd-mkblognav-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
        _ = Directory.CreateDirectory(Path.Combine(docsRoot, "blog", PostsDirectory));

        try
        {
            MkDocsBlogPlugin plugin = new(new("blog", [.. "News"u8], false, ExpectedOrder));
            BuildDiscoverContext ctx = new(docsRoot, "/out", [], new());
            await plugin.DiscoverAsync(ctx, CancellationToken.None);

            await Assert.That(plugin.SyntheticNavEntries.Count).IsEqualTo(1);
            var entry = plugin.SyntheticNavEntries[0];
            await Assert.That(entry.RelativePath.Value).IsEqualTo("blog/index.md");
            await Assert.That(Encoding.UTF8.GetString(entry.Title!)).IsEqualTo("News");
            await Assert.That(entry.Order).IsEqualTo(ExpectedOrder);
            await Assert.That(entry.Hidden).IsFalse();
        }
        finally
        {
            Directory.Delete(docsRoot, true);
        }
    }

    /// <summary>Reads the unique synthetic page with the requested path.</summary>
    /// <param name="pages">Generated pages.</param>
    /// <param name="relativePath">Requested source-relative path.</param>
    /// <returns>The page's markdown text.</returns>
    private static async Task<string> ReadSinglePageAsync(SyntheticPage[] pages, string relativePath)
    {
        var match = default(SyntheticPage);
        var count = 0;
        for (var i = 0; i < pages.Length; i++)
        {
            if (!string.Equals(pages[i].RelativePath.Value, relativePath, StringComparison.Ordinal))
            {
                continue;
            }

            match = pages[i];
            count++;
        }

        await Assert.That(count).IsEqualTo(1);
        return Encoding.UTF8.GetString(match.MarkdownBytes);
    }

    /// <summary>Creates a dated source post in a shared category.</summary>
    /// <param name="file">Source file.</param>
    /// <param name="title">Displayed label.</param>
    /// <param name="date">ISO publication date.</param>
    /// <param name="cancellationToken">Cancellation for the write.</param>
    /// <returns>The file write.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task WritePostAsync(FilePath file, string title, string date, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(file, $"---\nTitle: {title}\nTags: Guides\nPublished: {date}\n---\nSummary for {title}.\n", cancellationToken);

    /// <summary>Confirms both distinct titles occur in newest-first order.</summary>
    /// <param name="page">Generated Markdown.</param>
    /// <param name="newer">Newer post title.</param>
    /// <param name="older">Older post title.</param>
    /// <returns>The asynchronous assertions.</returns>
    private static async Task AssertPostOrderAsync(string page, string newer, string older)
    {
        var first = page.IndexOf(newer, StringComparison.Ordinal);
        await Assert.That(first).IsGreaterThanOrEqualTo(0);
        await Assert.That(page.IndexOf(older, StringComparison.Ordinal)).IsGreaterThan(first);
    }
}
