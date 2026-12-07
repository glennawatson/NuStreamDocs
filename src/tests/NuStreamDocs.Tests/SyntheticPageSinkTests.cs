// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Tests eager and streamed discovery through the synthetic page sink.</summary>
public class SyntheticPageSinkTests
{
    /// <summary>First page yielded by the reusable producer.</summary>
    private const string FirstPage = "first.md";

    /// <summary>A cancelled drain publishes only its prefix and cannot truncate an independent drain.</summary>
    /// <param name="cancellationToken">Cancels the complete verification drain.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedCancelledDrainsPreserveIndependentStreams(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaximumStreams = 7;
        await Gen.Select(Gen.Int[1, MaximumStreams], Gen.Int[0, MaximumStreams]).SampleAsync(
            async (streamCount, prefix) =>
            {
                SyntheticPageSink sink = new();
                List<string> model = [];
                for (var i = 0; i < streamCount; i++)
                {
                    sink.RegisterStream(StreamWithoutCancellation());
                    model.Add(FirstPage);
                    model.Add("second.md");
                }

                using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                await using (var partial = sink.DrainAsync(stop.Token).GetAsyncEnumerator(stop.Token))
                {
                    var count = prefix % model.Count;
                    for (var i = 0; i < count; i++)
                    {
                        await Assert.That(await partial.MoveNextAsync()).IsTrue();
                        await Assert.That(partial.Current.RelativePath.Value).IsEqualTo(model[i]);
                    }

                    await stop.CancelAsync();
                    await Assert.That(async () => { _ = await partial.MoveNextAsync(); }).Throws<OperationCanceledException>();
                }

                List<string> retry = [];
                await foreach (var page in sink.DrainAsync(cancellationToken))
                {
                    retry.Add(page.RelativePath.Value);
                }

                return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(retry).SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(model));
            },
            iter: Samples,
            threads: 1);
    }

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
        await Assert.That(sink.StreamCount).IsZero();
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
        await Assert.That(pages.Current.RelativePath).IsEqualTo((FilePath)FirstPage);
        await Assert.That(await pages.MoveNextAsync()).IsTrue();
        await Assert.That(await pages.MoveNextAsync()).IsFalse();
    }

    /// <summary>Invalid output paths leave the sink unchanged.</summary>
    /// <param name="path">The proposed output path.</param>
    /// <returns>The validation and ownership checks.</returns>
    [Test]
    [Arguments("/file")]
    [Arguments("a//b")]
    [Arguments("a/./file")]
    [Arguments("a/../file")]
    [Arguments("a\\file")]
    [Arguments("a:file")]
    public async Task MalformedOutputDoesNotReserveAPage(string path)
    {
        SyntheticPageSink sink = new();
        var exception = await Assert.That(() => sink.AddAtOutputPath(path, [])).Throws<ArgumentException>();
        await Assert.That(exception?.ParamName).IsEqualTo("relativeOutputPath");
        await Assert.That(sink.Count).IsZero();
    }

    /// <summary>Escaping changes the route without changing the filename used during publication.</summary>
    /// <param name="physical">Exact site-relative filename.</param>
    /// <param name="route">Expected route used by page plugins.</param>
    /// <returns>The route and filename checks.</returns>
    [Test]
    [Arguments("section-._~/help.html", "section-._~/help.html")]
    [Arguments("section-._~/Résumé #1.html", "section-._~/R%C3%A9sum%C3%A9%20%231.html")]
    public async Task ExactOutputRetainsItsFilenameWhenEscapingTheRoute(string physical, string route)
    {
        SyntheticPageSink sink = new();
        var registered = sink.AddAtOutputPath(physical, [.. "# Help"u8]);
        var pages = sink.Snapshot();

        await Assert.That(pages.Length).IsEqualTo(1);
        var page = pages[0];
        await Assert.That(registered.Value).IsEqualTo(route);
        await Assert.That(page.RelativePath).IsEqualTo(registered);
        await Assert.That(sink.GetExplicitOutput(page)).IsEqualTo(physical == route ? default : (FilePath)physical);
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
        yield return new(FirstPage, [.. "# First"u8]);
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
