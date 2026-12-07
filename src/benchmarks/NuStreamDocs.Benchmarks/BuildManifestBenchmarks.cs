// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Caching;
using NuStreamDocs.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures indexing caller-owned page entries for subsequent manifest lookups.</summary>
[DebuggerDisplay("BuildManifestBenchmarks: Pages={Pages}")]
[ShortRunJob]
[MemoryDiagnoser]
public class BuildManifestBenchmarks
{
    /// <summary>Small documentation project.</summary>
    private const int SmallSite = 50;

    /// <summary>Medium documentation project.</summary>
    private const int MediumSite = 500;

    /// <summary>Manifest receiving the entries.</summary>
    private readonly BuildManifest _manifest = BuildManifest.Empty();

    /// <summary>Entries supplied as a contiguous array.</summary>
    private ManifestEntry[] _entries = [];

    /// <summary>The same entries in their original queue order.</summary>
    private ConcurrentQueue<ManifestEntry> _queue = new();

    /// <summary>Gets or sets the number of distinct page paths.</summary>
    [Params(0, SmallSite, MediumSite)]
    public int Pages { get; set; }

    /// <summary>Creates the page keys and input collections outside the measured operation.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var digest = ContentHasher.Hash("page"u8);
        _entries = new ManifestEntry[Pages];
        for (var i = 0; i < _entries.Length; i++)
        {
            _entries[i] = new(StringCompose.ConcatInt("page-", i), digest, i);
        }

        _queue = new(_entries);
    }

    /// <summary>Replaces the lookup from a caller-owned array.</summary>
    /// <returns>Number of indexed paths.</returns>
    [Benchmark(Baseline = true)]
    public int ReplaceArray()
    {
        _manifest.Replace(_entries);
        return _manifest.Count;
    }

    /// <summary>Replaces the lookup without consuming the caller's queue.</summary>
    /// <returns>Number of indexed paths.</returns>
    [Benchmark]
    public int ReplaceQueue()
    {
        _manifest.Replace(_queue);
        return _manifest.Count;
    }
}
