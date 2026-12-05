// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using NuStreamDocs.Caching;
using NuStreamDocs.Common;
using NuStreamDocs.Logging;
using NuStreamDocs.Markdown.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Building;

/// <summary>Static helper for processing individual pages through the build pipeline.</summary>
internal static class BuildPipelinePageProcessor
{
    /// <summary>Initial-capacity multiplier for preprocessor scratch buffers — pages typically grow only modestly through rewrites.</summary>
    private const int PreprocessorScratchMultiplier = 2;

    /// <summary>Initial read capacity when the cached output does not report its length.</summary>
    private const int StreamingCachedHtmlCapacity = 512;

    /// <summary>
    /// Renders one page or short-circuits via the manifest. When the build needs cross-page
    /// resolution, transfers the rendered rental to the buffered queue instead of writing
    /// immediately.
    /// </summary>
    /// <param name="item">Page work item.</param>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="outputPath">Destination reserved during discovery.</param>
    /// <param name="dispatch">Bundle of per-page shared state (phases, previous manifest, timing, buffered queue).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The manifest entry, whether the cache hit, and whether the rental was transferred. Await this value once.</returns>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    internal static async ValueTask<(ManifestEntry Entry, bool CacheHit, bool DidBuffer)> ProcessOnePageAsync(
        PageWorkItem item,
        DirectoryPath outputRoot,
        FilePath outputPath,
        PerPageDispatch dispatch,
        CancellationToken cancellationToken)
    {
        // Synthetic pages skip the file-read entirely — bytes already live in process memory,
        // there's nothing to pool or release. Disk pages take the RandomAccess + ArrayPool
        // path: File.ReadAllBytesAsync allocates a fresh byte[] per page (158 MB on a 13.8K-page
        // corpus) and FileStream's BufferedFileStreamStrategy chain layers on more allocations.
        if (item.InMemorySource is { } memorySource)
        {
            return await ProcessSourceAsync(
                item,
                memorySource.AsMemory(),
                outputRoot,
                outputPath,
                dispatch,
                cancellationToken).ConfigureAwait(false);
        }

        using var sourceHandle = File.OpenHandle(
            item.AbsolutePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var sourceLength = (int)RandomAccess.GetLength(sourceHandle);
        var sourceBuffer = ArrayPool<byte>.Shared.Rent(sourceLength);
        try
        {
            var source = sourceBuffer.AsMemory(0, sourceLength);
            var firstRead = await RandomAccess.ReadAsync(sourceHandle, source, 0, cancellationToken)
                .ConfigureAwait(false);
            var read = await CompleteSourceReadAsync(sourceHandle, source, firstRead, cancellationToken).ConfigureAwait(false);

            return await ProcessSourceAsync(
                item,
                source[..read],
                outputRoot,
                outputPath,
                dispatch,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(sourceBuffer);
        }
    }

    /// <summary>Finishes a partial page read or returns the first read length if it was conclusive.</summary>
    /// <param name="handle">Open source file.</param>
    /// <param name="destination">Buffer receiving the page bytes.</param>
    /// <param name="bytesRead">Length already read into the start of the buffer.</param>
    /// <param name="cancellationToken">Cancellation for remaining reads.</param>
    /// <returns>Total bytes present, which can be less than the length reported before the read.</returns>
    internal static ValueTask<int> CompleteSourceReadAsync(
        SafeFileHandle handle,
        Memory<byte> destination,
        int bytesRead,
        CancellationToken cancellationToken) =>
        bytesRead > 0 && bytesRead < destination.Length
            ? ReadSourceTailAsync(handle, destination, bytesRead, cancellationToken)
            : new(bytesRead);

    /// <summary>Writes a rendered page, creating its output directory when needed.</summary>
    /// <param name="outputRoot">Output directory created at the start of the build.</param>
    /// <param name="outputPath">Destination file.</param>
    /// <param name="contents">Rendered page bytes.</param>
    internal static void WriteOutputPage(in DirectoryPath outputRoot, in FilePath outputPath, ReadOnlySpan<byte> contents)
    {
        var directory = Path.GetDirectoryName(outputPath.AsSpan());
        var atOutputRoot = directory.SequenceEqual(Path.TrimEndingDirectorySeparator(outputRoot.AsSpan()));
        if (!directory.IsEmpty && !atOutputRoot)
        {
            _ = Directory.CreateDirectory(directory.ToString());
        }

        try
        {
            File.WriteAllBytes(outputPath.Value, contents);
        }
        catch (DirectoryNotFoundException) when (atOutputRoot)
        {
            // A plugin or another process may have removed the root after the build started.
            _ = Directory.CreateDirectory(outputRoot.Value);
            File.WriteAllBytes(outputPath.Value, contents);
        }
    }

    /// <summary>Drains buffered pages through post-resolve and writes them to disk.</summary>
    /// <param name="bufferedPages">Pages held back from immediate write because the build registered cross-page-state plugins.</param>
    /// <param name="postResolves">Sorted post-resolve participants.</param>
    /// <param name="fresh">Manifest queue receiving entries for buffered pages once written.</param>
    /// <param name="shell">Shared build-wide phase state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when every buffered page has been written and its rental disposed.</returns>
    internal static async Task DrainBufferedPagesAsync(
        ConcurrentQueue<BufferedPage> bufferedPages,
        IPagePostResolvePlugin[] postResolves,
        ConcurrentQueue<ManifestEntry> fresh,
        BuildPhaseShell shell,
        CancellationToken cancellationToken)
    {
        var pluginTiming = shell.PluginTiming;
        ParallelOptions parallelOptions = new() { CancellationToken = cancellationToken, MaxDegreeOfParallelism = shell.Options.Parallelism, };

        try
        {
            await Parallel.ForEachAsync(DequeueBufferedPages(bufferedPages), parallelOptions, (page, _) =>
            {
                PageBuilderRental scratch = default;
                var owned = page.Rental;
                try
                {
                    owned = ApplyPostResolves(page.Rental, out scratch, postResolves, page.RelativePath, pluginTiming);
                    WriteOutputPage(shell.OutputRoot, page.OutputPath, owned.Writer.WrittenSpan);
                    fresh.Enqueue(new(page.RelativePath, page.Hash, owned.Writer.WrittenCount));
                }
                finally
                {
                    scratch.Dispose();
                    owned.Dispose();
                }

                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);
        }
        finally
        {
            DisposeBufferedPages(bufferedPages);
        }
    }

    /// <summary>Returns buffers for pages that did not start post-resolve processing.</summary>
    /// <param name="bufferedPages">Queue that still owns the page rentals.</param>
    internal static void DisposeBufferedPages(ConcurrentQueue<BufferedPage> bufferedPages)
    {
        while (bufferedPages.TryDequeue(out var page))
        {
            page.Rental.Dispose();
        }
    }

    /// <summary>Computes the on-disk output path for a relative source path.</summary>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="relativePath">Source-relative path.</param>
    /// <param name="useDirectoryUrls">When true, emits non-index pages as <c>foo/index.html</c>; when false, emits as <c>foo.html</c>.</param>
    /// <returns>The absolute output path with the <c>.html</c> extension.</returns>
    internal static FilePath OutputPathFor(in DirectoryPath outputRoot, in FilePath relativePath, bool useDirectoryUrls)
    {
        // 404.md always emits as /404.html at the site root, regardless of the
        // directory-URL toggle — most static hosts (GitHub Pages, Netlify, S3
        // static-website mode) only honour /404.html for not-found responses.
        if (string.Equals(relativePath.Value, "404.md", StringComparison.OrdinalIgnoreCase))
        {
            return OutputPathBuilder.ForFlatUrls(outputRoot, relativePath);
        }

        return useDirectoryUrls
            ? OutputPathBuilder.ForDirectoryUrls(outputRoot, relativePath)
            : OutputPathBuilder.ForFlatUrls(outputRoot, relativePath);
    }

    /// <summary>
    /// Resolves generated pages before source pages so each output has one owner.
    /// Generated Markdown remains in memory until the normal render pipeline writes it.
    /// </summary>
    /// <param name="shell">Build roots, options, and diagnostics.</param>
    /// <param name="syntheticPages">Sink populated during the discover phase.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Accepted work items paired with their reserved output paths.</returns>
    internal static async IAsyncEnumerable<(PageWorkItem Item, FilePath OutputPath)> EnumerateDiskAndSyntheticAsync(
        BuildPhaseShell shell,
        SyntheticPageSink syntheticPages,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var pages = shell.PageOutputs;
        await foreach (var page in syntheticPages.DrainAsync(cancellationToken).ConfigureAwait(false))
        {
            var flags = FrontmatterFlagReader.ReadFlags(page.MarkdownBytes);
            var item = new PageWorkItem(default, page.RelativePath.Replace('\\', '/'), flags) { InMemorySource = page.MarkdownBytes };
            if (pages.TryRegister(item, shell, out var outputPath, syntheticPages.GetExplicitOutput(page)))
            {
                yield return (item, outputPath);
            }
        }

        var filter = shell.Options.Filter ?? PathFilter.Empty;
        await foreach (var item in PageDiscovery.EnumerateAsync(shell.InputRoot.Value, filter, cancellationToken).WithCancellation(cancellationToken)
                           .ConfigureAwait(false))
        {
            if (pages.TryRegister(item, shell, out var outputPath))
            {
                yield return (item, outputPath);
            }
        }
    }

    /// <summary>Applies post-render plugins in order and transfers the unused rental to the caller.</summary>
    /// <param name="input">Rendered page rental owned by the caller.</param>
    /// <param name="scratch">Unused rental when a plugin rewrites the page; otherwise default.</param>
    /// <param name="source">Original UTF-8 Markdown.</param>
    /// <param name="plugins">Sorted post-render participants.</param>
    /// <param name="stableNames">Snapshot of plugin names, or empty to read names when the hooks run.</param>
    /// <param name="relativePath">Source-relative page path.</param>
    /// <param name="pluginTiming">Per-plugin time accumulator.</param>
    /// <returns>Rental containing the final HTML.</returns>
    internal static PageBuilderRental ApplyPostRenders(
        in PageBuilderRental input,
        out PageBuilderRental scratch,
        ReadOnlySpan<byte> source,
        IPagePostRenderPlugin[] plugins,
        ReadOnlySpan<byte[]> stableNames,
        in FilePath relativePath,
        PluginTimingTable pluginTiming)
    {
        PageBuilderRental spare = default;
        PageBuilderRental? back = null;
        var front = input;
        scratch = default;
        try
        {
            for (var i = 0; i < plugins.Length; i++)
            {
                var plugin = plugins[i];
                if (!plugin.NeedsRewrite(front.Writer.WrittenSpan))
                {
                    continue;
                }

                if (back is null)
                {
                    var capacity = Math.Max(input.Writer.WrittenCount, source.Length) * PreprocessorScratchMultiplier;
                    spare = PageBuilderPool.Rent(capacity);
                    back = spare;
                }

                var swap = back.Value;
                swap.Writer.ResetWrittenCount();
                PagePostRenderContext context = new(relativePath, source, front.Writer.WrittenSpan, swap.Writer);
                using (stableNames.IsEmpty ? pluginTiming.MeasureHook(plugin.Name) : pluginTiming.MeasureStable(stableNames[i]))
                {
                    plugin.PostRender(in context);
                }

                back = front;
                front = swap;
            }
        }
        catch
        {
            // The caller still owns the original input if the rewrite does not return.
            spare.Dispose();
            throw;
        }

        scratch = back.GetValueOrDefault();
        return front;
    }

    /// <summary>Gets the length of cached HTML without opening a stream.</summary>
    /// <param name="handle">Open cached output.</param>
    /// <returns>Number of bytes reported by the file, or minus one if it does not support seeking.</returns>
    internal static int CachedHtmlLength(SafeFileHandle handle)
    {
        try
        {
            return CheckedCachedHtmlLength(RandomAccess.GetLength(handle));
        }
        catch (NotSupportedException)
        {
            return -1;
        }
    }

    /// <summary>Checks that the saved output fits in a single span.</summary>
    /// <param name="length">Reported file length.</param>
    /// <returns>The length as the size of a span.</returns>
    /// <exception cref="IOException">The HTML is too large to read into one span.</exception>
    internal static int CheckedCachedHtmlLength(long length)
    {
        if (length > Array.MaxLength)
        {
            throw new IOException("The cached HTML is too large to scan.");
        }

        return (int)length;
    }

    /// <summary>Fills the unread part of a buffer sized to the cached length.</summary>
    /// <param name="handle">Open cached output.</param>
    /// <param name="destination">Buffer sized to the reported length.</param>
    /// <param name="bytesRead">Length of the first read.</param>
    /// <param name="cancellationToken">Cancellation for remaining reads.</param>
    /// <returns>A task that completes when the buffer is full.</returns>
    internal static ValueTask<int> CompleteCachedHtmlReadAsync(
        SafeFileHandle handle,
        Memory<byte> destination,
        int bytesRead,
        CancellationToken cancellationToken) =>
        bytesRead == destination.Length
            ? new(bytesRead)
            : ReadSourceTailAsync(handle, destination, bytesRead, cancellationToken, requireFullBuffer: true);

    /// <summary>Reads a cached output with no reported length until it ends.</summary>
    /// <param name="handle">Open cached output.</param>
    /// <param name="destination">Writer borrowed by the caller.</param>
    /// <param name="canSeek">Whether the file supports offset reads.</param>
    /// <param name="cancellationToken">Cancellation for reads.</param>
    /// <returns>A task that completes when the stream ends.</returns>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    internal static async ValueTask ReadCachedHtmlToEndAsync(
        SafeFileHandle handle,
        ArrayBufferWriter<byte> destination,
        bool canSeek,
        CancellationToken cancellationToken)
    {
        // A zero-length, seekable file can still contain bytes. Use a stream only when offset reads are unsupported.
        FileStream? stream = canSeek ? null : new(handle, FileAccess.Read, bufferSize: 1, isAsync: handle.IsAsync);
        try
        {
            while (true)
            {
                var buffer = destination.GetMemory(1);
                var read = stream is null
                    ? await RandomAccess.ReadAsync(handle, buffer, destination.WrittenCount, cancellationToken).ConfigureAwait(false)
                    : await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read is 0)
                {
                    return;
                }

                destination.Advance(read);
            }
        }
        finally
        {
            if (stream is not null)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Continues a partial page read until the destination is full or the file ends.</summary>
    /// <param name="handle">Open source file.</param>
    /// <param name="destination">Buffer receiving the page bytes.</param>
    /// <param name="bytesRead">Length already read into the start of the buffer.</param>
    /// <param name="cancellationToken">Cancellation for remaining reads.</param>
    /// <param name="requireFullBuffer">Whether an early end is an error.</param>
    /// <returns>Total bytes present, which can be less than the length reported before the read.</returns>
    /// <exception cref="EndOfStreamException">The file ended before filling a buffer that requires a full read.</exception>
    private static async ValueTask<int> ReadSourceTailAsync(
        SafeFileHandle handle,
        Memory<byte> destination,
        int bytesRead,
        CancellationToken cancellationToken,
        bool requireFullBuffer = false)
    {
        while (bytesRead < destination.Length)
        {
            var read = await RandomAccess.ReadAsync(handle, destination[bytesRead..], bytesRead, cancellationToken)
                .ConfigureAwait(false);
            if (read is 0)
            {
                if (requireFullBuffer)
                {
                    throw new EndOfStreamException("The cached HTML was truncated.");
                }

                break;
            }

            bytesRead += read;
        }

        return bytesRead;
    }

    /// <summary>Transfers one buffered page at a time to a post-resolve worker.</summary>
    /// <param name="bufferedPages">Queue that still owns the page rentals.</param>
    /// <returns>Pages transferred to workers.</returns>
    private static IEnumerable<BufferedPage> DequeueBufferedPages(ConcurrentQueue<BufferedPage> bufferedPages)
    {
        while (bufferedPages.TryDequeue(out var page))
        {
            yield return page;
        }
    }

    /// <summary>
    /// Renders one page given its already-materialized UTF-8 source. Shared body of <see cref="ProcessOnePageAsync"/>'s
    /// disk-loaded and synthetic-page branches — they differ only in how they obtain the source memory.
    /// </summary>
    /// <param name="item">Page work item.</param>
    /// <param name="raw">UTF-8 source bytes (BOM still present; stripped below).</param>
    /// <param name="outputRoot">Absolute output root.</param>
    /// <param name="outputPath">Destination reserved during discovery.</param>
    /// <param name="dispatch">Bundle of per-page shared state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The fresh manifest entry, a flag indicating cache hit, and a flag indicating whether the rental was transferred to the buffered queue.</returns>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    private static async ValueTask<(ManifestEntry Entry, bool CacheHit, bool DidBuffer)> ProcessSourceAsync(
        PageWorkItem item,
        ReadOnlyMemory<byte> raw,
        DirectoryPath outputRoot,
        FilePath outputPath,
        PerPageDispatch dispatch,
        CancellationToken cancellationToken)
    {
        Span<byte> computedDigest = stackalloc byte[ContentHasher.DigestSize];
        ContentHasher.Hash(raw.Span, computedDigest);
        var source = raw[Utf8Bom.LengthOf(raw.Span)..];
        var phases = dispatch.Phases;
        if (dispatch.Previous.TryGet(item.RelativePath, out var stale)
            && CryptographicOperations.FixedTimeEquals(stale.ContentHash, computedDigest)
            && File.Exists(outputPath))
        {
            await ScanCachedPageAsync(item.RelativePath, outputPath, source, dispatch, cancellationToken).ConfigureAwait(false);
            return (stale, true, false);
        }

        var contentDigest = computedDigest.ToArray();
        var rental = PageBuilderPool.Rent(source.Length * PreprocessorScratchMultiplier);
        PageBuilderRental firstPreRenderScratch = default;
        PageBuilderRental secondPreRenderScratch = default;
        PageBuilderRental postRenderScratch = default;
        PageBuilderRental? owned = rental;
        try
        {
            var processedSource = ApplyPreRenders(source, phases.PreRenders, out firstPreRenderScratch, out secondPreRenderScratch, item.RelativePath, dispatch.PluginTiming);
            MarkdownRenderer.Render(processedSource.Span, rental.Writer);

            var finalRental = ApplyPostRenders(
                rental,
                out postRenderScratch,
                source.Span,
                phases.PostRenders,
                [],
                item.RelativePath,
                dispatch.PluginTiming);
            owned = finalRental;

            FireScans(phases.Scans, item.RelativePath, source.Span, finalRental.Writer.WrittenSpan, dispatch.PluginTiming);

            if (phases.NeedsCrossPageBarrier
                && PageHasCrossPageMarker(finalRental.Writer.WrittenSpan, dispatch.CrossPageMarkerNeedles))
            {
                // Transfer rental ownership to the buffered queue. The drain phase
                // disposes the rental after PostResolve + Write.
                dispatch.Buffered.Enqueue(new(item.RelativePath, outputPath, finalRental, contentDigest));
                owned = null;
                return (default, false, true);
            }

            // Sync write skips the BufferedFileStreamStrategy + ThreadPoolValueTaskSource
            // alloc chain. Page bytes are already in memory; nothing to overlap with.
            WriteOutputPage(outputRoot, outputPath, finalRental.Writer.WrittenSpan);
            return (new(item.RelativePath, contentDigest, finalRental.Writer.WrittenCount), false, false);
        }
        finally
        {
            postRenderScratch.Dispose();
            firstPreRenderScratch.Dispose();
            secondPreRenderScratch.Dispose();
            owned?.Dispose();
        }
    }

    /// <summary>Runs scan plugins against a cached page.</summary>
    /// <param name="relativePath">Path relative to the documentation root.</param>
    /// <param name="outputPath">Cached output file.</param>
    /// <param name="source">Source markdown.</param>
    /// <param name="dispatch">Registered phases and timing state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes after scanning.</returns>
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    private static async ValueTask ScanCachedPageAsync(
        FilePath relativePath,
        FilePath outputPath,
        ReadOnlyMemory<byte> source,
        PerPageDispatch dispatch,
        CancellationToken cancellationToken)
    {
        if (dispatch.Phases.Scans.Length is 0)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        byte[]? rental = null;
        PageBuilderRental streaming = default;
        try
        {
            ReadOnlyMemory<byte> cachedHtml;
            using (var handle = File.OpenHandle(outputPath, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.Asynchronous))
            {
                var length = CachedHtmlLength(handle);
                if (length > 0)
                {
                    rental = ArrayPool<byte>.Shared.Rent(length);
                    var destination = rental.AsMemory(0, length);
                    var bytesRead = await RandomAccess.ReadAsync(handle, destination, 0, cancellationToken).ConfigureAwait(false);
                    _ = await CompleteCachedHtmlReadAsync(handle, destination, bytesRead, cancellationToken).ConfigureAwait(false);
                    cachedHtml = destination;
                }
                else
                {
                    streaming = PageBuilderPool.Rent(StreamingCachedHtmlCapacity);
                    var writer = streaming.Writer;
                    await ReadCachedHtmlToEndAsync(handle, writer, length is 0, cancellationToken).ConfigureAwait(false);
                    cachedHtml = writer.WrittenMemory;
                }
            }

            // Scan plugins can open the saved output themselves. Close the read handle before invoking them.
            FireScans(dispatch.Phases.Scans, relativePath, source.Span, cachedHtml.Span, dispatch.PluginTiming);
        }
        finally
        {
            streaming.Dispose();
            if (rental is not null)
            {
                ArrayPool<byte>.Shared.Return(rental);
            }
        }
    }

    /// <summary>Threads <paramref name="source"/> through every <see cref="IPagePreRenderPlugin"/> sorted by priority.</summary>
    /// <param name="source">UTF-8 markdown bytes as read from disk.</param>
    /// <param name="plugins">Sorted pre-render participants.</param>
    /// <param name="firstScratch">First scratch rental, or default when no rewrite runs. The caller disposes it.</param>
    /// <param name="secondScratch">Second scratch rental, or default when rewrites need only one buffer. The caller disposes it.</param>
    /// <param name="relativePath">Page path relative to the input root.</param>
    /// <param name="pluginTiming">Per-plugin time accumulator.</param>
    /// <returns>The rewritten bytes, or <paramref name="source"/> unchanged when no participant rewrites.</returns>
    private static ReadOnlyMemory<byte> ApplyPreRenders(
        in ReadOnlyMemory<byte> source,
        IPagePreRenderPlugin[] plugins,
        out PageBuilderRental firstScratch,
        out PageBuilderRental secondScratch,
        in FilePath relativePath,
        PluginTimingTable pluginTiming)
    {
        // CommonMark reference-style links are a core spec feature, not a plugin. Resolve them
        // before any preprocessor sees the source so plugins like Tables (which inline-renders
        // each cell at emission time) get already-inlined `[text](url)` links and emit proper
        // anchors rather than the literal `[text][label]` text.
        firstScratch = default;
        secondScratch = default;
        var current = source;
        PageBuilderRental? front = null;
        if (LinkReferenceRewriter.TryRewriteToRental(current.Span, ref firstScratch))
        {
            current = firstScratch.Writer.WrittenMemory;
            front = firstScratch;
        }

        if (plugins.Length is 0)
        {
            return current;
        }

        PageBuilderRental? back = null;
        for (var i = 0; i < plugins.Length; i++)
        {
            var plugin = plugins[i];
            if (!plugin.NeedsRewrite(current.Span))
            {
                continue;
            }

            // First-rewrite path: lazy-rent front, write, set current. Common case for single-plugin
            // pipelines (Macros / Snippets / Bibliography) where the plugin's NeedsRewrite filters
            // out 99%+ of pages.
            if (front is null)
            {
                firstScratch = PageBuilderPool.Rent(source.Length * PreprocessorScratchMultiplier);
                front = firstScratch;
                PagePreRenderContext ctx0 = new(relativePath, current.Span, firstScratch.Writer);
                using (pluginTiming.MeasureHook(plugin.Name))
                {
                    plugin.PreRender(in ctx0);
                }

                current = firstScratch.Writer.WrittenMemory;
                continue;
            }

            // Subsequent-rewrite path: lazy-rent back once, ping-pong each iteration.
            if (back is null)
            {
                secondScratch = PageBuilderPool.Rent(source.Length * PreprocessorScratchMultiplier);
                back = secondScratch;
            }

            var target = back.Value;
            target.Writer.ResetWrittenCount();
            PagePreRenderContext ctx = new(relativePath, current.Span, target.Writer);
            using (pluginTiming.MeasureHook(plugin.Name))
            {
                plugin.PreRender(in ctx);
            }

            current = target.Writer.WrittenMemory;
            (front, back) = (back, front);
        }

        return current;
    }

    /// <summary>Runs every <see cref="IPagePostResolvePlugin"/> in priority order, ping-ponging buffers when a participant rewrites.</summary>
    /// <param name="input">Rental holding the post-render HTML.</param>
    /// <param name="scratch">Unused rental when a plugin rewrites the page; otherwise default.</param>
    /// <param name="plugins">Sorted post-resolve participants.</param>
    /// <param name="relativePath">Page path relative to the input root.</param>
    /// <param name="pluginTiming">Per-plugin time accumulator.</param>
    /// <returns>The rental whose writer holds the final post-resolve HTML.</returns>
    private static PageBuilderRental ApplyPostResolves(
        in PageBuilderRental input,
        out PageBuilderRental scratch,
        IPagePostResolvePlugin[] plugins,
        in FilePath relativePath,
        PluginTimingTable pluginTiming)
    {
        PageBuilderRental spare = default;
        PageBuilderRental? back = null;
        var front = input;
        scratch = default;
        try
        {
            for (var i = 0; i < plugins.Length; i++)
            {
                var plugin = plugins[i];
                if (!plugin.NeedsRewrite(front.Writer.WrittenSpan))
                {
                    continue;
                }

                if (back is null)
                {
                    spare = PageBuilderPool.Rent(input.Writer.WrittenCount * PreprocessorScratchMultiplier);
                    back = spare;
                }

                var swap = back.Value;
                swap.Writer.ResetWrittenCount();
                PagePostResolveContext ctx = new(relativePath, front.Writer.WrittenSpan, swap.Writer);
                using (pluginTiming.MeasureHook(plugin.Name))
                {
                    plugin.Rewrite(in ctx);
                }

                back = front;
                front = swap;
            }
        }
        catch
        {
            spare.Dispose();
            throw;
        }

        scratch = back.GetValueOrDefault();
        return front;
    }

    /// <summary>Fires every <see cref="IPageScanPlugin.Scan"/> in priority order against the post-render HTML.</summary>
    /// <param name="scans">Sorted scan participants.</param>
    /// <param name="relativePath">Page path relative to the input root.</param>
    /// <param name="source">Original UTF-8 markdown bytes.</param>
    /// <param name="html">Post-render HTML bytes.</param>
    /// <param name="pluginTiming">Per-plugin time accumulator.</param>
    private static void FireScans(
        IPageScanPlugin[] scans,
        in FilePath relativePath,
        ReadOnlySpan<byte> source,
        ReadOnlySpan<byte> html,
        PluginTimingTable pluginTiming)
    {
        if (scans.Length is 0)
        {
            return;
        }

        PageScanContext scanContext = new(relativePath, source, html);
        for (var i = 0; i < scans.Length; i++)
        {
            var plugin = scans[i];
            using (pluginTiming.MeasureHook(plugin.Name))
            {
                plugin.Scan(in scanContext);
            }
        }
    }

    /// <summary>
    /// True when at least one <paramref name="needles"/> entry is present in
    /// <paramref name="html"/>, or when <paramref name="needles"/> is empty (in which case every
    /// page is buffered).
    /// </summary>
    /// <param name="html">UTF-8 HTML of the rendered page.</param>
    /// <param name="needles">Marker byte sequences registered by cross-page plugins during configure.</param>
    /// <returns>True when the page must be held for the cross-page barrier; false when it can write immediately.</returns>
    private static bool PageHasCrossPageMarker(ReadOnlySpan<byte> html, byte[][] needles)
    {
        if (needles.Length is 0)
        {
            // No registered markers means the cross-page barrier still has to drain
            // (e.g. an IBuildResolvePlugin that walks every page during the barrier
            // expects every page to be available); fall back to buffering everything.
            return true;
        }

        for (var i = 0; i < needles.Length; i++)
        {
            if (html.IndexOf(needles[i]) >= 0)
            {
                return true;
            }
        }

        return false;
    }
}
