// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Serve.Logging;

namespace NuStreamDocs.Serve;

/// <summary>Coordinates rebuild, browser launch, and shutdown operations for the development server.</summary>
internal static class WatchAndServeLifecycle
{
    /// <summary>Maximum graceful shutdown time in seconds.</summary>
    private const int ShutdownTimeoutSeconds = 2;

    /// <summary>Requests cancellation even when an interrupt races with watch-loop disposal.</summary>
    /// <param name="source">Cancellation source owned by the watch loop.</param>
    internal static void RequestCancellation(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The interrupt may have entered just before the watch loop unsubscribed.
        }
    }

    /// <summary>Stops the development server within the shutdown budget.</summary>
    /// <param name="app">Server to stop and dispose.</param>
    /// <param name="broker">Live-reload connections to abort.</param>
    /// <param name="logger">Logger for server diagnostics.</param>
    /// <returns>A task that completes after disposal.</returns>
    internal static async Task StopServerAsync(WebApplication app, LiveReloadBroker broker, ILogger logger)
    {
        ServeLoggingHelper.LogServerStopping(logger);
        broker.AbortAll();

        using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(ShutdownTimeoutSeconds));
        try
        {
            await app.StopAsync(stopCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Disposal closes connections that outlive the graceful shutdown budget.
        }

        await app.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Runs one rebuild and signals connected browsers when it succeeds.</summary>
    /// <param name="builder">Builder to drive.</param>
    /// <param name="broker">Live-reload connections.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="changes">Changed paths in this debounce window.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Async task.</returns>
    internal static async Task RebuildAndSignalAsync(
        DocBuilder builder,
        LiveReloadBroker broker,
        ILogger logger,
        HashSet<FilePath> changes,
        CancellationToken cancellationToken)
    {
        ServeLoggingHelper.LogRebuildStart(logger, changes.Count);
        var started = Stopwatch.GetTimestamp();
        try
        {
            await builder.BuildAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            ServeLoggingHelper.LogRebuildFailed(logger, ex);
            return;
        }

        var elapsed = Stopwatch.GetElapsedTime(started);
        var sent = await broker.ReloadAllAsync().ConfigureAwait(false);
        ServeLoggingHelper.LogRebuildComplete(logger, (long)elapsed.TotalMilliseconds, sent);
    }

    /// <summary>Opens the URL in its default browser when enabled and tolerates a missing launcher.</summary>
    /// <param name="enabled">Whether a browser should open.</param>
    /// <param name="url">URL to open.</param>
    /// <param name="start">Starts the configured process.</param>
    internal static void TryOpenBrowser(bool enabled, in UrlPath url, Func<ProcessStartInfo, Process?> start)
    {
        if (!enabled)
        {
            return;
        }

        try
        {
            ProcessStartInfo psi = new() { FileName = url, UseShellExecute = true };
            _ = start(psi);
        }
        catch (Win32Exception)
        {
            // The platform may not have a registered browser.
        }
        catch (FileNotFoundException)
        {
            // The configured launcher may have been removed.
        }
    }
}
