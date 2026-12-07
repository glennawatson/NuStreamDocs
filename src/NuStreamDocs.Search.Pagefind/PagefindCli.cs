// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Search.Pagefind.Logging;

namespace NuStreamDocs.Search.Pagefind;

/// <summary>Locates and invokes the bundled <c>pagefind</c> CLI binary against a rendered site.</summary>
/// <remarks>
/// Resolution order: explicit <see cref="PagefindOptions.BinaryPath"/> override, then the per-RID native under <c>runtimes/&lt;rid&gt;/native/</c>, then PATH.
/// Missing-binary handling honors <see cref="PagefindOptions.StrictBinaryRequired"/> — log-and-skip by default, throw when strict.
/// </remarks>
public static class PagefindCli
{
    /// <summary>Stdio drain buffer size in bytes.</summary>
    private const int DrainBufferSize = 4 * 1024;

    /// <summary>Gets the Pagefind release this package targets; matches the binary version under <c>runtimes/</c>.</summary>
    public static string PinnedVersion => "1.6.0";

    /// <summary>Discovers and invokes Pagefind against <paramref name="siteRoot"/>.</summary>
    /// <param name="siteRoot">Absolute path to the rendered site directory.</param>
    /// <param name="options">Plugin options carrying the binary override + strict/run toggles.</param>
    /// <param name="logger">Diagnostic logger.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when Pagefind ran and exited cleanly; false when skipped (binary missing with non-strict, or <c>RunCli=false</c>).</returns>
    /// <exception cref="FileNotFoundException">No executable was found and strict mode is enabled.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Task<bool> RunAsync(
        DirectoryPath siteRoot,
        PagefindOptions options,
        ILogger logger,
        CancellationToken cancellationToken) =>
        RunAsync(siteRoot, options, logger, static () => new PagefindProcess(), cancellationToken);

    /// <summary>Invokes Pagefind through the supplied process provider.</summary>
    /// <param name="siteRoot">Rendered site directory.</param>
    /// <param name="options">Binary selection and failure behavior.</param>
    /// <param name="logger">Diagnostic logger.</param>
    /// <param name="processFactory">Creates an invocation owned by this call.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when indexing succeeds; false when disabled, unavailable, or a tolerated failure.</returns>
    /// <exception cref="FileNotFoundException">No executable was found and strict mode is enabled.</exception>
    internal static async Task<bool> RunAsync(
        DirectoryPath siteRoot,
        PagefindOptions options,
        ILogger logger,
        Func<IPagefindProcess> processFactory,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(siteRoot.Value);

        if (!options.RunCli)
        {
            return false;
        }

        var binary = ResolveHostBinary(options.BinaryPath);
        return await RunResolvedAsync(binary, siteRoot, options, logger, processFactory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs the resolved executable or reports an unavailable binary.</summary>
    /// <param name="binary">Executable path, or null when no binary was found.</param>
    /// <param name="siteRoot">Rendered site directory.</param>
    /// <param name="options">Failure behavior.</param>
    /// <param name="logger">Diagnostic logger.</param>
    /// <param name="processFactory">Creates the process owned by this invocation.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True only if indexing succeeds.</returns>
    /// <exception cref="FileNotFoundException">No executable was found and strict mode is enabled.</exception>
    internal static Task<bool> RunResolvedAsync(
        FilePath? binary,
        DirectoryPath siteRoot,
        in PagefindOptions options,
        ILogger logger,
        Func<IPagefindProcess> processFactory,
        CancellationToken cancellationToken)
    {
        if (binary is { } binaryPath)
        {
            return InvokeAsync(binaryPath, siteRoot, options, logger, processFactory, cancellationToken);
        }

        var runtimeIdentifier = RuntimeInformation.RuntimeIdentifier;
        if (options.StrictBinaryRequired)
        {
            throw new FileNotFoundException(StringCompose.Concat("Pagefind CLI binary not found for RID ", runtimeIdentifier, "."));
        }

        PagefindCliLogging.LogBinaryMissing(logger, runtimeIdentifier);
        return Task.FromResult(false);
    }

    /// <summary>Locates the Pagefind binary for the host platform.</summary>
    /// <param name="explicitOverride">User-supplied override; tried first.</param>
    /// <returns>The first existing executable path, or null when none exists.</returns>
    internal static FilePath? ResolveHostBinary(in FilePath explicitOverride)
    {
        var windows = OperatingSystem.IsWindows();
        var binary = ResolveBundledBinary(
            explicitOverride,
            AppContext.BaseDirectory,
            RuntimeInformation.RuntimeIdentifier,
            RuntimeInformation.OSArchitecture,
            windows,
            OperatingSystem.IsMacOS());
        return binary ?? ResolveSearchPath(Environment.GetEnvironmentVariable("PATH"), windows);
    }

    /// <summary>Locates Pagefind at a configured path or in a bundled runtime.</summary>
    /// <param name="explicitOverride">User-supplied override; tried first.</param>
    /// <param name="baseDirectory">Application directory containing bundled runtimes.</param>
    /// <param name="runtimeIdentifier">Host runtime identifier.</param>
    /// <param name="architecture">Host operating system architecture.</param>
    /// <param name="windows">Whether the host is Windows.</param>
    /// <param name="macOs">Whether the host is macOS.</param>
    /// <returns>The first existing executable path, or null when none exists.</returns>
    internal static FilePath? ResolveBundledBinary(
        in FilePath explicitOverride,
        in DirectoryPath baseDirectory,
        in ApiCompatString runtimeIdentifier,
        Architecture architecture,
        bool windows,
        bool macOs)
    {
        if (!explicitOverride.IsEmpty && File.Exists(explicitOverride.Value))
        {
            return explicitOverride.Value;
        }

        var fileName = ExecutableName(windows);
        var probe = Path.Combine(baseDirectory.Value, "runtimes", runtimeIdentifier.ToStringValue(), "native", fileName);
        if (File.Exists(probe))
        {
            return probe;
        }

        var fallback = Path.Combine(baseDirectory.Value, "runtimes", FallbackRid(architecture, windows, macOs), "native", fileName);
        return File.Exists(fallback) ? new FilePath(fallback) : (FilePath?)null;
    }

    /// <summary>Searches the configured executable directories in order.</summary>
    /// <param name="searchPath">The operating system search path.</param>
    /// <param name="windows">Whether the host is Windows.</param>
    /// <returns>The first matching path, or null when none exists.</returns>
    internal static FilePath? ResolveSearchPath(in ApiCompatString searchPath, bool windows)
    {
        var fileName = ExecutableName(windows);
        var pathDirs = searchPath.ToStringValue().Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < pathDirs.Length; i++)
        {
            var candidate = Path.Combine(pathDirs[i], fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Spawns Pagefind, waits for exit, and reports success based on the exit code.</summary>
    /// <param name="binary">Resolved binary path.</param>
    /// <param name="siteRoot">Rendered site directory (passed via <c>--site</c>).</param>
    /// <param name="options">Plugin options (carries the strict toggle).</param>
    /// <param name="logger">Diagnostic logger.</param>
    /// <param name="processFactory">Creates the process owned by this invocation.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True on exit-code-zero; false on tolerated failure (strict off).</returns>
    private static async Task<bool> InvokeAsync(
        FilePath binary,
        DirectoryPath siteRoot,
        PagefindOptions options,
        ILogger logger,
        Func<IPagefindProcess> processFactory,
        CancellationToken cancellationToken)
    {
        PagefindCliLogging.LogInvoking(logger, binary, siteRoot);

        using var process = processFactory();
        try
        {
            process.Start(CreateStartInfo(binary, siteRoot));
        }
        catch (Exception ex) when (!options.StrictBinaryRequired)
        {
            PagefindCliLogging.LogStartFailed(logger, binary, ex.Message);
            return false;
        }

        // Drain both pipes concurrently so a full pipe cannot prevent the child from exiting.
        var stderrSink = new ArrayBufferWriter<byte>();
        var stdoutDrain = DrainStdoutAsync(process.StandardOutput, cancellationToken).AsTask();
        var stderrDrain = DrainIntoAsync(process.StandardError, stderrSink, cancellationToken).AsTask();
        var result = await WaitForCompletionAsync(process, stdoutDrain, stderrDrain, cancellationToken).ConfigureAwait(false);

        if (!HandleExit(result.ExitCode, result.Signal, stderrSink.WrittenSpan, options.StrictBinaryRequired, logger))
        {
            return false;
        }

        PagefindCliLogging.LogSucceeded(logger, int.CreateSaturating(result.StdoutBytes), stderrSink.WrittenCount);
        return true;
    }

    /// <summary>Configures the Pagefind command for the rendered site.</summary>
    /// <param name="binary">Resolved executable path.</param>
    /// <param name="siteRoot">Rendered site directory.</param>
    /// <returns>The process launch configuration.</returns>
    private static ProcessStartInfo CreateStartInfo(in FilePath binary, in DirectoryPath siteRoot)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = binary.Value,
            WorkingDirectory = siteRoot.Value,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        startInfo.ArgumentList.Add("--site");
        startInfo.ArgumentList.Add(siteRoot.Value);
        startInfo.ArgumentList.Add("--output-subdir");
        startInfo.ArgumentList.Add("pagefind");
        startInfo.ArgumentList.Add("--quiet");
        return startInfo;
    }

    /// <summary>Waits for output and process termination, killing the process when canceled.</summary>
    /// <param name="process">Running Pagefind process.</param>
    /// <param name="stdoutDrain">Output drain reporting the number of bytes read.</param>
    /// <param name="stderrDrain">Error output drain.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The exit code, termination signal when available, and stdout byte count.</returns>
    /// <exception cref="OperationCanceledException">The invocation was canceled.</exception>
    private static async Task<(int ExitCode, PosixSignal? Signal, long StdoutBytes)> WaitForCompletionAsync(
        IPagefindProcess process,
        Task<long> stdoutDrain,
        Task stderrDrain,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.WhenAll(stdoutDrain, stderrDrain).ConfigureAwait(false);
            var stdoutBytes = await stdoutDrain.ConfigureAwait(false);
            var exitStatus = await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return (exitStatus.ExitCode, exitStatus.Signal, stdoutBytes);
        }
        catch (OperationCanceledException)
        {
            process.KillIfRunning();
            throw;
        }
    }

    /// <summary>Reports process failure according to the strict-mode setting.</summary>
    /// <param name="exitCode">Process exit code.</param>
    /// <param name="signal">Termination signal when reported by the runtime.</param>
    /// <param name="stderr">Captured stderr bytes.</param>
    /// <param name="strict">Whether failures throw.</param>
    /// <param name="logger">Diagnostic logger.</param>
    /// <returns>True for a normal zero exit code; otherwise false.</returns>
    /// <exception cref="InvalidOperationException">The process failed and strict mode is enabled.</exception>
    private static bool HandleExit(int exitCode, PosixSignal? signal, ReadOnlySpan<byte> stderr, bool strict, ILogger logger)
    {
        if (exitCode is 0 && signal is null)
        {
            return true;
        }

        var stderrText = new ApiCompatString(Encoding.UTF8.GetString(stderr));
        if (signal is { } terminationSignal)
        {
            PagefindCliLogging.LogTerminated(logger, terminationSignal, stderrText);
        }
        else
        {
            PagefindCliLogging.LogFailed(logger, exitCode, stderrText);
        }

        if (!strict)
        {
            return false;
        }

        throw new InvalidOperationException(signal is { } failureSignal
            ? StringCompose.Concat("Pagefind terminated by signal ", failureSignal.ToString(), ". stderr: ", stderrText)
            : StringCompose.ConcatInt("Pagefind exited with code ", exitCode, StringCompose.Concat(". stderr: ", stderrText)));
    }

    /// <summary>Drains <paramref name="stream"/> into <paramref name="sink"/> a pooled chunk at a time.</summary>
    /// <param name="stream">Source stream.</param>
    /// <param name="sink">Byte sink.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the stream signals EOF.</returns>
    private static async ValueTask DrainIntoAsync(
        Stream stream,
        IBufferWriter<byte> sink,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(DrainBufferSize);
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return;
                }

                sink.Write(buffer.AsSpan(0, read));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Drains <paramref name="stream"/> and returns the byte count.</summary>
    /// <param name="stream">Source stream.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Total bytes read.</returns>
    private static async ValueTask<long> DrainStdoutAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(DrainBufferSize);
        try
        {
            long total = 0;
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return total;
                }

                total += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Returns the platform's executable file name.</summary>
    /// <param name="windows">Whether the host is Windows.</param>
    /// <returns>Executable file name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ApiCompatString ExecutableName(bool windows) => windows ? "pagefind.exe" : "pagefind";

    /// <summary>Returns the bundled runtime folder for the platform.</summary>
    /// <param name="architecture">Host operating system architecture.</param>
    /// <param name="windows">Whether the host is Windows.</param>
    /// <param name="macOs">Whether the host is macOS.</param>
    /// <returns>A broad RID like <c>linux-x64</c>.</returns>
    private static ApiCompatString FallbackRid(Architecture architecture, bool windows, bool macOs)
    {
        ApiCompatString arch = architecture is Architecture.Arm64 ? "arm64" : "x64";

        if (windows)
        {
            return StringCompose.Concat("win-", arch);
        }

        ApiCompatString prefix = macOs ? "osx-" : "linux-";
        return StringCompose.Concat(prefix, arch);
    }
}
