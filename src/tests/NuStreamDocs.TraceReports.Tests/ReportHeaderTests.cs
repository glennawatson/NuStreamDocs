// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using Microsoft.Diagnostics.Tracing.Etlx;
using NuStreamDocs.AllocReport;

namespace NuStreamDocs.TraceReports.Tests;

/// <summary>Tests how both trace reports describe the scope of their samples.</summary>
public class ReportHeaderTests
{
    /// <summary>A method label with no parameter list.</summary>
    private const string MethodLabel = "Worker.Active";

    /// <summary>Shows the missing stack totals even if those samples do not make the top rows.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AllocationHeader_IncludesMissingStackTotals()
    {
        const int SampleBytes = 64;
        AllocationSamples samples = new();
        samples.Add("System.String", CallStackIndex.Invalid, SampleBytes);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);

        AllocReport.Program.WriteHeader("allocations.nettrace", samples, output);

        var report = output.ToString();
        await Assert.That(report).Contains("Allocation Report -- allocations.nettrace");
        await Assert.That(report).Contains("No call stack: **1** samples, **64 B** sampled allocation bytes");
    }

    /// <summary>Reports allocation weights across the full supported range, including a zero-weight trace.</summary>
    /// <param name="bytes">The sample's byte weight.</param>
    /// <param name="expectedCell">Expected formatted bytes and percentage.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(0L, "0 B | 0.0%")]
    [Arguments(2L << 10, "2.00 KB | 100.0%")]
    [Arguments(2L << 20, "2.00 MB | 100.0%")]
    [Arguments(2L << 30, "2.00 GB | 100.0%")]
    public async Task AllocationTypeTable_FormatsSampledWeight(long bytes, string expectedCell)
    {
        AllocationSamples samples = new();
        samples.Add("System.Byte[]", CallStackIndex.Invalid, bytes);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);

        AllocReport.Program.WriteTypeTable(samples, 1, output);

        var localizedCell = expectedCell.Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal);
        await Assert.That(output.ToString()).Contains(localizedCell);
    }

    /// <summary>Describes the recorded counts without treating samples from different threads as elapsed or CPU time.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ThreadHeader_ReportsCountsWithoutInferringDuration()
    {
        const int SampleCount = 3;
        await using var output = new StringWriter(CultureInfo.InvariantCulture);

        CpuReport.Program.WriteHeader("threads.nettrace", SampleCount, output);

        var report = output.ToString();
        await Assert.That(report).Contains("Thread Sample Report -- threads.nettrace");
        await Assert.That(report).Contains("Thread samples with a call stack: **3**");
        await Assert.That(report).Contains("can overlap and include waiting threads");
        await Assert.That(report).DoesNotContain("wall-time");
    }

    /// <summary>Thread samples without a captured stack do not inflate either table's counts.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ThreadSampleWithoutStackIsNotCounted()
    {
        var samples = new CpuReport.Program.ThreadSamples(CancellationToken.None);
        samples.Add(null);
        var stats = samples.GetStatistics();
        await Assert.That(stats.TotalSamples).IsEqualTo(0L);
        await Assert.That(stats.ByMethod).IsEmpty();
        await Assert.That(stats.ByStack).IsEmpty();
    }

    /// <summary>Recognizes unresolved frames and names that do not carry a signature.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FormatsThreadStackBoundaries()
    {
        await Assert.That(CpuReport.Program.ResolveFrameName(null, []).IsEmpty).IsTrue();
        await Assert.That(CpuReport.Program.FormatFrames([]).ToStringValue()).IsEqualTo("<no frames>");
        await Assert.That(CpuReport.Program.ShortenFrame(MethodLabel).ToStringValue()).IsEqualTo(MethodLabel);
        await Assert.That(CpuReport.Program.ShortenFrame("Worker.Active(int)").ToStringValue()).IsEqualTo(MethodLabel);
    }

    /// <summary>Handles allocation frames that lack an address or a parameter list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FormatsAllocationStackBoundaries()
    {
        await Assert.That(AllocReport.Program.GetFrameName(null).IsEmpty).IsTrue();
        await Assert.That(AllocReport.Program.FormatStack(null, 1).ToStringValue()).IsEqualTo("<no frames>");
        await Assert.That(AllocReport.Program.ShortenFrame(MethodLabel).ToStringValue()).IsEqualTo(MethodLabel);
        await Assert.That(AllocReport.Program.ShortenFrame("Worker.Active(int)").ToStringValue()).IsEqualTo(MethodLabel);
    }

    /// <summary>Counts recursive methods once per sample and leaves unmanaged frames out of method counts.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CountsResolvedMethodFramesOncePerThreadSample()
    {
        Dictionary<string, CpuReport.Program.MethodStat> methods = [];
        HashSet<string> seen = [];

        var leaf = CpuReport.Program.RecordLeaf(default, methods);
        CpuReport.Program.RecordInclusive(default, methods, seen);
        await Assert.That(leaf.ToStringValue()).IsEqualTo("<unmanaged>");
        await Assert.That(methods).IsEmpty();

        leaf = CpuReport.Program.RecordLeaf(MethodLabel, methods);
        CpuReport.Program.RecordInclusive(MethodLabel, methods, seen);
        CpuReport.Program.RecordInclusive(MethodLabel, methods, seen);
        await Assert.That(leaf.ToStringValue()).IsEqualTo(MethodLabel);
        await Assert.That(methods[MethodLabel].SelfSamples).IsEqualTo(1L);
        await Assert.That(methods[MethodLabel].InclusiveSamples).IsEqualTo(1L);
    }
}
