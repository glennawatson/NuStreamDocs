// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics.Tracing;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Tracing.Etlx;
using NuStreamDocs.AllocReport;

namespace NuStreamDocs.TraceReports.Tests;

/// <summary>Tests both report commands using freshly recorded EventPipe traces.</summary>
public class TraceReportCommandTests
{
    /// <summary>CLR events for garbage collection and sampled allocations.</summary>
    private const long GcKeywords = 1;

    /// <summary>Number of allocations to make allocation ticks observable.</summary>
    private const int AllocationCount = 4 * 1024;

    /// <summary>Size of each managed allocation used to exercise the sampler.</summary>
    private const int AllocationSize = 8 * 1024;

    /// <summary>Runtime's circular trace buffer capacity.</summary>
    private const int TraceBufferMegabytes = 16;

    /// <summary>Trace capture timeout in milliseconds.</summary>
    private const int CaptureTimeoutMilliseconds = 20_000;

    /// <summary>File stream copy buffer size.</summary>
    private const int CopyBufferSize = 8192;

    /// <summary>A report limited to one row in each of its two tables.</summary>
    private const int OneRowPerTable = 2;

    /// <summary>Reports allocations and thread samples when both providers are enabled.</summary>
    /// <param name="cancellationToken">Cancellation for trace collection.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Timeout(CaptureTimeoutMilliseconds)]
    [NotInParallel]
    public async Task Main_TraceWithAllocationsAndThreadSamples_ReturnsSuccess(CancellationToken cancellationToken)
    {
        EventPipeProvider[] providers =
        [
            new("Microsoft-Windows-DotNETRuntime", EventLevel.Verbose, GcKeywords),
            new("Microsoft-DotNETCore-SampleProfiler", EventLevel.Informational),
        ];

        var path = GetUniqueTracePath();
        var indexedPath = $"{path}.etlx";
        try
        {
            await CaptureTraceAsync(path, providers, cancellationToken);

            var allocation = CaptureReport(AllocReport.Program.Run, path, "1");
            var threads = CaptureReport(CpuReport.Program.Run, path, "1");
            await Assert.That(allocation.ExitCode).IsEqualTo(0);
            await Assert.That(threads.ExitCode).IsEqualTo(0);
            await Assert.That(allocation.Report).Contains("| Type | Sampled bytes | % | Samples | Stack ID | Stack |");
            await Assert.That(threads.Report).Contains("| Method | Self samples | Self % | Inclusive samples | Inclusive % |");
            await Assert.That(CountRows(allocation.Report)).IsEqualTo(OneRowPerTable);
            await Assert.That(CountRows(threads.Report)).IsEqualTo(OneRowPerTable);

            var allocationDefault = CaptureReport(AllocReport.Program.Run, path, "not-a-count");
            var threadsDefault = CaptureReport(CpuReport.Program.Run, path, "0");
            await Assert.That(allocationDefault.ExitCode).IsEqualTo(0);
            await Assert.That(threadsDefault.ExitCode).IsEqualTo(0);
            await Assert.That(allocationDefault.Report).Contains("## Top 25 types by sampled bytes");
            await Assert.That(threadsDefault.Report).Contains("## Top 25 methods by self samples");
            await Assert.That(File.Exists(indexedPath)).IsFalse();

            using TraceLog indexed = new(TraceLog.CreateFromEventPipeDataFile(path));
            var missingStack = new AllocationSamples();
            missingStack.Add("System.Byte[]", CallStackIndex.Invalid, AllocationSize);
            await using var output = new StringWriter(CultureInfo.InvariantCulture);
            AllocReport.Program.WriteStackTable(missingStack, indexed.CallStacks, 1, output);
            await Assert.That(output.ToString()).Contains("| -1 | <no call stack> |");
            await Assert.That(AllocReport.Program.FormatStack(indexed.CallStacks[(CallStackIndex)0], 0).ToStringValue())
                .IsEqualTo("<no frames>");
        }
        finally
        {
            File.Delete(path);
            File.Delete(indexedPath);
        }
    }

