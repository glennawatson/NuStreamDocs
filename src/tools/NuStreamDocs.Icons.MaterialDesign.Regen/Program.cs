// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Icons.MaterialDesign.Regen;

/// <summary>
/// Regenerates the embedded MDI icon catalogue from
/// <c>Templarian/MaterialDesign-SVG</c>. Emits a single
/// <c>MdiIconData.g.cs</c> file containing a bucket-by-length nested
/// switch — outer dispatch on name length picks the right per-length
/// method, inner dispatch switches on the first UTF-8 byte before
/// verbatim-matching the name and returning the SVG bytes as a
/// <c>"..."u8</c> literal.
/// </summary>
/// <remarks>
/// Generated layout — chosen for the perf characteristics laid out in
/// the assembly's README:
/// <list type="bullet">
/// <item>Zero startup cost — no resource decode, no dictionary build.</item>
/// <item>~50–100 ns per lookup — JIT lowers each length bucket to a first-byte switch plus a tight exact-match chain.</item>
/// <item>Avoids the 64 KB IL-size-per-method limit — each per-length partial stays small.</item>
/// <item>Zero managed heap retention — every SVG is a <c>"..."u8</c> blob in the assembly's <c>#Blob</c> heap.</item>
/// </list>
/// Run on every MDI release (~quarterly major bumps). Assumes <c>git</c> is on the <c>PATH</c>.
/// </remarks>
public static class Program
{
    /// <summary>Upstream MDI SVG repository.</summary>
    private const string MdiRepoUrl = "https://github.com/Templarian/MaterialDesign-SVG.git";

    /// <summary>Subdirectory in the cloned repo that holds one SVG per icon.</summary>
    private const string SvgSubdirectory = "svg";

    /// <summary>Lowest ASCII byte written without hex escaping.</summary>
    private const byte FirstPrintableAsciiByte = 0x20;

    /// <summary>Highest printable ASCII byte — bytes at or above this (i.e. DEL + non-ASCII) get hex-escaped.</summary>
    private const byte LastPrintableAsciiByte = 0x7E;

    /// <summary>Sonar analyzer category — repeated across every suppression we emit.</summary>
    private const string SonarCategory = "Sonar Code Smell";

    /// <summary>Generated-file extension required of any caller-supplied <c>--output</c> path.</summary>
    private const string RequiredOutputExtension = ".g.cs";

    /// <summary>Initial space for a bucket of names with the same UTF-8 length.</summary>
    private const int InitialBucketCapacity = 16;

    /// <summary>Initial capacity for a generated icon case.</summary>
    private const int InitialGeneratedLineCapacity = 128;

    /// <summary>Source form of one length dispatch case.</summary>
    private static readonly CompositeFormat LengthCaseFormat = CompositeFormat.Parse("            case {0}: return TryGetLen{0}(name, out svg);");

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

    /// <summary>Escapes one char for inclusion inside a single-quoted C# char literal.</summary>
    /// <param name="value">Char to render.</param>
    /// <returns>Escaped source form without the surrounding quotes.</returns>
    internal static ApiCompatString EscapeCharLiteral(char value) =>
        value switch
        {
            '\'' => "\\'",
            '\\' => "\\\\",
            _ => value.ToString(CultureInfo.InvariantCulture),
        };

