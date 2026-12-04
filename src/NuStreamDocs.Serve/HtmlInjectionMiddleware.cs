// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.ObjectPool;

namespace NuStreamDocs.Serve;

/// <summary>
/// ASP.NET Core middleware that intercepts HTML responses and splices
/// the LiveReload <c>&lt;script&gt;</c> tag in just before
/// <c>&lt;/body&gt;</c>. Non-HTML responses pass through untouched.
/// </summary>
internal static class HtmlInjectionMiddleware
{
    /// <summary>Length above which we don't try to splice (large HTML pages get the script appended at end-of-stream instead).</summary>
    private const int ScanLimitBytes = 64 * 1024;

    /// <summary>Maximum number of idle response buffers retained by the development server.</summary>
    private const int RetainedBufferCount = 4;

    /// <summary>Reusable response buffers for the static file pipeline.</summary>
    private static readonly DefaultObjectPool<ResponseBuffer> ResponseBuffers = new(new ResponseBufferPolicy(), RetainedBufferCount);

    /// <summary>Middleware entry point.</summary>
    /// <param name="ctx">Request context.</param>
    /// <param name="next">Next middleware delegate.</param>
    /// <returns>Async task.</returns>
    internal static async Task InvokeAsync(HttpContext ctx, RequestDelegate next)
    {
        var originalBody = ctx.Response.Body;
        var buffer = ResponseBuffers.Get();
        ctx.Response.Body = buffer;
        try
        {
            await next(ctx).ConfigureAwait(false);
            buffer.Position = 0;
            await CopyToWithInjectionAsync(ctx, buffer, originalBody).ConfigureAwait(false);
        }
        finally
        {
            ctx.Response.Body = originalBody;
            ResponseBuffers.Return(buffer);
        }
    }

