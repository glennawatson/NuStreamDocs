// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.AspNetCore.Http;

namespace NuStreamDocs.Serve.Tests;

/// <summary>Checks development server path filtering and response injection against independent models.</summary>
public class ServeModelTests
{
    /// <summary>Seed for reproducing the generated responses and paths.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Cases to check for each model.</summary>
    private const int Samples = 128;

    /// <summary>Maximum number of path components for watcher fixtures.</summary>
    private const int MaximumSegments = 12;

    /// <summary>Checks the watcher filter without creating a native watcher.</summary>
    /// <param name="cancellationToken">Cancels path generation.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WatcherFiltersOnlyWholePathSegments(CancellationToken cancellationToken)
    {
        var segments = Gen.OneOf(".git", "git", "gitignore", "Git", "输出", "文档", "build", "build.html");
        Gen.Select(segments.Array[1, MaximumSegments], segments, Gen.OneOf('/', '\\'), Gen.Bool)
            .Sample(
                fixture =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (components, ignored, delimiter, absolute) = fixture;
                    var path = string.Join(delimiter, components);
                    var expected = Array.IndexOf(components, ignored) >= 0;
                    return WatchLoop.ContainsPathSegment(absolute ? $"{delimiter}{path}" : path, ignored) == expected;
                },
                seed: Seed,
                iter: Samples,
                threads: 1);
    }

    /// <summary>Checks HTML insertion, passthrough, and content lengths across Unicode responses.</summary>
    /// <param name="cancellationToken">Cancels generated request processing.</param>
    /// <returns>Generated response checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ResponseInjectionPreservesGeneratedPayload(CancellationToken cancellationToken) =>
        Gen.Select(Gen.OneOf(string.Empty, "Hello", "文档 🦕", "body-text", "Café"), Gen.Bool, Gen.Bool, Gen.Bool)
            .SampleAsync(
                fixture => MatchesResponseModelAsync(fixture.Item1, fixture.Item2, fixture.Item3, fixture.Item4, cancellationToken),
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Compares middleware bytes and HTTP length with an independently assembled response.</summary>
    /// <param name="text">Text in the response payload.</param>
    /// <param name="html">Whether the content type allows injection.</param>
    /// <param name="closed">Whether the body has an explicit closing tag.</param>
    /// <param name="hasContentLength">Whether the upstream response supplied its content length.</param>
    /// <param name="cancellationToken">Cancels processing of the response.</param>
    /// <returns>True when the actual bytes and length match the model.</returns>
    private static async Task<bool> MatchesResponseModelAsync(
        string text,
        bool html,
        bool closed,
        bool hasContentLength,
        CancellationToken cancellationToken)
    {
        var opening = $"<html><body><p>{text}</p>";
        var closing = closed ? "</body></html>" : string.Empty;
        var input = Encoding.UTF8.GetBytes(opening + closing);
        var injected = html ? Encoding.UTF8.GetString(DevServer.ReloadScriptMarker) : string.Empty;
        var expected = Encoding.UTF8.GetBytes(opening + injected + closing);
        await using MemoryStream sink = new();
        DefaultHttpContext context = new();
        context.RequestAborted = cancellationToken;
        context.Response.Body = sink;
        context.Response.ContentType = html ? "TEXT/HTML; charset=utf-8" : "text/plain";
        context.Response.ContentLength = hasContentLength ? input.Length : null;
        await HtmlInjectionMiddleware.InvokeAsync(context, fixture => fixture.Response.Body.WriteAsync(input, cancellationToken).AsTask());

        return ReferenceEquals(context.Response.Body, sink)
            && sink.ToArray().AsSpan().SequenceEqual(expected)
            && context.Response.ContentLength == (hasContentLength ? expected.Length : null);
    }
}
