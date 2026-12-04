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

/// <summary>Measures post-render highlighting for fenced code while reusing the page output buffer.</summary>
[DebuggerDisplay("HighlightFenceBenchmarks: LineCount={LineCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class HighlightFenceBenchmarks
{
    /// <summary>Highlights the same fences across invocations.</summary>
    private readonly HighlightPlugin _plugin = new();

    /// <summary>Receives the wrapped and highlighted page HTML.</summary>
    private readonly ArrayBufferWriter<byte> _output = new();

    /// <summary>HTML containing a fence without options.</summary>
    private byte[] _plain = [];

    /// <summary>HTML containing a numbered fence with no escaped characters.</summary>
    private byte[] _numbered = [];

    /// <summary>HTML containing a numbered fence with escaped code and a quoted title.</summary>
    private byte[] _numberedEscaped = [];

    /// <summary>HTML containing a fence with inline annotations and escaped code.</summary>
    private byte[] _annotated = [];

    /// <summary>Gets or sets the number of lines in each fence.</summary>
    [Params(8, 128)]
    public int LineCount { get; set; }

    /// <summary>Builds the fixtures and warms the shared output before measurement.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _plain = CreatePage([], "var x = a + b;\n"u8);
        _numbered = CreatePage(" data-info=\"linenums=10\""u8, "var x = a + b;\n"u8);
        _numberedEscaped = CreatePage(" data-info=\"linenums=10 title=&quot;mix &amp; match&quot;\""u8, "var x = a &lt; b &amp;&amp; b &gt; 0;\n"u8);
        _annotated = CreatePage([], "var x = a &lt; b; // [!code focus]\n"u8);
        _ = Plain();
        _ = Numbered();
        _ = NumberedEscaped();
        _ = Annotated();
    }

    /// <summary>Highlights a fence without extra options.</summary>
    /// <returns>Bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int Plain() => Run(_plain);

    /// <summary>Highlights and numbers unescaped code lines.</summary>
    /// <returns>Bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int Numbered() => Run(_numbered);

    /// <summary>Highlights escaped code and renders line numbers and a title.</summary>
    /// <returns>Bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int NumberedEscaped() => Run(_numberedEscaped);

    /// <summary>Highlights escaped code and renders inline focus annotations.</summary>
    /// <returns>Bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int Annotated() => Run(_annotated);

    /// <summary>Builds a rendered page containing one labeled code block.</summary>
    /// <param name="attributes">Extra attributes on the code tag.</param>
    /// <param name="line">Code line to repeat.</param>
    /// <returns>Page HTML.</returns>
    private byte[] CreatePage(ReadOnlySpan<byte> attributes, ReadOnlySpan<byte> line)
    {
        var writer = new ArrayBufferWriter<byte>();
        writer.Write("<p>intro</p><pre><code class=\"language-csharp\""u8);
        writer.Write(attributes);
        writer.Write(">"u8);
        for (var i = 0; i < LineCount; i++)
        {
            writer.Write(line);
        }

        writer.Write("</code></pre><p>outro</p>"u8);
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>Rewrites a page into the reusable buffer.</summary>
    /// <param name="page">Page HTML.</param>
    /// <returns>Bytes written.</returns>
    private int Run(byte[] page)
    {
        _output.ResetWrittenCount();
        PagePostRenderContext context = new("fences.md", default, page, _output);
        _plugin.PostRender(in context);
        return _output.WrittenCount;
    }
}
