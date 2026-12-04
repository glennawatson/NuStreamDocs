// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.ReadingTime;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures reading-time estimation separately from explicit and hidden estimates.</summary>
[DebuggerDisplay("ReadingTimeBenchmarks: SectionCount={SectionCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class ReadingTimeBenchmarks
{
    /// <summary>Leaves room for the reading-time paragraph in the output buffer.</summary>
    private const int ReadingTimeMarkupCapacity = 128;

    /// <summary>Relative path of the page being rendered.</summary>
    private static readonly FilePath PagePath = new("guide/install.md");

    /// <summary>Plugin with an option label that needs escaping in the emitted block.</summary>
    private readonly ReadingTimePlugin _plugin = new(ReadingTimeOptions.Default with { Label = [.. "min read & review"u8] });

    /// <summary>Page source without a reading-time override.</summary>
    private byte[] _automaticEstimate = [];

    /// <summary>Page source that uses a frontmatter minute count.</summary>
    private byte[] _explicitEstimate = [];

    /// <summary>Page source that opts out of the reading-time block.</summary>
    private byte[] _hiddenEstimate = [];

    /// <summary>HTML produced by rendering the fixture's Markdown body.</summary>
    private byte[] _html = [];

    /// <summary>Output buffer reused across post-render passes.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of prose and code sections in the fixture.</summary>
    [Params(1, 128)]
    public int SectionCount { get; set; }

    /// <summary>Builds identical Markdown bodies under three frontmatter variants.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var section = "Run the command once it is safe to connect to the server. V\u00e9rifiez les r\u00e9sultats.\n\n```sh\ndotnet build\n```\n\n"u8;
        var heading = "# Installation\n\n"u8;
        var body = new ArrayBufferWriter<byte>(heading.Length + (SectionCount * section.Length));
        body.Write(heading);
        for (var index = 0; index < SectionCount; index++)
        {
            body.Write(section);
        }

        _automaticEstimate = [.. "---\ntitle: Install\n---\n"u8, .. body.WrittenSpan];
        _explicitEstimate = [.. "---\nreading_time: 7\n---\n"u8, .. body.WrittenSpan];
        _hiddenEstimate = [.. "---\nreading_time: false\n---\n"u8, .. body.WrittenSpan];

        ArrayBufferWriter<byte> rendered = new();
        MarkdownRenderer.Render(body.WrittenSpan, rendered);
        _html = rendered.WrittenSpan.ToArray();
        _output = new(_html.Length + ReadingTimeMarkupCapacity);
    }

    /// <summary>Counts prose words while skipping code fences and inserts the estimate after the heading.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int EstimateFromMarkdown() => Render(_automaticEstimate);

    /// <summary>Inserts the frontmatter minute count without scanning the Markdown body.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int UseExplicitEstimate() => Render(_explicitEstimate);

    /// <summary>Copies the rendered HTML unchanged when the page opts out.</summary>
    /// <returns>The number of UTF-8 bytes written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int PassThroughHiddenEstimate() => Render(_hiddenEstimate);

    /// <summary>Runs one reading-time post-render pass with the selected source.</summary>
    /// <param name="source">Markdown and frontmatter for this run.</param>
    /// <returns>The number of UTF-8 bytes written.</returns>
    private int Render(ReadOnlySpan<byte> source)
    {
        _output.ResetWrittenCount();
        var context = new PagePostRenderContext(PagePath, source, _html, _output);
        _plugin.PostRender(in context);
        return _output.WrittenCount;
    }
}
