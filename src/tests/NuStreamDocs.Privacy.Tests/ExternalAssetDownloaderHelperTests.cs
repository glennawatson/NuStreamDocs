// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using Polly;

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Branch-coverage tests for the ExternalAssetDownloader retry/CSS-detection helpers.</summary>
public class ExternalAssetDownloaderHelperTests
{
    /// <summary>Gets the relative directory used for cached assets.</summary>
    private static ReadOnlySpan<byte> Assets => "assets"u8;

    /// <summary>Invalid request timeouts are rejected even when the registry is empty.</summary>
    /// <param name="milliseconds">Configured timeout in milliseconds.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments(0D)]
    [Arguments(-2D)]
    [Arguments(2147483648D)]
    public async Task DownloadAllRejectsInvalidTimeout(double milliseconds)
    {
        var registry = new ExternalAssetRegistry([.. Assets]);
        var filter = new HostFilter(null, null);
        var settings = new ExternalAssetDownloader.DownloadSettings(1, TimeSpan.FromMilliseconds(milliseconds), 1);
        await Assert.That(async () =>
        {
            _ = await ExternalAssetDownloader.DownloadAllAsync(registry, "/output", "/cache", settings, filter, NullLogger.Instance, CancellationToken.None);
        }).Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>A finite or infinite request timeout is accepted for an empty download batch.</summary>
    /// <param name="milliseconds">Configured timeout in milliseconds.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments(-1D)]
    [Arguments(1000D)]
    public async Task DownloadAllAcceptsValidTimeout(double milliseconds)
    {
        var registry = new ExternalAssetRegistry([.. Assets]);
        var filter = new HostFilter(null, null);
        var settings = new ExternalAssetDownloader.DownloadSettings(1, TimeSpan.FromMilliseconds(milliseconds), 1);
        var failures = await ExternalAssetDownloader.DownloadAllAsync(registry, "/output", "/cache", settings, filter, NullLogger.Instance, CancellationToken.None);
        await Assert.That(failures).IsEmpty();
    }

    /// <summary>Server-error and rate-limited HTTP statuses are flagged as transient.</summary>
    /// <param name="status">HTTP status code.</param>
    /// <param name="expected">Expected IsTransient result.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(HttpStatusCode.RequestTimeout, true)]
    [Arguments(HttpStatusCode.TooManyRequests, true)]
    [Arguments(HttpStatusCode.InternalServerError, true)]
    [Arguments(HttpStatusCode.BadGateway, true)]
    [Arguments(HttpStatusCode.ServiceUnavailable, true)]
    [Arguments(HttpStatusCode.OK, false)]
    [Arguments(HttpStatusCode.NotFound, false)]
    [Arguments(HttpStatusCode.BadRequest, false)]
    public async Task IsTransientStatusCodes(HttpStatusCode status, bool expected)
    {
        using HttpResponseMessage response = new(status);
        var outcome = Outcome.FromResult(response);
        await Assert.That(DownloadHttpClassifier.IsTransient(outcome)).IsEqualTo(expected);
    }

    /// <summary>Transport exceptions are flagged as transient.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IsTransientHttpRequestException()
    {
        var outcome = Outcome.FromException<HttpResponseMessage>(new HttpRequestException("boom"));
        await Assert.That(DownloadHttpClassifier.IsTransient(outcome)).IsTrue();
    }

    /// <summary>Cancellation/timeouts are flagged as transient.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IsTransientTaskCanceledException()
    {
        var outcome = Outcome.FromException<HttpResponseMessage>(new TaskCanceledException());
        await Assert.That(DownloadHttpClassifier.IsTransient(outcome)).IsTrue();
    }

    /// <summary>Unrelated exceptions are not transient.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IsTransientOtherExceptionFalse()
    {
        var outcome = Outcome.FromException<HttpResponseMessage>(new InvalidOperationException());
        await Assert.That(DownloadHttpClassifier.IsTransient(outcome)).IsFalse();
    }

    /// <summary>A text/css Content-Type is detected as CSS.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LooksLikeCssByContentType()
    {
        using HttpResponseMessage response = new(HttpStatusCode.OK);
        response.Content = new StringContent("body{}", Encoding.UTF8, "text/css");
        Uri uri = new("https://x.test/no-extension");
        await Assert.That(DownloadHttpClassifier.LooksLikeCss(uri, response)).IsTrue();
    }

    /// <summary>A .css path is detected as CSS even when Content-Type is generic.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LooksLikeCssByExtension()
    {
        using HttpResponseMessage response = new(HttpStatusCode.OK);
        response.Content = new StringContent("body{}", Encoding.UTF8, "application/octet-stream");
        Uri uri = new("https://x.test/path/style.CSS");
        await Assert.That(DownloadHttpClassifier.LooksLikeCss(uri, response)).IsTrue();
    }

    /// <summary>Non-CSS URLs with non-CSS Content-Type are not detected as CSS.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LooksLikeCssNeitherFalse()
    {
        using HttpResponseMessage response = new(HttpStatusCode.OK);
        response.Content = new StringContent("hi", Encoding.UTF8, "text/plain");
        Uri uri = new("https://x.test/page.html");
        await Assert.That(DownloadHttpClassifier.LooksLikeCss(uri, response)).IsFalse();
    }

    /// <summary>Uses the path extension when no server-provided media type is available.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LooksLikeCss_MissingContentType_FallsBackToPath()
    {
        using HttpResponseMessage response = new(HttpStatusCode.OK);
        Uri uri = new("https://x.test/path/style.css?mode=print");

        await Assert.That(DownloadHttpClassifier.LooksLikeCss(uri, response)).IsTrue();
    }

    /// <summary>Verifies HTTP failures and timeouts never publish partial output and an invalid URL is never requested.</summary>
    /// <param name="url">URL registered by the batch.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("invalid")]
    [Arguments("https://asset.test/fault.png")]
    [Arguments("https://asset.test/timeout.png")]
    public async Task DownloadOneAsync_InvalidUrlOrTransportFailure_DoesNotPublish(string url, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            using var client = new FaultingClient();
            var output = Path.Combine(directory.FullName, "output.png");
            var cache = Path.Combine(directory.FullName, "cached.png");
            ExternalAssetDownloader.DownloadEnvironment environment = new(
                client.Client,
                ResiliencePipeline<HttpResponseMessage>.Empty,
                new([.. Assets]),
                new(null, null),
                Timeout.InfiniteTimeSpan);

            var downloaded = await ExternalAssetDownloader.DownloadOneAsync(environment, new(url, output, cache), NullLogger.Instance, cancellationToken);

            await Assert.That(downloaded).IsFalse();
            await Assert.That(File.Exists(output)).IsFalse();
            await Assert.That(File.Exists(cache)).IsFalse();
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Verifies the batch reports a real cached asset without needing a transport request.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DownloadAllAsync_CachedAsset_ReportsOneSuccessfulIteration(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            ExternalAssetRegistry registry = new([.. Assets]);
            var local = Encoding.UTF8.GetString(registry.GetOrAdd("http://127.0.0.1:1/cached.png"u8));
            DirectoryPath output = Path.Combine(directory.FullName, "out");
            DirectoryPath cache = Path.Combine(directory.FullName, "cache");
            var cachedFile = Path.Combine(cache, local);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(cachedFile)!);
            await File.WriteAllTextAsync(cachedFile, "image", cancellationToken);
            IterationLogger logger = new();
            ExternalAssetDownloader.DownloadSettings settings = new(1, Timeout.InfiniteTimeSpan, 1);

            var failed = await ExternalAssetDownloader.DownloadAllAsync(registry, output, cache, settings, new(null, null), logger, cancellationToken);

            await Assert.That(failed).IsEmpty();
            await Assert.That(logger.Messages).Contains(static message => message.Contains("1 processed, 0 failed", StringComparison.Ordinal));
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(output, local), cancellationToken)).IsEqualTo("image");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Verifies that early or stale worker notifications do not emit duplicate progress messages.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LogProgressIfDue_EarlyAndStaleWorkers_LogsOnlyWinningReport()
    {
        const long Baseline = 100;
        const long WinTick = 5100;
        const int Total = 4;
        const int WinningCompletion = 2;
        var lastTick = Baseline;
        IterationLogger logger = new();

        ExternalAssetDownloader.LogProgressIfDue(logger, ref lastTick, (WinTick - 1, Baseline), (1, 1, Total));
        ExternalAssetDownloader.LogProgressIfDue(logger, ref lastTick, (WinTick, Baseline), (1, WinningCompletion, Total));
        ExternalAssetDownloader.LogProgressIfDue(logger, ref lastTick, (WinTick + 1, Baseline), (1, WinningCompletion + 1, Total));

        await Assert.That(lastTick).IsEqualTo(WinTick);
        await Assert.That(logger.Messages).HasSingleItem();
        await Assert.That(logger.Messages).Contains("Privacy iteration 1 progress: 2/4");
    }

    /// <summary>Owns a client that simulates transport errors without opening a connection.</summary>
    private sealed class FaultingClient : IDisposable
    {
        /// <summary>Gets the in-memory HTTP client owned by this fixture.</summary>
        public HttpClient Client { get; } = new(new FailingHandler());

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => Client.Dispose();
    }

    /// <summary>In-memory HTTP handler that simulates only the two configured transport failures.</summary>
    private sealed class FailingHandler : HttpMessageHandler
    {
        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromException<HttpResponseMessage>(request.RequestUri?.AbsolutePath switch
            {
                "/timeout.png" => new TaskCanceledException(),
                "/fault.png" => new HttpRequestException(),
                _ => new InvalidOperationException("Unexpected fake download URL."),
            });
        }
    }

    /// <summary>Collects iteration diagnostics from background download workers.</summary>
    private sealed class IterationLogger : ILogger
    {
        /// <summary>Gets the captured messages.</summary>
        public ConcurrentQueue<string> Messages { get; } = new();

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception));
    }
}
