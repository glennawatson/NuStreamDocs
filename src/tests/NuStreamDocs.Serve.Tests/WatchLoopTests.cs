// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Threading.Channels;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;

namespace NuStreamDocs.Serve.Tests;

/// <summary>Tests for <see cref="WatchLoop"/> debounce behavior.</summary>
public class WatchLoopTests
{
    /// <summary>Burst timeout seconds.</summary>
    private const int BurstTimeoutSeconds = 10;

    /// <summary>Debounce milliseconds.</summary>
    private const int DebounceMilliseconds = 200;

    /// <summary>Batch timeout seconds.</summary>
    private const int BatchTimeoutSeconds = 5;

    /// <summary>Ignored event timeout milliseconds.</summary>
    private const int IgnoredEventTimeoutMilliseconds = 800;

    /// <summary>Bursts of watcher overflows require one full rebuild each, without duplicating notifications within a batch.</summary>
    /// <param name="cancellationToken">Cancels watcher operations.</param>
    /// <returns>The asynchronous watcher checks.</returns>
    [Test]
    public async Task GeneratedOverflowsCoalesceWithinEachBatch(CancellationToken cancellationToken)
    {
        const int Samples = 12;
        const int MaximumBurst = 6;
        const int MaximumBatches = 4;
        await Gen.Int[1, MaximumBurst].Array[1, MaximumBatches].SampleAsync(
            async counts =>
            {
                var dir = CreateTempDir();
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(BatchTimeoutSeconds));
                    using WatchLoop watcher = new(dir, null, 1, null, NullLogger.Instance);
                    await using var batches = watcher.WaitAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
                    foreach (var count in counts)
                    {
                        for (var i = 0; i < count; i++)
                        {
                            WatchLoop.DispatchError(watcher, new(new InternalBufferOverflowException()));
                        }

                        await Assert.That(await batches.MoveNextAsync()).IsTrue();
                        await Assert.That(batches.Current.Count).IsEqualTo(1);
                        await Assert.That(batches.Current.Contains(WatchLoop.OverflowSentinel)).IsTrue();
                    }
                }
                finally
                {
                    CleanupTempDir(dir);
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Output filtering respects component boundaries rather than just a text prefix.</summary>
    /// <param name="path">Filesystem path to classify.</param>
    /// <param name="directory">Directory whose changes are ignored.</param>
    /// <param name="within">Whether the directory contains the path.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("/docs", "/docs", true)]
    [Arguments("/docs/site/page.html", "/docs/site", true)]
    [Arguments("/docs/site-backup/page.html", "/docs/site", false)]
    [Arguments("/docs/index.md", "/", true)]
    [Arguments("/work/guide.md", "/docs", false)]
    public async Task IsWithinDirectoryChecksPathBoundary(string path, string directory, bool within) =>
        await Assert.That(WatchLoop.IsWithinDirectory(path, directory)).IsEqualTo(within);

    /// <summary>Ignore segments match components, not fragments of a directory or file name.</summary>
    /// <param name="path">Path to inspect.</param>
    /// <param name="segment">Ignored component.</param>
    /// <param name="contains">Whether the path has the component.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("bin", "bin", true)]
    [Arguments("/docs/bin", "bin", true)]
    [Arguments("C:\\docs\\bin\\entry.md", "bin", true)]
    [Arguments("/docs/binary/bin/script", "bin", true)]
    [Arguments("/docs/binary", "bin", false)]
    [Arguments("/docs/image.md", "bin", false)]
    [Arguments("ab", "b", false)]
    public async Task ContainsPathSegmentMatchesOnlyAnEntireComponent(string path, string segment, bool contains) =>
        await Assert.That(WatchLoop.ContainsPathSegment(path, segment)).IsEqualTo(contains);

    /// <summary>Touching files in quick succession yields a single debounced batch.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BurstOfWritesCoalescesIntoOneBatch()
    {
        var dir = CreateTempDir();
        try
        {
            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(BurstTimeoutSeconds));
            using WatchLoop watcher = new(dir, null, DebounceMilliseconds, null, NullLogger.Instance);
            var enumerator = watcher.WaitAsync(cts.Token).GetAsyncEnumerator(cts.Token);
            var moveNext = enumerator.MoveNextAsync();

            await File.WriteAllTextAsync(Path.Combine(dir, "a.md"), "x", cts.Token);
            await File.WriteAllTextAsync(Path.Combine(dir, "b.md"), "x", cts.Token);
            await File.WriteAllTextAsync(Path.Combine(dir, "c.md"), "x", cts.Token);

            var advanced = await moveNext.AsTask().WaitAsync(TimeSpan.FromSeconds(BatchTimeoutSeconds), cts.Token);
            await Assert.That(advanced).IsTrue();
            await Assert.That(enumerator.Current.Count).IsGreaterThanOrEqualTo(1);
            await enumerator.DisposeAsync();
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    /// <summary>Events under the ignored output root never reach the channel.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EventsUnderIgnoreRootAreSuppressed()
    {
        var dir = CreateTempDir();
        var ignored = Path.Combine(dir, "site");
        _ = Directory.CreateDirectory(ignored);
        try
        {
            using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(IgnoredEventTimeoutMilliseconds));
            using WatchLoop watcher = new(dir, ignored, DebounceMilliseconds, null, NullLogger.Instance);
            var enumerator = watcher.WaitAsync(cts.Token).GetAsyncEnumerator(cts.Token);
            var moveNext = enumerator.MoveNextAsync();

            await File.WriteAllTextAsync(Path.Combine(ignored, "page.html"), "x", CancellationToken.None);

            var advanced = await moveNext.AsTask();
            await Assert.That(advanced).IsFalse();
            await enumerator.DisposeAsync();
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    /// <summary>Events whose path contains a denylisted segment never reach the channel.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EventsUnderIgnoredSegmentAreSuppressed()
    {
        var dir = CreateTempDir();
        var binDir = Path.Combine(dir, "bin");
        _ = Directory.CreateDirectory(binDir);
        try
        {
            using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(IgnoredEventTimeoutMilliseconds));
            using WatchLoop watcher = new(dir, null, DebounceMilliseconds, ["bin"], NullLogger.Instance);
            var enumerator = watcher.WaitAsync(cts.Token).GetAsyncEnumerator(cts.Token);
            var moveNext = enumerator.MoveNextAsync();

            await File.WriteAllTextAsync(Path.Combine(binDir, "noisy.dll"), "x", CancellationToken.None);

            var advanced = await moveNext.AsTask();
            await Assert.That(advanced).IsFalse();
            await enumerator.DisposeAsync();
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    /// <summary>A rename contributes its destination, even when the old path is ignored.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RenamingIntoAVisiblePathYieldsItsDestination(CancellationToken cancellationToken)
    {
        var dir = CreateTempDir();
        try
        {
            var ignored = Path.Combine(dir, "bin");
            _ = Directory.CreateDirectory(ignored);
            var previous = Path.Combine(ignored, "old.md");
            var changed = Path.Combine(dir, "article.md");
            await File.WriteAllTextAsync(previous, "body", cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(BatchTimeoutSeconds));
            using WatchLoop watcher = new(dir, null, DebounceMilliseconds, ["bin", "preview"], NullLogger.Instance);
            await using var batches = watcher.WaitAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
            var waiting = batches.MoveNextAsync();

            File.Move(previous, changed);

            await Assert.That(await waiting).IsTrue();
            await Assert.That(batches.Current.Contains(changed)).IsTrue();
            await timeout.CancelAsync();
            await Assert.That(await batches.MoveNextAsync()).IsFalse();
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    /// <summary>A watcher error queues a full-rebuild notification instead of ending the watch.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task WatcherOverflowQueuesAFullRebuild(CancellationToken cancellationToken)
    {
        var dir = CreateTempDir();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(BatchTimeoutSeconds));
            using WatchLoop watcher = new(dir, null, DebounceMilliseconds, null, NullLogger.Instance);
            await using var batches = watcher.WaitAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
            WatchLoop.DispatchError(watcher, new(new InternalBufferOverflowException()));

            await Assert.That(await batches.MoveNextAsync()).IsTrue();
            await Assert.That(batches.Current.Contains(WatchLoop.OverflowSentinel)).IsTrue();
        }
        finally
        {
            CleanupTempDir(dir);
        }
    }

    /// <summary>Subscriber cancellation and watcher disposal leave the owner's token untouched.</summary>
    /// <param name="disposeWatcher">Whether disposal closes the channel instead of subscriber cancellation.</param>
    /// <param name="separateSubscriber">Whether the subscriber has an independent token.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false, true)]
    [Arguments(true, true)]
    [Arguments(true, false)]
    public async Task SubscriptionExitDoesNotCancelTheWatchOwner(
        bool disposeWatcher,
        bool separateSubscriber,
        CancellationToken cancellationToken)
    {
        var dir = CreateTempDir();
        var disposed = false;
        WatchLoop watcher = new(dir, null, DebounceMilliseconds, null, NullLogger.Instance);
        try
        {
            using var owner = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var subscriber = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var subscriberToken = separateSubscriber ? subscriber.Token : owner.Token;
            await using var batches = watcher.WaitAsync(owner.Token).GetAsyncEnumerator(subscriberToken);
            var pending = batches.MoveNextAsync().AsTask();
            if (disposeWatcher)
            {
                watcher.Dispose();
                disposed = true;
                await Assert.That(() => pending).Throws<ChannelClosedException>();
            }
            else
            {
                await subscriber.CancelAsync();
                await Assert.That(await pending).IsFalse();
            }

            await Assert.That(owner.IsCancellationRequested).IsFalse();
        }
        finally
        {
            if (!disposed)
            {
                watcher.Dispose();
            }

            CleanupTempDir(dir);
        }
    }

    /// <summary>Cancellation before a debounce window starts preserves its initial batch and leaves queued events unread.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task CanceledWindowLeavesQueuedChangesUntouched(CancellationToken cancellationToken)
    {
        FilePath pending = "pending.md";
        HashSet<FilePath> batch = ["first.md"];
        var events = Channel.CreateUnbounded<FilePath>();
        await events.Writer.WriteAsync(pending, cancellationToken);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await stopping.CancelAsync();

        await WatchLoop.DrainDebounceWindowAsync(events.Reader, batch, DebounceMilliseconds, stopping.Token);

        await Assert.That(batch.Count).IsEqualTo(1);
        await Assert.That(events.Reader.TryRead(out var queued)).IsTrue();
        await Assert.That(queued).IsEqualTo(pending);
    }

    /// <summary>Helper that creates a unique temp directory.</summary>
    /// <returns>Absolute path of the new directory.</returns>
    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"NuStreamDocs.Serve.Tests-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Best-effort cleanup; the watcher may still hold handles briefly.</summary>
    /// <param name="dir">Directory to remove.</param>
    private static void CleanupTempDir(string dir)
    {
        try
        {
            Directory.Delete(dir, true);
        }
        catch (IOException)
        {
            // tests run in sequence; the next run uses a fresh GUID name.
        }
        catch (UnauthorizedAccessException)
        {
            // same.
        }
    }
}
