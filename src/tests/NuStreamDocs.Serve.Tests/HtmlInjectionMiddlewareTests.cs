// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using Microsoft.AspNetCore.Http;

namespace NuStreamDocs.Serve.Tests;

/// <summary>Verifies live-reload injection and response stream ownership.</summary>
public sealed class HtmlInjectionMiddlewareTests
{
    /// <summary>Content type that enables script injection.</summary>
    private const string HtmlContentType = "text/html";

    /// <summary>HTML whose closing body tag requires three response writes.</summary>
    private const string HtmlBody = "<body>hello</body>";

    /// <summary>Length beyond both the scan limit and the retained response capacity.</summary>
    private const int OversizedResponseLength = 192 * 1024;

    /// <summary>Large response that is still eligible for buffer reuse.</summary>
    private const int RetainedResponseLength = 96 * 1024;

    /// <summary>HTML payload for content type detection.</summary>
    private static readonly byte[] FallbackBody = [.. "<body>fallback</body>"u8];

    /// <summary>Payload written by the first concurrent request.</summary>
    private static readonly byte[] FirstBody = [.. "first"u8];

    /// <summary>Payload written by the second concurrent request.</summary>
    private static readonly byte[] SecondBody = [.. "second"u8];

    /// <summary>Every response operation observes request cancellation and restores the original stream.</summary>
    /// <param name="contentType">Response content type.</param>
    /// <param name="body">Buffered response content.</param>
    /// <param name="abortAfterWrites">Writes allowed before request cancellation; zero aborts before copying.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("text/plain", "plain", 0)]
    [Arguments("text/plain", "", 0)]
    [Arguments(HtmlContentType, "hello", 0)]
    [Arguments(HtmlContentType, "hello", 1)]
    [Arguments(HtmlContentType, HtmlBody, 0)]
    [Arguments(HtmlContentType, HtmlBody, 1)]
    [Arguments(HtmlContentType, HtmlBody, 2)]
    public async Task InvokeAsync_RequestAborted_StopsWriting(
        string contentType,
        string body,
        int abortAfterWrites,
        CancellationToken cancellationToken)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var output = new RequestAbortStream(request, abortAfterWrites);
        var context = new DefaultHttpContext { RequestAborted = request.Token };
        context.Response.ContentType = contentType;
        context.Response.Body = output;
        var bytes = Encoding.UTF8.GetBytes(body);
        if (abortAfterWrites is 0)
        {
            await request.CancelAsync();
        }

        await Assert.That(() => HtmlInjectionMiddleware.InvokeAsync(
            context,
            ctx => ctx.Response.Body.WriteAsync(bytes, CancellationToken.None).AsTask())).Throws<OperationCanceledException>();

