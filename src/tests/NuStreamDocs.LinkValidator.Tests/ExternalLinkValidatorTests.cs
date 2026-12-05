// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.RateLimiting;
using CsCheck;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.LinkValidator.Tests;

/// <summary>Exercises external validation through a local response fixture, without opening a connection.</summary>
public class ExternalLinkValidatorTests
{
    /// <summary>URL answered only by the fake transport.</summary>
    private const string FirstLink = "https://alpha.test/one";

    /// <summary>Second URL on the same host.</summary>
    private const string SecondLink = "https://alpha.test/two";

    /// <summary>Default user-agent identifying the HTTP validator.</summary>
    private const string UserAgent = "NuStreamDocs-LinkValidator/1.0";

    /// <summary>How many requests the two-link case makes.</summary>
    private const int TwoRequests = 2;

    /// <summary>Zero retries still performs the initial request and reports only failed HTTP responses.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ZeroRetriesStillChecksStatusAndHeaders(CancellationToken cancellationToken)
    {
        ConcurrentQueue<(HttpMethod Method, string Agent)> observed = new();
        using ExternalHttpFixture fixture = new((request, _) =>
        {
            observed.Enqueue((request.Method, request.Headers.UserAgent.ToString()));
            var status = request.RequestUri?.AbsoluteUri == FirstLink ? HttpStatusCode.OK : HttpStatusCode.NotFound;
            return Task.FromResult(new HttpResponseMessage(status));
        });

        var options = ExternalLinkValidatorOptions.Default with { MaxRetries = 0 };
        var diagnostics = await ExternalLinkValidator.ValidateAsync(ForLinks(FirstLink, SecondLink), options, fixture.Client, cancellationToken);
        await Assert.That(diagnostics.Length).IsEqualTo(1);
        await Assert.That(diagnostics[0].Link.Value).IsEqualTo(SecondLink);
        await Assert.That(diagnostics[0].SourcePage.Value).IsEqualTo("guide.html");
        await Assert.That(diagnostics[0].Message.Value).IsEqualTo($"HTTP 404 Not Found for {SecondLink}");
        await Assert.That(observed.Count).IsEqualTo(TwoRequests);
        foreach (var request in observed)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Head);
            await Assert.That(request.Agent).IsEqualTo(UserAgent);
        }
    }

    /// <summary>A transient server response is retried before reporting a link as broken.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RetriesServerErrorsBeforeReporting(CancellationToken cancellationToken)
    {
        var attempts = 0;
        using ExternalHttpFixture fixture = new((_, _) =>
        {
            var status = Interlocked.Increment(ref attempts) > 1 ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
            return Task.FromResult(new HttpResponseMessage(status));
        });

        var options = ExternalLinkValidatorOptions.Default with { MaxRetries = 1 };
        var diagnostics = await ExternalLinkValidator.ValidateAsync(ForLinks(FirstLink), options, fixture.Client, cancellationToken);
        await Assert.That(attempts).IsEqualTo(TwoRequests);
        await Assert.That(diagnostics).IsEmpty();
    }

    /// <summary>A transient response can recover only before the configured retry budget expires.</summary>
    /// <param name="cancellationToken">Cancels validation.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedRetryBudgetsMatchTransportAttempts(CancellationToken cancellationToken)
    {
        const int Samples = 12;
        const int MaxFailures = 2;
        await Gen.Select(Gen.Int[0, MaxFailures], Gen.Bool).SampleAsync(
            async (failures, allowRetry) =>
            {
                var attempts = 0;
                using ExternalHttpFixture fixture = new((_, _) =>
                {
                    attempts++;
                    var status = attempts <= failures ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK;
                    return Task.FromResult(new HttpResponseMessage(status));
                });
                var budget = allowRetry ? 1 : 0;
                var options = ExternalLinkValidatorOptions.Default with { MaxRetries = budget };
                var findings = await ExternalLinkValidator.ValidateAsync(ForLinks(FirstLink), options, fixture.Client, cancellationToken);
                await Assert.That(attempts).IsEqualTo(1 + Math.Min(failures, budget));
                await Assert.That(findings.Length).IsEqualTo(failures > budget ? 1 : 0);
                if (findings.Length != 0)
                {
                    await Assert.That(findings[0].Link.Value).IsEqualTo(FirstLink);
                    await Assert.That(findings[0].Message.Value).Contains("503");
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Requests to one host share its permit and wait for it before reaching the transport.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task HostRequestsWaitForASharedRateLimiter(CancellationToken cancellationToken)
    {
        var sent = 0;
        using ExternalHttpFixture fixture = new((_, _) =>
        {
            _ = Interlocked.Increment(ref sent);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        var options = ExternalLinkValidatorOptions.Default with { MaxRequestsPerHost = 1, MaxRetries = 0 };
        ConcurrencyLimiter? limiter = null;
        RateLimitLease? heldPermit = null;
        var check = ExternalLinkValidator.ValidateAsync(
            ForLinks(FirstLink, SecondLink),
            options,
            fixture.Client,
            settings =>
            {
                var limiterOptions = new ConcurrencyLimiterOptions { PermitLimit = settings.MaxRequestsPerHost, QueueLimit = TwoRequests, QueueProcessingOrder = QueueProcessingOrder.OldestFirst };
                ConcurrencyLimiter hostLimiter = new(limiterOptions);
                if (limiter is null)
                {
                    limiter = hostLimiter;
                    heldPermit = hostLimiter.AttemptAcquire();
                }

                return hostLimiter;
            },
            cancellationToken);

        long? queued;
        int sentBeforeRelease;
        using (heldPermit)
        {
            // The calls reach the limiter before yielding, so both waits are visible while the permit is held.
            queued = check.IsCompleted ? 0 : limiter?.GetStatistics()?.CurrentQueuedCount;
            sentBeforeRelease = Volatile.Read(ref sent);
        }

        var diagnostics = await check;
        await Assert.That(queued).IsEqualTo((long?)TwoRequests);
        await Assert.That(sentBeforeRelease).IsEqualTo(0);
        await Assert.That(diagnostics).IsEmpty();
        await Assert.That(sent).IsEqualTo(TwoRequests);
    }

    /// <summary>No transport is contacted for an empty inventory or an already canceled run.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task EmptyInventoryAndCanceledRunsDoNotSendRequests(CancellationToken cancellationToken)
    {
        using ExternalHttpFixture fixture = new(static (_, _) => throw new InvalidOperationException("No request was expected."));
        var options = ExternalLinkValidatorOptions.Default;
        await Assert.That(await ExternalLinkValidator.ValidateAsync(ForLinks(), options, fixture.Client, cancellationToken)).IsEmpty();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();
        await Assert.That(() => ExternalLinkValidator.ValidateAsync(ForLinks(FirstLink), options, fixture.Client, canceled.Token))
            .Throws<OperationCanceledException>();
    }

    /// <summary>Only the HTTP success class passes validation, including unnamed status values.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task StatusCodesFollowTheHttpSuccessClass(CancellationToken cancellationToken)
    {
        const int Samples = 128;
        const int FirstStatus = 100;
        const int LastStatus = 599;
        await Gen.Int[FirstStatus, LastStatus].SampleAsync(
            async status =>
            {
                using ExternalHttpFixture fixture = new((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)));
                var options = ExternalLinkValidatorOptions.Default with { MaxRetries = 0 };
                var diagnostics = await ExternalLinkValidator.ValidateAsync(ForLinks(FirstLink), options, fixture.Client, cancellationToken);
                var success = (HttpStatusCode)status is >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices;
                await Assert.That(diagnostics.Length).IsEqualTo(success ? 0 : 1);
                if (!success)
                {
                    await Assert.That(diagnostics[0].Link.Value).IsEqualTo(FirstLink);
                }
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>A network failure becomes a diagnostic when retry is disabled.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task NetworkErrorBecomesAFinding(CancellationToken cancellationToken)
    {
        using ExternalHttpFixture fixture = new(static (_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("Transport unavailable.")));
        var options = ExternalLinkValidatorOptions.Default with { MaxRetries = 0 };
        var diagnostics = await ExternalLinkValidator.ValidateAsync(ForLinks(FirstLink), options, fixture.Client, cancellationToken);
        await Assert.That(diagnostics.Length).IsEqualTo(1);
        await Assert.That(diagnostics[0].Message.Value).IsEqualTo("HttpRequestException: Transport unavailable.");
    }

    /// <summary>An individual request timeout reports a broken link without canceling the validation run.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RequestTimeoutBecomesAFinding(CancellationToken cancellationToken)
    {
        using ExternalHttpFixture fixture = new(static async (_, requestToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, requestToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var options = ExternalLinkValidatorOptions.Default with { MaxRetries = 0, RequestTimeoutSeconds = 1 };
        var diagnostics = await ExternalLinkValidator.ValidateAsync(ForLinks(FirstLink), options, fixture.Client, cancellationToken);
        await Assert.That(diagnostics.Length).IsEqualTo(1);
        await Assert.That(diagnostics[0].Link.Value).IsEqualTo(FirstLink);
        await Assert.That(diagnostics[0].Severity).IsEqualTo(LinkSeverity.Error);
    }

    /// <summary>A transient transport failure consumes a retry and can recover.</summary>
    /// <param name="timeout">Whether the first exception is an attempt timeout.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RetriesTemporaryTransportFailures(bool timeout, CancellationToken cancellationToken)
    {
        var attempts = 0;
        using ExternalHttpFixture fixture = new((_, _) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                return Task.FromException<HttpResponseMessage>(timeout ? new TaskCanceledException() : new HttpRequestException());
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        });
        var options = ExternalLinkValidatorOptions.Default with { MaxRetries = 1 };
        var diagnostics = await ExternalLinkValidator.ValidateAsync(ForLinks(FirstLink), options, fixture.Client, cancellationToken);
        await Assert.That(attempts).IsEqualTo(TwoRequests);
        await Assert.That(diagnostics).IsEmpty();
    }

    /// <summary>An unassigned status beyond the 5xx range is reported without consuming a retry.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task StatusOutsideServerErrorClassIsNotRetried(CancellationToken cancellationToken)
    {
        const HttpStatusCode UnknownStatus = (HttpStatusCode)650;
        var attempts = 0;
        using ExternalHttpFixture fixture = new((_, _) =>
        {
            attempts++;
            return Task.FromResult(new HttpResponseMessage(UnknownStatus));
        });
        var diagnostics = await ExternalLinkValidator.ValidateAsync(
            ForLinks(FirstLink),
            ExternalLinkValidatorOptions.Default,
            fixture.Client,
            cancellationToken);
        await Assert.That(attempts).IsEqualTo(1);
        await Assert.That(diagnostics.Length).IsEqualTo(1);
        await Assert.That(diagnostics[0].Message.Value).Contains("HTTP 650");
    }

    /// <summary>A canceled run stops an already-started request and does not turn user cancellation into a warning.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task CancelsAnInFlightRequest(CancellationToken cancellationToken)
    {
        const int RequestStartTimeoutSeconds = 5;
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using ExternalHttpFixture fixture = new(async (request, token) =>
        {
            _ = started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new(HttpStatusCode.OK);
        });

        var check = ExternalLinkValidator.ValidateAsync(ForLinks(FirstLink), ExternalLinkValidatorOptions.Default, fixture.Client, canceled.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(RequestStartTimeoutSeconds), cancellationToken);
        await canceled.CancelAsync();
        await Assert.That(() => check).Throws<OperationCanceledException>();
    }

    /// <summary>The plugin finalizes the same external diagnostics and preserves strict-mode log levels.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [NotInParallel]
    public async Task FinalizeLogsWarningsAndErrorsWithAFakeExternalClient(CancellationToken cancellationToken)
    {
        const int LinkValidationExitCode = 2;
        var site = Directory.CreateTempSubdirectory("nstd-links-finalize-");
        var savedExitCode = Environment.ExitCode;
        try
        {
            const string Html = $"""
                <a href="missing.html">Broken local link</a>
                <a href="{FirstLink}">Broken external link</a>
                """;
            await File.WriteAllTextAsync(Path.Combine(site.FullName, "index.html"), Html, cancellationToken);
            using ExternalHttpFixture fixture = new(static (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
            var settings = LinkValidatorOptions.Default with
            {
                StrictExternal = true,
                External = ExternalLinkValidatorOptions.Default with { MaxRetries = 0 },
            };
            RecordingLogger logger = new();
            LinkValidatorPlugin plugin = new(settings, () => fixture.Client, logger);
            await plugin.FinalizeAsync(new(site.FullName, []), cancellationToken);
            await Assert.That(plugin.Name.SequenceEqual("link-validator"u8)).IsTrue();
            await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
            await Assert.That(plugin.FinalizePriority).IsEqualTo(new(PluginBand.Late));
            await Assert.That(plugin.LastDiagnostics.Length).IsEqualTo(TwoRequests);
            await Assert.That(logger.Levels).Contains(LogLevel.Information);
            await Assert.That(logger.Levels).Contains(LogLevel.Warning);
            await Assert.That(logger.Levels).Contains(LogLevel.Error);
            await Assert.That(Environment.ExitCode).IsEqualTo(LinkValidationExitCode);
        }
        finally
        {
            Environment.ExitCode = savedExitCode;
            site.Delete(recursive: true);
        }
    }

    /// <summary>Creates one page inventory with explicit external URLs.</summary>
    /// <param name="urls">URLs to place in that page.</param>
    /// <returns>The in-memory site inventory.</returns>
    private static ValidationCorpus ForLinks(params string[] urls)
    {
        var page = ValidationCorpus.Scan("guide.html"u8.ToArray(), []) with { ExternalLinks = Array.ConvertAll(urls, Encoding.UTF8.GetBytes) };
        return ValidationCorpus.FromPages(new Dictionary<byte[], PageLinks>(ByteArrayComparer.Instance) { [page.PageUrl] = page });
    }

    /// <summary>Records the levels emitted during plugin finalization.</summary>
    private sealed class RecordingLogger : ILogger
    {
        /// <summary>Gets diagnostic levels sent by the plugin.</summary>
        public List<LogLevel> Levels { get; } = [];

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Levels.Add(logLevel);
    }

    /// <summary>Owns an HTTP client that never opens a socket.</summary>
    /// <param name="respond">Synthetic request handler.</param>
    private sealed class ExternalHttpFixture(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : IDisposable
    {
        /// <summary>Gets the client owned by this fixture.</summary>
        public HttpClient Client { get; } = new(new FakeHandler(respond));

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => Client.Dispose();

        /// <summary>Returns the test's response for each request.</summary>
        /// <param name="respond">Synthetic request handler.</param>
        private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
        {
            /// <inheritdoc />
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                respond(request, cancellationToken);
        }
    }
}
