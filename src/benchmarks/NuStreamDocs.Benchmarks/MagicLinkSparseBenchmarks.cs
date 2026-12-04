// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.MagicLink;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the output buffer for large Markdown inputs with few or no matches.</summary>
[DebuggerDisplay("MagicLinkSparseBenchmarks: inputBytes={_unchanged.Length}")]
[ShortRunJob]
[MemoryDiagnoser]
public class MagicLinkSparseBenchmarks
{
    /// <summary>Size of each Markdown input in bytes.</summary>
    private const int InputLength = 500_000;

    /// <summary>Initial buffer capacity before the first output write.</summary>
    private const int InitialCapacity = 256;

    /// <summary>Input with no match, including fenced code and an existing link.</summary>
    private byte[] _unchanged = [];

    /// <summary>Input with a bare URL before the unchanged Markdown.</summary>
    private byte[] _early = [];

    /// <summary>Input with a bare URL after the unchanged Markdown.</summary>
    private byte[] _late = [];

    /// <summary>Creates identical-size fixtures with false candidates and protected URLs.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var line = "Markdown from the site has https: without a host and <https://already.example>.\n"u8;
        var bare = "https://new.example\n"u8;
        var fence = "~~~\nhttps://code.example\n~~~\n"u8;
        _unchanged = new byte[InputLength];
        _unchanged.AsSpan().Fill((byte)' ');
        fence.CopyTo(_unchanged);
        for (var offset = fence.Length; offset + line.Length <= _unchanged.Length - bare.Length; offset += line.Length)
        {
            line.CopyTo(_unchanged.AsSpan(offset));
        }

        _early = (byte[])_unchanged.Clone();
        _late = (byte[])_unchanged.Clone();
        bare.CopyTo(_early.AsSpan(fence.Length));
        bare.CopyTo(_late.AsSpan(^bare.Length));
    }

    /// <summary>Copies unchanged Markdown that contains false candidates and protected URLs.</summary>
    /// <returns>The output buffer.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark(Baseline = true)]
    public ArrayBufferWriter<byte> Unchanged() => Rewrite(_unchanged);

    /// <summary>Wraps one bare URL near the start of a large input.</summary>
    /// <returns>The output buffer.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public ArrayBufferWriter<byte> Early() => Rewrite(_early);

    /// <summary>Wraps one bare URL after a large unchanged prefix.</summary>
    /// <returns>The output buffer.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public ArrayBufferWriter<byte> Late() => Rewrite(_late);

    /// <summary>Runs the rewriter with a small initial output buffer.</summary>
    /// <param name="source">Markdown bytes.</param>
    /// <returns>The output buffer.</returns>
    private static ArrayBufferWriter<byte> Rewrite(byte[] source)
    {
        ArrayBufferWriter<byte> writer = new(InitialCapacity);
        MagicLinkRewriter.Rewrite(source, writer);
        return writer;
    }
}
