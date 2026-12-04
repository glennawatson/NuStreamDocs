// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Lightbox;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures writing Lightbox assets and the initializer into a page head.</summary>
[DebuggerDisplay("LightboxHeadBenchmarks: EmitAssets={EmitAssets}")]
[ShortRunJob]
[MemoryDiagnoser]
public class LightboxHeadBenchmarks
{
    /// <summary>Capacity for the stylesheet tag, script tag, and inline initializer.</summary>
    private const int HeadCapacity = 1024;

    /// <summary>Reused output for the markup emitted by the plugin.</summary>
    private readonly ArrayBufferWriter<byte> _output = new(HeadCapacity);

    /// <summary>Plugin configured for the selected asset mode.</summary>
    private LightboxPlugin _plugin = null!;

    /// <summary>Gets or sets whether the page head references the Lightbox assets.</summary>
    [Params(false, true)]
    public bool EmitAssets { get; set; }

    /// <summary>Prepares default options or disables both asset URLs for a site that supplies them separately.</summary>
    [GlobalSetup]
    public void Setup() =>
        _plugin = new(EmitAssets ? LightboxOptions.Default : LightboxOptions.Default with { StylesheetUrl = [], ScriptUrl = [] });

    /// <summary>Emits the assets when configured and otherwise leaves the page head unchanged.</summary>
    /// <returns>The number of bytes written.</returns>
    [Benchmark]
    public int WritePageHead()
    {
        _output.ResetWrittenCount();
        _plugin.WriteHeadExtra(_output);
        return _output.WrittenCount;
    }
}
