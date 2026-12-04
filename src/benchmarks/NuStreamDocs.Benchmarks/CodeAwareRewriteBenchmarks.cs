// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.MarkdownExtensions.CaretTilde;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures writing Markdown with sparse and dense rewrite candidates.</summary>
[DebuggerDisplay("CodeAwareRewriteBenchmarks: {Position}")]
[ShortRunJob]
[MemoryDiagnoser]
public class CodeAwareRewriteBenchmarks
{
    /// <summary>Length of the long sparse fixture.</summary>
    private const int PayloadBytes = 500_000;

    /// <summary>Distance between the final substitution and end of input in the trailing-text control.</summary>
    private const int TailBytes = 1024;

    /// <summary>Number of translated snippets in the dense control.</summary>
    private const int DenseCount = 1024;

    /// <summary>Starting capacity of each fresh destination.</summary>
    private const int InitialCapacity = 256;

    /// <summary>Production rewriter exercised by the input.</summary>
    private readonly CaretTildePlugin _plugin = new();

    /// <summary>Prepared UTF-8 input outside the measured allocation window.</summary>
    private byte[] _source = [];

    /// <summary>Candidate placement modes for the prepared input.</summary>
    public enum RewritePosition
    {
        /// <summary>One candidate that does not match.</summary>
        Miss = 0,

        /// <summary>One match near the start.</summary>
        Early = 1,

        /// <summary>One match followed by a short tail.</summary>
        Late = 2,

        /// <summary>Many matches and copied code spans.</summary>
        Dense = 3,
    }

    /// <summary>Gets or sets which position contains a candidate, or whether candidates fill the input.</summary>
    [Params(RewritePosition.Miss, RewritePosition.Early, RewritePosition.Late, RewritePosition.Dense)]
    public RewritePosition Position { get; set; }

    /// <summary>Prepares the selected fixture.</summary>
    [GlobalSetup]
    public void Setup()
    {
        if (Position is RewritePosition.Dense)
        {
            var line = "Ordinary prose ^one^ `^raw^` and ~~two~~.\n"u8;
            _source = new byte[line.Length * DenseCount];
            for (var i = 0; i < DenseCount; i++)
            {
                line.CopyTo(_source.AsSpan(i * line.Length));
            }

            return;
        }

        _source = new byte[PayloadBytes];
        _source.AsSpan().Fill((byte)'a');
        var marker = Position is RewritePosition.Miss ? "^ "u8 : " ^one^ "u8;
        var start = Position is RewritePosition.Late ? PayloadBytes - TailBytes : 0;
        marker.CopyTo(_source.AsSpan(start));
    }

    /// <summary>Runs the normal plugin callback into a fresh page buffer.</summary>
    /// <returns>Buffer holding the rewritten page.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ArrayBufferWriter<byte> Rewrite()
    {
        ArrayBufferWriter<byte> buffer = new(InitialCapacity);
        PagePreRenderContext context = new("rewrite.md", _source, buffer);
        _plugin.PreRender(in context);
        return buffer;
    }
}