    /// <summary>Copies the buffered response to <paramref name="originalBody"/>, splicing the reload script when the response is HTML.</summary>
    /// <param name="ctx">Request context (for content-type inspection + content-length adjustment).</param>
    /// <param name="buffer">Buffered response body.</param>
    /// <param name="originalBody">Real outbound stream.</param>
    /// <returns>Async task.</returns>
    private static async Task CopyToWithInjectionAsync(HttpContext ctx, ResponseBuffer buffer, Stream originalBody)
    {
        if (!IsHtmlResponse(ctx))
        {
            await WriteBufferedBodyAsync(buffer, originalBody, ctx.RequestAborted).ConfigureAwait(false);
            return;
        }

        var body = buffer.CapturedMemory;
        var idx = LocateInjectionOffset(body.Span);
        if (idx < 0)
        {
            // Fall back to appending at end-of-stream when no </body> is found.
            await TryAdjustContentLengthAsync(ctx, originalBody, body.Length + (long)DevServer.ReloadScriptMarker.Length)
                .ConfigureAwait(false);
            await WriteBufferedBodyAsync(buffer, originalBody, ctx.RequestAborted).ConfigureAwait(false);
            await originalBody.WriteAsync(DevServer.ReloadScriptMemory, ctx.RequestAborted).ConfigureAwait(false);
            return;
        }

        var newLength = body.Length + (long)DevServer.ReloadScriptMarker.Length;
        await TryAdjustContentLengthAsync(ctx, originalBody, newLength).ConfigureAwait(false);
        await originalBody.WriteAsync(body[..idx], ctx.RequestAborted).ConfigureAwait(false);
        await originalBody.WriteAsync(DevServer.ReloadScriptMemory, ctx.RequestAborted).ConfigureAwait(false);
        await originalBody.WriteAsync(body[idx..], ctx.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>Writes the captured response directly without renting a second copy buffer.</summary>
    /// <param name="buffer">Buffered response body.</param>
    /// <param name="destination">Real outbound stream.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <returns>A task representing the write.</returns>
    private static ValueTask WriteBufferedBodyAsync(ResponseBuffer buffer, Stream destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var body = buffer.CapturedMemory;
        buffer.Position = body.Length;
        return body.IsEmpty ? ValueTask.CompletedTask : destination.WriteAsync(body, cancellationToken);
    }

    /// <summary>Returns true when the buffered response is text/html (or unset and the URL ends in <c>.html</c>).</summary>
    /// <param name="ctx">Request context.</param>
    /// <returns>True for HTML.</returns>
    private static bool IsHtmlResponse(HttpContext ctx)
    {
        var contentType = ctx.Response.ContentType;
        if (contentType?.Contains("text/html", StringComparison.OrdinalIgnoreCase) is true)
        {
            return true;
        }

        if (contentType is not null)
        {
            return false;
        }

        var path = ctx.Request.Path.Value;
        return !string.IsNullOrEmpty(path)
               && (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith('/'));
    }

    /// <summary>Finds the offset of <c>&lt;/body&gt;</c> in <paramref name="span"/>, or <c>-1</c> when absent.</summary>
    /// <param name="span">Buffered response.</param>
    /// <returns>Insertion offset or <c>-1</c>.</returns>
    private static int LocateInjectionOffset(ReadOnlySpan<byte> span)
    {
        var scanLength = span.Length > ScanLimitBytes ? ScanLimitBytes : span.Length;
        var slice = span[^scanLength..];
        var rel = slice.IndexOf(DevServer.BodyCloseMarker);
        return rel < 0 ? -1 : span.Length - scanLength + rel;
    }

    /// <summary>Updates <c>Content-Length</c> when the framework set one; ignored otherwise.</summary>
    /// <param name="ctx">Request context.</param>
    /// <param name="originalBody">Real outbound stream (unused here; reserved for future flush coordination).</param>
    /// <param name="newLength">New length to advertise.</param>
    /// <returns>Async task.</returns>
    private static Task TryAdjustContentLengthAsync(HttpContext ctx, Stream originalBody, long newLength)
    {
        _ = originalBody;
        if (ctx.Response.ContentLength is not null)
        {
            ctx.Response.ContentLength = newLength;
        }

        return Task.CompletedTask;
    }

    /// <summary>Resets reusable response streams and releases large or closed streams.</summary>
    private sealed class ResponseBufferPolicy : PooledObjectPolicy<ResponseBuffer>
    {
        /// <summary>Maximum retained capacity per response stream.</summary>
        private const int RetainedCapacity = 128 * 1024;

        /// <inheritdoc/>
        public override ResponseBuffer Create() => new();

        /// <inheritdoc/>
        public override bool Return(ResponseBuffer obj)
        {
            if (!obj.CanWrite || obj.Capacity > RetainedCapacity || obj.ExposedBackingArray)
            {
                obj.Dispose();
                return false;
            }

            obj.ResetForReuse();
            return true;
        }
    }

    /// <summary>Captures response bytes in a stream that can be retained between requests.</summary>
    private sealed class ResponseBuffer : MemoryStream
    {
        /// <summary>Largest length from before a downstream request resized the stream.</summary>
        private int _maximumResizedLength;

        /// <summary>Gets the response bytes for writing to the outbound stream.</summary>
        public ReadOnlyMemory<byte> CapturedMemory => base.GetBuffer().AsMemory(0, (int)Length);

        /// <summary>Gets a value indicating whether downstream can still hold the backing array.</summary>
        public bool ExposedBackingArray { get; private set; }

        /// <inheritdoc/>
        public override byte[] GetBuffer()
        {
            ExposedBackingArray = true;
            return base.GetBuffer();
        }

        /// <inheritdoc/>
        public override bool TryGetBuffer(out ArraySegment<byte> buffer)
        {
            ExposedBackingArray = true;
            return base.TryGetBuffer(out buffer);
        }

        /// <inheritdoc/>
        public override void WriteTo(Stream stream)
        {
            // MemoryStream.WriteTo passes its array directly to the supplied stream.
            ExposedBackingArray = true;
            base.WriteTo(stream);
        }

        /// <inheritdoc/>
        public override void SetLength(long value)
        {
            _ = base.TryGetBuffer(out var previous);
            base.SetLength(value);
            _maximumResizedLength = Math.Max(_maximumResizedLength, previous.Count);
        }

        /// <summary>Clears every byte the request could have written and resets the cursor for reuse.</summary>
        public void ResetForReuse()
        {
            var buffer = base.GetBuffer();
            var clearLength = Math.Min(buffer.Length, Math.Max((int)Length, _maximumResizedLength));
            buffer.AsSpan(0, clearLength).Clear();
            base.SetLength(0);
            _maximumResizedLength = 0;
        }
    }
}
