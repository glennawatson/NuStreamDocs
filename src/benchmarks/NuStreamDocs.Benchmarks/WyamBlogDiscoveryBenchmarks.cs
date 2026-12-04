// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Blog;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures discovery of a flat Wyam blog, with or without tag archives.</summary>
[DebuggerDisplay("WyamBlogDiscoveryBenchmarks: Posts={Posts}, EmitTagArchives={EmitTagArchives}")]
[ShortRunJob]
[MemoryDiagnoser]
public class WyamBlogDiscoveryBenchmarks
{
    /// <summary>Number of posts in a small blog.</summary>
    private const int SmallBlog = 12;

    /// <summary>Number of posts in an established blog.</summary>
    private const int EstablishedBlog = 96;

    /// <summary>One index and one archive are generated when archives are enabled.</summary>
    private const int IndexAndArchivePages = 2;

    /// <summary>First publication date in the fixture.</summary>
    private static readonly DateOnly FirstPublication = new(2024, 1, 1);

    /// <summary>Root of the fixture.</summary>
    private DirectoryPath _root;

    /// <summary>Plugin configured for the current case.</summary>
    private WyamBlogPlugin _plugin = null!;

    /// <summary>Discovery context whose synthetic sink is replaced on each call.</summary>
    private BuildDiscoverContext _context;

    /// <summary>Gets or sets the number of posts.</summary>
    [Params(SmallBlog, EstablishedBlog)]
    public int Posts { get; set; }

    /// <summary>Gets or sets whether tag archives are emitted.</summary>
    [Params(false, true)]
    public bool EmitTagArchives { get; set; }

    /// <summary>Prepares dated posts and verifies discovery output before measuring.</summary>
    /// <returns>A task that completes when the fixture is ready.</returns>
    /// <exception cref="InvalidDataException">Discovery did not generate the expected pages and navigation.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Path.Combine(
            Path.GetTempPath(),
            StringCompose.Concat("smkd-bench-wyam-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)));
        var docs = _root / "docs";
        var postsRoot = docs / "announcements";
        _ = postsRoot.Create();
        var latest = default(FilePath);
        for (var index = 0; index < Posts; index++)
        {
            var date = FirstPublication.AddDays(index).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            latest = StringCompose.Concat(date, "-update.md");
            await File.WriteAllTextAsync(
                postsRoot.File(latest),
                "---\nTitle: \"Project update\"\nAuthor: Documentation Team\nTags: Releases\n---\n\nRead the release notes.\n",
                CancellationToken.None).ConfigureAwait(false);
        }

        _plugin = new(new WyamBlogOptions("announcements", [.. "Project News"u8], EmitTagArchives));
        _context = new(docs, _root / "site", [_plugin], new());
        var pageCount = await DiscoverPostsAsync().ConfigureAwait(false);
        var navigation = _plugin.SyntheticNavEntries;
        if (pageCount != (EmitTagArchives ? IndexAndArchivePages : 1) || navigation.Count != Posts + 1
            || !navigation[0].Title.AsSpan().SequenceEqual("Project News"u8)
            || !navigation[1].RelativePath.AsSpan().EndsWith(latest.AsSpan(), StringComparison.Ordinal)
            || postsRoot.File("index.md").Exists())
        {
            throw new InvalidDataException("Wyam discovery did not generate the expected pages and newest-first navigation.");
        }
    }

    /// <summary>Removes the temporary fixture.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [GlobalCleanup]
    public void Cleanup() => Directory.Delete(_root, true);

    /// <summary>Discovers posts and registers generated pages in a fresh sink.</summary>
    /// <returns>Number of synthetic pages generated.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public async ValueTask<int> DiscoverPostsAsync()
    {
        SyntheticPageSink pages = new();
        await _plugin.DiscoverAsync(_context with { SyntheticPages = pages }, CancellationToken.None).ConfigureAwait(false);
        return pages.Count;
    }
}
