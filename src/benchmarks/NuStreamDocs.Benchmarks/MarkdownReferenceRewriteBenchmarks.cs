// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures real reference definitions and brackets that look like definitions but are only text.</summary>
[DebuggerDisplay("Markdown reference rewrite fixtures")]
[ShortRunJob]
[MemoryDiagnoser]
public class MarkdownReferenceRewriteBenchmarks
{
    /// <summary>Document without definition markers.</summary>
    private byte[] _plain = [];

    /// <summary>Prose whose definition markers are not at the start of lines.</summary>
    private byte[] _prose = [];

    /// <summary>Documents whose apparent definitions are inside a code fence.</summary>
    private byte[] _fence = [];

    /// <summary>Document with a definition reused by many links.</summary>
    private byte[] _references = [];

    /// <summary>Reused destination for both rewriting and rendering.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Prepares source and enough destination space for the largest output.</summary>
    [GlobalSetup]
    public void Setup()
    {
        const int ProseLines = 256;
        const int FencedMarkerCount = 16_384;
        const int OutputCapacity = 1024 * 1024;
        _plain = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("See the ordinary guide for an example.\n", ProseLines)));
        _prose = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("See [guide]: useful prose, not a definition.\n", ProseLines)));
        var markerText = string.Concat(Enumerable.Repeat("[code-label]: /not-a-link ", FencedMarkerCount));
        _fence = Encoding.UTF8.GetBytes($"```text\n{markerText}\n```\n");
        var referenceText = string.Concat(Enumerable.Repeat("See [the guide][guide] for this example.\n", ProseLines));
        _references = Encoding.UTF8.GetBytes($"{referenceText}\n[guide]: /manual/guide \"Guide\"\n");
        _output = new(OutputCapacity);
    }

    /// <summary>Renders a document that cannot contain definitions.</summary>
    /// <returns>Bytes written.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Plain() => Render(_plain);

    /// <summary>Renders text containing definition markers but no usable definition.</summary>
    /// <returns>Bytes written.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ProseMarkers() => Render(_prose);

    /// <summary>Renders a code fence with enough literal markers to exceed the rewrite scratch cache.</summary>
    /// <returns>Bytes written.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int FencedMarkers() => Render(_fence);

    /// <summary>Resolves the references and renders the resulting inline links.</summary>
    /// <returns>Bytes written.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ValidReferences() => Render(_references);

    /// <summary>Copies literal code unchanged through the public writer overload.</summary>
    /// <returns>Bytes written.</returns>
    [Benchmark]
    public int RewriteFencedMarkers()
    {
        _output.ResetWrittenCount();
        LinkReferenceRewriter.Rewrite(_fence, _output);
        return _output.WrittenCount;
    }

    /// <summary>Renders one prepared document into the reused destination.</summary>
    /// <param name="source">Prepared Markdown.</param>
    /// <returns>Bytes written.</returns>
    private int Render(ReadOnlySpan<byte> source)
    {
        _output.ResetWrittenCount();
        MarkdownRenderer.Render(source, _output);
        return _output.WrittenCount;
    }
}
