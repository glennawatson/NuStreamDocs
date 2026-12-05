// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using CsCheck;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Blog.Common;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Blog.Tests;

/// <summary>Tests the shared blog generator's page and operation contracts.</summary>
public class BlogContentGeneratorTests
{
    /// <summary>Directory containing the test posts.</summary>
    private const string PostsDirectory = "posts";

    /// <summary>Filename of the generated index.</summary>
    private const string IndexFileName = "index.md";

    /// <summary>Cancelled generation returns a cancelled operation without replacing existing section or sink entries.</summary>
    /// <param name="cancellationToken">Cancels the containing test.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedCancelledSectionsLeaveTheSinkIntact(CancellationToken cancellationToken)
    {
        const int Samples = 30;
        const int MaximumSections = 12;
        await Gen.Int[1, MaximumSections].SampleAsync(
            async count =>
            {
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                await stop.CancelAsync();
                SyntheticPageSink sink = new();
                var sections = new SyntheticNavEntry[count];
                for (var i = 0; i < count; i++)
                {
                    var path = $"section-{i}.md";
                    sink.Add(path, []);
                    sections[i] = new(path, null, i, false);
                }

                var options = Options("docs", PostsDirectory, IndexFileName);
                var pending = BlogContentGenerator.GenerateWithSectionEntriesAsync(NullLogger.Instance, options, sink, sections, stop.Token);
                var error = await Assert.That(async () => { _ = await pending; }).Throws<OperationCanceledException>();
                await Assert.That(error!.CancellationToken).IsEqualTo(stop.Token);
                var original = sink.Snapshot();
                await Assert.That(original.Length).IsEqualTo(count);
                HashSet<string> paths = [with(StringComparer.Ordinal)];
                foreach (var page in original)
                {
                    _ = paths.Add(page.RelativePath.Value);
                }

                for (var i = 0; i < sections.Length; i++)
                {
                    await Assert.That(sections[i].RelativePath.Value).IsEqualTo($"section-{i}.md");
                    await Assert.That(paths.Contains(sections[i].RelativePath.Value)).IsTrue();
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Root indexes link to posts and a change in logging level can stop per-post logging.</summary>
    /// <param name="absoluteIndex">Whether the index path includes its directory.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task GeneratesRootIndexWithConditionalDiagnostics(bool absoluteIndex)
    {
        const int PostCount = 2;
        var temp = Directory.CreateTempSubdirectory("nstd-blog-generator-");
        try
        {
            DirectoryPath root = temp.FullName;
            var posts = root / PostsDirectory;
            _ = posts.Create();
            await File.WriteAllTextAsync(posts.File("2026-01-01-first.md"), "first article");
            await File.WriteAllTextAsync(posts.File("2026-01-02-second.md"), "second article");
            FilePath index = absoluteIndex ? root.File(IndexFileName) : IndexFileName;
            var options = Options(root, posts, index);
            SyntheticPageSink sink = new();
            RecordingLogger logger = new();

            var navigation = await BlogContentGenerator.GenerateAsync(logger, options, sink, CancellationToken.None);

            await Assert.That(navigation.Length).IsEqualTo(PostCount);
            await Assert.That(navigation[0].RelativePath.FileName).IsEqualTo("2026-01-02-second.md");
            var pages = sink.Snapshot();
            await Assert.That(pages.Length).IsEqualTo(1);
            await Assert.That(pages[0].RelativePath.FileName).IsEqualTo(IndexFileName);
            await Assert.That(logger.PostDiagnostics).IsEqualTo(1);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    /// <summary>Reports cancellation on the returned operation without adding output.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CancellationRemainsOnReturnedOperation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        SyntheticPageSink sink = new();
        var task = BlogContentGenerator.GenerateAsync(NullLogger.Instance, Options("docs", PostsDirectory, IndexFileName), sink, cancellation.Token)
            .AsTask();
        await Assert.That(task.IsCanceled).IsTrue();
        var error = await Assert.That(async () => await task).Throws<OperationCanceledException>();
        await Assert.That(error!.CancellationToken).IsEqualTo(cancellation.Token);
        await Assert.That(sink.Count).IsEqualTo(0);
    }

    /// <summary>A discovery fault keeps its original exception and is observed when the operation is awaited.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DiscoveryFaultRemainsOnReturnedOperation()
    {
        var expected = new InvalidOperationException("Discovery logging failed.");
        var logger = new RecordingLogger(expected);
        var task = BlogContentGenerator.GenerateAsync(logger, Options("docs", PostsDirectory, IndexFileName), new(), CancellationToken.None)
            .AsTask();
        await Assert.That(task.IsFaulted).IsTrue();
        var error = await Assert.That(async () => await task).Throws<InvalidOperationException>();
        await Assert.That(ReferenceEquals(error, expected)).IsTrue();
    }

    /// <summary>Supplies the options for an index without archives.</summary>
    /// <param name="root">Documentation root.</param>
    /// <param name="posts">Post directory.</param>
    /// <param name="index">Index path.</param>
    /// <returns>Blog generation options.</returns>
    private static BlogGenerationOptions Options(DirectoryPath root, DirectoryPath posts, FilePath index) =>
        new(posts, root, index, [.. "Articles"u8], false, root / "tags", [.. "tag"u8]);

    /// <summary>Records the first post diagnostic and subsequently disables debug logging.</summary>
    /// <param name="fault">Optional exception to throw on the first log call.</param>
    private sealed class RecordingLogger(Exception? fault) : ILogger
    {
        /// <summary>Initializes a new instance of the <see cref="RecordingLogger"/> class without a log fault.</summary>
        public RecordingLogger()
            : this(null)
        {
        }

        /// <summary>Gets the number of post diagnostics received.</summary>
        public int PostDiagnostics { get; private set; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => logLevel is not LogLevel.Debug || PostDiagnostics is 0;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (fault is not null)
            {
                ExceptionDispatchInfo.Throw(fault);
            }

            if (formatter(state, exception).StartsWith("Discovered post ", StringComparison.Ordinal))
            {
                PostDiagnostics++;
            }
        }
    }
}
