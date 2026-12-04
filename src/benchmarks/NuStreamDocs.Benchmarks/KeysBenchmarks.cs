// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Keys;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures shortcut markup in Markdown, including pages without shortcut markers.</summary>
[DebuggerDisplay("KeysBenchmarks: ParagraphCount={ParagraphCount}, HasShortcuts={HasShortcuts}")]
[ShortRunJob]
[MemoryDiagnoser]
public class KeysBenchmarks
{
    /// <summary>Number of paragraphs in a short page.</summary>
    private const int SmallPage = 8;

    /// <summary>Number of paragraphs in a long page.</summary>
    private const int LargePage = 128;

    /// <summary>Allows room for markup substituted for shortcuts.</summary>
    private const int OutputCapacityFactor = 4;

    /// <summary>Plugin used to detect and rewrite shortcuts.</summary>
    private readonly KeysPlugin _plugin = new();

    /// <summary>Markdown input for the selected case.</summary>
    private byte[] _source = [];

    /// <summary>Reusable destination for the rewrite.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of paragraphs in the input.</summary>
    [Params(SmallPage, LargePage)]
    public int ParagraphCount { get; set; }

    /// <summary>Gets or sets whether the input contains shortcut markers.</summary>
    [Params(false, true)]
    public bool HasShortcuts { get; set; }

    /// <summary>Creates the input page and its output destination.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var paragraph = HasShortcuts
            ? "Press ++ctrl+shift+k++ to open the search box. An example in code, `++f1++`, is left alone.\n\n"u8
            : "Open the search box on the toolbar to look for a command.\n\n"u8;
        _source = new byte[paragraph.Length * ParagraphCount];
        for (var offset = 0; offset < _source.Length; offset += paragraph.Length)
        {
            paragraph.CopyTo(_source.AsSpan(offset));
        }

        _output = new(_source.Length * OutputCapacityFactor);
    }

    /// <summary>Tests whether the Markdown needs a shortcut rewrite.</summary>
    /// <returns>Whether a shortcut marker was found.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Probe() => _plugin.NeedsRewrite(_source);

    /// <summary>Rewrites shortcuts while preserving ordinary Markdown and code.</summary>
    /// <returns>Number of bytes produced by the rewrite.</returns>
    [Benchmark]
    public int Rewrite()
    {
        _output.ResetWrittenCount();
        PagePreRenderContext context = new(default, _source, _output);
        _plugin.PreRender(in context);
        return _output.WrittenCount;
    }
}
