// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using Microsoft.Diagnostics.NETCore.Client;
using NuStreamDocs.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures converting a managed trace and writing its Markdown reports.</summary>
[DebuggerDisplay("Trace report fixture: {_workspace}")]
[ShortRunJob]
[MemoryDiagnoser]
public class TraceReportCommandBenchmarks
{
    /// <summary>CLR keyword for GC events, including sampled allocations.</summary>
    private const long GcKeyword = 1;

    /// <summary>Trace session's circular buffer capacity in megabytes.</summary>
    private const int TraceBufferMegabytes = 16;

    /// <summary>Number of payloads to allocate while recording the fixture.</summary>
    private const int PayloadCount = 4_096;

    /// <summary>Each payload's byte size.</summary>
    private const int PayloadSize = 8_192;

    /// <summary>Time limit for diagnostics IPC and writing the fixture.</summary>
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Directory containing the fixture and any intermediate trace index.</summary>
    private DirectoryPath _workspace;

    /// <summary>Arguments shared by both commands for this fixture.</summary>
    private string[] _arguments = [];

    /// <summary>Records a valid trace outside the measured operation.</summary>
    /// <returns>A task representing fixture creation.</returns>
    /// <exception cref="InvalidOperationException">The trace has no allocation or CPU samples.</exception>
    [GlobalSetup]
    public async Task GlobalSetup()
    {
        _workspace = Directory.CreateTempSubdirectory("nustreamdocs-report-benchmark-").FullName;
        var tracePath = _workspace.File("samples.nettrace");
        _arguments = [tracePath];

        try
        {
            using var timeout = new CancellationTokenSource(CaptureTimeout);
            var cancellationToken = timeout.Token;
            EventPipeProvider[] providers =
            [
                new("Microsoft-Windows-DotNETRuntime", EventLevel.Verbose, GcKeyword),
                new("Microsoft-DotNETCore-SampleProfiler", EventLevel.Informational),
            ];

            await using (var file = File.OpenWrite(tracePath))
            {
                var client = new DiagnosticsClient(Environment.ProcessId);
                using var session = await client.StartEventPipeSessionAsync(providers, requestRundown: true, TraceBufferMegabytes, cancellationToken).ConfigureAwait(false);
                await Task.WhenAll(
                    session.EventStream.CopyToAsync(file, cancellationToken),
                    RecordSamplesAsync(session, cancellationToken)).ConfigureAwait(false);
            }

            if (WriteAllocationReport() != 0 || WriteCpuReport() != 0)
            {
                throw new InvalidOperationException("The benchmark trace must contain allocation and thread samples.");
            }
        }
        catch
        {
            GlobalCleanup();
            throw;
        }
    }

    /// <summary>Removes the trace and any intermediate files.</summary>
    [GlobalCleanup]
    public void GlobalCleanup()
    {
        if (Directory.Exists(_workspace))
        {
            Directory.Delete(_workspace, recursive: true);
        }
    }

    /// <summary>Indexes the trace, aggregates allocation samples, and formats the report.</summary>
    /// <returns>The command exit code.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int WriteAllocationReport() => AllocReport.Program.Run(_arguments, TextWriter.Null);

    /// <summary>Reads the thread samples, aggregates stacks and methods, and formats the report.</summary>
    /// <returns>The command exit code.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int WriteCpuReport() => CpuReport.Program.Run(_arguments, TextWriter.Null);

    /// <summary>Produces managed allocations and CPU samples, then stops the recording.</summary>
    /// <param name="session">Active diagnostic session.</param>
    /// <param name="cancellationToken">Cancellation for fixture generation.</param>
    /// <returns>A task representing completion of the recording.</returns>
    private static async Task RecordSamplesAsync(EventPipeSession session, CancellationToken cancellationToken)
    {
        try
        {
            var payloads = new byte[PayloadCount][];
            for (var i = 0; i < payloads.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var payload = new byte[PayloadSize];
                payload.AsSpan().Fill((byte)i);
                payloads[i] = payload;
            }

            GC.KeepAlive(payloads);
        }
        finally
        {
            await session.StopAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
