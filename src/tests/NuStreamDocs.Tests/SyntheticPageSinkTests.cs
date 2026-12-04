// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Tests eager and streamed discovery through the synthetic page sink.</summary>
public class SyntheticPageSinkTests
{
    /// <summary>The sink reports its eager pages and delivers them before registered streams.</summary>
    /// <param name="cancellationToken">Cancellation for enumeration.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EagerPagesPrecedeStreams(CancellationToken cancellationToken)
    {
        FilePath eager = "eager.md";
        using var discover = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var render = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        SyntheticPageSink sink = new();
        sink.Add(eager, [.. "# Eager"u8]);
        sink.RegisterStream(StreamWithoutCancellation());

        await Assert.That(sink.Count).IsEqualTo(1);
        await Assert.That(sink.StreamCount).IsEqualTo(1);
        var eagerPages = sink.Snapshot();
        await Assert.That(eagerPages.Length).IsEqualTo(1);
        await Assert.That(eagerPages[0].RelativePath).IsEqualTo(eager);

        await using var pages = sink.DrainAsync(discover.Token).GetAsyncEnumerator(render.Token);
        await Assert.That(await pages.MoveNextAsync()).IsTrue();
        await Assert.That(pages.Current.RelativePath).IsEqualTo(eager);
        await Assert.That(await pages.MoveNextAsync()).IsTrue();
        await Assert.That(pages.Current.RelativePath).IsEqualTo((FilePath)"first.md");
        await Assert.That(await pages.MoveNextAsync()).IsTrue();
        await Assert.That(await pages.MoveNextAsync()).IsFalse();
    }

    /// <summary>A producer's failure to observe cancellation does not expose more pages after cancellation.</summary>
    /// <param name="cancellationToken">Cancellation for the test.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SinkObservesCancellationBetweenStreamedPages(CancellationToken cancellationToken)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var consumer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        SyntheticPageSink sink = new();
        sink.RegisterStream(StreamWithoutCancellation());

        await using var pages = sink.DrainAsync(cancel.Token).GetAsyncEnumerator(consumer.Token);
        await Assert.That(await pages.MoveNextAsync()).IsTrue();
        await cancel.CancelAsync();

        await Assert.That(async () => { _ = await pages.MoveNextAsync(); }).Throws<OperationCanceledException>();
    }

    /// <summary>Stopping partway through a stream awaits the producer's asynchronous cleanup.</summary>
    /// <param name="cancellationToken">Cancellation for the test.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SinkWaitsForStreamDisposal(CancellationToken cancellationToken)
    {
        TaskCompletionSource cleanup = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SyntheticPageSink sink = new();
        sink.RegisterStream(StreamWithAsyncDisposal(cleanup.Task));

        var pages = sink.DrainAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        ValueTask pending;
        bool suspended;
        try
        {
            await Assert.That(await pages.MoveNextAsync()).IsTrue();
            pending = pages.DisposeAsync();
            suspended = !pending.IsCompleted;
        }
        finally
        {
            _ = cleanup.TrySetResult();
        }

        await pending;
        await Assert.That(suspended).IsTrue();
    }

    /// <summary>Supplies a test producer that ignores cancellation.</summary>
    /// <returns>Two discovered pages.</returns>
    private static async IAsyncEnumerable<SyntheticPage> StreamWithoutCancellation()
    {
        yield return new("first.md", [.. "# First"u8]);
        await Task.Yield();
        yield return new("second.md", [.. "# Second"u8]);
    }

    /// <summary>Supplies a page while holding the stream's disposal until a test signal arrives.</summary>
    /// <param name="cleanup">Signal that permits disposal to finish.</param>
    /// <returns>A stream that releases its resources asynchronously.</returns>
    private static async IAsyncEnumerable<SyntheticPage> StreamWithAsyncDisposal(Task cleanup)
    {
        try
        {
            yield return new("cleanup.md", [.. "# Cleanup"u8]);
        }
        finally
        {
            await cleanup.ConfigureAwait(false);
        }
    }
}
