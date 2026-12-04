// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Optimize;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures HTML minification with comments, whitespace, and code that must remain unchanged.</summary>
[DebuggerDisplay("HtmlMinificationBenchmarks: BlockCount={BlockCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class HtmlMinificationBenchmarks
{
    /// <summary>Short page.</summary>
    private const int SmallPage = 8;

    /// <summary>Long page.</summary>
    private const int LargePage = 128;

    /// <summary>Plugin that strips comments and collapses whitespace outside preserved tags.</summary>
    private readonly HtmlMinifyPlugin _plugin = new();

    /// <summary>Generated input reused for each iteration.</summary>
    private byte[] _source = [];

    /// <summary>Reusable destination, sized to hold the original document.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of document sections.</summary>
    [Params(SmallPage, LargePage)]
    public int BlockCount { get; set; }

    /// <summary>Builds the HTML fixture before measurement.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var block = "  <section>\n<!-- Draft -->\n<p>Text   and more text</p>\n<pre>  int x =  2;\n</pre></section>\n"u8;
        _source = new byte[BlockCount * block.Length];
        for (var offset = 0; offset < _source.Length; offset += block.Length)
        {
            block.CopyTo(_source.AsSpan(offset));
        }

        _output = new(_source.Length);
    }

    /// <summary>Rewrites the fixture through the normal page plugin entry point.</summary>
    /// <returns>Length of the minified document.</returns>
    [Benchmark]
    public int Minify()
    {
        _output.ResetWrittenCount();
        PagePostResolveContext context = new("page.md", _source, _output);
        _plugin.Rewrite(in context);
        return _output.WrittenCount;
    }
}
