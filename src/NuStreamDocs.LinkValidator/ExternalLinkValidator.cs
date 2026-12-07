// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.RateLimiting;
using NuStreamDocs.Common;
using Polly;

namespace NuStreamDocs.LinkValidator;

/// <summary>HTTP-checks every absolute URL recorded in a <see cref="ValidationCorpus"/>.</summary>
public static class ExternalLinkValidator
{
    /// <summary>Initial bucket capacity for per-host hit lists.</summary>
    private const int HostBucketCapacity = 8;

    /// <summary>Validates every external URL in <paramref name="corpus"/>.</summary>
    /// <param name="corpus">The pre-built corpus.</param>
    /// <param name="options">Rate-limit + retry configuration.</param>
    /// <param name="httpClient">HTTP client to use; the caller owns its lifetime.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Diagnostics in arbitrary order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Task<LinkDiagnostic[]> ValidateAsync(
        ValidationCorpus corpus,
        ExternalLinkValidatorOptions options,
        HttpClient httpClient,
        CancellationToken cancellationToken) => ValidateAsync(corpus, options, httpClient, null, cancellationToken);

    /// <summary>Validates external URLs, using a separate limiter for each host.</summary>
    /// <param name="corpus">External links to validate.</param>
    /// <param name="options">Rate-limit and retry settings.</param>
    /// <param name="httpClient">HTTP client to use; the caller owns its lifetime.</param>
    /// <param name="createHostLimiter">Creates a limiter owned by the validation run, or null to use the default.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Diagnostics in arbitrary order.</returns>
    internal static async Task<LinkDiagnostic[]> ValidateAsync(
        ValidationCorpus corpus,
        ExternalLinkValidatorOptions options,
        HttpClient httpClient,
        Func<ExternalLinkValidatorOptions, RateLimiter>? createHostLimiter,
        CancellationToken cancellationToken)
    {
        options.Validate();

        var byHost = BucketByHost(corpus);
        if (byHost.Count == 0)
        {
            return [];
        }

        ConcurrentBag<LinkDiagnostic> diagnostics = [];
        List<Task> hostTasks = [with(byHost.Count)];
        foreach (var urls in byHost.Values)
        {
            hostTasks.Add(ProcessHostAsync(urls, options, httpClient, diagnostics, createHostLimiter, cancellationToken));
        }

        await Task.WhenAll(hostTasks).ConfigureAwait(false);
        return diagnostics.ToArray();
    }

    /// <summary>Buckets every external URL in the corpus by host, recording each occurrence's source page.</summary>
    /// <param name="corpus">Corpus.</param>
    /// <returns>Map from host to per-URL hit list.</returns>
    internal static Dictionary<string, List<ExternalHit>> BucketByHost(ValidationCorpus corpus)
    {
        Dictionary<string, List<ExternalHit>> map = [with(StringComparer.OrdinalIgnoreCase)];
        for (var p = 0; p < corpus.Pages.Length; p++)
        {
            var page = corpus.Pages[p];
            string? sourcePageString = null;
            for (var i = 0; i < page.ExternalLinks.Length; i++)
            {
                var urlBytes = page.ExternalLinks[i];
                var url = Encoding.UTF8.GetString(urlBytes);
                if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed))
                {
                    continue;
                }

                sourcePageString ??= Encoding.UTF8.GetString(page.PageUrl);
                ref var bucket = ref CollectionsMarshal.GetValueRefOrAddDefault(map, parsed.Host, out _);
                bucket ??= [with(HostBucketCapacity)];
                bucket.Add(new(sourcePageString, url, parsed));
            }
        }

        return map;
    }

    /// <summary>Runs the per-host pipeline against every URL in the bucket.</summary>
    /// <param name="hits">URLs targeting this host.</param>
    /// <param name="options">Validator options.</param>
    /// <param name="httpClient">Shared HTTP client.</param>
    /// <param name="sink">Diagnostic accumulator.</param>
    /// <param name="createHostLimiter">Creates the limiter for the host, or null to use the default.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the per-host run.</returns>
    [SuppressMessage(
        "Reliability",
        "CA2025:Ensure tasks using 'IDisposable' instances complete before the instances are disposed",
        Justification = "Task.WhenAll(tasks) is awaited inside the using scope, so the SemaphoreSlim lives until every per-URL task has completed.")]
    private static async Task ProcessHostAsync(
        List<ExternalHit> hits,
        ExternalLinkValidatorOptions options,
        HttpClient httpClient,
        ConcurrentBag<LinkDiagnostic> sink,
        Func<ExternalLinkValidatorOptions, RateLimiter>? createHostLimiter,
        CancellationToken cancellationToken)
    {
        var limiter = createHostLimiter?.Invoke(options) ?? ExternalLinkPipelineFactory.CreateHostLimiter(options);
        await using var ownedLimiter = limiter.ConfigureAwait(false);
        var pipeline = ExternalLinkPipelineFactory.Create(options, limiter);
        using SemaphoreSlim concurrency = new(options.MaxConcurrencyPerHost, options.MaxConcurrencyPerHost);
        List<Task> tasks = [with(hits.Count)];
        for (var i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            tasks.Add(CheckOneAsync(hit, pipeline, httpClient, options, concurrency, sink, cancellationToken));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>Issues one HEAD request through the pipeline and records the result.</summary>
    /// <param name="hit">Source-page + URL pair.</param>
    /// <param name="pipeline">Polly pipeline.</param>
    /// <param name="httpClient">HTTP client.</param>
    /// <param name="options">Validator options.</param>
    /// <param name="concurrency">Per-host concurrency gate.</param>
    /// <param name="sink">Diagnostic accumulator.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the request.</returns>
    private static async Task CheckOneAsync(
        ExternalHit hit,
        ResiliencePipeline<HttpCheckResult> pipeline,
        HttpClient httpClient,
        ExternalLinkValidatorOptions options,
        SemaphoreSlim concurrency,
        ConcurrentBag<LinkDiagnostic> sink,
        CancellationToken cancellationToken)
    {
        await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await pipeline.ExecuteAsync(
                static async (state, ct) =>
                {
                    using HttpRequestMessage request = new(HttpMethod.Head, state.Hit.Uri);
                    request.Headers.UserAgent.ParseAdd(state.Options.UserAgent);

                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(state.Options.RequestTimeoutSeconds));
                    using var response = await state.Client
                        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                        .ConfigureAwait(false);
                    return new HttpCheckResult(response.StatusCode, response.ReasonPhrase);
                },
                (Hit: hit, Client: httpClient, Options: options),
                cancellationToken).ConfigureAwait(false);

            if (result.StatusCode is < HttpStatusCode.OK or >= HttpStatusCode.MultipleChoices)
            {
                sink.Add(new(hit.SourcePage, hit.Url, LinkSeverity.Error, BuildHttpErrorMessage(result, hit.Url)));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            sink.Add(new(
                hit.SourcePage,
                hit.Url,
                LinkSeverity.Error,
                StringCompose.Concat(ex.GetType().Name, ": ", ex.Message)));
        }
        finally
        {
            _ = concurrency.Release();
        }
    }

    /// <summary>Describes the HTTP response that made a link fail.</summary>
    /// <param name="result">Final HTTP response.</param>
    /// <param name="url">Source link URL.</param>
    /// <returns>Composed message.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ApiCompatString BuildHttpErrorMessage(in HttpCheckResult result, UrlPath url) =>
        StringCompose.ConcatInt(
            "HTTP ",
            (int)result.StatusCode,
            StringCompose.Concat(" ", result.ReasonPhrase, " for ", url.Value));

    /// <summary>One external-URL occurrence: source page plus the parsed URI.</summary>
    /// <param name="SourcePage">Page URL the link came from.</param>
    /// <param name="Url">Raw URL.</param>
    /// <param name="Uri">Parsed URI.</param>
    internal readonly record struct ExternalHit(UrlPath SourcePage, UrlPath Url, Uri Uri);

    /// <summary>HTTP outcome retained after disposing a response.</summary>
    /// <param name="StatusCode">HTTP status code.</param>
    /// <param name="ReasonPhrase">HTTP reason phrase.</param>
    internal readonly record struct HttpCheckResult(HttpStatusCode StatusCode, ApiCompatString ReasonPhrase)
    {
        /// <summary>Highest status code in the HTTP server error class.</summary>
        private const int LastServerError = 599;

        /// <summary>Gets whether the server should be tried again.</summary>
        internal bool IsServerError => StatusCode is >= HttpStatusCode.InternalServerError && (int)StatusCode <= LastServerError;
    }
}
