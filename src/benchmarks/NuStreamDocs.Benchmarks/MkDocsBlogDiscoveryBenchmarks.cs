// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Blog.MkDocs;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures MkDocs blog discovery over local Markdown posts, with or without category archives.</summary>
[DebuggerDisplay("MkDocsBlogDiscoveryBenchmarks: Posts={Posts}, EmitCategoryArchives={EmitCategoryArchives}")]
[ShortRunJob]
[MemoryDiagnoser]
public class MkDocsBlogDiscoveryBenchmarks
{
    /// <summary>Post count for a recently launched documentation blog.</summary>
    private const int SmallBlog = 12;

    /// <summary>Post count for an established documentation blog.</summary>
    private const int EstablishedBlog = 96;

    /// <summary>Explicit order of the blog section in navigation.</summary>
    private const int BlogNavOrder = 4;

    /// <summary>Maximum expected fixture source length in characters.</summary>
    private const int PostSourceCapacity = 384;

    /// <summary>Format for dated post filenames and their frontmatter.</summary>
    private const string PostDateFormat = "yyyy-MM-dd";

    /// <summary>First publication date in the fixture.</summary>
    private static readonly DateOnly FirstPublication = new(2024, 1, 1);

    /// <summary>Tags distributed across the generated posts.</summary>
    private static readonly ApiCompatString[] Categories = ["Design", "Guides", "Releases"];

    /// <summary>Root for local source documents and the build output path.</summary>
    private DirectoryPath _root;

    /// <summary>Plugin configured for the current benchmark parameters.</summary>
    private MkDocsBlogPlugin _plugin = null!;

    /// <summary>Discovery context for the current site.</summary>
    private BuildDiscoverContext _context;

    /// <summary>Gets or sets the number of local posts.</summary>
    [Params(SmallBlog, EstablishedBlog)]
    public int Posts { get; set; }

    /// <summary>Gets or sets whether discovery generates category archives.</summary>
    [Params(false, true)]
    public bool EmitCategoryArchives { get; set; }

    /// <summary>Prepares dated posts and verifies the generated index, archives, and navigation.</summary>
    /// <returns>A task that completes when the fixture is ready.</returns>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Path.Combine(Path.GetTempPath(), StringCompose.Concat("smkd-bench-mkdocs-blog-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)));
        var docs = _root / "docs";
        var postsRoot = docs / "blog" / "posts";
        _ = postsRoot.Create();
        for (var index = 0; index < Posts; index++)
        {
            var date = FirstPublication.AddDays(index).ToString(PostDateFormat, CultureInfo.InvariantCulture);
            var path = postsRoot.File(PostFileName(date, index));
            await File.WriteAllTextAsync(path, PostMarkdown(date, index, Categories[index % Categories.Length]), CancellationToken.None).ConfigureAwait(false);
        }

        _plugin = new(new MkDocsBlogOptions("blog", [.. "Project News"u8], EmitCategoryArchives, BlogNavOrder));
        _context = new(docs, _root / "site", [_plugin], new());
        await _plugin.DiscoverAsync(_context, CancellationToken.None).ConfigureAwait(false);
        VerifyGeneratedPages(docs);
        VerifyNavigation();
    }

    /// <summary>Removes the fixture's temporary directories.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [GlobalCleanup]
    public void Cleanup() => Directory.Delete(_root, true);

    /// <summary>Loads posts and registers the discovery output with a fresh build sink.</summary>
    /// <returns>Number of synthetic pages registered.</returns>
    [Benchmark]
    public async ValueTask<int> DiscoverPostsAsync()
    {
        SyntheticPageSink pages = new();
        await _plugin.DiscoverAsync(_context with { SyntheticPages = pages }, CancellationToken.None).ConfigureAwait(false);
        return pages.Count;
    }

    /// <summary>Names the Markdown source file for a dated post.</summary>
    /// <param name="date">ISO publication date.</param>
    /// <param name="index">Unique post number.</param>
    /// <returns>Post filename.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FilePath PostFileName(ApiCompatString date, int index) =>
        StringCompose.ConcatInt(StringCompose.Concat(date, "-update-"), index, ".md");

    /// <summary>Builds a Markdown post with frontmatter and an index excerpt.</summary>
    /// <param name="date">ISO publication date.</param>
    /// <param name="index">Unique post number.</param>
    /// <param name="category">Category to assign to the post.</param>
    /// <returns>Markdown source for the post.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ApiCompatString PostMarkdown(ApiCompatString date, int index, ApiCompatString category) =>
        new StringBuilder(PostSourceCapacity)
            .Append("---\nTitle: Project update ").Append(index.ToString(CultureInfo.InvariantCulture))
            .Append("\nAuthor: Documentation Team\nTags: ").Append(category.Value)
            .Append("\nPublished: ").Append(date.Value)
            .Append("\n---\n\nThis update explains the latest changes to the project.\n\n")
            .Append("Read the migration guide before updating the example configuration.\n")
            .ToString();

    /// <summary>Gets the Markdown bytes registered under a synthetic path.</summary>
    /// <param name="pages">Pages registered in discovery.</param>
    /// <param name="path">Site-relative Markdown path.</param>
    /// <returns>The registered page, or an empty span if absent.</returns>
    private static ReadOnlySpan<byte> FindPage(SyntheticPage[] pages, FilePath path)
    {
        for (var index = 0; index < pages.Length; index++)
        {
            if (pages[index].RelativePath == path)
            {
                return pages[index].MarkdownBytes;
            }
        }

        return [];
    }

    /// <summary>Confirms discovery generates the index and optional archives in memory only.</summary>
    /// <param name="docs">Documentation source directory.</param>
    /// <exception cref="InvalidDataException">Discovery did not generate the configured pages.</exception>
    private void VerifyGeneratedPages(DirectoryPath docs)
    {
        var pages = _context.SyntheticPages.Snapshot();
        var index = FindPage(pages, "blog/index.md");
        var archive = FindPage(pages, "blog/category/design.md");
        if (pages.Length != (EmitCategoryArchives ? Categories.Length + 1 : 1)
            || index.IndexOf("# Project News"u8) < 0 || index.IndexOf("This update explains"u8) < 0
            || EmitCategoryArchives != (archive.IndexOf("# Posts tagged \"Design\""u8) >= 0)
            || (docs / "blog").File("index.md").Exists() || (docs / "blog" / "category").Exists())
        {
            throw new InvalidDataException("The MkDocs blog fixture did not generate its in-memory index and configured archives.");
        }
    }

    /// <summary>Confirms navigation anchors the blog index and lists the newest post first.</summary>
    /// <exception cref="InvalidDataException">The navigation did not contain the blog index and posts in order.</exception>
    private void VerifyNavigation()
    {
        var nav = _plugin.SyntheticNavEntries;
        var latestDate = FirstPublication.AddDays(Posts - 1).ToString(PostDateFormat, CultureInfo.InvariantCulture);
        var latest = PostFileName(latestDate, Posts - 1);
        if (nav.Count != Posts + 1 || nav[0].Order is not BlogNavOrder || nav[1].Order is not 0
            || !nav[0].Title.AsSpan().SequenceEqual("Project News"u8)
            || !nav[1].RelativePath.AsSpan().EndsWith(latest.AsSpan(), StringComparison.Ordinal))
        {
            throw new InvalidDataException("The MkDocs blog fixture did not publish the index and newest post in its navigation.");
        }
    }
}
