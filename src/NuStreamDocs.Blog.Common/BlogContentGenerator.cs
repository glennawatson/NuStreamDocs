// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using NuStreamDocs.Blog.Common.Logging;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Blog.Common;

/// <summary>
/// Shared blog index/archive generator used by the built-in blog plugins.
/// Pages flow through a <see cref="SyntheticPageSink"/> rather than landing
/// on disk, so the source folder stays clean and the rendered output appears
/// directly under <c>site/</c> via the regular render pipeline.
/// </summary>
public static class BlogContentGenerator
{
    /// <summary>Initial bucket capacity for the per-tag post list.</summary>
    private const int TagBucketCapacity = 8;

    /// <summary>Initial pool rental size for the shared page writer; matches the index-page hint inside <see cref="BlogIndexEmitter"/>.</summary>
    private const int InitialPageWriterCapacity = 2 * 1024;

    /// <summary>Scans posts and registers the generated index + archive pages with <paramref name="sink"/>.</summary>
    /// <param name="logger">Logger for diagnostics.</param>
    /// <param name="options">Generation options.</param>
    /// <param name="sink">Destination synthetic-page sink the rendered pages are added to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One path-only nav entry per post, ascending Order (0 = newest); empty when there are no posts. The blog index page's own nav entry is the caller's responsibility.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask<SyntheticNavEntry[]> GenerateAsync(
        ILogger logger,
        in BlogGenerationOptions options,
        SyntheticPageSink sink,
        in CancellationToken cancellationToken) => GenerateWithSectionEntriesAsync(logger, options, sink, [], cancellationToken);

    /// <summary>Generates pages and appends post navigation to its existing section entries.</summary>
    /// <param name="logger">Logger for diagnostics.</param>
    /// <param name="options">Generation options.</param>
    /// <param name="sink">Destination for generated pages.</param>
    /// <param name="sectionEntries">Entries to place ahead of the generated post entries.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Combined navigation entries, or the section entries alone when no posts are found.</returns>
    public static ValueTask<SyntheticNavEntry[]> GenerateWithSectionEntriesAsync(
        ILogger logger,
        in BlogGenerationOptions options,
        SyntheticPageSink sink,
        SyntheticNavEntry[] sectionEntries,
        in CancellationToken cancellationToken)
    {
        options.Validate();
        try
        {
            return new(Generate(logger, options, sink, sectionEntries, cancellationToken));
        }
        catch (Exception exception)
        {
            // Generation does not yield. Keep faults and cancellation on the returned operation.
            var builder = AsyncValueTaskMethodBuilder<SyntheticNavEntry[]>.Create();
            builder.SetException(exception);
            return builder.Task;
        }
    }

    /// <summary>Scans posts and registers the generated index + archive pages.</summary>
    /// <param name="logger">Logger for diagnostics.</param>
    /// <param name="options">Generation options.</param>
    /// <param name="sink">Destination synthetic-page sink.</param>
    /// <param name="sectionEntries">Entries to place ahead of the generated post entries.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Combined navigation entries, with posts in publish-date-descending order.</returns>
    private static SyntheticNavEntry[] Generate(
        ILogger logger,
        BlogGenerationOptions options,
        SyntheticPageSink sink,
        SyntheticNavEntry[] sectionEntries,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        BlogLoggingHelper.LogDiscoveryStart(logger, options.PostsRoot.Value);
        var posts = BlogPostScanner.Scan(options.PostsRoot, options.DocsRoot);
        BlogLoggingHelper.LogDiscoveryComplete(logger, posts.Length, 0);
        if (logger.IsEnabled(LogLevel.Debug))
        {
            for (var i = 0; i < posts.Length; i++)
            {
                var post = posts[i];
                BlogLoggingHelper.LogPostDiscovered(logger, post.Slug, post.Published, post.Title);
            }
        }

        if (posts.Length is 0)
        {
            return sectionEntries;
        }

        // The scanner returns posts newest-first; carry that into the nav by handing each post an
        // ascending Order (0 = newest). The nav builder grafts these onto the matching disk page
        // nodes, replacing the default filename sort, so a date-prefixed blog section reads
        // newest-first by default. Path-only — no title — so each disk page keeps its own
        // frontmatter title.
        var navEntries = new SyntheticNavEntry[sectionEntries.Length + posts.Length];
        sectionEntries.AsSpan().CopyTo(navEntries);
        var postEntries = navEntries.AsSpan(sectionEntries.Length);
        for (var i = 0; i < posts.Length; i++)
        {
            postEntries[i] = new(posts[i].RelativePath, null, i, false);
        }

        var indexDirectory = options.IndexPath.Directory;
        var indexDirectoryRelativeUtf8 = ComputeRelativeDirectoryUtf8(options.DocsRoot, indexDirectory);
        var indexSubdir = options.DocsRoot.Relative(indexDirectory);
        var indexFileName = (UrlPath)options.IndexPath.FileName;

        // Pool-backed writer rented once and reused across every page emit. The
        // PageBuilderPool's thread-static caching means the underlying ArrayBufferWriter
        // is shared with every other plugin that uses Rent — and the cross-build warmup
        // means the first build pays the buffer allocation, subsequent builds reuse.
        // Per-page detach hands each SyntheticPage its own owned bytes via
        // WrittenSpan.ToArray, and ResetWrittenCount between pages keeps the rental
        // active for the next emit.
        using var rental = PageBuilderPool.Rent(InitialPageWriterCapacity);
        var writer = rental.Writer;
        BlogIndexEmitter.WriteIndex(writer, options.IndexTitle, posts, indexDirectoryRelativeUtf8);
        sink.Add(new(indexSubdir.UrlJoin(indexFileName), writer.WrittenSpan.ToArray()));

        if (!options.EmitArchives)
        {
            BlogLoggingHelper.LogIndexGenerated(logger, options.IndexPath.Value, 0);
            return navEntries;
        }

        var archiveDirectoryRelativeUtf8 = ComputeRelativeDirectoryUtf8(options.DocsRoot, options.ArchiveRoot);
        var archiveSubdir = options.DocsRoot.Relative(options.ArchiveRoot);
        var archiveCount = 0;
        var fallback = options.ArchiveFallbackSlug;
        foreach (var (tag, postsForTag) in GroupByTag(posts))
        {
            var safeSlugBytes = BlogSlugifier.Slugify(tag, fallback);
            var slugFileName = (UrlPath)($"{Encoding.UTF8.GetString(safeSlugBytes)}.md");
            writer.ResetWrittenCount();
            BlogIndexEmitter.WriteTagArchiveFromPosts(writer, tag, CollectionsMarshal.AsSpan(postsForTag), archiveDirectoryRelativeUtf8);
            sink.Add(new(archiveSubdir.UrlJoin(slugFileName), writer.WrittenSpan.ToArray()));
            archiveCount++;
        }

        BlogLoggingHelper.LogIndexGenerated(logger, options.IndexPath.Value, archiveCount);
        return navEntries;
    }

    /// <summary>Computes the relative directory path from <paramref name="docsRoot"/> to <paramref name="absoluteDirectory"/>, if any.</summary>
    /// <param name="docsRoot">Absolute docs root.</param>
    /// <param name="absoluteDirectory">Absolute directory path.</param>
    /// <returns>Forward-slashed UTF-8 bytes; empty when no relative segments are needed.</returns>
    private static byte[] ComputeRelativeDirectoryUtf8(in DirectoryPath docsRoot, in DirectoryPath absoluteDirectory)
    {
        if (absoluteDirectory.IsEmpty)
        {
            return [];
        }

        // BCL boundary: Path.GetRelativePath returns a string; the result is encoded to UTF-8 immediately.
        DirectoryPath relative = Path.GetRelativePath(docsRoot.Value, absoluteDirectory.Value);
        if (relative.Value is ".")
        {
            return [];
        }

        var bytes = Utf8Encoder.Encode(relative.Value);
        bytes.AsSpan().Replace((byte)'\\', (byte)'/');
        return bytes;
    }

    /// <summary>Buckets posts by tag with deterministic ordering.</summary>
    /// <param name="posts">Posts to group.</param>
    /// <returns>Tag → posts map.</returns>
    private static SortedDictionary<byte[], List<BlogPost>> GroupByTag(BlogPost[] posts)
    {
        SortedDictionary<byte[], List<BlogPost>> map = new(ByteArrayComparer.Instance);
        for (var i = 0; i < posts.Length; i++)
        {
            var post = posts[i];
            for (var t = 0; t < post.Tags.Length; t++)
            {
                var tag = post.Tags[t];
                if (!map.TryGetValue(tag, out var bucket))
                {
                    bucket = [with(TagBucketCapacity)];
                    map[tag] = bucket;
                }

                bucket.Add(post);
            }
        }

        return map;
    }
}
