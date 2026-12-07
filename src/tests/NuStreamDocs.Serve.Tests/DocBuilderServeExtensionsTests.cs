// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;

namespace NuStreamDocs.Serve.Tests;

/// <summary>Tests build, watcher, and shutdown behavior through the serve extensions.</summary>
public class DocBuilderServeExtensionsTests
{
    /// <summary>Diagnostic ID emitted when the server starts listening.</summary>
    private const int StartedEvent = 8001;

    /// <summary>Diagnostic ID emitted when a rebuild begins.</summary>
    private const int RebuildStartedEvent = 8002;

    /// <summary>Diagnostic ID emitted when a rebuild completes.</summary>
    private const int RebuiltEvent = 8003;

    /// <summary>Diagnostic ID emitted when a rebuild fails.</summary>
    private const int RebuildFailedEvent = 8004;

    /// <summary>Diagnostic ID emitted when the watcher accepts a file change.</summary>
    private const int WatchEvent = 8005;

    /// <summary>Diagnostic ID emitted during server shutdown.</summary>
    private const int StoppingEvent = 8006;

    /// <summary>Upper bound for the loopback and watcher tests.</summary>
    private const int LifecycleTimeoutSeconds = 8;

    /// <summary>Debounce window for the end-to-end rebuild path.</summary>
    private const int DebounceMilliseconds = 35;

    /// <summary>Follows an observed server-start event while waiting for watcher registration.</summary>
    private const int WatcherPollMilliseconds = 75;

    /// <summary>Root Markdown document used in lifecycle tests.</summary>
    private const string IndexSource = "index.md";

    /// <summary>Child-only path used to report that the console handler is installed.</summary>
    private const string InterruptReadyPathVariable = "NUSTREAMDOCS_SERVE_INTERRUPT_TEST_READY";

    /// <summary>Microsoft.Testing.Platform exit code for a session canceled by SIGINT.</summary>
    private const int CanceledTestSessionExitCode = 3;

    /// <summary>Child marker proving the server stopped before its independent deadline.</summary>
    private const string InterruptHandled = "stopped";

