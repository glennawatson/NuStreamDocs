// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Blog.Common;

namespace NuStreamDocs.Blog.Tests;

/// <summary>Coverage for BlogIndexEmitter.CreateArchiveWriter.</summary>
public class BlogIndexEmitterCoverageTests
{
    /// <summary>Publish date for the listing tests' post.</summary>
    private static readonly DateOnly PublishedDate = DateOnly.Parse("2026-12-03", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>CreateArchiveWriter returns a fresh ArrayBufferWriter.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ArchiveWriterFresh()
    {
        var writer = BlogIndexEmitter.CreateArchiveWriter();
        await Assert.That(writer).IsNotNull();
        await Assert.That(writer.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Post titles in the index are h2, the level straight under the page's h1 heading.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteIndex_PostTitles_AreH2()
    {
        var writer = BlogIndexEmitter.CreateIndexWriter();
        BlogIndexEmitter.WriteIndex(writer, "Blog"u8, [CreatePost()], "blog"u8);

        var page = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(page).Contains("<h2 class=\"md-post__title\">");
        await Assert.That(page).DoesNotContain("<h3");
    }

    /// <summary>Post titles in a tag archive are h2, the level straight under the page's h1 heading.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteTagArchive_PostTitles_AreH2()
    {
        var writer = BlogIndexEmitter.CreateArchiveWriter();
        BlogIndexEmitter.WriteTagArchive(writer, [.. "news"u8], [CreatePost()], "blog/tags"u8);

        var page = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(page).Contains("<h2 class=\"md-post__title\">");
        await Assert.That(page).DoesNotContain("<h3");
    }

    /// <summary>Empty listings show the index placeholder but do not fabricate archive cards.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyListings()
    {
        var writer = BlogIndexEmitter.CreateIndexWriter();
        BlogIndexEmitter.WriteIndex(writer, "Journal"u8, [], []);
        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).Contains("_No posts yet._");

        writer.ResetWrittenCount();
        BlogIndexEmitter.WriteTagArchive(writer, [.. "release"u8], [], []);
        var archive = Encoding.UTF8.GetString(writer.WrittenSpan);
        await Assert.That(archive).Contains("Posts tagged \"release\"");
        await Assert.That(archive).DoesNotContain("<article");
    }

    /// <summary>Titles and tag names are required before an emitter starts writing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RejectsEmptyTitleAndTag()
    {
        var writer = BlogIndexEmitter.CreateIndexWriter();
        var titleError = await Assert.That(() => BlogIndexEmitter.WriteIndex(writer, [], [], [])).Throws<ArgumentException>();
        var tagError = await Assert.That(() => BlogIndexEmitter.WriteTagArchive(writer, [], [], [])).Throws<ArgumentException>();
        await Assert.That(titleError!.ParamName).IsEqualTo("title");
        await Assert.That(tagError!.ParamName).IsEqualTo("tag");
        await Assert.That(writer.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Renders text safely, leaves absent optional values out, and formats the full supported date range.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RendersOptionalFieldsAndExtremeDates()
    {
        var writer = BlogIndexEmitter.CreateIndexWriter();
        var oldest = CreatePost() with { Published = DateOnly.MinValue, Lead = [.. "<notes>"u8] };
        var newest = CreatePost() with { Published = DateOnly.MaxValue, Lead = null!, Author = null!, Description = null!, Tags = null! };
        BlogIndexEmitter.WriteIndex(writer, "Entries"u8, [oldest, newest], []);
        var output = Encoding.UTF8.GetString(writer.WrittenSpan);

        await Assert.That(output).Contains("datetime=\"0001-01-01\"");
        await Assert.That(output).Contains("datetime=\"9999-12-31\"");
        await Assert.That(output).Contains("&lt;notes&gt;");
        await Assert.That(output).DoesNotContain("md-post__description");
    }

    /// <summary>Creates a minimal post for the listing tests.</summary>
    /// <returns>The post.</returns>
    private static BlogPost CreatePost() => new(
        "blog/posts/first.md",
        [.. "blog/posts/first/"u8],
        [.. "first"u8],
        [.. "First post"u8],
        [],
        [],
        [],
        PublishedDate,
        [[.. "news"u8]],
        []);
}
