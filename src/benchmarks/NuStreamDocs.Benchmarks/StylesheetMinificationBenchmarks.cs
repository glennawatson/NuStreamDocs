// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Optimize;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the finalizer reading, minifying and writing a stylesheet.</summary>
[DebuggerDisplay("StylesheetMinificationBenchmarks: RuleCount={RuleCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class StylesheetMinificationBenchmarks
{
    /// <summary>Finalizer used by the normal build pipeline.</summary>
    private readonly AssetMinifyPlugin _plugin = new();

    /// <summary>Original stylesheet restored before each invocation.</summary>
    private byte[] _source = [];

    /// <summary>Isolated output folder for the current benchmark.</summary>
    private BuildFinalizeContext _context;

    /// <summary>Gets or sets the number of CSS rules.</summary>
    [Params(8, 512)]
    public int RuleCount { get; set; }

    /// <summary>Prepares a stylesheet with comments, quoted content and descendant selectors.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var rule = "/* theme */\n.article :hover { padding: calc(10% - 2px); content: 'a  >  b'; }\n"u8;
        _source = new byte[RuleCount * rule.Length];
        for (var offset = 0; offset < _source.Length; offset += rule.Length)
        {
            rule.CopyTo(_source.AsSpan(offset));
        }

        _context = new(Directory.CreateTempSubdirectory("nstd-stylesheet-").FullName, [_plugin]);
    }

    /// <summary>Restores the unminified source outside the measured operation.</summary>
    /// <returns>The file write.</returns>
    [IterationSetup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RestoreSource() => File.WriteAllBytesAsync(Path.Combine(_context.OutputRoot, "theme.css"), _source, CancellationToken.None);

    /// <summary>Minifies the on-disk stylesheet through the public plugin entry point.</summary>
    /// <returns>The finalization operation.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask Minify() => _plugin.FinalizeAsync(_context, CancellationToken.None);

    /// <summary>Removes the isolated output folder.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _context.OutputRoot.DeleteRecursive(true);
}
