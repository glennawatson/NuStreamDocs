// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Metadata;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures discovering inherited metadata and merging it into page frontmatter.</summary>
[DebuggerDisplay("MetadataBenchmarks: DirectoryCount={DirectoryCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class MetadataBenchmarks
{
    /// <summary>Minimum root size for the directory fixture.</summary>
    private const int SmallTree = 1;

    /// <summary>Number of directories in the larger fixture.</summary>
    private const int LargeTree = 64;

    /// <summary>Output capacity for the fixed page and inherited values.</summary>
    private const int OutputCapacity = 256;

    /// <summary>Plugin used for configure and pre-render.</summary>
    private readonly MetadataPlugin _plugin = new();

    /// <summary>Reusable destination for merged frontmatter.</summary>
    private readonly ArrayBufferWriter<byte> _output = new(OutputCapacity);

    /// <summary>Source tree owned by the benchmark.</summary>
    private DirectoryPath _root;

    /// <summary>Context used to scan the source tree.</summary>
    private BuildConfigureContext _configuration;

    /// <summary>Gets or sets the number of directories containing metadata.</summary>
    [Params(SmallTree, LargeTree)]
    public int DirectoryCount { get; set; }

    /// <summary>Gets the page whose frontmatter takes precedence over inherited metadata.</summary>
    private static ReadOnlySpan<byte> PageSource => "---\nlevel: advanced\n---\n# Introduction\n"u8;

    /// <summary>Creates the metadata tree and loads its initial configuration.</summary>
    /// <returns>A task representing the setup.</returns>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        var cancellationToken = CancellationToken.None;
        _root = Path.Combine(Path.GetTempPath(), StringCompose.Concat("nustreamdocs-metadata-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)));
        _ = Directory.CreateDirectory(_root);
        await File.WriteAllBytesAsync(_root.File("_meta.yml"), "status: current\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);

        var directoryMetadata = "owner: documentation\nlevel: introductory\n"u8.ToArray();
        var sidecarMetadata = "level: intermediate\nreview: true\n"u8.ToArray();
        var page = PageSource.ToArray();
        for (var i = 0; i < DirectoryCount; i++)
        {
            var directory = _root / StringCompose.ConcatInt("chapter-", i);
            _ = Directory.CreateDirectory(directory);
            await File.WriteAllBytesAsync(directory.File("_meta.yml"), directoryMetadata, cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(directory.File("intro.md"), page, cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(directory.File("intro.md.meta.yml"), sidecarMetadata, cancellationToken).ConfigureAwait(false);
        }

        _configuration = new(_root, default, [_plugin], new());
        await _plugin.ConfigureAsync(_configuration, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes the metadata tree owned by the benchmark.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Discovers metadata for a documentation tree.</summary>
    /// <returns>A task representing the configure pass.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task Configure() => _plugin.ConfigureAsync(_configuration, CancellationToken.None).AsTask();

    /// <summary>Merges page, sidecar, and directory frontmatter without touching the source file.</summary>
    /// <returns>Number of bytes produced by the rewrite.</returns>
    [Benchmark]
    public int MergePageMetadata()
    {
        _output.ResetWrittenCount();
        PagePreRenderContext context = new("chapter-0/intro.md", PageSource, _output);
        _plugin.PreRender(in context);
        return _output.WrittenCount;
    }
}
