// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Blog.Common;
using NuStreamDocs.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures reading metadata and a short excerpt from flat, dated blog posts.</summary>
[DebuggerDisplay("BlogPostScanBenchmarks: PostBytes={PostBytes}")]
[ShortRunJob]
[MemoryDiagnoser]
public class BlogPostScanBenchmarks
{
    /// <summary>Width of a post consisting of just a short header and excerpt.</summary>
    private const int BriefPost = 96;

    /// <summary>Width of a brief announcement.</summary>
    private const int SmallPost = 224;

    /// <summary>Width of an ordinary article.</summary>
    private const int Article = 8 * 1024;

    /// <summary>Width of a larger article, above the large object heap allocation threshold.</summary>
    private const int LongArticle = 128 * 1024;

    /// <summary>Number of posts in the fixture.</summary>
    private const int PostCount = 24;

    /// <summary>First publication date used to name fixture posts.</summary>
    private static readonly DateOnly FirstDay = new(2024, 1, 1);

    /// <summary>Documentation root and post directory for the fixture.</summary>
    private DirectoryPath _root;

    /// <summary>Gets or sets the size of an individual post in bytes.</summary>
    [Params(BriefPost, SmallPost, Article, LongArticle)]
    public int PostBytes { get; set; }

    /// <summary>Creates the dated posts and verifies what the scanner returns.</summary>
    /// <returns>A task that completes when the fixture is ready.</returns>
    /// <exception cref="InvalidDataException">The scanner returned unexpected fixture metadata.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Path.Combine(
            Path.GetTempPath(),
            StringCompose.Concat("smkd-bench-blog-scan-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)));
        _ = _root.Create();
        var post = new byte[PostBytes];
        post.AsSpan().Fill((byte)'a');
        "---\nTitle: Release notes\nAuthor: Docs team\nTags: Releases\n---\n\nThe latest release is ready.\n\n"u8.CopyTo(post);
        for (var i = 0; i < PostCount; i++)
        {
            var date = FirstDay.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            await File.WriteAllBytesAsync(_root.File(StringCompose.Concat(date, "-notes.md")), post, CancellationToken.None)
                .ConfigureAwait(false);
        }

        var posts = ScanPosts();
        if (posts.Length != PostCount || !posts[0].Title.AsSpan().SequenceEqual("Release notes"u8)
            || !posts[0].Excerpt.AsSpan().SequenceEqual("The latest release is ready."u8))
        {
            throw new InvalidDataException("The post scanner did not return the expected fixture metadata.");
        }
    }

    /// <summary>Removes the temporary fixture.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [GlobalCleanup]
    public void Cleanup() => Directory.Delete(_root, true);

    /// <summary>Reads the posts through the public blog scanner.</summary>
    /// <returns>The metadata and excerpts in publish-date order.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public BlogPost[] ScanPosts() => BlogPostScanner.Scan(_root, _root);
}
