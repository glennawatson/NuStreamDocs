// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Threading.RateLimiting;
using Polly;

namespace NuStreamDocs.LinkValidator;

/// <summary>Builds the Polly pipeline (sliding-window rate limit + exponential-backoff retry) used by <see cref="ExternalLinkValidator"/>.</summary>
internal static class ExternalLinkPipelineFactory
{
    /// <summary>Creates the shared rate limiter for a host.</summary>
    /// <param name="options">Validator options.</param>
    /// <returns>The caller-owned rate limiter.</returns>
    internal static SlidingWindowRateLimiter CreateHostLimiter(ExternalLinkValidatorOptions options) => new(new()
    {
        PermitLimit = options.MaxRequestsPerHost,
        Window = TimeSpan.FromSeconds(options.WindowSeconds),
        SegmentsPerWindow = options.WindowSeconds,
        QueueLimit = int.MaxValue,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
    });

    /// <summary>Creates a configured pipeline for <paramref name="options"/>.</summary>
    /// <param name="options">Validator options.</param>
    /// <param name="limiter">Rate limiter shared across this host's requests and retries.</param>
    /// <returns>The configured pipeline.</returns>
    internal static ResiliencePipeline<ExternalLinkValidator.HttpCheckResult> Create(ExternalLinkValidatorOptions options, RateLimiter limiter)
    {
        ResiliencePipelineBuilder<ExternalLinkValidator.HttpCheckResult> builder = new();
        if (options.MaxRetries > 0)
        {
            _ = builder.AddRetry(new()
            {
                MaxRetryAttempts = options.MaxRetries,
                Delay = TimeSpan.FromSeconds(1),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = static args => ValueTask.FromResult(
                    args.Outcome.Exception is HttpRequestException or TaskCanceledException || args.Outcome.Result.IsServerError),
            });
        }

        // The limiter is inside the retry strategy so that retries also consume permits.
        return builder.AddRateLimiter(limiter).Build();
    }
}
