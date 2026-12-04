// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Common;

namespace NuStreamDocs.CpuReport;

/// <summary>
/// Console entry point for the thread-sample report tool. Reads a <c>.nettrace</c> file produced
/// by BenchmarkDotNet's <c>EventPipeProfiler(EventPipeProfile.CpuSampling)</c>, aggregates the
/// per-thread sample events, and emits a markdown table of the top-N methods and call stacks
/// by sample count. Output is meant to be greppable / pastable so a thread profile can be
/// evaluated without a GUI.
/// </summary>
internal static partial class Program
{
    /// <summary>Default number of rows to surface in each table.</summary>
    private const int DefaultTopN = 25;

    /// <summary>Exit code when a trace file is not found.</summary>
    private const int ExitCodeTraceFileNotFound = 2;

    /// <summary>Exit code when no thread samples are found.</summary>
    private const int ExitCodeNoThreadSamples = 3;

    /// <summary>Exit code when usage is incorrect.</summary>
    private const int ExitCodeUsageError = 1;

    /// <summary>How deep to walk each managed call stack when bucketing.</summary>
    private const int StackDepth = 6;

    /// <summary>Multiplier for percentage calculations.</summary>
    private const double PercentMultiplier = 100.0;

    /// <summary>Provider name for the EventPipe sample-profiler events emitted by <c>EventPipeProfile.CpuSampling</c>.</summary>
    private const string SampleProfilerProvider = "Microsoft-DotNETCore-SampleProfiler";

    /// <summary>Opcode name on the sample-profiler thread-sample event.</summary>
    private const string SampleEventOpcode = "Sample";

    /// <summary>Prints the thread sample count and explains how to interpret it.</summary>
    /// <param name="tracePath">Trace file name surfaced in the title.</param>
    /// <param name="totalSamples">Number of thread samples containing a stack.</param>
    /// <param name="writer">Report output destination.</param>
    internal static void WriteHeader(in FilePath tracePath, long totalSamples, TextWriter writer)
    {
        writer.WriteLine($"# Thread Sample Report -- {tracePath.FileName}");
        writer.WriteLine();
        writer.WriteLine($"- Thread samples with a call stack: **{totalSamples:N0}**");
        writer.WriteLine(
                    "- Samples from multiple threads can overlap and include waiting threads. Counts are neither elapsed time nor CPU time.");
        writer.WriteLine();
    }

    /// <summary>Console entry point.</summary>
    /// <param name="args">Command-line args: <c>&lt;trace.nettrace&gt; [topN]</c>.</param>
    /// <returns>0 on success; non-zero on usage / file / sampling error.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Main(string[] args) => Run(args, Console.Out);

    /// <summary>Runs the thread-sample report command and writes its Markdown output.</summary>
    /// <param name="args">Trace path and optional row limit.</param>
    /// <param name="output">Report destination.</param>
    /// <returns>The command's exit code.</returns>
    internal static int Run(string[] args, TextWriter output)
    {
        using var loggerFactory = LoggerFactory.Create(static builder =>
            builder.AddConsole(static options => options.LogToStandardErrorThreshold = LogLevel.Trace));
        var logger = loggerFactory.CreateLogger("NuStreamDocs.CpuReport");
        if (args.Length is 0)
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

        var topN = args.Length >= 2
                   && int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                   && parsed > 0
            ? parsed
            : DefaultTopN;

        var stats = AggregateSamples(tracePath, CancellationToken.None);
        if (stats.TotalSamples is 0)
        {
            LogNoThreadSamples(logger);
            return ExitCodeNoThreadSamples;
        }

        WriteHeader(tracePath, stats.TotalSamples, output);
        WriteMethodTable(stats, topN, output);
        WriteStackTable(stats, topN, output);
        return 0;
    }

    /// <summary>Formats the resolved names in leaf-to-caller order.</summary>
    /// <param name="frames">Resolved names at the report's depth.</param>
    /// <returns>Formatted names, or an explicit empty-stack label.</returns>
    internal static ApiCompatString FormatFrames(ReadOnlySpan<string> frames) =>
        frames.IsEmpty ? "<no frames>" : string.Join(" <- ", frames);

