// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Common;

namespace NuStreamDocs.AllocReport;

/// <summary>
/// Console entry point for the allocation-report tool. Reads a
/// <c>.nettrace</c> file produced by BenchmarkDotNet's
/// <c>EventPipeProfiler</c> (with <c>GcVerbose</c>), aggregates
/// <c>GCAllocationTick</c> samples, and emits a markdown table of the
/// top-N types and call stacks by sampled bytes. The output is meant to
/// be greppable / pastable so a profile can be evaluated without a GUI.
/// </summary>
internal static partial class Program
{
    /// <summary>Default number of rows to surface in each table.</summary>
    private const int DefaultTopN = 25;

    /// <summary>Exit code when a trace file is not found.</summary>
    private const int ExitCodeTraceFileNotFound = 2;

    /// <summary>Exit code when no allocation samples are found.</summary>
    private const int ExitCodeNoAllocationSamples = 3;

    /// <summary>Exit code when usage is incorrect.</summary>
    private const int ExitCodeUsageError = 1;

    /// <summary>Maximum number of frames shown in a call stack row.</summary>
    private const int StackDepth = 6;

    /// <summary>Bits to shift for Gigabytes.</summary>
    private const int GbShift = 30;

    /// <summary>Bits to shift for Megabytes.</summary>
    private const int MbShift = 20;

    /// <summary>Bits to shift for Kilobytes.</summary>
    private const int KbShift = 10;

    /// <summary>Multiplier for percentage calculations.</summary>
    private const double PercentMultiplier = 100.0;

    /// <summary>Console entry point.</summary>
    /// <param name="args">Command-line args: <c>&lt;trace.nettrace&gt; [topN]</c>.</param>
    /// <returns>0 on success; non-zero on usage / file / sampling error.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Main(string[] args) => Run(args, Console.Out);

    /// <summary>Runs the allocation report command and writes its Markdown output.</summary>
    /// <param name="args">Trace path and optional row limit.</param>
    /// <param name="output">Report destination.</param>
    /// <returns>The command's exit code.</returns>
    internal static int Run(string[] args, TextWriter output)
    {
        using var loggerFactory = LoggerFactory.Create(static builder =>
            builder.AddConsole(static options => options.LogToStandardErrorThreshold = LogLevel.Trace));
        var logger = loggerFactory.CreateLogger("NuStreamDocs.AllocReport");
        if (args.Length == 0)
        {
            LogUsage(logger);
            return ExitCodeUsageError;
        }

        FilePath tracePath = args[0];
        if (!tracePath.Exists())
        {
            LogTraceFileNotFound(logger, tracePath.Value);
            return ExitCodeTraceFileNotFound;
        }

        var topN = args.Length > 1
                   && int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : DefaultTopN;

        FilePath etlxPath = TraceLog.CreateFromEventPipeDataFile(tracePath.Value);
        try
        {
            using TraceLog traceLog = new(etlxPath.Value);
            var samples = ReadAllocations(traceLog, CancellationToken.None);
            if (samples.TotalSamples is 0)
            {
                LogNoAllocationSamples(logger);
                return ExitCodeNoAllocationSamples;
            }

            WriteHeader(tracePath, samples, output);
            WriteTypeTable(samples, topN, output);
            WriteStackTable(samples, traceLog.CallStacks, topN, output);
            return 0;
        }
        finally
        {
            if (!string.Equals(etlxPath.Value, tracePath.Value, StringComparison.OrdinalIgnoreCase))
            {
                etlxPath.Delete();
            }
        }
    }

    /// <summary>Reads allocation ticks and groups them by sampled type and exact trace stack.</summary>
    /// <param name="traceLog">The indexed trace.</param>
    /// <param name="cancellationToken">Cancellation requested while reading the trace.</param>
    /// <returns>The aggregated stats.</returns>
    internal static AllocationSamples ReadAllocations(TraceLog traceLog, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var samples = new AllocationSamples();
        using var source = traceLog.Events.GetSource();
        source.Clr.GCAllocationTick += data =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddAllocation(samples, data.TypeName, traceLog.GetCallStackIndexForEvent(data), data.AllocationAmount64, data.AllocationAmount);
        };

