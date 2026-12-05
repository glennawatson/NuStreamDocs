// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures fresh writer rentals while every previously parked writer is held out of the pool.</summary>
[DebuggerDisplay("Cold page writer rentals")]
[ShortRunJob]
[MemoryDiagnoser]
public class ColdPageWriterBenchmarks
{
    /// <summary>Independent rentals kept alive throughout the measured iteration.</summary>
    private const int Batch = 2048;

    /// <summary>Initial capacity of the small-page fixture.</summary>
    private const int Capacity = 64;

    /// <summary>Leases held across the iteration so no parked writers can be reused.</summary>
    private readonly PageBuilderRental[] _held = new PageBuilderRental[Batch];

    /// <summary>Fresh leases returned only after the measured interval.</summary>
    private readonly PageBuilderRental[] _fresh = new PageBuilderRental[Batch];

    /// <summary>Empties the pool before the measured batch.</summary>
    [IterationSetup]
    public void HoldParkedWriters()
    {
        for (var i = 0; i < _held.Length; i++)
        {
            _held[i] = PageBuilderPool.Rent(Capacity);
        }
    }

    /// <summary>Rents a batch without allowing any writer to be returned during measurement.</summary>
    [Benchmark(OperationsPerInvoke = Batch)]
    public void RentFresh()
    {
        for (var i = 0; i < _fresh.Length; i++)
        {
            _fresh[i] = PageBuilderPool.Rent(Capacity);
        }
    }

    /// <summary>Returns both batches after measurement.</summary>
    [IterationCleanup]
    public void ReturnAll()
    {
        for (var i = 0; i < _fresh.Length; i++)
        {
            _fresh[i].Dispose();
            _held[i].Dispose();
        }
    }
}
