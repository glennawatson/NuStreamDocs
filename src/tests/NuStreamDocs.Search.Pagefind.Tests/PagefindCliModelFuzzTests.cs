// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using CsCheck;
using Microsoft.Extensions.Logging;

namespace NuStreamDocs.Search.Pagefind.Tests;

/// <summary>Checks Pagefind process outcomes without requiring an installed binary.</summary>
public sealed class PagefindCliModelFuzzTests
{
    /// <summary>Number of generated invocations per property.</summary>
    private const int Samples = 96;

    /// <summary>Largest pipe payload, long enough to require multiple reads.</summary>
    private const int MaximumOutputBytes = 9_000;

    /// <summary>Largest generated startup diagnostic.</summary>
    private const int MaximumFailureLength = 64;

    /// <summary>Normal exit code that must not be mistaken for a signal.</summary>
    private const int SignalLikeExitCode = 143;

    /// <summary>Exit status controls success or failure after both streams have been consumed.</summary>
    /// <param name="strict">Whether a failed run throws.</param>
    /// <param name="cancellationToken">Cancels generation and process operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RunAsync_GeneratedExitStatus_MatchesOutcome(bool strict, CancellationToken cancellationToken)
    {
        using var files = new PagefindTestFiles();
        var options = PagefindOptions.Default with { BinaryPath = files.Binary, StrictBinaryRequired = strict };
        var exitCodes = Gen.OneOf(Gen.Const(0), Gen.Const(SignalLikeExitCode), Gen.Int);
        var signals = Gen.OneOf<PosixSignal?>(null, PosixSignal.SIGINT, PosixSignal.SIGTERM);
        await Gen.Select(exitCodes, signals, Gen.Int[0, MaximumOutputBytes], Gen.Byte.Array[0, MaximumOutputBytes]).SampleAsync(
            async (exitCode, signal, stdoutLength, stderr) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var process = new StubPagefindProcess { ExitStatus = (exitCode, signal), StandardOutput = new MemoryStream(new byte[stdoutLength]), StandardError = new MemoryStream(stderr) };
                var logger = new PagefindRecordingLogger();
                var success = exitCode is 0 && signal is null;
                var stderrText = Encoding.UTF8.GetString(stderr);
                var expectedMessage = signal switch
                {
                    { } termination => $"Pagefind terminated by signal {termination}. stderr: {stderrText}",
                    null when success => string.Create(CultureInfo.InvariantCulture, $"Pagefind succeeded ({stdoutLength} byte(s) stdout, {stderr.Length} byte(s) stderr)"),
                    _ => string.Create(CultureInfo.InvariantCulture, $"Pagefind exited with code {exitCode}. stderr: {stderrText}"),
                };

                var invocation = PagefindCli.RunAsync(files.Root, options, logger, () => process, cancellationToken);
                if (strict && !success)
                {
                    var exception = await Assert.That(() => invocation).Throws<InvalidOperationException>();
                    await Assert.That(exception?.Message).IsEqualTo(expectedMessage);
                }
                else
                {
                    await Assert.That(await invocation).IsEqualTo(success);
                }

                await Assert.That(logger.Messages[^1]).IsEqualTo((success ? LogLevel.Information : LogLevel.Error, expectedMessage));
                await Assert.That(process.StdoutBytesRead).IsEqualTo(stdoutLength);
                await Assert.That(process.KillCalls).IsEqualTo(0);
                await Assert.That(process.WasDisposed).IsTrue();
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Startup errors are reported or propagated according to strict mode.</summary>
    /// <param name="cancellationToken">Cancels generation and process operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunAsync_GeneratedStartupFailure_RespectsRunAndStrictOptions(CancellationToken cancellationToken)
    {
        using var files = new PagefindTestFiles();
        var messages = Gen.String[Gen.OneOf('a', 'β', '\n', ' '), 1, MaximumFailureLength];
        await Gen.Select(messages, Gen.Bool, Gen.Bool).SampleAsync(
            async (message, enabled, strict) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var options = PagefindOptions.Default with { BinaryPath = files.Binary, RunCli = enabled, StrictBinaryRequired = strict };
                var logger = new PagefindRecordingLogger();
                var failure = new IOException(message);
                if (!enabled)
                {
                    var result = await PagefindCli.RunAsync(files.Root, options, logger, UnexpectedProcess, cancellationToken);
                    await Assert.That(result).IsFalse();
                    await Assert.That(logger.Messages).IsEmpty();
                    return;
                }

                using var process = new StubPagefindProcess { StartException = failure };
                var invocation = PagefindCli.RunAsync(files.Root, options, logger, () => process, cancellationToken);
                if (strict)
                {
                    var exception = await Assert.That(() => invocation).Throws<IOException>();
                    await Assert.That(ReferenceEquals(exception, failure)).IsTrue();
                }
                else
                {
                    await Assert.That(await invocation).IsFalse();
                    await Assert.That(logger.Messages[^1]).IsEqualTo((LogLevel.Error, $"Failed to start Pagefind process at {files.Binary.Value}: {message}"));
                }

                await Assert.That(process.KillCalls).IsEqualTo(0);
                await Assert.That(process.WasDisposed).IsTrue();
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Cancellation kills and disposes the child whether reading a pipe or waiting for exit.</summary>
    /// <param name="cancelDuringRead">Cancels while reading stdout rather than at the exit wait.</param>
    /// <param name="cancellationToken">Cancels generation and process operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [Timeout(10_000)]
    public async Task RunAsync_GeneratedCanceledInvocation_KillsAndDisposesProcess(bool cancelDuringRead, CancellationToken cancellationToken)
    {
        using var files = new PagefindTestFiles();
        await Gen.Select(Gen.Bool, Gen.Int[0, MaximumOutputBytes], Gen.Int[0, MaximumOutputBytes]).SampleAsync(
            async (strict, stdoutLength, stderrLength) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var options = PagefindOptions.Default with { BinaryPath = files.Binary, StrictBinaryRequired = strict };
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                using var process = new StubPagefindProcess
                {
                    StandardOutput = cancelDuringRead ? new CancelingReadStream(cancellation) : new MemoryStream(new byte[stdoutLength]),
                    StandardError = new MemoryStream(new byte[stderrLength]),
                    WaitForCancellation = true,
                    OnWait = cancelDuringRead ? null : cancellation.Cancel,
                };
                var logger = new PagefindRecordingLogger();

                var exception = await Assert.That(() => PagefindCli.RunAsync(files.Root, options, logger, () => process, cancellation.Token))
                    .Throws<OperationCanceledException>();

                await Assert.That(exception?.CancellationToken).IsEqualTo(cancellation.Token);
                await Assert.That(logger.Messages.Count).IsEqualTo(1);
                await Assert.That(process.KillCalls).IsEqualTo(1);
                await Assert.That(process.WasDisposed).IsTrue();
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Distinguishes a missing executable from a tolerated failure when strict indexing is enabled.</summary>
    /// <param name="cancellationToken">Cancels generation and process operations.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RunResolvedAsync_StrictAndMissingBinary_Throws(CancellationToken cancellationToken)
    {
        using var files = new PagefindTestFiles();
        var logger = new PagefindRecordingLogger();
        var options = PagefindOptions.Default.WithStrictBinaryRequired(true);

        var exception = await Assert.That(() => PagefindCli.RunResolvedAsync(
            null,
            files.Root,
            options,
            logger,
            UnexpectedProcess,
            cancellationToken)).Throws<FileNotFoundException>();

        await Assert.That(exception!.Message).Contains(RuntimeInformation.RuntimeIdentifier);
        await Assert.That(logger.Messages).IsEmpty();
    }

    /// <summary>Rejects process creation when the runner must stop before launching.</summary>
    /// <returns>Never returns a process.</returns>
    /// <exception cref="InvalidOperationException">The runner unexpectedly attempts to create a process.</exception>
    private static IPagefindProcess UnexpectedProcess() => throw new InvalidOperationException("Indexing must stop before process creation.");

    /// <summary>Cancels the invocation when the runner attempts its first stdout read.</summary>
    /// <param name="cancellation">Cancellation source for the active invocation.</param>
    private sealed class CancelingReadStream(CancellationTokenSource cancellation) : MemoryStream
    {
        /// <inheritdoc/>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellation.Cancel();
            return base.ReadAsync(buffer, cancellationToken);
        }
    }
}
