// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Highlight;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures fence range parsing and rendering with a reusable output writer.</summary>
[DebuggerDisplay("HighlightRangeBenchmarks: LineCount={LineCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class HighlightRangeBenchmarks
{
    /// <summary>Applies the same highlighting options for each case.</summary>
    private readonly HighlightPlugin _plugin = new();

    /// <summary>Receives rendered HTML without including writer growth in the measurement.</summary>
    private readonly ArrayBufferWriter<byte> _output = new();

    /// <summary>Fence with individual numbers near word boundaries and beyond the body.</summary>
    private byte[] _sparse = [];

    /// <summary>Fence with overlapping ranges in both supported attributes.</summary>
    private byte[] _overlapping = [];

    /// <summary>Fence with invalid range tokens that must not activate line layout.</summary>
    private byte[] _invalid = [];

    /// <summary>Gets or sets the number of rendered code lines.</summary>
    [Params(8, 128, 4096)]
    public int LineCount { get; set; }

    /// <summary>Builds the inputs and warms the shared destination.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _sparse = CreatePage("hl_lines=&quot;2 7 64 65 127 128 9999 10000&quot;"u8);
        _overlapping = CreatePage("hl_lines=&quot;1-10000 5-5000 1-128&quot; {2-128,63-68,10000}"u8);
        _invalid = CreatePage("hl_lines=&quot;0 10001 3-2 1-x&quot; {bad-2}"u8);
        _ = Sparse();
        _ = Overlapping();
        _ = Invalid();
    }

    /// <summary>Applies sparse highlights and ignores numbers past the last line.</summary>
    /// <returns>Number of rendered bytes.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int Sparse() => Run(_sparse);

    /// <summary>Applies overlapping ranges from both attributes.</summary>
    /// <returns>Number of rendered bytes.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int Overlapping() => Run(_overlapping);

    /// <summary>Leaves the line layout disabled for invalid ranges.</summary>
    /// <returns>Number of rendered bytes.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int Invalid() => Run(_invalid);

    /// <summary>Builds a page with one labeled fence and the supplied fence attributes.</summary>
    /// <param name="info">HTML-escaped value for the fence info attribute.</param>
    /// <returns>Page HTML.</returns>
    private byte[] CreatePage(ReadOnlySpan<byte> info)
    {
        var writer = new ArrayBufferWriter<byte>();
        writer.Write("<p>intro</p><pre><code class=\"language-csharp\" data-info=\""u8);
        writer.Write(info);
        writer.Write("\">"u8);
        for (var i = 0; i < LineCount; i++)
        {
            writer.Write("var x = a + b;\n"u8);
        }

        writer.Write("</code></pre><p>outro</p>"u8);
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Renders a fixture into the reusable writer.</summary>
    /// <param name="page">Page HTML.</param>
    /// <returns>Number of rendered bytes.</returns>
    private int Run(byte[] page)
    {
        _output.ResetWrittenCount();
        PagePostRenderContext context = new("ranges.md", default, page, _output);
        _plugin.PostRender(in context);
        return _output.WrittenCount;
    }
}