    /// <summary>Returns the no-samples status when a valid trace enabled neither report's provider.</summary>
    /// <param name="cancellationToken">Cancellation for trace collection.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Timeout(CaptureTimeoutMilliseconds)]
    [NotInParallel]
    public async Task Main_TraceWithoutReportProviders_ReturnsNoSamples(CancellationToken cancellationToken)
    {
        const int NoSamplesExitCode = 3;
        EventPipeProvider[] providers = [new("System.Runtime", EventLevel.Informational)];
        var path = GetUniqueTracePath();
        try
        {
            await CaptureTraceAsync(path, providers, cancellationToken);

            await Assert.That(AllocReport.Program.Main([path])).IsEqualTo(NoSamplesExitCode);
            await Assert.That(CpuReport.Program.Main([path])).IsEqualTo(NoSamplesExitCode);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Rejects missing arguments with the command usage status.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Main_NoArguments_ReturnsUsageError()
    {
        await Assert.That(AllocReport.Program.Main([])).IsEqualTo(1);
        await Assert.That(CpuReport.Program.Main([])).IsEqualTo(1);
    }

    /// <summary>Rejects a missing input file before attempting to index it.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Main_MissingTrace_ReturnsFileNotFound()
    {
        const int FileNotFoundExitCode = 2;
        var path = GetUniqueTracePath();

        await Assert.That(AllocReport.Program.Main([path])).IsEqualTo(FileNotFoundExitCode);
        await Assert.That(CpuReport.Program.Main([path])).IsEqualTo(FileNotFoundExitCode);
    }

    /// <summary>Captures the command's Markdown output in an isolated writer.</summary>
    /// <param name="command">Report entry point.</param>
    /// <param name="path">Input trace path.</param>
    /// <param name="rowLimit">Value passed as the optional row limit.</param>
    /// <returns>The command status and written Markdown.</returns>
    private static (int ExitCode, string Report) CaptureReport(Func<string[], TextWriter, int> command, string path, string rowLimit)
    {
        using var output = new StringWriter(CultureInfo.CurrentCulture);
        var exitCode = command([path, rowLimit], output);
        return (exitCode, output.ToString());
    }

    /// <summary>Counts Markdown data rows across both tables.</summary>
    /// <param name="report">Markdown output.</param>
    /// <returns>Number of emitted data rows.</returns>
    private static int CountRows(string report)
    {
        var count = 0;
        foreach (var line in report.AsSpan().EnumerateLines())
        {
            if (line.StartsWith("| `", StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Captures a short local trace with a managed workload.</summary>
    /// <param name="path">Temporary trace file.</param>
    /// <param name="providers">Enabled EventPipe providers.</param>
    /// <param name="cancellationToken">Cancellation for the trace session and file copy.</param>
    /// <returns>A task representing the capture.</returns>
    private static async Task CaptureTraceAsync(string path, EventPipeProvider[] providers, CancellationToken cancellationToken)
    {
        var client = new DiagnosticsClient(Environment.ProcessId);
        using var session = await client.StartEventPipeSessionAsync(providers, requestRundown: true, TraceBufferMegabytes, cancellationToken);
        await Task.WhenAll(CopyTraceAsync(session.EventStream, path, cancellationToken), FinishTraceAsync(session, cancellationToken));
    }

    /// <summary>Drains the diagnostic stream into a temporary trace file.</summary>
    /// <param name="events">Stream from the active diagnostic session.</param>
    /// <param name="path">Temporary trace file.</param>
    /// <param name="cancellationToken">Cancellation for the trace copy.</param>
    /// <returns>A task representing the copy.</returns>
    private static async Task CopyTraceAsync(Stream events, string path, CancellationToken cancellationToken)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferSize, FileOptions.Asynchronous);
        await events.CopyToAsync(file, cancellationToken);
    }

    /// <summary>Runs the workload and signals the end of the trace.</summary>
    /// <param name="session">Active diagnostic session.</param>
    /// <param name="cancellationToken">Cancellation for the workload and trace session.</param>
    /// <returns>A task representing workload completion.</returns>
    private static async Task FinishTraceAsync(EventPipeSession session, CancellationToken cancellationToken)
    {
        try
        {
            Allocate(cancellationToken);
        }
        finally
        {
            await session.StopAsync(cancellationToken);
        }
    }

    /// <summary>Creates managed allocations while sampling is enabled.</summary>
    /// <param name="cancellationToken">Cancellation for the workload.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Allocate(CancellationToken cancellationToken)
    {
        var payload = new byte[AllocationCount][];
        for (var i = 0; i < payload.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = new byte[AllocationSize];
            bytes.AsSpan().Fill((byte)i);
            payload[i] = bytes;
        }

        GC.KeepAlive(payload);
    }

    /// <summary>Gets a file name outside the checkout for a test trace.</summary>
    /// <returns>A unique absolute path ending in <c>.nettrace</c>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GetUniqueTracePath() => Path.Join(Path.GetTempPath(), $"nustreamdocs-report-{Guid.NewGuid():N}.nettrace");
}