        await Assert.That(output.WriteCount).IsEqualTo(abortAfterWrites);
        await Assert.That(ReferenceEquals(context.Response.Body, output)).IsTrue();
    }

    /// <summary>Injects only in HTML, including path fallback when the content type is unset.</summary>
    /// <param name="contentType">Response content type, if supplied by the next middleware.</param>
    /// <param name="path">Request path.</param>
    /// <param name="inject">Whether the script belongs in the response.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(null, "", false)]
    [Arguments(null, "/page.HTML", true)]
    [Arguments(null, "/guide/", true)]
    [Arguments(null, "/asset.js", false)]
    [Arguments("application/octet-stream", "/page.HTML", false)]
    public async Task InvokeAsync_UsesContentTypeOrPath(
        string? contentType,
        string path,
        bool inject,
        CancellationToken cancellationToken)
    {
        await using var output = new MemoryStream();
        var context = new DefaultHttpContext { RequestAborted = cancellationToken };
        context.Request.Path = path;
        context.Response.Body = output;
        var body = Encoding.UTF8.GetString(FallbackBody);
        var expected = inject
            ? body.Replace("</body>", $"{Encoding.UTF8.GetString(DevServer.ReloadScriptMarker)}</body>", StringComparison.Ordinal)
            : body;

        await HtmlInjectionMiddleware.InvokeAsync(context, async ctx =>
        {
            ctx.Response.ContentType = contentType;
            await ctx.Response.Body.WriteAsync(FallbackBody, ctx.RequestAborted);
        });

        await Assert.That(Encoding.UTF8.GetString(output.ToArray())).IsEqualTo(expected);
        await Assert.That(context.Response.ContentLength).IsNull();
        await Assert.That(context.Response.Body).IsSameReferenceAs(output);
    }

    /// <summary>Appends after the original bytes when the closing tag is outside the scan window.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InvokeAsync_AppendsForClosingTagOutsideWindow(CancellationToken cancellationToken)
    {
        var original = new byte[OversizedResponseLength];
        original.AsSpan().Fill((byte)'x');
        FallbackBody.AsSpan().CopyTo(original);
        await using var output = new MemoryStream();
        var context = new DefaultHttpContext { RequestAborted = cancellationToken };
        context.Response.Body = output;
        context.Response.ContentType = HtmlContentType;
        context.Response.ContentLength = original.Length;

        await HtmlInjectionMiddleware.InvokeAsync(context, ctx =>
            ctx.Response.Body.WriteAsync(original, ctx.RequestAborted).AsTask());

        var bytes = output.ToArray();
        var expected = new byte[original.Length + DevServer.ReloadScriptMarker.Length];
        original.CopyTo(expected.AsSpan());
        DevServer.ReloadScriptMarker.CopyTo(expected.AsSpan(original.Length));
        await Assert.That(bytes.AsSpan().SequenceEqual(expected)).IsTrue();
        await Assert.That(context.Response.ContentLength).IsEqualTo((long)expected.Length);
        await Assert.That(context.Response.Body).IsSameReferenceAs(output);
    }

    /// <summary>Does not share a rented stream while its request is awaiting the downstream writer.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InvokeAsync_SeparatesConcurrentResponses(CancellationToken cancellationToken)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var firstOutput = new MemoryStream();
        await using var secondOutput = new MemoryStream();
        var first = new DefaultHttpContext { RequestAborted = cancellationToken };
        var second = new DefaultHttpContext { RequestAborted = cancellationToken };
        first.Response.Body = firstOutput;
        second.Response.Body = secondOutput;
        var firstRequest = HtmlInjectionMiddleware.InvokeAsync(first, async ctx =>
        {
            await ctx.Response.Body.WriteAsync(FirstBody, ctx.RequestAborted);
            entered.SetResult();
            await release.Task.WaitAsync(ctx.RequestAborted);
        });

        try
        {
            await entered.Task.WaitAsync(cancellationToken);
            await HtmlInjectionMiddleware.InvokeAsync(second, static ctx =>
                ctx.Response.Body.WriteAsync(SecondBody, ctx.RequestAborted).AsTask());
        }
        finally
        {
            _ = release.TrySetResult();
            await firstRequest;
        }

        await Assert.That(firstOutput.ToArray().AsSpan().SequenceEqual(FirstBody)).IsTrue();
        await Assert.That(secondOutput.ToArray().AsSpan().SequenceEqual(SecondBody)).IsTrue();
    }

    /// <summary>A pending transport write retains the captured bytes until the transport consumes them.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InvokeAsync_RetainsBytesDuringAnIncompleteOutboundWrite(CancellationToken cancellationToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var slowOutput = new PausedResponseStream(started, release.Task);
        await using var fastOutput = new MemoryStream();
        var slow = new DefaultHttpContext { RequestAborted = cancellationToken };
        var fast = new DefaultHttpContext { RequestAborted = cancellationToken };
        slow.Response.Body = slowOutput;
        fast.Response.Body = fastOutput;
        var pending = HtmlInjectionMiddleware.InvokeAsync(slow, static ctx =>
            ctx.Response.Body.WriteAsync(FirstBody, ctx.RequestAborted).AsTask());

        try
        {
            await started.Task.WaitAsync(cancellationToken);
            await HtmlInjectionMiddleware.InvokeAsync(fast, static ctx =>
                ctx.Response.Body.WriteAsync(SecondBody, ctx.RequestAborted).AsTask());
        }
        finally
        {
            _ = release.TrySetResult();
            await pending;
        }

        await Assert.That(slowOutput.ToArray().AsSpan().SequenceEqual(FirstBody)).IsTrue();
        await Assert.That(fastOutput.ToArray().AsSpan().SequenceEqual(SecondBody)).IsTrue();
    }

    /// <summary>Restores the response and discards a stream closed by downstream middleware.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InvokeAsync_DiscardsClosedBuffer(CancellationToken cancellationToken)
    {
        await using var output = new MemoryStream();
        var context = new DefaultHttpContext { RequestAborted = cancellationToken };
        context.Response.Body = output;

        await Assert.That(() => HtmlInjectionMiddleware.InvokeAsync(
            context,
            static async ctx => await ctx.Response.Body.DisposeAsync())).Throws<ObjectDisposedException>();

        await Assert.That(context.Response.Body).IsSameReferenceAs(output);
        await HtmlInjectionMiddleware.InvokeAsync(context, static ctx =>
            ctx.Response.Body.WriteAsync(FirstBody, ctx.RequestAborted).AsTask());
        await Assert.That(output.ToArray().AsSpan().SequenceEqual(FirstBody)).IsTrue();
    }

    /// <summary>An empty response does not write an empty segment to the outbound stream.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InvokeAsync_EmptyNonHtmlResponseSkipsTheOutboundWrite(CancellationToken cancellationToken)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var output = new RequestAbortStream(request, 1);
        var context = new DefaultHttpContext { RequestAborted = request.Token };
        context.Response.Body = output;
        context.Response.ContentType = "application/octet-stream";

        await HtmlInjectionMiddleware.InvokeAsync(context, static _ => Task.CompletedTask);

        await Assert.That(output.WriteCount).IsEqualTo(0);
        await Assert.That(request.IsCancellationRequested).IsFalse();
    }

    /// <summary>Even bytes beyond a truncated response are cleared before the array can be reused.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [NotInParallel]
    public async Task InvokeAsync_ClearsTheTruncatedTailOnReuse(CancellationToken cancellationToken)
    {
        var previousBytes = new byte[RetainedResponseLength];
        previousBytes.AsSpan().Fill((byte)'x');
        await using var output = new MemoryStream();
        var context = new DefaultHttpContext { RequestAborted = cancellationToken };
        context.Response.Body = output;
        MemoryStream? previousBuffer = null;
        await HtmlInjectionMiddleware.InvokeAsync(context, async ctx =>
        {
            previousBuffer = (MemoryStream)ctx.Response.Body;
            await previousBuffer.WriteAsync(previousBytes, ctx.RequestAborted);
            previousBuffer.SetLength(FirstBody.Length);
        });

        var firstWrite = output.ToArray();
        output.SetLength(0);
        var reused = false;
        var clean = false;
        await HtmlInjectionMiddleware.InvokeAsync(context, async ctx =>
        {
            var capture = (MemoryStream)ctx.Response.Body;
            reused = ReferenceEquals(capture, previousBuffer);
            clean = capture.GetBuffer().AsSpan(0, previousBytes.Length).IndexOfAnyExcept((byte)0) < 0;
            await capture.WriteAsync(SecondBody, ctx.RequestAborted);
        });

        await Assert.That(firstWrite.AsSpan().SequenceEqual(previousBytes.AsSpan(0, FirstBody.Length))).IsTrue();
        await Assert.That(reused).IsTrue();
        await Assert.That(clean).IsTrue();
        await Assert.That(output.ToArray().AsSpan().SequenceEqual(SecondBody)).IsTrue();
    }

    /// <summary>Downstream code that retains the backing array cannot read or modify the next response.</summary>
    /// <param name="exposure">Method used to expose the backing array.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [NotInParallel]
    [Arguments("get")]
    [Arguments("try-get")]
    [Arguments("write-to")]
    public async Task InvokeAsync_RetiresAnExposedBackingArray(string exposure, CancellationToken cancellationToken)
    {
        await using var output = new MemoryStream();
        var context = new DefaultHttpContext { RequestAborted = cancellationToken };
        context.Response.Body = output;
        byte[] escaped = [];
        MemoryStream? previous = null;
        await HtmlInjectionMiddleware.InvokeAsync(context, async ctx =>
        {
            previous = (MemoryStream)ctx.Response.Body;
            await previous.WriteAsync(FirstBody, ctx.RequestAborted);
            escaped = GetBackingArray(previous, exposure);
        });

        var firstWrite = output.ToArray();
        output.SetLength(0);
        var reused = false;
        await HtmlInjectionMiddleware.InvokeAsync(context, async ctx =>
        {
            reused = ReferenceEquals(previous, ctx.Response.Body);
            await ctx.Response.Body.WriteAsync(SecondBody, ctx.RequestAborted);
            escaped.AsSpan().Fill((byte)'!');
        });

        await Assert.That(reused).IsFalse();
        await Assert.That(firstWrite.AsSpan().SequenceEqual(FirstBody)).IsTrue();
        await Assert.That(output.ToArray().AsSpan().SequenceEqual(SecondBody)).IsTrue();
    }

    /// <summary>Captures the actual array provided by one of the stream's exposure APIs.</summary>
    /// <param name="source">Stream whose buffer is exposed.</param>
    /// <param name="exposure">Method used to expose the array.</param>
    /// <returns>The escaped array.</returns>
    private static byte[] GetBackingArray(MemoryStream source, string exposure)
    {
        switch (exposure)
        {
            case "get":
                return source.GetBuffer();
            case "try-get" when source.TryGetBuffer(out var segment):
                return segment.Array!;
            default:
                using (var capture = new CaptureArrayStream())
                {
                    source.WriteTo(capture);
                    return capture.BackingArray;
                }
        }
    }

    /// <summary>Retains a buffer passed to the byte array overload of Write.</summary>
    private sealed class CaptureArrayStream : MemoryStream
    {
        /// <summary>Gets the backing array passed by the source stream.</summary>
        public byte[] BackingArray { get; private set; } = [];

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count) => BackingArray = buffer;
    }

    /// <summary>Defers reading a response segment until the test releases the transport.</summary>
    /// <param name="started">Signal that the write is pending.</param>
    /// <param name="release">Signal that the segment can be read.</param>
    private sealed class PausedResponseStream(TaskCompletionSource started, Task release) : MemoryStream
    {
        /// <inheritdoc/>
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            started.SetResult();
            await release.WaitAsync(cancellationToken);
            await base.WriteAsync(buffer, cancellationToken);
        }
    }
}
