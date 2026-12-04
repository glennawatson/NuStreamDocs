// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Transitions;

namespace NuStreamDocs.Benchmarks;

/// <summary>Separates transitions configuration cost from the per-page cost of writing head markup.</summary>
[DebuggerDisplay("TransitionsBenchmarks: Enabled={Enabled}")]
[ShortRunJob]
[MemoryDiagnoser]
public class TransitionsBenchmarks
{
    /// <summary>Transitions configuration for the current test case.</summary>
    private TransitionsOptions _options;

    /// <summary>Plugin reused when generating head markup for a page.</summary>
    private TransitionsPlugin _plugin = null!;

    /// <summary>Output buffer pre-sized for the generated head fragment.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets whether client navigation is enabled.</summary>
    [Params(false, true)]
    public bool Enabled { get; set; }

    /// <summary>Creates the per-site options with selectors that need escaping.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _options = TransitionsOptions.Default with
        {
            Enabled = Enabled,
            ContentSelector = [.. "[data-region=\"content;docs & guides%\"]"u8],
            Prefetch = PrefetchStrategy.Viewport,
        };
        _plugin = new(in _options);
        ArrayBufferWriter<byte> initialOutput = new();
        _plugin.WriteHeadExtra(initialOutput);
        _output = new(Math.Max(1, initialOutput.WrittenCount));
    }

    /// <summary>Creates a registered plugin and, when enabled, its router asset and encoded settings.</summary>
    /// <returns>The configured plugin.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public TransitionsPlugin Configure() => new(in _options);

    /// <summary>Writes the per-site markup or passes through when disabled.</summary>
    /// <returns>The number of UTF-8 head bytes written.</returns>
    [Benchmark]
    public int WriteHeadExtra()
    {
        _output.ResetWrittenCount();
        _plugin.WriteHeadExtra(_output);
        return _output.WrittenCount;
    }
}
