// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Serve.Logging;

namespace NuStreamDocs.Serve;

/// <summary>Builder-extension surface for the watch / dev-server pipeline.</summary>
/// <remarks>
/// Example:
/// <code>
/// await new DocBuilder()
///     .WithInput("docs").WithOutput("site")
///     .UseMaterialTheme().UseNav()
///     .WatchAndServeAsync();
/// </code>
/// </remarks>
public static class DocBuilderServeExtensions
{
    /// <summary>Extension members for <c>DocBuilder</c>.</summary>
    /// <param name="builder">Builder to run and watch.</param>
    extension(DocBuilder builder)
    {
        /// <summary>Runs an initial build, starts the dev server, then loops on file-system changes — rebuilding and signaling connected browsers.</summary>
        /// <returns>Async task that completes when the loop exits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task WatchAndServeAsync() =>
            builder.WatchAndServeAsync(WatchAndServeOptions.Default, NullLogger.Instance, CancellationToken.None);

        /// <summary>Runs the watch + serve loop with explicit cancellation.</summary>
        /// <param name="cancellationToken">Cancellation token; cancellation triggers graceful shutdown.</param>
        /// <returns>Async task.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task WatchAndServeAsync(in CancellationToken cancellationToken) =>
            builder.WatchAndServeAsync(WatchAndServeOptions.Default, NullLogger.Instance, cancellationToken);

        /// <summary>Runs the watch + serve loop with options-customization.</summary>
        /// <param name="configure">Function that receives <see cref="WatchAndServeOptions.Default"/> and returns the customized set.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Async task.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task WatchAndServeAsync(
            Func<WatchAndServeOptions, WatchAndServeOptions> configure,
            in CancellationToken cancellationToken) =>
            builder.WatchAndServeAsync(configure(WatchAndServeOptions.Default), NullLogger.Instance, cancellationToken);

        /// <summary>Runs the watch + serve loop with options + logger.</summary>
        /// <param name="configure">Options customization.</param>
        /// <param name="logger">Logger that receives lifecycle events.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Async task.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task WatchAndServeAsync(
            Func<WatchAndServeOptions, WatchAndServeOptions> configure,
            ILogger logger,
            in CancellationToken cancellationToken) =>
            builder.WatchAndServeAsync(configure(WatchAndServeOptions.Default), logger, cancellationToken);

        /// <summary>Most-specific overload — every other entry point delegates here.</summary>
        /// <param name="options">Resolved watch + serve options.</param>
        /// <param name="logger">Logger.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Async task.</returns>
        [SuppressMessage(
            "ReSharper",
            "AccessToDisposedClosure",
            Justification = "Handler unregistered in finally before linkedCts dispose; catch ObjectDisposedException guards SIGINT race.")]
        public async Task WatchAndServeAsync(
            WatchAndServeOptions options,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            // Link the supplied token with an internal Ctrl+C handler. Callers that pass CancellationToken.None
            // (e.g. Nuke's Serve target) still need an exit path on console interrupt — without this the
            // `await foreach` over the watcher never observes cancellation and the process hangs.
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var combinedToken = linkedCts.Token;
            ConsoleCancelEventHandler consoleHandler = (_, args) => CancelFromConsole(linkedCts, args);
            Console.CancelKeyPress += consoleHandler;

            try
            {
                // Initial build: synchronous in the lifecycle so the host has something to serve immediately.
                await builder.BuildAsync(combinedToken).ConfigureAwait(false);

                LiveReloadBroker broker = new();
                var app = await DevServer.StartAsync(builder.OutputRoot, options, broker, combinedToken)
                    .ConfigureAwait(false);
                var url = DevServer.BuildUrl(options);

                Exception? watchFailure = null;
                try
                {
                    using WatchLoop watcher = new(
                        builder.InputRoot,
                        options.WatchOutput ? builder.OutputRoot : default(DirectoryPath?),
                        options.DebounceMs,
                        options.IgnoredPathSegments,
                        logger);
                    ServeLoggingHelper.LogServerStart(logger, url.Value, builder.InputRoot.Value, builder.OutputRoot.Value);
                    WatchAndServeLifecycle.TryOpenBrowser(options.OpenBrowser, url, Process.Start);

                    await foreach (var changes in watcher.WaitAsync(combinedToken).ConfigureAwait(false))
                    {
                        await WatchAndServeLifecycle.RebuildAndSignalAsync(builder, broker, logger, changes, combinedToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Expected on Ctrl+C / token cancellation; fall through to shutdown.
                }
                catch (Exception error)
                {
                    watchFailure = error;
                }

                await WatchAndServeLifecycle.StopServerAsync(app, broker, logger).ConfigureAwait(false);
                var dispatch = watchFailure is null ? null : ExceptionDispatchInfo.Capture(watchFailure);
                dispatch?.Throw();
            }
            finally
            {
                Console.CancelKeyPress -= consoleHandler;
            }
        }
    }

    /// <summary>Requests watch-loop cancellation instead of letting the console terminate the process.</summary>
    /// <param name="source">Cancellation source owned by the watch loop.</param>
    /// <param name="args">Console interrupt event.</param>
    private static void CancelFromConsole(CancellationTokenSource source, ConsoleCancelEventArgs args)
    {
        args.Cancel = true;
        WatchAndServeLifecycle.RequestCancellation(source);
    }
}