        _ = source.Process();
        return samples;
    }

    /// <summary>Records an allocation tick, using the old payload field when no 64-bit weight is present.</summary>
    /// <param name="samples">The allocation report's sample totals.</param>
    /// <param name="type">Sampled type name, if present on the event.</param>
    /// <param name="stack">Call stack ID from the indexed trace.</param>
    /// <param name="weight64">The 64-bit weight written by modern runtimes.</param>
    /// <param name="weight32">The legacy weight field.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void AddAllocation(AllocationSamples samples, ApiCompatString type, CallStackIndex stack, long weight64, int weight32) =>
        samples.Add(type.Value ?? "<unknown>", stack, weight64 > 0 ? weight64 : weight32);

    /// <summary>Prints the markdown header + summary line.</summary>
    /// <param name="tracePath">Trace file name surfaced in the title.</param>
    /// <param name="stats">Aggregated stats whose totals are printed.</param>
    /// <param name="writer">Report output destination.</param>
    internal static void WriteHeader(in FilePath tracePath, AllocationSamples stats, TextWriter writer)
    {
        writer.WriteLine($"# Allocation Report -- {tracePath.FileName}");
        writer.WriteLine();
        writer.WriteLine($"- Total sampled allocation bytes: **{FormatBytes(stats.TotalBytes)}**");
        writer.WriteLine($"- Total sample events: **{stats.TotalSamples:N0}**");
        writer.WriteLine($"- No call stack: **{stats.UnattributedSamples:N0}** samples, **{FormatBytes(stats.UnattributedBytes)}** sampled allocation bytes");
        writer.WriteLine(
                    "- GCAllocationTick byte weights estimate allocation volume. An allocation site may not appear in the sample.");
        writer.WriteLine();
    }

    /// <summary>Prints the top-N types-by-bytes table.</summary>
    /// <param name="stats">Aggregated stats to render.</param>
    /// <param name="topN">Maximum rows to emit.</param>
    /// <param name="writer">Report output destination.</param>
    internal static void WriteTypeTable(AllocationSamples stats, int topN, TextWriter writer)
    {
        writer.WriteLine($"## Top {topN} types by sampled bytes");
        writer.WriteLine();
        writer.WriteLine("| Type | Sampled bytes | % | Samples |");
        writer.WriteLine("|---|---:|---:|---:|");
        KeyValuePair<ApiCompatString, AllocationSamples.Weight>[] types = [.. stats.ByType];
        Array.Sort(types, static (left, right) => right.Value.Bytes.CompareTo(left.Value.Bytes));
        for (var i = 0; i < Math.Min(topN, types.Length); i++)
        {
            var (type, stat) = types[i];
            var pct = SamplePercentage(stat.Bytes, stats.TotalBytes);
            writer.WriteLine($"| `{Escape(type)}` | {FormatBytes(stat.Bytes)} | {pct:F1}% | {stat.Samples:N0} |");
        }

        writer.WriteLine();
    }

    /// <summary>Prints the top-N type and stack pairs by sampled bytes.</summary>
    /// <param name="stats">Aggregated stats to render.</param>
    /// <param name="callStacks">Stack indexes from the same trace.</param>
    /// <param name="topN">Maximum rows to emit.</param>
    /// <param name="writer">Report output destination.</param>
    internal static void WriteStackTable(AllocationSamples stats, TraceCallStacks callStacks, int topN, TextWriter writer)
    {
        writer.WriteLine($"## Top {topN} type and stack pairs by sampled bytes (first {StackDepth} frames)");
        writer.WriteLine();
        writer.WriteLine("| Type | Sampled bytes | % | Samples | Stack ID | Stack |");
        writer.WriteLine("|---|---:|---:|---:|---:|---|");
        KeyValuePair<(ApiCompatString Type, CallStackIndex Stack), AllocationSamples.Weight>[] stacks = [.. stats.ByStack];
        Array.Sort(stacks, static (left, right) => right.Value.Bytes.CompareTo(left.Value.Bytes));
        for (var i = 0; i < Math.Min(topN, stacks.Length); i++)
        {
            var ((type, index), stat) = stacks[i];
            var pct = SamplePercentage(stat.Bytes, stats.TotalBytes);
            ApiCompatString stack = index is CallStackIndex.Invalid ? "<no call stack>" : FormatStack(callStacks[index], StackDepth);
            writer.WriteLine(
                            $"| `{Escape(type)}` | {FormatBytes(stat.Bytes)} | {pct:F1}% | {stat.Samples:N0} | {(int)index} | {Escape(stack)} |");
        }
    }

    /// <summary>Formats the resolved frame names in leaf-to-caller order.</summary>
    /// <param name="stack">First frame to render, if present.</param>
    /// <param name="depth">Maximum number of resolved frames to include.</param>
    /// <returns>Formatted names, or an explicit empty-stack label.</returns>
    internal static ApiCompatString FormatStack(TraceCallStack? stack, int depth)
    {
        List<string> frames = [with(depth)];
        var current = stack;
        while (current is not null && frames.Count < depth)
        {
            var name = GetFrameName(current.CodeAddress);
            if (!name.IsEmpty)
            {
                frames.Add(ShortenFrame(name));
            }

            current = current.Caller;
        }

        return frames.Count == 0 ? "<no frames>" : string.Join(" <- ", frames);
    }

    /// <summary>Returns the method name of a stack address, or an empty name when absent.</summary>
    /// <param name="address">Code address from the trace.</param>
    /// <returns>The recorded method name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ApiCompatString GetFrameName(TraceCodeAddress? address) => address?.FullMethodName;

    /// <summary>Drops the parameter list from a frame name.</summary>
    /// <param name="fullName">Method name from the trace.</param>
    /// <returns>The shortened frame name.</returns>
    internal static ApiCompatString ShortenFrame(ApiCompatString fullName)
    {
        var text = fullName.Value.AsSpan();
        var paren = text.IndexOf('(');
        return paren > 0 ? new string(text[..paren]) : fullName;
    }

    /// <summary>Reports the required command-line arguments.</summary>
    /// <param name="logger">Diagnostic destination.</param>
    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "usage: smkd-allocreport <path-to-trace.nettrace> [topN]")]
    private static partial void LogUsage(ILogger logger);

    /// <summary>Reports a missing trace input.</summary>
    /// <param name="logger">Diagnostic destination.</param>
    /// <param name="tracePath">Requested trace path.</param>
    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "trace file not found: {TracePath}")]
    private static partial void LogTraceFileNotFound(ILogger logger, string tracePath);

    /// <summary>Reports a trace without allocation samples.</summary>
    /// <param name="logger">Diagnostic destination.</param>
    [LoggerMessage(EventId = 3, Level = LogLevel.Error,
        Message = "trace contained no GC allocation tick events. Make sure the benchmark was instrumented with [EventPipeProfiler(EventPipeProfile.GcVerbose)].")]
    private static partial void LogNoAllocationSamples(ILogger logger);

    /// <summary>Returns the share of sampled bytes represented by a row.</summary>
    /// <param name="bytes">Byte weight across samples in a row.</param>
    /// <param name="totalBytes">Byte weight across all samples.</param>
    /// <returns>The percentage, or zero when the trace has no byte weights.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double SamplePercentage(long bytes, long totalBytes) => totalBytes is 0 ? 0D : bytes * PercentMultiplier / totalBytes;

    /// <summary>Formats <paramref name="bytes"/> as a human-readable size string.</summary>
    /// <param name="bytes">Byte count.</param>
    /// <returns>Formatted "1.23 MB" / "456 B" string.</returns>
    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1L << GbShift => $"{bytes / (double)(1L << GbShift):F2} GB",
        >= 1L << MbShift => $"{bytes / (double)(1L << MbShift):F2} MB",
        >= 1L << KbShift => $"{bytes / (double)(1L << KbShift):F2} KB",
        _ => $"{bytes} B"
    };

    /// <summary>Escapes a value so it's safe to drop into a markdown table cell.</summary>
    /// <param name="value">Raw text.</param>
    /// <returns>Escaped text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Escape(string value) => value
        .Replace("|", "\\|", StringComparison.Ordinal)
        .Replace("\n", " ", StringComparison.Ordinal);
}