    /// <summary>Returns the shortened name for a code address in the trace.</summary>
    /// <param name="address">Code address from the trace.</param>
    /// <param name="frameNames">Names already resolved for this trace.</param>
    /// <returns>Shortened method name, or empty for an unresolved address.</returns>
    internal static ApiCompatString ResolveFrameName(TraceCodeAddress? address, Dictionary<CodeAddressIndex, ApiCompatString> frameNames)
    {
        if (address is null)
        {
            return default;
        }

        ref var name = ref CollectionsMarshal.GetValueRefOrAddDefault(frameNames, address.CodeAddressIndex, out var found);
        if (!found)
        {
            name = ShortenFrame(address.FullMethodName);
        }

        return name;
    }

    /// <summary>Drops the parameter list from a frame name.</summary>
    /// <param name="fullName">Method name from the trace.</param>
    /// <returns>The shortened frame name.</returns>
    internal static ApiCompatString ShortenFrame(ApiCompatString fullName)
    {
        var text = fullName.Value.AsSpan();
        var paren = text.IndexOf('(');
        return paren > 0 ? new string(text[..paren]) : fullName;
    }

    /// <summary>Records the leaf's self sample and returns its label for the stack table.</summary>
    /// <param name="name">Shortened leaf name, if the trace resolved it.</param>
    /// <param name="byMethod">Per-method accumulator map.</param>
    /// <returns>Method label, or an unmanaged label when the name is absent.</returns>
    internal static ApiCompatString RecordLeaf(ApiCompatString name, Dictionary<string, MethodStat> byMethod)
    {
        if (name.IsEmpty)
        {
            return "<unmanaged>";
        }

        ref var stat = ref CollectionsMarshal.GetValueRefOrAddDefault(byMethod, name, out _);
        stat.SelfSamples++;
        return name;
    }

    /// <summary>Counts a resolved method at most once for the current thread sample.</summary>
    /// <param name="name">Shortened method name, if the trace resolved it.</param>
    /// <param name="byMethod">Per-method accumulator map.</param>
    /// <param name="seen">Methods already counted for this sample.</param>
    internal static void RecordInclusive(ApiCompatString name, Dictionary<string, MethodStat> byMethod, HashSet<string> seen)
    {
        if (name.IsEmpty || !seen.Add(name))
        {
            return;
        }

        ref var stat = ref CollectionsMarshal.GetValueRefOrAddDefault(byMethod, name, out _);
        stat.InclusiveSamples++;
    }

