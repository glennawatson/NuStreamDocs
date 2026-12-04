// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Html;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures emitting prepared raw HTML blocks into a fresh page buffer.</summary>
[DebuggerDisplay("RawHtmlOutputBenchmarks: {Lines}, CrLf={CrLf}")]
[ShortRunJob]
[MemoryDiagnoser]
public class RawHtmlOutputBenchmarks
{
    /// <summary>Small embedded HTML section.</summary>
    private const int SmallLineCount = 64;

    /// <summary>Long embedded HTML section.</summary>
    private const int LargeLineCount = 16_384;

    /// <summary>Initial capacity of a small reused page buffer.</summary>
    private const int InitialCapacity = 256;

    /// <summary>UTF-8 test document.</summary>
    private byte[] _source = [];

    /// <summary>Raw HTML descriptors prepared before the measured call.</summary>
    private BlockSpan[] _blocks = [];

    /// <summary>Gets or sets the number of lines between the opening and closing tags.</summary>
    [Params(SmallLineCount, LargeLineCount)]
    public int Lines { get; set; }

    /// <summary>Gets or sets whether the source uses CRLF instead of LF.</summary>
    [Params(false, true)]
    public bool CrLf { get; set; }

    /// <summary>Creates the UTF-8 input and scans it into block descriptors.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var newline = CrLf ? "\r\n"u8 : "\n"u8;
        var body = "  <b>Raw text &amp; spaces</b>"u8;
        ArrayBufferWriter<byte> source = new();
        source.Write("<pre>"u8);
        source.Write(newline);
        for (var i = 0; i < Lines; i++)
        {
            source.Write(body);
            source.Write(newline);
        }

        source.Write("</pre>"u8);
        _source = source.WrittenSpan.ToArray();
        ArrayBufferWriter<BlockSpan> descriptors = new();
        _ = BlockScanner.Scan(_source, descriptors);
        _blocks = descriptors.WrittenSpan.ToArray();
    }

    /// <summary>Writes the prepared blocks to a small initial buffer.</summary>
    /// <returns>Buffer holding the emitted HTML.</returns>
    [Benchmark]
    public ArrayBufferWriter<byte> Emit()
    {
        ArrayBufferWriter<byte> buffer = new(InitialCapacity);
        HtmlEmitter.Emit(_source, _blocks, buffer);
        return buffer;
    }
}
