// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures block scratch for small, reusable and oversized Markdown documents.</summary>
[DebuggerDisplay("Markdown source lines: {LineCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class MarkdownBlockBufferBenchmarks
{
    /// <summary>Document prepared before measurement.</summary>
    private byte[] _source = [];

    /// <summary>Output already large enough for every render of the prepared document.</summary>
    private ArrayBufferWriter<byte> _writer = null!;

    /// <summary>Gets or sets the number of source lines.</summary>
    [Params(64, 3000, 5000)]
    public int LineCount { get; set; }

    /// <summary>Prepares source and output outside the measurement window.</summary>
    [GlobalSetup]
    public void Setup()
    {
        const string SourceLine = "# Shared & safe\n";
        const int CodeWarmupRenders = 32;
        var outputLineBytes = "<h1>Shared &amp; safe</h1>\n"u8.Length;
        _source = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(SourceLine, LineCount)));
        _writer = new(LineCount * outputLineBytes);
        for (var i = 0; i < CodeWarmupRenders; i++)
        {
            _ = RenderWarm();
        }
    }

    /// <summary>Drops only the scanner's block cache before each cold iteration.</summary>
    [IterationSetup(Target = nameof(RenderCold))]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearBlockScratch() => MarkdownRenderer.ClearBlockBuffer();

    /// <summary>Renders on a worker whose reusable scratch has already warmed.</summary>
    /// <returns>Bytes written into the reused output buffer.</returns>
    [Benchmark]
    public int RenderWarm()
    {
        _writer.ResetWrittenCount();
        MarkdownRenderer.Render(_source, _writer);
        return _writer.WrittenCount;
    }

    /// <summary>Renders with no cached block scratch on this worker.</summary>
    /// <returns>Bytes written into the reused output buffer.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int RenderCold() => RenderWarm();
}
