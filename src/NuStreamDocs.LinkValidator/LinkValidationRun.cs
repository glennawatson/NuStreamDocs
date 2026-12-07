// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;

namespace NuStreamDocs.LinkValidator;

/// <summary>Shared parallel-fan-out for the per-page link validators.</summary>
internal static class LinkValidationRun
{
    /// <summary>Gets the completed result for a site with no references to validate.</summary>
    internal static Task<LinkDiagnostic[]> EmptyResult { get; } = Task.FromResult(Array.Empty<LinkDiagnostic>());

    /// <summary>Checks whether the selected validator has no references to inspect.</summary>
    /// <param name="site">Site being validated.</param>
    /// <param name="assets">Whether to check asset rather than page references.</param>
    /// <param name="parallelism">Requested degree of parallelism.</param>
    /// <param name="cancellationToken">Cancellation for the scan.</param>
    /// <returns>True when the validation can return an empty result without scheduling workers.</returns>
    internal static bool HasNoLinks(ValidationCorpus? site, bool assets, int parallelism, CancellationToken cancellationToken)
    {
        if (parallelism <= 0 || site is null)
        {
            return false;
        }

        foreach (var page in site.Pages)
        {
            if (cancellationToken.IsCancellationRequested || page is null || (assets ? page.InternalAssets : page.InternalLinks) is not [])
            {
                return false;
            }
        }

        return !cancellationToken.IsCancellationRequested;
    }

    /// <summary>Validates every page in <paramref name="corpus"/> in parallel and returns the combined diagnostics.</summary>
    /// <param name="corpus">The pre-built corpus.</param>
    /// <param name="parallelism">Maximum parallel page checks.</param>
    /// <param name="validatePage">Per-page validation step; receives the corpus, the page, and the shared diagnostic accumulator.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Diagnostics in arbitrary order.</returns>
    internal static async Task<LinkDiagnostic[]> ForEachPageAsync(
        ValidationCorpus corpus,
        int parallelism,
        Action<ValidationCorpus, PageLinks, ConcurrentBag<LinkDiagnostic>> validatePage,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parallelism);

        ConcurrentBag<LinkDiagnostic> diagnostics = [];
        ParallelOptions parallelOptions = new() { CancellationToken = cancellationToken, MaxDegreeOfParallelism = parallelism, };

        await Parallel.ForEachAsync(
            corpus.Pages,
            parallelOptions,
            (page, _) =>
            {
                validatePage(corpus, page, diagnostics);
                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);

        return diagnostics.ToArray();
    }
}
