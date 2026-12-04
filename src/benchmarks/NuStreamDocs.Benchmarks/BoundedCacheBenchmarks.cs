// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Caching;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures cache hits and replacements in a cache at capacity.</summary>
[DebuggerDisplay("BoundedCacheBenchmarks: {Capacity}")]
[ShortRunJob]
[MemoryDiagnoser]
public class BoundedCacheBenchmarks
{
    /// <summary>Cache that is filled before measurements begin.</summary>
    private BoundedCache<int, int> _cache = null!;

    /// <summary>Number of distinct keys in the replacement cycle.</summary>
    private int _keyRange;

    /// <summary>Next missing key to insert.</summary>
    private int _nextKey;

    /// <summary>Gets or sets the number of retained entries.</summary>
    [Params(64, 1024)]
    public int Capacity { get; set; }

    /// <summary>Fills the cache with known entries.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _cache = new(Capacity, TimeSpan.FromHours(1));
        for (var key = 0; key < Capacity; key++)
        {
            _cache.Set(key, key);
        }

        _nextKey = Capacity;
        _keyRange = Capacity + Capacity;
    }

    /// <summary>Reads an entry present in the cache.</summary>
    /// <returns>The entry value.</returns>
    [Benchmark]
    public int Hit() => _cache.TryGet(0, out var value) ? value : -1;

    /// <summary>Inserts a missing key, evicting one least-recently-used entry.</summary>
    /// <returns>The inserted value.</returns>
    [Benchmark]
    public int InsertAtCapacity()
    {
        var key = _nextKey;
        _cache.Set(key, key);
        _nextKey = (key + 1) % _keyRange;
        return key;
    }
}