    /// <summary>Reports the required command-line arguments.</summary>
    /// <param name="logger">Diagnostic destination.</param>
    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "usage: smkd-cpureport <path-to-trace.nettrace> [topN]")]
    private static partial void LogUsage(ILogger logger);

    /// <summary>Reports a missing trace input.</summary>
    /// <param name="logger">Diagnostic destination.</param>
    /// <param name="tracePath">Requested trace path.</param>
    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "trace file not found: {TracePath}")]
    private static partial void LogTraceFileNotFound(ILogger logger, string tracePath);

    /// <summary>Reports a trace without thread samples with call stacks.</summary>
    /// <param name="logger">Diagnostic destination.</param>
    [LoggerMessage(EventId = 3, Level = LogLevel.Error,
        Message = "trace contained no thread samples with call stacks. Make sure the benchmark was instrumented with [EventPipeProfiler(EventPipeProfile.CpuSampling)].")]
    private static partial void LogNoThreadSamples(ILogger logger);

    /// <summary>Counts self and inclusive thread samples per managed method and samples per call stack.</summary>
    /// <param name="tracePath">Absolute path to the <c>.nettrace</c> file.</param>
    /// <param name="cancellationToken">Cancellation requested while reading the trace.</param>
    /// <returns>The aggregated stats.</returns>
    private static AggregatedStats AggregateSamples(in FilePath tracePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ThreadSamples samples = new(cancellationToken);

        // TraceLog needs the .etlx indexed form to expose CallStack data.
        FilePath etlxPath = TraceLog.CreateFromEventPipeDataFile(tracePath.Value);
        try
        {
            using TraceLog traceLog = new(etlxPath.Value);
            using var source = traceLog.Events.GetSource();

            // Listen through AllEvents because the typed sample-profiler parser is internal.
            source.AllEvents += samples.RecordEvent;

            _ = source.Process();
        }
        finally
        {
            // clean it up so repeat runs don't accumulate copies.
            if (!string.Equals(etlxPath.Value, tracePath.Value, StringComparison.OrdinalIgnoreCase))
            {
                etlxPath.Delete();
            }
        }

        return samples.GetStatistics();
    }

    /// <summary>Adds one inclusive sample for every distinct method in the stack.</summary>
    /// <param name="stack">Sample call stack (leaf-first).</param>
    /// <param name="byMethod">Per-method accumulator map.</param>
    /// <param name="seen">Reusable set of methods already counted for this sample.</param>
    /// <param name="frameNames">Resolved method names for this trace.</param>
    private static void AccumulateInclusive(
        TraceCallStack stack,
        Dictionary<string, MethodStat> byMethod,
        HashSet<string> seen,
        Dictionary<CodeAddressIndex, ApiCompatString> frameNames)
    {
        seen.Clear();
        var current = stack;
        while (current is not null)
        {
            RecordInclusive(ResolveFrameName(current.CodeAddress, frameNames), byMethod, seen);
            current = current.Caller;
        }
    }

    /// <summary>Prints the top-N methods by self and inclusive sample counts.</summary>
    /// <param name="stats">Aggregated stats to render.</param>
    /// <param name="topN">Maximum rows to emit.</param>
    /// <param name="writer">Report output destination.</param>
    private static void WriteMethodTable(AggregatedStats stats, int topN, TextWriter writer)
    {
        writer.WriteLine($"## Top {topN} methods by self samples");
        writer.WriteLine();
        writer.WriteLine("| Method | Self samples | Self % | Inclusive samples | Inclusive % |");
        writer.WriteLine("|---|---:|---:|---:|---:|");
        KeyValuePair<string, MethodStat>[] methods = [.. stats.ByMethod];
        Array.Sort(methods, static (left, right) => right.Value.SelfSamples.CompareTo(left.Value.SelfSamples));
        for (var i = 0; i < Math.Min(topN, methods.Length); i++)
        {
            var (method, stat) = methods[i];
            var selfPct = stat.SelfSamples * PercentMultiplier / stats.TotalSamples;
            var inclPct = stat.InclusiveSamples * PercentMultiplier / stats.TotalSamples;
            writer.WriteLine(
                            $"| `{Escape(method)}` | {stat.SelfSamples:N0} | {selfPct:F1}% | {stat.InclusiveSamples:N0} | {inclPct:F1}% |");
        }

        writer.WriteLine();
    }

    /// <summary>Prints the top-N call stacks by sample count.</summary>
    /// <param name="stats">Aggregated stats to render.</param>
    /// <param name="topN">Maximum rows to emit.</param>
    /// <param name="writer">Report output destination.</param>
    private static void WriteStackTable(AggregatedStats stats, int topN, TextWriter writer)
    {
        writer.WriteLine($"## Top {topN} call stacks by sample count (depth {StackDepth})");
        writer.WriteLine();
        writer.WriteLine("| Leaf | Samples | % | Stack |");
        writer.WriteLine("|---|---:|---:|---|");
        KeyValuePair<string, StackStat>[] stacks = [.. stats.ByStack];
        Array.Sort(stacks, static (left, right) => right.Value.Samples.CompareTo(left.Value.Samples));
        for (var i = 0; i < Math.Min(topN, stacks.Length); i++)
        {
            var (stack, stat) = stacks[i];
            var pct = stat.Samples * PercentMultiplier / stats.TotalSamples;
            writer.WriteLine($"| `{Escape(stat.LeafMethod)}` | {stat.Samples:N0} | {pct:F1}% | {Escape(stack)} |");
        }
    }

    /// <summary>Walks <paramref name="stack"/> top-down and formats it as a single line, truncated to <paramref name="depth"/> frames.</summary>
    /// <param name="stack">Stack to render.</param>
    /// <param name="depth">Maximum frame count to include.</param>
    /// <param name="frameNames">Resolved method names for this trace.</param>
    /// <returns>The formatted stack line.</returns>
    private static ApiCompatString FormatStack(TraceCallStack stack, int depth, Dictionary<CodeAddressIndex, ApiCompatString> frameNames)
    {
        List<string> frames = [with(depth)];
        var current = stack;
        while (current is not null && frames.Count < depth)
        {
            var name = ResolveFrameName(current.CodeAddress, frameNames);
            if (!name.IsEmpty)
            {
                frames.Add(name);
            }

            current = current.Caller;
        }

        return FormatFrames(CollectionsMarshal.AsSpan(frames));
    }

    /// <summary>Escapes a value so it's safe to drop into a markdown table cell.</summary>
    /// <param name="value">Raw text.</param>
    /// <returns>Escaped text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Escape(string value) => value
        .Replace("|", "\\|", StringComparison.Ordinal)
        .Replace("\n", " ", StringComparison.Ordinal);

    /// <summary>Per-method sample accumulator (mutable struct held in dictionary).</summary>
    internal record struct MethodStat
    {
        /// <summary>Gets or sets number of samples whose leaf-most stack frame was this method.</summary>
        public long SelfSamples { get; set; }

        /// <summary>Gets or sets number of samples whose stack contained this method anywhere.</summary>
        public long InclusiveSamples { get; set; }
    }

    /// <summary>Per-stack sample accumulator (mutable struct held in dictionary).</summary>
    internal record struct StackStat
    {
        /// <summary>Gets or sets number of samples that landed on this stack.</summary>
        public long Samples { get; set; }

        /// <summary>Gets or sets the leaf method used as the row label.</summary>
        public ApiCompatString LeafMethod { get; set; }
    }

    /// <summary>Accumulates method and stack counts for one input trace.</summary>
    /// <param name="cancellationToken">Cancellation for the trace pass.</param>
    [System.Diagnostics.DebuggerDisplay("ThreadSamples: {_totalSamples} samples")]
    internal sealed class ThreadSamples(CancellationToken cancellationToken)
    {
        /// <summary>Sample counts by method.</summary>
        private readonly Dictionary<string, MethodStat> _byMethod = [with(StringComparer.Ordinal)];

        /// <summary>Sample counts by rendered stack.</summary>
        private readonly Dictionary<string, StackStat> _byStack = [with(StringComparer.Ordinal)];

        /// <summary>Rendered stack labels for previously seen stacks.</summary>
        private readonly Dictionary<CallStackIndex, ApiCompatString> _stackNames = [];

        /// <summary>Shortened names for previously seen code addresses.</summary>
        private readonly Dictionary<CodeAddressIndex, ApiCompatString> _frameNames = [];

        /// <summary>Methods counted in the current thread sample.</summary>
        private readonly HashSet<string> _seen = [with(StringComparer.Ordinal)];

        /// <summary>Number of samples with a call stack.</summary>
        private long _totalSamples;

        /// <summary>Records a thread sample and ignores unrelated trace events.</summary>
        /// <param name="data">Trace event under inspection.</param>
        internal void RecordEvent(TraceEvent data)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(data.ProviderName, SampleProfilerProvider, StringComparison.Ordinal)
                || !string.Equals(data.OpcodeName, SampleEventOpcode, StringComparison.Ordinal))
            {
                return;
            }

            Add(data.CallStack());
        }

        /// <summary>Adds a sample when its stack was captured.</summary>
        /// <param name="stack">Stack from a thread sample, or null when absent.</param>
        internal void Add(TraceCallStack? stack)
        {
            if (stack is null)
            {
                return;
            }

            _totalSamples++;
            var leaf = RecordLeaf(ResolveFrameName(stack.CodeAddress, _frameNames), _byMethod);
            AccumulateInclusive(stack, _byMethod, _seen, _frameNames);

            ref var stackKey = ref CollectionsMarshal.GetValueRefOrAddDefault(_stackNames, stack.CallStackIndex, out var seenStack);
            if (!seenStack)
            {
                stackKey = FormatStack(stack, StackDepth, _frameNames);
            }

            ref var stat = ref CollectionsMarshal.GetValueRefOrAddDefault(_byStack, stackKey, out var seenLabel);
            if (!seenLabel)
            {
                stat.LeafMethod = leaf;
            }

            stat.Samples++;
        }

        /// <summary>Returns the report counts for samples recorded so far.</summary>
        /// <returns>Aggregated trace statistics.</returns>
        internal AggregatedStats GetStatistics() => new(_byMethod, _byStack, _totalSamples);
    }

    /// <summary>Result of the trace pass.</summary>
    /// <param name="ByMethod">Per-method sample accumulators.</param>
    /// <param name="ByStack">Per-stack sample accumulators (stack key -> stat).</param>
    /// <param name="TotalSamples">Total number of thread samples with a call stack.</param>
    internal sealed record AggregatedStats(
        Dictionary<string, MethodStat> ByMethod,
        Dictionary<string, StackStat> ByStack,
        long TotalSamples);
}
