// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures rendering of Markdown with tabs in content, rare indentation and dense indentation.</summary>
[DebuggerDisplay("Markdown source lines: {LineCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class MarkdownIndentationBenchmarks
{
    /// <summary>Control document without tabs.</summary>
    private byte[] _plain = [];

    /// <summary>Document whose tabs are part of the content.</summary>
    private byte[] _bodyTabs = [];

    /// <summary>Document whose final code line has tab indentation.</summary>
    private byte[] _rareIndentation = [];

    /// <summary>Document with tab indentation on each code line.</summary>
    private byte[] _denseIndentation = [];

    /// <summary>Output prepared large enough for the entire fixture.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of nonempty Markdown lines.</summary>
    [Params(64, 1024)]
    public int LineCount { get; set; }

    /// <summary>Builds the documents and their shared destination.</summary>
    [GlobalSetup]
    public void Setup()
    {
        const string Heading = "# Shared words\n";
        const string CodeLine = "\tcode line\n";
        const int BytesPerOutputLine = 64;
        _plain = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(Heading, LineCount)));
        _bodyTabs = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("# Shared\twords\n", LineCount)));
        _rareIndentation = Encoding.UTF8.GetBytes($"{string.Concat(Enumerable.Repeat(Heading, LineCount - 1))}\n{CodeLine}");
        _denseIndentation = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(CodeLine, LineCount)));
        _output = new(LineCount * BytesPerOutputLine);
    }

    /// <summary>Renders tab-free headings as a speed control.</summary>
    /// <returns>Number of bytes of HTML written.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Plain() => Render(_plain);

    /// <summary>Renders headings whose literal tabs need no expansion.</summary>
    /// <returns>Number of bytes of HTML written.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int BodyTabs() => Render(_bodyTabs);

    /// <summary>Renders a document with indentation confined to a short suffix.</summary>
    /// <returns>Number of bytes of HTML written.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int RareIndentation() => Render(_rareIndentation);

    /// <summary>Renders code with tab indentation on every line.</summary>
    /// <returns>Number of bytes of HTML written.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int DenseIndentation() => Render(_denseIndentation);

    /// <summary>Renders one prepared document into the reused destination.</summary>
    /// <param name="source">Prepared Markdown.</param>
    /// <returns>Number of bytes of HTML written.</returns>
    private int Render(ReadOnlySpan<byte> source)
    {
        _output.ResetWrittenCount();
        MarkdownRenderer.Render(source, _output);
        return _output.WrittenCount;
    }
}
