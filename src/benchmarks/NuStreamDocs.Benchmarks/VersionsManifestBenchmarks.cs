// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Versions;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures reading, writing, and editing the version selector manifest.</summary>
[DebuggerDisplay("VersionsManifestBenchmarks: EntryCount={EntryCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class VersionsManifestBenchmarks
{
    /// <summary>Number of entries in a short release history.</summary>
    private const int SmallHistory = 8;

    /// <summary>Number of entries in a long release history.</summary>
    private const int LargeHistory = 256;

    /// <summary>Reusable destination for editing the manifest.</summary>
    private readonly ArrayBufferWriter<byte> _output = new();

    /// <summary>Release entries including stable and latest aliases.</summary>
    private VersionEntry[] _entries = [];

    /// <summary>UTF-8 manifest for the read workload.</summary>
    private byte[] _manifest = [];

    /// <summary>Most recent release with updated metadata.</summary>
    private VersionEntry _replacement;

    /// <summary>New release that does not appear in the manifest.</summary>
    private VersionEntry _newRelease;

    /// <summary>Gets or sets the number of releases in the manifest.</summary>
    [Params(SmallHistory, LargeHistory)]
    public int EntryCount { get; set; }

    /// <summary>Creates the release history and its UTF-8 manifest.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _entries = new VersionEntry[EntryCount];
        for (var i = 0; i < EntryCount; i++)
        {
            _entries[i] = new(StringCompose.ConcatInt("v", i), StringCompose.ConcatInt("Release ", i), []);
        }

        _entries[^1] = _entries[^1] with { Aliases = ["latest"u8.ToArray(), "stable"u8.ToArray()] };
        _replacement = _entries[^1] with { Title = "Latest stable release" };
        _newRelease = new(StringCompose.ConcatInt("v", EntryCount), "Upcoming release", []);
        VersionsManifest.WriteToUtf8(_entries, _output);
        _manifest = _output.WrittenSpan.ToArray();
    }

    /// <summary>Reads a version selector manifest from UTF-8.</summary>
    /// <returns>Parsed version entries.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public VersionEntry[] Read() => VersionsManifest.ReadFromUtf8(_manifest);

    /// <summary>Writes a manifest to a reusable destination.</summary>
    /// <returns>Number of bytes written.</returns>
    [Benchmark]
    public int Write()
    {
        _output.ResetWrittenCount();
        VersionsManifest.WriteToUtf8(_entries, _output);
        return _output.WrittenCount;
    }

    /// <summary>Updates a release while retaining its place in the manifest.</summary>
    /// <returns>Updated version entries.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public VersionEntry[] Replace() => VersionsManifest.Upsert(_entries, _replacement);

    /// <summary>Adds a previously unpublished release to the manifest.</summary>
    /// <returns>Version entries including the new release.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public VersionEntry[] Append() => VersionsManifest.Upsert(_entries, _newRelease);
}
