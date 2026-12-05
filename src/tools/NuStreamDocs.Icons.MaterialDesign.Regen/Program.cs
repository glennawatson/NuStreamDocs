// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Icons.MaterialDesign.Regen;

/// <summary>Regenerates the embedded MDI name and path tables from the pinned SVG release.</summary>
public static class Program
{
    /// <summary>Upstream MDI SVG repository.</summary>
    private const string MdiRepoUrl = "https://github.com/Templarian/MaterialDesign-SVG.git";

    /// <summary>Subdirectory in the cloned repo that holds one SVG per icon.</summary>
    private const string SvgSubdirectory = "svg";

    /// <summary>Generated-file extension required of any caller-supplied <c>--output</c> path.</summary>
    private const string RequiredOutputExtension = ".g.cs";

    /// <summary>Entry point.</summary>
    /// <param name="args">CLI args — optional <c>--output &lt;path&gt;</c> to override the generated-file location.</param>
    /// <returns>Process exit code.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Task<int> Main(string[] args) =>
        RunAsync(args, ResolveRepoRoot(), Console.Out, Console.Error, RunCloneProcessAsync, CancellationToken.None);

    /// <summary>Regenerates the catalog using the requested clone runner and diagnostic sinks.</summary>
    /// <param name="args">Command-line arguments.</param>
    /// <param name="repoRoot">Root that contains the generated output.</param>
    /// <param name="stdout">Progress output.</param>
    /// <param name="stderr">Warnings and errors.</param>
    /// <param name="runClone">Runner for the upstream checkout command.</param>
    /// <param name="cancellationToken">Cancellation for cloning and file I/O.</param>
    /// <returns>The command exit code.</returns>
    internal static async Task<int> RunAsync(
        string[] args,
        DirectoryPath repoRoot,
        TextWriter stdout,
        TextWriter stderr,
        Func<ProcessStartInfo, CancellationToken, Task> runClone,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        var outputPath = ResolveOutputPath(args, repoRoot);
        cancellationToken.ThrowIfCancellationRequested();
        await stdout.WriteLineAsync($"Writing MDI catalogue to: {outputPath}".AsMemory(), cancellationToken).ConfigureAwait(false);

        DirectoryPath workdir = Directory.CreateTempSubdirectory("smkd-mdi-regen-").FullName;
        var result = 0;
        ExceptionDispatchInfo? failure = null;
        try
        {
            result = await RunWithCheckoutAsync(workdir, outputPath, stdout, stderr, runClone, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failure = ExceptionDispatchInfo.Capture(exception);
        }

        await DeleteWorkspaceAsync(workdir, stderr).ConfigureAwait(false);
        failure?.Throw();
        return result;
    }

    /// <summary>Runs the clone command and reports failed exit status with its standard error.</summary>
    /// <param name="info">Process settings with both output streams redirected.</param>
    /// <param name="cancellationToken">Cancellation checked before starting and after draining the child process.</param>
    /// <returns>A task that completes once the process exits successfully.</returns>
    internal static async Task RunCloneProcessAsync(ProcessStartInfo info, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using Process process = new() { StartInfo = info };
        _ = process.Start();

        // Let an active clone finish using the checkout directory before cleanup can remove it.
        var stdoutTask = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
#if NET11_0_OR_GREATER
        var status = await process.WaitForExitStatusAsync(CancellationToken.None).ConfigureAwait(false);
#else
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
#endif
        await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
#if NET11_0_OR_GREATER
        CheckCloneExit(status.ExitCode, status.Signal, stderr);
#else
        CheckCloneExit(process.ExitCode, null, stderr);
#endif
    }

    /// <summary>Rejects a clone process that failed or was terminated by a signal.</summary>
    /// <param name="exitCode">Child exit code.</param>
    /// <param name="signal">Terminating signal, when the runtime reports one.</param>
    /// <param name="error">Captured standard error.</param>
    /// <exception cref="InvalidOperationException">The process was terminated or failed.</exception>
    internal static void CheckCloneExit(int exitCode, PosixSignal? signal, ApiCompatString error)
    {
        if (signal is { } termination)
        {
            throw new InvalidOperationException($"git clone terminated by signal {termination}: {error}");
        }

        if (exitCode is not 0)
        {
            throw new InvalidOperationException($"git clone exited {exitCode}: {error}");
        }
    }

    /// <summary>Resolves the output path from CLI args, defaulting to <c>MdiIconData.g.cs</c> under the assembly.</summary>
    /// <param name="args">CLI args.</param>
    /// <param name="repoRoot">Root that contains the generated output.</param>
    /// <returns>Absolute path constrained to live under the repository root.</returns>
    /// <remarks>
    /// Validates that any caller-supplied <c>--output</c> resolves to a
    /// descendant of the repository root and ends in <c>.g.cs</c>. The
    /// resolved path then feeds <see cref="Directory.CreateDirectory(string)"/>
    /// so an unconstrained CLI value would be a path-traversal vector
    /// (CWE-23).
    /// </remarks>
    private static FilePath ResolveOutputPath(string[] args, in DirectoryPath repoRoot)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] is "--output" or "-o")
            {
                return ValidateOutputPath(Path.GetFullPath(args[i + 1]), repoRoot);
            }
        }

        return Path.Combine(repoRoot, "src", "NuStreamDocs.Icons.MaterialDesign", "MdiIconData.g.cs");
    }

    /// <summary>Resolves the repository root the regen tool is running inside.</summary>
    /// <returns>Absolute, trailing-slash-free repo root.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static DirectoryPath ResolveRepoRoot() =>
        new(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..")));

    /// <summary>Validates that <paramref name="resolved"/> lives under <paramref name="repoRoot"/> and ends in <see cref="RequiredOutputExtension"/>.</summary>
    /// <param name="resolved">Absolute path produced by <see cref="Path.GetFullPath(string)"/>.</param>
    /// <param name="repoRoot">Absolute repo root.</param>
    /// <returns>The validated path.</returns>
    /// <exception cref="ArgumentException">Thrown when validation fails.</exception>
    private static FilePath ValidateOutputPath(in FilePath resolved, in DirectoryPath repoRoot)
    {
        var normalizedRoot = repoRoot.Value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!resolved.AsSpan().StartsWith(normalizedRoot, StringComparison.Ordinal))
        {
            throw new ArgumentException($"--output '{resolved}' resolves outside the repository root '{repoRoot}'.", nameof(resolved));
        }

        if (!resolved.EndsWith(RequiredOutputExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"--output '{resolved}' must end with '{RequiredOutputExtension}'.", nameof(resolved));
        }

        return resolved;
    }

    /// <summary>Creates the process settings for a shallow upstream clone.</summary>
    /// <param name="targetDirectory">Empty directory to clone into.</param>
    /// <returns>The clone command with both output streams redirected.</returns>
    private static ProcessStartInfo CreateCloneStartInfo(DirectoryPath targetDirectory) =>
        new("git")
        {
            ArgumentList = { "clone", "--depth", "1", "--single-branch", "--branch", "v7.4.47", "--", MdiRepoUrl, targetDirectory },
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

    /// <summary>Clones the source and writes the catalog if the checkout contains SVGs.</summary>
    /// <param name="workdir">Temporary checkout directory.</param>
    /// <param name="outputPath">Destination for the generated source file.</param>
    /// <param name="stdout">Progress output.</param>
    /// <param name="stderr">Warnings and errors.</param>
    /// <param name="runClone">Runner for the upstream checkout command.</param>
    /// <param name="cancellationToken">Cancellation for cloning and file I/O.</param>
    /// <returns>The command exit code.</returns>
    private static async Task<int> RunWithCheckoutAsync(
        DirectoryPath workdir,
        FilePath outputPath,
        TextWriter stdout,
        TextWriter stderr,
        Func<ProcessStartInfo, CancellationToken, Task> runClone,
        CancellationToken cancellationToken)
    {
        await stdout.WriteLineAsync($"Cloning {MdiRepoUrl} → {workdir}".AsMemory(), cancellationToken).ConfigureAwait(false);
        await runClone(CreateCloneStartInfo(workdir), cancellationToken).ConfigureAwait(false);

        var svgRoot = workdir / SvgSubdirectory;
        if (!Directory.Exists(svgRoot))
        {
            await stderr.WriteLineAsync(
                $"  error: clone did not produce '{SvgSubdirectory}/' under {workdir}".AsMemory(),
                cancellationToken).ConfigureAwait(false);
            return 1;
        }

        await stdout.WriteLineAsync($"Reading SVGs from {svgRoot}".AsMemory(), cancellationToken).ConfigureAwait(false);
        var entries = await CollectEntriesAsync(svgRoot, stderr, cancellationToken).ConfigureAwait(false);
        await stdout.WriteLineAsync($"Generating catalogue with {entries.Count} entries".AsMemory(), cancellationToken).ConfigureAwait(false);
        await MdiCatalogueWriter.WriteAsync(outputPath, entries, cancellationToken).ConfigureAwait(false);
        await stdout.WriteLineAsync("Done.".AsMemory(), cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Removes the checkout and reports I/O cleanup failures.</summary>
    /// <param name="workdir">Temporary checkout directory.</param>
    /// <param name="stderr">Warnings sink.</param>
    /// <returns>A task tracking the cleanup warning, if any.</returns>
    private static async Task DeleteWorkspaceAsync(DirectoryPath workdir, TextWriter stderr)
    {
        try
        {
            Directory.Delete(workdir, recursive: true);
        }
        catch (IOException ex)
        {
            await stderr.WriteLineAsync($"  warn: temp dir not fully deleted: {ex.Message}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Reads every <c>.svg</c> under <paramref name="svgRoot"/>, strips the SVG wrapper, and returns <c>(name, path-bytes)</c> pairs sorted by name.</summary>
    /// <param name="svgRoot">Path to the cloned <c>svg/</c> directory.</param>
    /// <param name="stderr">Receives diagnostics for unsupported SVG files.</param>
    /// <param name="cancellationToken">Cancellation for reading input files.</param>
    /// <returns>Per-icon path-data entries in <see cref="StringComparer.Ordinal"/> order so generated output is byte-stable.</returns>
    private static async Task<List<(ApiCompatString Name, byte[] Svg)>> CollectEntriesAsync(
        DirectoryPath svgRoot,
        TextWriter stderr,
        CancellationToken cancellationToken)
    {
        var paths = Directory.GetFiles(svgRoot, "*.svg", SearchOption.TopDirectoryOnly);
        Array.Sort(paths, StringComparer.Ordinal);
        var entries = new List<(ApiCompatString Name, byte[] Svg)>(paths.Length);
        var skipped = 0;
        for (var i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            ApiCompatString name = Path.GetFileNameWithoutExtension(path);
            var svg = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            var pathData = ExtractPathData(svg);
            if (pathData is null)
            {
                skipped++;
                await stderr.WriteLineAsync($"  warn: skipped {name} — could not extract <path d=\"…\"/>".AsMemory(), cancellationToken).ConfigureAwait(false);
                continue;
            }

            entries.Add((name, pathData));
        }

        if (skipped > 0)
        {
            await stderr.WriteLineAsync($"  warn: {skipped} icon(s) skipped due to non-standard SVG shape".AsMemory(), cancellationToken).ConfigureAwait(false);
        }

        return entries;
    }

    /// <summary>Extracts the value of the <c>&lt;path d="…"/&gt;</c> attribute from a single-path MDI SVG.</summary>
    /// <param name="svg">Raw SVG file bytes.</param>
    /// <returns>Path-data bytes on success, or <c>null</c> when the SVG doesn't have the expected single-path shape.</returns>
    private static byte[]? ExtractPathData(byte[] svg)
    {
        var span = svg.AsSpan();
        var pathDataStart = span.IndexOf("<path d=\""u8);
        if (pathDataStart < 0)
        {
            return null;
        }

        var afterOpen = pathDataStart + "<path d=\"".Length;
        var rel = span[afterOpen..].IndexOf((byte)'"');
        return rel < 0 ? null : span.Slice(afterOpen, rel).ToArray();
    }
}