    /// <summary>Appends a quoted C# UTF-8 literal.</summary>
    /// <param name="builder">Source line to append to.</param>
    /// <param name="bytes">UTF-8 bytes.</param>
    internal static void AppendUtf8Literal(StringBuilder builder, ReadOnlySpan<byte> bytes)
    {
        _ = builder.Append('"');
        for (var i = 0; i < bytes.Length; i++)
        {
            AppendByte(builder, bytes[i]);
        }

        _ = builder.Append("\"u8");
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
            ArgumentList = { "clone", "--depth", "1", "--single-branch", "--", MdiRepoUrl, targetDirectory },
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
        await WriteGeneratedFileAsync(outputPath, entries, cancellationToken).ConfigureAwait(false);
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

    /// <summary>Writes the generated catalogue file (<c>MdiIconData.g.cs</c>) for <paramref name="entries"/>.</summary>
    /// <param name="outputPath">Absolute output path.</param>
    /// <param name="entries">Per-icon entries in ordinal-name order.</param>
    /// <param name="cancellationToken">Cancellation for writing the generated file.</param>
    /// <returns>Task tracking the write.</returns>
    private static async Task WriteGeneratedFileAsync(FilePath outputPath, List<(ApiCompatString Name, byte[] Svg)> entries, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = Directory.CreateDirectory(outputPath.Directory);
        await using var writer = new StreamWriter(outputPath, append: false, encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        await EmitFilePreambleAsync(writer, entries.Count, cancellationToken).ConfigureAwait(false);

        var byLength = new SortedList<int, List<(ApiCompatString Name, byte[] Svg)>>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var length = Encoding.UTF8.GetByteCount(entry.Name.Value.AsSpan());
            if (!byLength.TryGetValue(length, out var group))
            {
                group = [with(InitialBucketCapacity)];
                byLength.Add(length, group);
            }

            group.Add(entry);
        }

        for (var i = 0; i < byLength.Count; i++)
        {
            await writer.WriteLineAsync(
                string.Format(CultureInfo.InvariantCulture, LengthCaseFormat, byLength.Keys[i]).AsMemory(),
                cancellationToken).ConfigureAwait(false);
        }

        await writer.WriteLineAsync("            default: svg = default; return false;".AsMemory(), cancellationToken).ConfigureAwait(false);
        await writer.WriteLineAsync("        }".AsMemory(), cancellationToken).ConfigureAwait(false);
        await writer.WriteLineAsync("    }".AsMemory(), cancellationToken).ConfigureAwait(false);

        // Per-length methods. Within each, switch on the first byte before exact matching.
        StringBuilder outputLine = new(InitialGeneratedLineCapacity);
        for (var i = 0; i < byLength.Count; i++)
        {
            await EmitLengthBucketAsync(writer, byLength.Keys[i], byLength.Values[i], outputLine, cancellationToken).ConfigureAwait(false);
        }

        await writer.WriteLineAsync("}".AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes the fixed file preamble plus the top-level dispatch.</summary>
    /// <param name="writer">Target writer.</param>
    /// <param name="count">Total icon count.</param>
    /// <param name="cancellationToken">Cancellation for writing source.</param>
    /// <returns>Task tracking the write.</returns>
    private static async Task EmitFilePreambleAsync(TextWriter writer, int count, CancellationToken cancellationToken)
    {
        ApiCompatString preamble = """
            // Copyright (c) 2026 Glenn Watson and Contributors. All rights reserved.
            // Glenn Watson and Contributors licenses this file to you under the MIT license.
            // See the LICENSE file in the project root for full license information.

            // <auto-generated>
            // This file is regenerated by tools/NuStreamDocs.Icons.MaterialDesign.Regen.
            // Do not edit by hand — manual edits will be lost on the next regen.
            // </auto-generated>

            namespace NuStreamDocs.Icons.MaterialDesign;

            /// <summary>Generated MDI icon catalogue — bucket-by-length switch over the upstream <c>Templarian/MaterialDesign-SVG</c> set.</summary>
            """;
        await writer.WriteAsync(preamble.Value.AsMemory(), cancellationToken).ConfigureAwait(false);
        await writer.WriteLineAsync(ReadOnlyMemory<char>.Empty, cancellationToken).ConfigureAwait(false);
        await EmitSuppressionsAsync(writer, cancellationToken).ConfigureAwait(false);
        await writer.WriteLineAsync(ReadOnlyMemory<char>.Empty, cancellationToken).ConfigureAwait(false);
        ApiCompatString dispatch = $$"""
            internal static class MdiIconData
            {
                /// <summary>Number of icons in the generated catalogue.</summary>
                public const int Count = {{count.ToString(CultureInfo.InvariantCulture)}};

                /// <summary>Tries to resolve <paramref name="name"/> to its UTF-8 SVG bytes.</summary>
                /// <param name="name">UTF-8 icon name (no <c>material-</c> prefix).</param>
                /// <param name="svg">UTF-8 SVG bytes on hit.</param>
                /// <returns>True when the icon is in the catalogue.</returns>
                public static bool TryGet(System.ReadOnlySpan<byte> name, out System.ReadOnlySpan<byte> svg)
                {
                    switch (name.Length)
                    {
            """;
        await writer.WriteAsync(dispatch.Value.AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes one per-length lookup bucket.</summary>
    /// <param name="writer">Target writer.</param>
    /// <param name="length">UTF-8 byte length for the bucket.</param>
    /// <param name="sortedGroup">Entries in ordinal-name order.</param>
    /// <param name="outputLine">Reusable buffer for a generated icon case.</param>
    /// <param name="cancellationToken">Cancellation for writing source.</param>
    /// <returns>Task tracking the write.</returns>
    private static async Task EmitLengthBucketAsync(
        TextWriter writer,
        int length,
        List<(ApiCompatString Name, byte[] Svg)> sortedGroup,
        StringBuilder outputLine,
        CancellationToken cancellationToken)
    {
        ApiCompatString heading = $$"""

                /// <summary>{{length}}-byte names ({{sortedGroup.Count}} entries).</summary>
                private static bool TryGetLen{{length}}(System.ReadOnlySpan<byte> name, out System.ReadOnlySpan<byte> svg)
                {
                    switch (name[0])
                    {
            """;
        await writer.WriteAsync(heading.Value.AsMemory(), cancellationToken).ConfigureAwait(false);

        var firstIndex = 0;
        while (firstIndex < sortedGroup.Count)
        {
            var firstChar = sortedGroup[firstIndex].Name.Value.AsSpan()[0];
            var nextIndex = firstIndex + 1;
            while (nextIndex < sortedGroup.Count && sortedGroup[nextIndex].Name.Value.AsSpan()[0] == firstChar)
            {
                nextIndex++;
            }

            await writer.WriteLineAsync(
                StringCompose.Concat("            case (byte)'", EscapeCharLiteral((char)(byte)firstChar), "':").AsMemory(),
                cancellationToken).ConfigureAwait(false);
            for (var i = firstIndex; i < nextIndex; i++)
            {
                var (entryName, svg) = sortedGroup[i];
                _ = outputLine.Clear().Append("                if (name.SequenceEqual(");
                AppendUtf8Literal(outputLine, Encoding.UTF8.GetBytes((string)entryName));
                _ = outputLine.Append(")) { svg = ");
                AppendUtf8Literal(outputLine, svg);
                _ = outputLine.Append("; return true; }");
                await writer.WriteLineAsync(outputLine, cancellationToken).ConfigureAwait(false);
            }

            await writer.WriteLineAsync("                break;".AsMemory(), cancellationToken).ConfigureAwait(false);
            firstIndex = nextIndex;
        }

        ApiCompatString endBucket = """
                        default:
                            break;
                    }
                    svg = default; return false;
                }
            """;
        await writer.WriteAsync(endBucket.Value.AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Emits the per-class <c>[SuppressMessage]</c> attributes covering the analyzer noise that doesn't apply to a generated catalogue.</summary>
    /// <param name="writer">Source writer.</param>
    /// <param name="cancellationToken">Cancellation for writing source.</param>
    /// <returns>Task tracking the writes.</returns>
    private static async Task EmitSuppressionsAsync(TextWriter writer, CancellationToken cancellationToken)
    {
        // Each suppression goes on its own multi-line attribute so individual lines stay under 200 chars.
        var rules = new (ApiCompatString Category, ApiCompatString Rule, ApiCompatString Reason)[]
        {
            (SonarCategory, "S1541:Methods should not be too complex", "Generated bucket dispatch."),
            (SonarCategory, "S138:Methods should not have too many lines", "Generated catalogue."),
            (SonarCategory, "S1067:Expressions should not be too complex", "Generated catalogue."),
            (SonarCategory, "S103:Lines should not be too long", "Generated catalogue — SVG path data is sometimes long."),
            ("Style", "IDE0010:Add missing cases", "Default arm covers unmatched lengths."),
        };

        for (var i = 0; i < rules.Length; i++)
        {
            var (category, rule, reason) = rules[i];
            ApiCompatString attribute = $$"""
                [System.Diagnostics.CodeAnalysis.SuppressMessage(
                    "{{category}}",
                    "{{rule}}",
                    Justification = "{{reason}}")]
                """;
            await writer.WriteLineAsync(attribute.Value.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Appends one byte's source form to <paramref name="builder"/>.</summary>
    /// <param name="builder">Destination.</param>
    /// <param name="b">Byte to render.</param>
    private static void AppendByte(StringBuilder builder, byte b)
    {
        if (b is (byte)'"')
        {
            _ = builder.Append("\\\"");
            return;
        }

        if (b is (byte)'\\')
        {
            _ = builder.Append("\\\\");
            return;
        }

        if (b is (byte)'\n')
        {
            _ = builder.Append("\\n");
            return;
        }

        if (b is (byte)'\r')
        {
            _ = builder.Append("\\r");
            return;
        }

        if (b is (byte)'\t')
        {
            _ = builder.Append("\\t");
            return;
        }

        if (b is >= FirstPrintableAsciiByte and <= LastPrintableAsciiByte)
        {
            _ = builder.Append((char)b);
            return;
        }

        _ = builder.Append('\\').Append('x').Append(b.ToString("X2", CultureInfo.InvariantCulture));
    }
}
