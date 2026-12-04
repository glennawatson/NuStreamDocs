// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Xml;
using NuStreamDocs.Blog.Common;

namespace NuStreamDocs.Feed.Tests;

/// <summary>Behavior tests for <c>FeedWriter</c>.</summary>
public class FeedWriterTests
{
    /// <summary>Year in the sample post publication dates.</summary>
    private const int PublicationYear = 2024;

    /// <summary>Month of the launch post.</summary>
    private const int LaunchMonth = 6;

    /// <summary>Month of the update post.</summary>
    private const int UpdateMonth = 5;

    /// <summary>The UpdateTitle fixture value.</summary>
    private const string UpdateTitle = "Update";

    /// <summary>Gets the UpdateTitle fixture value.</summary>
    private static ReadOnlySpan<byte> UpdateTitleBytes => "Update"u8;

    /// <summary>Gets the deterministic feed generation timestamp.</summary>
    private static DateTimeOffset GenerationTime => new(2024, 6, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Gets the launch post's publication date.</summary>
    private static DateOnly LaunchDate => new(PublicationYear, LaunchMonth, 1);

    /// <summary>Gets the update post's publication date.</summary>
    private static DateOnly UpdateDate => new(PublicationYear, UpdateMonth, 1);

    /// <summary>The RSS document validates as XML and lists every supplied post.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RssDocumentIncludesEveryPost()
    {
        const int ExpectedItemCount = 2;
        var options = BuildOptions();
        var posts = BuildPosts();
        var bytes = FeedWriter.WriteRss(options, posts, GenerationTime);
        var xml = Encoding.UTF8.GetString(bytes);
        XmlDocument doc = new();
        doc.LoadXml(xml);

        var titles = doc.SelectNodes("//item/title")!;
        await Assert.That(titles.Count).IsEqualTo(ExpectedItemCount);
        await Assert.That(xml.Contains("Launch", StringComparison.Ordinal)).IsTrue();
        await Assert.That(xml.Contains(UpdateTitle, StringComparison.Ordinal)).IsTrue();
        await Assert.That(xml.Contains("https://example.com/blog/2024-06-01-launch.html", StringComparison.Ordinal))
            .IsTrue();
    }

    /// <summary>The Atom document carries the configured feed metadata and entry count.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AtomDocumentHasFeedMetadata()
    {
        var options = BuildOptions();
        var posts = BuildPosts();
        var bytes = FeedWriter.WriteAtom(options, posts, GenerationTime);
        var xml = Encoding.UTF8.GetString(bytes);

        await Assert.That(xml.Contains("<feed", StringComparison.Ordinal)).IsTrue();
        await Assert.That(xml.Contains("Test Feed", StringComparison.Ordinal)).IsTrue();
        await Assert.That(xml.Contains("<entry>", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>RSS writes UTC timestamps while Atom retains the offset and fractional seconds.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GenerationDatesUseFeedSpecificFormats()
    {
        const int offsetHours = 2;
        var generated = GenerationTime.ToOffset(TimeSpan.FromHours(offsetHours)).AddTicks(1);
        var options = BuildOptions();
        var rss = Encoding.UTF8.GetString(FeedWriter.WriteRss(options, [], in generated));
        var atom = Encoding.UTF8.GetString(FeedWriter.WriteAtom(options, [], in generated));

        await Assert.That(rss).Contains("<lastBuildDate>Sat, 01 Jun 2024 00:00:00 GMT</lastBuildDate>");
        await Assert.That(atom).Contains("<updated>2024-06-01T02:00:00.0000001+02:00</updated>");
    }

    /// <summary>Subsequent writes do not change XML arrays previously returned by the writer.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReturnedFeedBytesOutliveWriterReuse()
    {
        var options = BuildOptions();
        var posts = BuildPosts();
        var rss = FeedWriter.WriteRss(options, posts, GenerationTime);
        byte[] rssBefore = [.. rss];
        var atom = FeedWriter.WriteAtom(options, posts, GenerationTime);
        byte[] atomBefore = [.. atom];

        _ = FeedWriter.WriteAtom(options, [], GenerationTime);
        _ = FeedWriter.WriteRss(options, [], GenerationTime);

        await Assert.That(rss.AsSpan().SequenceEqual(rssBefore)).IsTrue();
        await Assert.That(atom.AsSpan().SequenceEqual(atomBefore)).IsTrue();
    }

    /// <summary>The MaxItems cap clips the entry list.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MaxItemsCapsItemCount()
    {
        var options = BuildOptions() with { MaxItems = 1 };
        var posts = BuildPosts();
        var bytes = FeedWriter.WriteRss(options, posts, GenerationTime);
        var xml = Encoding.UTF8.GetString(bytes);
        XmlDocument doc = new();
        doc.LoadXml(xml);

        var items = doc.SelectNodes("//item")!;
        await Assert.That(items.Count).IsEqualTo(1);
    }

    /// <summary>Post URLs retain UTF-8 names and convert Markdown extensions without changing existing HTML paths.</summary>
    /// <param name="path">Relative path supplied to the writer.</param>
    /// <param name="expected">Expected suffix of the public URL.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("blog/café.MD", "blog/café.html")]
    [Arguments("blog/日本語.html", "blog/日本語.html")]
    public async Task PostLinks_PreserveUtf8Paths(string path, string expected)
    {
        var options = BuildOptions();
        var posts = BuildPosts();
        BlogPost[] selected = [posts[0] with { RelativePath = path, Author = [], Excerpt = [] }];
        var rss = Encoding.UTF8.GetString(FeedWriter.WriteRss(options, selected, GenerationTime));
        var atom = Encoding.UTF8.GetString(FeedWriter.WriteAtom(options, selected, GenerationTime));

        await Assert.That(rss).Contains($"<link>https://example.com/{expected}</link>");
        await Assert.That(atom).Contains($"<link href=\"https://example.com/{expected}\" />");
        await Assert.That(rss).DoesNotContain("<author>");
        await Assert.That(atom).DoesNotContain("<author>");
        await Assert.That(atom).DoesNotContain("<summary>");
    }

    /// <summary>A long URL and the following short URL do not include truncated or stale bytes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostUrlsCanReuseSpaceAfterLongPath()
    {
        const int longPathLength = 4096;
        var name = new string('名', longPathLength);
        var options = BuildOptions();
        var posts = BuildPosts();
        posts[0] = posts[0] with { RelativePath = $"blog/{name}.md" };
        posts[1] = posts[1] with { RelativePath = "blog/short.md" };
        var rss = Encoding.UTF8.GetString(FeedWriter.WriteRss(options, posts, GenerationTime));
        var atom = Encoding.UTF8.GetString(FeedWriter.WriteAtom(options, posts, GenerationTime));

        await Assert.That(rss).Contains($"<link>https://example.com/blog/{name}.html</link>");
        await Assert.That(atom).Contains($"<link href=\"https://example.com/blog/{name}.html\" />");
        await Assert.That(rss).Contains("<link>https://example.com/blog/short.html</link>");
        await Assert.That(atom).Contains("<link href=\"https://example.com/blog/short.html\" />");
    }

    /// <summary>Builds standard test options.</summary>
    /// <returns>Options.</returns>
    private static FeedOptions BuildOptions() =>
        new([.. "https://example.com"u8], [.. "Test Feed"u8], [.. "A test feed"u8], "blog");

    /// <summary>Builds two posts for the writer to consume.</summary>
    /// <returns>Posts list.</returns>
    private static BlogPost[] BuildPosts() =>
    [
        new(
            "blog/2024-06-01-launch.md",
            [.. "blog/2024-06-01-launch.html"u8],
            [.. "launch"u8],
            [.. "Launch"u8],
            [],
            [],
            [.. "Author A"u8],
            LaunchDate,
            [[.. "Release"u8]],
            [.. "Launch announcement."u8]),
        new(
            "blog/2024-05-01-update.md",
            [.. "blog/2024-05-01-update.html"u8],
            [.. "update"u8],
            [.. UpdateTitleBytes],
            [],
            [],
            [.. "Author B"u8],
            UpdateDate,
            [[.. UpdateTitleBytes]],
            [.. "Update announcement."u8])
    ];
}
