// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.Diagnostics.Tracing.Etlx;
using NuStreamDocs.AllocReport;
using NuStreamDocs.Common;

namespace NuStreamDocs.TraceReports.Tests;

/// <summary>Checks allocation and thread reports against independent counting models.</summary>
public class TraceReportModelTests
{
    /// <summary>Seed for the trace fixtures.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Cases tried for each trace model.</summary>
    private const int Samples = 128;

    /// <summary>Maximum number of entries in one generated trace.</summary>
    private const int MaximumEvents = 64;

    /// <summary>Index of the unknown type or unresolved stack.</summary>
    private const int Unresolved = 0;

    /// <summary>Number of modeled allocation type labels.</summary>
    private const int AllocationTypeCount = 3;

    /// <summary>Number of modeled allocation stack labels.</summary>
    private const int AllocationStackCount = 4;

    /// <summary>Type labels used by the allocation model.</summary>
    private static readonly string[] AllocationTypes = ["<unknown>", "System.Byte[]", "System.String"];

    /// <summary>Resolved and unresolved method names for thread samples.</summary>
    private static readonly string[] ThreadMethods = [string.Empty, "Worker.Parse", "Worker.Render", "Worker.Flush"];

    /// <summary>Every modern or legacy allocation tick contributes exactly once to its total and groups.</summary>
    /// <param name="cancellationToken">Cancellation for generating allocation events.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AllocationTotalsAgreeWithIndependentBuckets(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, AllocationTypeCount - 1], Gen.Int[0, AllocationStackCount - 1], Gen.Int[0, 100_000], Gen.Bool)
            .Array[0, MaximumEvents]
            .Sample(events => CheckAllocations(events, cancellationToken), seed: Seed, iter: Samples, threads: 1);

    /// <summary>Recursion is counted once per thread sample and only the first frame counts as self time.</summary>
    /// <param name="cancellationToken">Cancellation for generating thread stacks.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ThreadCountsAgreeWithIndependentStackMembership(CancellationToken cancellationToken) =>
        Gen.Int[0, ThreadMethods.Length - 1].Array[1, MaximumEvents].Array[0, MaximumEvents]
            .Sample(events => CheckThreadStacks(events, cancellationToken), seed: Seed, iter: Samples, threads: 1);

    /// <summary>Checks the totals from a sequence of allocation ticks.</summary>
    /// <param name="events">Generated type, stack and event weight inputs.</param>
    /// <param name="cancellationToken">Cancellation for running the allocation model.</param>
    /// <returns>True when all counters agree.</returns>
    private static bool CheckAllocations((int Type, int Stack, int Bytes, bool Modern)[] events, CancellationToken cancellationToken)
    {
        const long BeyondLegacyRange = (long)uint.MaxValue + 1;
        AllocationSamples actual = new();
        var reference = new (ApiCompatString Type, CallStackIndex Stack, long Bytes)[events.Length];
        for (var i = 0; i < events.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (type, stack, bytes, modern) = events[i];
            var modernBytes = modern ? BeyondLegacyRange + bytes : 0;
            var stackIdentity = stack is Unresolved ? CallStackIndex.Invalid : (CallStackIndex)stack;
            Program.AddAllocation(actual, type is Unresolved ? default : AllocationTypes[type], stackIdentity, modernBytes, bytes);
            reference[i] = (AllocationTypes[type], stackIdentity, modern ? modernBytes : bytes);
        }

        var (bytesTotal, ticksTotal) = SumAllocations(reference, static _ => true);
        var (bytesUnresolved, ticksUnresolved) = SumAllocations(reference, static x => x.Stack is CallStackIndex.Invalid);
        return (actual.TotalBytes, actual.TotalSamples) == (bytesTotal, ticksTotal)
            && (actual.UnattributedBytes, actual.UnattributedSamples) == (bytesUnresolved, ticksUnresolved)
            && AllocationGroupsMatch(reference, static x => x.Type, actual.ByType)
            && AllocationGroupsMatch(reference, static x => (x.Type, x.Stack), actual.ByStack);
    }

    /// <summary>Checks each observed group by rescanning the reference events instead of aggregating as they arrive.</summary>
    /// <typeparam name="TKey">The grouping key.</typeparam>
    /// <param name="expected">The reference events.</param>
    /// <param name="keySelector">Selects a group from an event.</param>
    /// <param name="actual">The report's recorded weights.</param>
    /// <returns>True when both maps agree.</returns>
    private static bool AllocationGroupsMatch<TKey>(
        (ApiCompatString Type, CallStackIndex Stack, long Bytes)[] expected,
        Func<(ApiCompatString Type, CallStackIndex Stack, long Bytes), TKey> keySelector,
        Dictionary<TKey, AllocationSamples.Weight> actual)
        where TKey : notnull
    {
        HashSet<TKey> keys = [];
        foreach (var sample in expected)
        {
            _ = keys.Add(keySelector(sample));
        }

        foreach (var key in keys)
        {
            if (!actual.TryGetValue(key, out var weight)
                || (weight.Bytes, weight.Samples) != SumAllocations(expected, x => EqualityComparer<TKey>.Default.Equals(keySelector(x), key)))
            {
                return false;
            }
        }

        return keys.Count == actual.Count;
    }

    /// <summary>Counts raw events accepted by the reference filter.</summary>
    /// <param name="expected">The reference events.</param>
    /// <param name="filter">The filter for the total being checked.</param>
    /// <returns>The bytes and tick count.</returns>
    private static (long Bytes, long Ticks) SumAllocations(
        (ApiCompatString Type, CallStackIndex Stack, long Bytes)[] expected,
        Func<(ApiCompatString Type, CallStackIndex Stack, long Bytes), bool> filter)
    {
        long bytes = 0;
        long ticks = 0;
        foreach (var sample in expected)
        {
            if (!filter(sample))
            {
                continue;
            }

            bytes += sample.Bytes;
            ticks++;
        }

        return (bytes, ticks);
    }

    /// <summary>Checks self and inclusive counts from generated thread stacks.</summary>
    /// <param name="stacks">Generated stacks in leaf-to-root order.</param>
    /// <param name="cancellationToken">Cancellation for running the thread model.</param>
    /// <returns>True when all counts agree.</returns>
    private static bool CheckThreadStacks(int[][] stacks, CancellationToken cancellationToken)
    {
        Dictionary<string, CpuReport.Program.MethodStat> actual = [];
        HashSet<string> seen = [];
        foreach (var stack in stacks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            seen.Clear();
            _ = CpuReport.Program.RecordLeaf(ThreadMethods[stack[0]], actual);
            foreach (var method in stack)
            {
                CpuReport.Program.RecordInclusive(ThreadMethods[method], actual, seen);
            }
        }

        for (var method = 1; method < ThreadMethods.Length; method++)
        {
            var name = ThreadMethods[method];
            var stat = actual.GetValueOrDefault(name);
            var inclusive = 0;
            var self = 0;
            foreach (var stack in stacks)
            {
                inclusive += stack.AsSpan().Contains(method) ? 1 : 0;
                self += stack[0] == method ? 1 : 0;
            }

            if (stat.InclusiveSamples != inclusive || stat.SelfSamples != self)
            {
                return false;
            }
        }

        return !actual.ContainsKey(string.Empty);
    }
}
