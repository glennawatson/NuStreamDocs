// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using Microsoft.AspNetCore.Http;
using NuStreamDocs.Serve;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the live-reload middleware with in-memory responses and no listening socket.</summary>
[DebuggerDisplay("ServeResponseBenchmarks: SizeKiB={SizeKiB}, Html={Html}")]
[ShortRunJob]
[MemoryDiagnoser]
public class ServeResponseBenchmarks : IDisposable
{
    /// <summary>Small response size in KiB.</summary>
    private const int SmallResponse = 4;

    /// <summary>Response size beyond the live-reload scan limit, in KiB.</summary>
    private const int LargeResponse = 96;

    /// <summary>Number of bytes in a KiB.</summary>
    private const int KiB = 1024;

    /// <summary>Request whose response is intercepted by the middleware.</summary>
    private readonly DefaultHttpContext _context = new();

    /// <summary>Data returned by the downstream response writer.</summary>
    private byte[] _payload = [];

    /// <summary>Reusable stream for outbound bytes.</summary>
    private MemoryStream _outbound = null!;

    /// <summary>Downstream delegate allocated once during setup.</summary>
    private RequestDelegate _next = null!;

    /// <summary>Gets or sets the response size in KiB.</summary>
    [Params(SmallResponse, LargeResponse)]
    public int SizeKiB { get; set; }

    /// <summary>Gets or sets whether the response is HTML.</summary>
    [Params(false, true)]
    public bool Html { get; set; }

    /// <summary>Prepares each response and checks output bytes, the injection location, and content length.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">The transformed response does not match the expected bytes or length.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _payload = new byte[SizeKiB * KiB];
        _payload.AsSpan().Fill((byte)'x');
        if (Html)
        {
            "<html><body>"u8.CopyTo(_payload);
            "</body></html>"u8.CopyTo(_payload.AsSpan()[^"</body></html>"u8.Length..]);
        }

        _next = WriteResponseAsync;
        _outbound = new(_payload.Length + DevServer.ReloadScriptMarker.Length);
        _context.Request.Path = Html ? "/guide.html" : "/assets/fixture.bin";
        _context.Response.ContentType = Html ? "text/html; charset=utf-8" : "application/octet-stream";
        _context.Response.Body = _outbound;
        await TransformAsync().ConfigureAwait(false);

        var bytes = _outbound.GetBuffer().AsSpan(0, (int)_outbound.Length);
        var valid = Html ? IsInjectedHtml(bytes) : bytes.SequenceEqual(_payload);
        if (!valid || _context.Response.ContentLength != bytes.Length)
        {
            throw new InvalidDataException("The middleware did not produce the configured response.");
        }
    }

    /// <summary>Releases the benchmark's outbound stream.</summary>
    [GlobalCleanup]
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Runs one response through the actual injection middleware.</summary>
    /// <returns>A task representing the middleware call.</returns>
    [Benchmark]
    public Task TransformAsync()
    {
        _outbound.SetLength(0);
        _context.Response.ContentLength = _payload.Length;
        return HtmlInjectionMiddleware.InvokeAsync(_context, _next);
    }

    /// <summary>Releases the benchmark's managed resources.</summary>
    /// <param name="disposing">Whether to release managed resources.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _outbound.Dispose();
        }
    }

    /// <summary>Writes the sample response body.</summary>
    /// <param name="context">Middleware request context.</param>
    /// <returns>A task representing the body write.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task WriteResponseAsync(HttpContext context) =>
        context.Response.Body.WriteAsync(_payload, context.RequestAborted).AsTask();

    /// <summary>Checks a response for its original body and exactly one inserted script.</summary>
    /// <param name="output">Bytes produced by the middleware.</param>
    /// <returns>Whether the response matches the fixture.</returns>
    private bool IsInjectedHtml(ReadOnlySpan<byte> output)
    {
        var closing = _payload.AsSpan().IndexOf(DevServer.BodyCloseMarker);
        var script = DevServer.ReloadScriptMarker;
        return output[..closing].SequenceEqual(_payload.AsSpan(0, closing))
            && output.Slice(closing, script.Length).SequenceEqual(script)
            && output[(closing + script.Length)..].SequenceEqual(_payload.AsSpan(closing));
    }
}
