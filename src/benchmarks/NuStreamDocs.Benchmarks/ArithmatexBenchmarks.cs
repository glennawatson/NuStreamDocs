// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Arithmatex;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures inline and block math rendering while ordinary Markdown and code are preserved.</summary>
[DebuggerDisplay("ArithmatexBenchmarks: SectionCount={SectionCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class ArithmatexBenchmarks
{
    /// <summary>Number of sample sections in a short page.</summary>
    private const int SmallPage = 8;

    /// <summary>Number of sample sections in a long page.</summary>
    private const int LargePage = 128;

    /// <summary>Room for the markers that replace dollar delimiters.</summary>
    private const int OutputCapacityFactor = 2;

    /// <summary>Math plugin used for every rewrite.</summary>
    private readonly ArithmatexPlugin _plugin = new();

    /// <summary>Repeated sample Markdown.</summary>
    private byte[] _source = [];

    /// <summary>Reusable destination for the rewritten page.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of Markdown sections.</summary>
    [Params(SmallPage, LargePage)]
    public int SectionCount { get; set; }

    /// <summary>Prepares Markdown with math, prices, and code, then verifies the math and code cases.</summary>
    /// <exception cref="InvalidDataException">The plugin did not produce the expected math and code markup.</exception>
    [GlobalSetup]
    public void Setup()
    {
        var section = "Try $x^2$ first. The price is $5. Keep `echo $value` as code.\n\n$$\nx + y = 1\n$$\n\n"u8;
        _source = new byte[SectionCount * section.Length];
        for (var offset = 0; offset < _source.Length; offset += section.Length)
        {
            section.CopyTo(_source.AsSpan(offset));
        }

        _output = new(_source.Length * OutputCapacityFactor);
        _ = Rewrite();
        var output = _output.WrittenSpan;
        if (output.IndexOf("<span class=\"arithmatex\">"u8) < 0
            || output.IndexOf("<div class=\"arithmatex\">"u8) < 0
            || output.IndexOf("`echo $value`"u8) < 0)
        {
            throw new InvalidDataException("Expected math and code content was not found in the rewritten document.");
        }
    }

    /// <summary>Expands math markers through the page pre-render hook.</summary>
    /// <returns>Number of bytes produced.</returns>
    [Benchmark]
    public int Rewrite()
    {
        _output.ResetWrittenCount();
        PagePreRenderContext context = new("math.md", _source, _output);
        _plugin.PreRender(in context);
        return _output.WrittenCount;
    }
}