    /// <summary>Watching a generated page publishes its initial content, replaces it after a save, and stops after cancellation.</summary>
    /// <param name="cancellationToken">Cancels the live build and watcher.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedSavesReplaceTheServedPage(CancellationToken cancellationToken)
    {
        const int Examples = 8;
        const int MaxLength = 20;
        var text = Gen.String[Gen.Char['a', 'z'], 1, MaxLength];
        return Gen.Select(text, text, Gen.Bool).SampleAsync(
            async (slug, content, pretty) =>
            {
                using ServeWorkspace workspace = new();
                var stem = $"topic-{slug}";
                var source = Path.Combine(workspace.Input, $"{stem}.md");
                var output = pretty
                    ? Path.Combine(workspace.Output, stem, "index.html")
                    : Path.Combine(workspace.Output, $"{stem}.html");
                var initial = $"Before {content}";
                var updated = $"After {content}";
                await File.WriteAllTextAsync(source, initial, cancellationToken);
                var builder = new DocBuilder().WithInput(workspace.Input).WithOutput(workspace.Output).UseDirectoryUrls(pretty);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(LifecycleTimeoutSeconds));
                using var stopping = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                ServeEventLogger logger = new();
                var running = builder.WatchAndServeAsync(
                    static options => options with { Port = 0, DebounceMs = DebounceMilliseconds, OpenBrowser = false, WatchOutput = false },
                    logger,
                    stopping.Token);
                string before;
                string after;
                try
                {
                    await logger.WaitForAsync(StartedEvent, timeout.Token);
                    before = await File.ReadAllTextAsync(output, timeout.Token);
                    await SaveUntilEventAsync(source, updated, logger, RebuiltEvent, timeout.Token);
                    after = await File.ReadAllTextAsync(output, timeout.Token);
                }
                finally
                {
                    await stopping.CancelAsync();
                    await running;
                }

                return before.Contains(initial, StringComparison.Ordinal)
                    && after.Contains(updated, StringComparison.Ordinal)
                    && !after.Contains(initial, StringComparison.Ordinal)
                    && logger.Saw(StoppingEvent);
            },
            seed: "0000007mYRGG",
            iter: Examples,
            threads: 1);
    }

    /// <summary>The parameterless overload delegates into the pipeline and surfaces missing-input validation without leaking a background server.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SingleArgOverloadReturnsTask()
    {
        DocBuilder unconfigured = new();
        await Assert.That(() => unconfigured.WatchAndServeAsync()).Throws<Exception>();
    }

    /// <summary>The cancellation-token overload honors a pre-cancelled token at the initial-build step.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CancellationTokenOverloadHonorsPreCancelledToken()
    {
        var builder = NewBuilder();
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        await Assert.That(() => builder.WatchAndServeAsync(cts.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>The configure-only overload runs the customization once and honors the pre-cancelled token.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConfigureOverloadInvokesCustomization()
    {
        var builder = NewBuilder();
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        var invocations = 0;

        WatchAndServeOptions Configure(WatchAndServeOptions o)
        {
            invocations++;
            return o with { OpenBrowser = false };
        }

        await Assert.That(() => builder.WatchAndServeAsync(Configure, cts.Token)).Throws<OperationCanceledException>();
        await Assert.That(invocations).IsEqualTo(1);
    }

    /// <summary>The configure + logger overload also runs the customization once.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConfigureAndLoggerOverloadInvokesCustomization()
    {
        var builder = NewBuilder();
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        var invocations = 0;

        WatchAndServeOptions Configure(WatchAndServeOptions o)
        {
            invocations++;
            return o with { OpenBrowser = false };
        }

        await Assert.That(() => builder.WatchAndServeAsync(Configure, NullLogger.Instance, cts.Token))
            .Throws<OperationCanceledException>();
        await Assert.That(invocations).IsEqualTo(1);
    }

    /// <summary>A console interrupt stops a real server without terminating its host process.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task WatchAndServeAsync_StopsOnConsoleInterrupt(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            Skip.Test("Sending SIGINT to one process requires a POSIX host.");
        }

        var readyPath = Environment.GetEnvironmentVariable(InterruptReadyPathVariable);
        if (readyPath is not null)
        {
            // The child runner also receives SIGINT. Its cancellation must not stop the server under test.
            using var childDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(LifecycleTimeoutSeconds));
            await ServeUntilInterruptedAsync(readyPath, childDeadline.Token);
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(LifecycleTimeoutSeconds));
        using ServeWorkspace workspace = new();
        await InterruptChildAsync(Path.Combine(workspace.Input, "interrupt-ready"), timeout.Token);
    }

    /// <summary>A file change rebuilds the running site and request cancellation stops the server.</summary>
    /// <param name="watchOutput">Whether to filter output events.</param>
    /// <param name="cancelDuringRebuild">Whether cancellation interrupts the rebuild notification callback.</param>
    /// <param name="failDuringRebuild">Whether a failing diagnostic interrupts the watch loop.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(true, false, false)]
    [Arguments(false, false, false)]
    [Arguments(true, true, false)]
    [Arguments(true, false, true)]
    public async Task WatchAndServeAsync_RebuildsOnSaveAndStopsOnCancellation(
        bool watchOutput,
        bool cancelDuringRebuild,
        bool failDuringRebuild,
        CancellationToken cancellationToken)
    {
        using ServeWorkspace workspace = new();
        var pagePath = Path.Combine(workspace.Input, IndexSource);
        await File.WriteAllTextAsync(pagePath, "Initial page.", cancellationToken);
        var builder = new DocBuilder().WithInput(workspace.Input).WithOutput(workspace.Output);
        var options = WatchAndServeOptions.Default with
        {
            Port = 0,
            DebounceMs = DebounceMilliseconds,
            OpenBrowser = false,
            WatchOutput = watchOutput,
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(LifecycleTimeoutSeconds));
        var token = timeout.Token;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(token);
        var rebuildFailure = failDuringRebuild ? new InvalidOperationException("Rebuild diagnostic sink failed.") : null;
        ServeEventLogger logger = new() { CancelOnRebuild = cancelDuringRebuild ? stopping : null, RebuildFailure = rebuildFailure };
        var serving = builder.WatchAndServeAsync(options, logger, stopping.Token);
        var rebuildCompletes = !cancelDuringRebuild && !failDuringRebuild;
        try
        {
            await logger.WaitForAsync(StartedEvent, token);
            const string Updated = "Updated page from the watched file.";
            var expectedSignal = rebuildCompletes ? RebuiltEvent : StoppingEvent;
            await SaveUntilEventAsync(pagePath, Updated, logger, expectedSignal, token);

            if (rebuildCompletes)
            {
                var html = await File.ReadAllTextAsync(Path.Combine(workspace.Output, "index.html"), token);
                await Assert.That(html).Contains(Updated);
            }

            await Assert.That(logger.Saw(RebuildStartedEvent)).IsTrue();
            await Assert.That(logger.Saw(RebuiltEvent)).IsEqualTo(rebuildCompletes);
        }
        finally
        {
            await stopping.CancelAsync();
            if (rebuildFailure is not null)
            {
                var observed = await Assert.That(() => serving).Throws<InvalidOperationException>();
                await Assert.That(observed).IsSameReferenceAs(rebuildFailure);
            }
            else
            {
                await serving;
            }
        }

        await Assert.That(logger.Saw(StoppingEvent)).IsTrue();
    }

    /// <summary>Failed rebuilds are reported; cancellation returns without a failure or reload signal.</summary>
    /// <param name="cancel">Whether cancellation is requested before building.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RebuildAndSignalAsync_DoesNotReloadAfterAnAbortedBuild(bool cancel, CancellationToken cancellationToken)
    {
        using ServeWorkspace workspace = new();
        var outputRoot = workspace.Output;
        if (!cancel)
        {
            outputRoot = Path.Combine(outputRoot, "not-a-directory");
            await File.WriteAllTextAsync(outputRoot, "A file occupying the output path.", cancellationToken);
        }

        var builder = new DocBuilder().WithInput(workspace.Input).WithOutput(outputRoot);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (cancel)
        {
            await stopping.CancelAsync();
        }

        ServeEventLogger logger = new();
        await WatchAndServeLifecycle.RebuildAndSignalAsync(builder, new(), logger, [IndexSource], stopping.Token);

        await Assert.That(logger.Saw(RebuildStartedEvent)).IsTrue();
        await Assert.That(logger.Saw(RebuildFailedEvent)).IsEqualTo(!cancel);
        await Assert.That(logger.Saw(RebuiltEvent)).IsFalse();
    }

    /// <summary>The browser flag and launcher errors are handled without opening a desktop process.</summary>
    /// <param name="enabled">Whether to call the process seam.</param>
    /// <param name="failure">Launcher failure to simulate.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false, null)]
    [Arguments(true, null)]
    [Arguments(true, "native")]
    [Arguments(true, "missing")]
    public async Task TryOpenBrowser_UsesTheDefaultHandlerWhenEnabled(bool enabled, string? failure)
    {
        const string Url = "http://127.0.0.1:8000";
        ProcessStartInfo? received = null;
        WatchAndServeLifecycle.TryOpenBrowser(enabled, Url, start =>
        {
            received = start;
            return failure switch
            {
                "native" => throw new Win32Exception(),
                "missing" => throw new FileNotFoundException(),
                _ => null
            };
        });

        await Assert.That(received?.UseShellExecute).IsEqualTo(enabled ? true : (bool?)null);
        await Assert.That(received?.FileName).IsEqualTo(enabled ? Url : null);
    }

    /// <summary>Interrupts request cancellation even if shutdown already disposed the source.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RequestCancellation_ToleratesACompletedWatchLoop()
    {
        using CancellationTokenSource source = new();
        WatchAndServeLifecycle.RequestCancellation(source);
        await Assert.That(source.IsCancellationRequested).IsTrue();

        CancellationTokenSource completed = new();
        completed.Dispose();
        WatchAndServeLifecycle.RequestCancellation(completed);
    }

    /// <summary>The host is disposed even if a service cancels graceful shutdown.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task StopServerAsync_DisposesTheHostAfterCanceledShutdown(CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.ConfigureKestrel(static kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        ShutdownService service = new();
        _ = builder.Services.AddSingleton<IHostedService>(_ => service);
        var app = builder.Build();
        try
        {
            await app.StartAsync(cancellationToken);
            ServeEventLogger logger = new();
            await WatchAndServeLifecycle.StopServerAsync(app, new(), logger);
            await Assert.That(service.DidDispose).IsTrue();
            await Assert.That(logger.Saw(StoppingEvent)).IsTrue();
        }
        finally
        {
            if (!service.DidDispose)
            {
                await app.DisposeAsync();
            }
        }
    }

    /// <summary>Interrupts only the isolated test child after the server has started.</summary>
    /// <param name="readyPath">File created when the child can receive the interrupt.</param>
    /// <param name="cancellationToken">Upper bound for the child process.</param>
    /// <returns>The asynchronous test.</returns>
    /// <exception cref="InvalidOperationException">The test child or signal sender could not start.</exception>
    private static async Task InterruptChildAsync(string readyPath, CancellationToken cancellationToken)
    {
        var executable = Path.Combine(AppContext.BaseDirectory, typeof(DocBuilderServeExtensionsTests).Assembly.GetName().Name!);
        ProcessStartInfo start = new(executable) { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("--treenode-filter");
        start.ArgumentList.Add($"/*/*/{nameof(DocBuilderServeExtensionsTests)}/{nameof(WatchAndServeAsync_StopsOnConsoleInterrupt)}");
        start.ArgumentList.Add("--results-directory");
        start.ArgumentList.Add(Path.GetDirectoryName(readyPath)!);
        start.Environment[InterruptReadyPathVariable] = readyPath;

        using var child = Process.Start(start) ?? throw new InvalidOperationException("The isolated test child could not start.");
        var stdout = child.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = child.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            using var polls = new PeriodicTimer(TimeSpan.FromMilliseconds(WatcherPollMilliseconds));
            while (!File.Exists(readyPath) && !child.HasExited)
            {
                _ = await polls.WaitForNextTickAsync(cancellationToken);
            }

            if (!child.HasExited)
            {
                ProcessStartInfo signal = new("/bin/kill");
                signal.ArgumentList.Add("-s");
                signal.ArgumentList.Add("INT");
                signal.ArgumentList.Add(child.Id.ToString(CultureInfo.InvariantCulture));
                using var sender = Process.Start(signal) ?? throw new InvalidOperationException("The interrupt could not be sent.");
                await Assert.That(await ReadExitCodeAsync(sender, cancellationToken)).IsEqualTo(0);
            }

            var exitCode = await ReadExitCodeAsync(child, cancellationToken);
            var output = (await stdout) + (await stderr);
            await Assert.That(exitCode is 0 or CanceledTestSessionExitCode).IsTrue().Because(output);
            await Assert.That(File.Exists(readyPath)).IsTrue().Because(output);
            var outcome = await File.ReadAllTextAsync(readyPath, cancellationToken);
            await Assert.That(outcome).IsEqualTo(InterruptHandled).Because(output);
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }
        }
    }

    /// <summary>Waits for a process to exit and returns its exit code.</summary>
    /// <param name="process">Process whose completion is required.</param>
    /// <param name="cancellationToken">Upper bound for the process.</param>
    /// <returns>The child process exit code.</returns>
    private static async Task<int> ReadExitCodeAsync(Process process, CancellationToken cancellationToken)
    {
#if NET11_0_OR_GREATER
        var status = await process.WaitForExitStatusAsync(cancellationToken);
        return status.ExitCode;
#else
        await process.WaitForExitAsync(cancellationToken);
        return process.ExitCode;
#endif
    }

    /// <summary>Reports readiness in the isolated child and waits for a real interrupt to stop the server.</summary>
    /// <param name="readyPath">File that signals the running server is ready to interrupt.</param>
    /// <param name="cancellationToken">Upper bound for receiving the interrupt.</param>
    /// <returns>The asynchronous test.</returns>
    private static async Task ServeUntilInterruptedAsync(string readyPath, CancellationToken cancellationToken)
    {
        using ServeWorkspace workspace = new();
        await File.WriteAllTextAsync(Path.Combine(workspace.Input, IndexSource), "Initial page.", cancellationToken);
        var builder = new DocBuilder().WithInput(workspace.Input).WithOutput(workspace.Output);
        var options = WatchAndServeOptions.Default with { Port = 0, OpenBrowser = false };
        ServeEventLogger logger = new();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var serving = builder.WatchAndServeAsync(options, logger, stopping.Token);
        try
        {
            await logger.WaitForAsync(StartedEvent, cancellationToken);
            await File.WriteAllTextAsync(readyPath, string.Empty, cancellationToken);
            await serving.WaitAsync(cancellationToken);
            await Assert.That(logger.Saw(StoppingEvent)).IsTrue();
            await Assert.That(stopping.IsCancellationRequested).IsFalse();
            await File.WriteAllTextAsync(readyPath, InterruptHandled, cancellationToken);
        }
        finally
        {
            await stopping.CancelAsync();
            await serving;
        }
    }

    /// <summary>Repeats the save until the watcher has registered and processed the change.</summary>
    /// <param name="path">Source file to write.</param>
    /// <param name="content">New Markdown content.</param>
    /// <param name="logger">Lifecycle event observer.</param>
    /// <param name="expectedSignal">Diagnostic that confirms the watcher saw the change.</param>
    /// <param name="cancellationToken">Upper bound for the wait.</param>
    /// <returns>The asynchronous save sequence.</returns>
    private static async Task SaveUntilEventAsync(
        string path,
        string content,
        ServeEventLogger logger,
        int expectedSignal,
        CancellationToken cancellationToken)
    {
        var stagingRoot = Path.GetDirectoryName(Path.GetDirectoryName(path)!)!;
        var stagingPath = Path.Combine(stagingRoot, $"save-{Guid.NewGuid():N}.tmp");
        while (!logger.Saw(WatchEvent) && !logger.Saw(RebuildStartedEvent) && !logger.Saw(expectedSignal))
        {
            await File.WriteAllTextAsync(stagingPath, content, cancellationToken);
            File.Move(stagingPath, path, overwrite: true);
            using var retryWindow = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            retryWindow.CancelAfter(TimeSpan.FromMilliseconds(WatcherPollMilliseconds));
            try
            {
                await logger.WaitForAsync(WatchEvent, retryWindow.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Repeat the atomic replace if an OS watcher had not finished attaching yet.
            }
        }

        await logger.WaitForAsync(expectedSignal, cancellationToken);
    }

    /// <summary>Builds a minimal <see cref="DocBuilder"/> pointed at scratch directories for argument validation.</summary>
    /// <returns>A configured builder.</returns>
    private static DocBuilder NewBuilder()
    {
        var input = Path.Combine(Path.GetTempPath(), $"smd-serve-in-{Guid.NewGuid():N}");
        var output = Path.Combine(Path.GetTempPath(), $"smd-serve-out-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(input);
        return new DocBuilder().WithInput(input).WithOutput(output);
    }

    /// <summary>Signals that a particular serve diagnostic has been recorded.</summary>
    private sealed class ServeEventLogger : ILogger
    {
        /// <summary>Recorded events, including waiters registered before a message arrives.</summary>
        private readonly ConcurrentDictionary<int, TaskCompletionSource> _events = new();

        /// <summary>Gets the optional source to cancel from a rebuild notification.</summary>
        public CancellationTokenSource? CancelOnRebuild { get; init; }

        /// <summary>Gets the optional failure to throw from a rebuild notification.</summary>
        public InvalidOperationException? RebuildFailure { get; init; }

        /// <summary>Waits for a diagnostic to be logged.</summary>
        /// <param name="id">Expected diagnostic ID.</param>
        /// <param name="cancellationToken">Cancellation for the wait.</param>
        /// <returns>The corresponding wait.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task WaitForAsync(int id, CancellationToken cancellationToken) => Find(id).Task.WaitAsync(cancellationToken);

        /// <summary>Returns whether a diagnostic has already been logged.</summary>
        /// <param name="id">Diagnostic ID.</param>
        /// <returns>Whether the diagnostic was logged.</returns>
        public bool Saw(int id) => _events.TryGetValue(id, out var ready) && ready.Task.IsCompletedSuccessfully;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => logLevel is not LogLevel.None;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _ = Find(eventId.Id).TrySetResult();
            if (eventId.Id != RebuildStartedEvent)
            {
                return;
            }

            if (RebuildFailure is { } error)
            {
                throw error;
            }

            if (CancelOnRebuild is not { } stopping)
            {
                return;
            }

            stopping.Cancel();
            stopping.Token.ThrowIfCancellationRequested();
        }

        /// <summary>Returns the signal associated with a diagnostic.</summary>
        /// <param name="id">Diagnostic ID.</param>
        /// <returns>The signal notified by the logger.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private TaskCompletionSource Find(int id) =>
            _events.GetOrAdd(id, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    /// <summary>Provides isolated input and output directories for a serve lifecycle.</summary>
    private sealed class ServeWorkspace : IDisposable
    {
        /// <summary>Root directory owned by this fixture.</summary>
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("serve-lifecycle-");

        /// <summary>Initializes a new instance of the <see cref="ServeWorkspace"/> class.</summary>
        public ServeWorkspace()
        {
            Input = _root.CreateSubdirectory("docs").FullName;
            Output = _root.CreateSubdirectory("site").FullName;
        }

        /// <summary>Gets the root of the source site.</summary>
        public string Input { get; }

        /// <summary>Gets the generated site directory.</summary>
        public string Output { get; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => _root.Delete(true);
    }

    /// <summary>A hosted service that cannot complete graceful shutdown.</summary>
    private sealed class ShutdownService : IHostedService, IDisposable
    {
        /// <summary>Gets whether the host released the service.</summary>
        public bool DidDispose { get; private set; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task StopAsync(CancellationToken cancellationToken) =>
            Task.FromException(new OperationCanceledException(cancellationToken));

        /// <inheritdoc/>
        public void Dispose() => DidDispose = true;
    }
}
