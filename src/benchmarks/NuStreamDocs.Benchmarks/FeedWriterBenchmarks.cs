// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Blog.Common;
using NuStreamDocs.Common;
using NuStreamDocs.Feed;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the managed cost of writing published posts as RSS and Atom.</summary>
[DebuggerDisplay("FeedWriterBenchmarks: PostCount={PostCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class FeedWriterBenchmarks
{
    /// <summary>Small collection that fits the normal feed item cap.</summary>
    private const int SmallFeed = 8;

    /// <summary>Larger collection that exceeds the initial writer capacity.</summary>
    private const int LargeFeed = 128;

    /// <summary>Stable timestamp for equivalent XML on every run.</summary>
    private static readonly DateTimeOffset GeneratedAt = DateTimeOffset.UnixEpoch;

    /// <summary>Configuration with no item cap, so every post is written.</summary>
    private readonly FeedOptions _options = new([.. "https://example.test/docs/"u8], [.. "Docs & releases"u8], [.. "Post updates"u8], "posts", "posts", FeedFormats.Both, 0);

    /// <summary>Configured posts reused by both feed formats.</summary>
    private BlogPost[] _posts = [];

    /// <summary>Gets or sets the number of posts to serialize.</summary>
    [Params(SmallFeed, LargeFeed)]
    public int PostCount { get; set; }

    /// <summary>Creates distinct URLs, titles, and optional fields before measurement.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _posts = new BlogPost[PostCount];
        var published = DateOnly.FromDateTime(GeneratedAt.UtcDateTime);
        for (var i = 0; i < _posts.Length; i++)
        {
            var path = StringCompose.ConcatInt("posts/post-", i, ".md");
            _posts[i] = new(
                path,
                Encoding.UTF8.GetBytes(path),
                Encoding.UTF8.GetBytes(StringCompose.ConcatInt("post-", i)),
                Encoding.UTF8.GetBytes(StringCompose.ConcatInt("Release & notes ", i)),
                [],
                [.. "Changes < examples"u8],
                [.. "Docs team"u8],
                published.AddDays(i - _posts.Length),
                [[.. "release"u8]],
                [.. "Release notes."u8]);
        }
    }

    /// <summary>Writes RSS 2.0.</summary>
    /// <returns>Feed XML.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte[] Rss() => FeedWriter.WriteRss(_options, _posts, in GeneratedAt);

    /// <summary>Writes Atom 1.0.</summary>
    /// <returns>Feed XML.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte[] Atom() => FeedWriter.WriteAtom(_options, _posts, in GeneratedAt);
}
