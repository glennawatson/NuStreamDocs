// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures writer lease ownership on the same thread with and without a stale copy.</summary>
[DebuggerDisplay("Page writer rentals")]
[ShortRunJob]
[MemoryDiagnoser]
public class PageWriterRentalBenchmarks
{
    /// <summary>Rents and returns one writer for an empty page.</summary>
    /// <returns>The initial byte count.</returns>
    [Benchmark]
    public int RentAndReturn()
    {
        using var page = PageBuilderPool.Rent();
        return page.Writer.WrittenCount;
    }

    /// <summary>Returns a copy after the same writer has been rented again.</summary>
    /// <returns>The new page's byte count after disposing the stale lease.</returns>
    [Benchmark]
    public int ReturnStaleCopy()
    {
        var original = PageBuilderPool.Rent();
        var stale = original;
        original.Dispose();
        using var next = PageBuilderPool.Rent();
        next.Writer.GetSpan(1)[0] = 1;
        next.Writer.Advance(1);
        stale.Dispose();
        return next.Writer.WrittenCount;
    }
}
