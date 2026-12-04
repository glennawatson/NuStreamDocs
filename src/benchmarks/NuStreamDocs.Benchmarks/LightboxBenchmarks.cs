// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Lightbox;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the page check and selective wrapping of standalone images for Lightbox.</summary>
[DebuggerDisplay("LightboxBenchmarks: SectionCount={SectionCount}, WithImages={WithImages}")]
[ShortRunJob]
[MemoryDiagnoser]
public class LightboxBenchmarks
{
    /// <summary>Capacity reserved for the anchor around one standalone screenshot.</summary>
    private const int AnchorCapacity = 64;

    /// <summary>Identifies the rendered source page.</summary>
    private static readonly FilePath PagePath = new("guide/screenshots.md");

    /// <summary>Plugin using the default selector.</summary>
    private readonly LightboxPlugin _plugin = new();

    /// <summary>Rendered page with prose and optional screenshots.</summary>
    private byte[] _html = [];

    /// <summary>Reusable destination for the transformed page.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets how many sections the page contains.</summary>
    [Params(1, 64)]
    public int SectionCount { get; set; }

    /// <summary>Gets or sets whether each section has a standalone image and an image already linked.</summary>
    [Params(false, true)]
    public bool WithImages { get; set; }

    /// <summary>Prepares mixed HTML and reserves enough output for its rewritten form.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var html = new ArrayBufferWriter<byte>();
        html.Write("<main>"u8);
        for (var index = 0; index < SectionCount; index++)
        {
            html.Write("<section><h2>Layout</h2><p>Compare the view with the earlier version.</p>"u8);
            if (WithImages)
            {
                html.Write("<img src=\"/assets/layout.png\" alt=\"Current layout\">"u8);
                html.Write("<a href=\"/guide/old/\"><img src=\"/assets/previous.png\" alt=\"Previous layout\"></a>"u8);
            }

            html.Write("</section>"u8);
        }

        html.Write("</main>"u8);
        _html = html.WrittenSpan.ToArray();
        _output = WithImages ? new(_html.Length + (SectionCount * AnchorCapacity)) : new();
    }

    /// <summary>Skips prose-only pages or wraps only images that are not already inside anchors.</summary>
    /// <returns>The length of the HTML passed to the next pipeline stage.</returns>
    [Benchmark]
    public int RewritePage()
    {
        if (!_plugin.NeedsRewrite(_html))
        {
            return _html.Length;
        }

        _output.ResetWrittenCount();
        var page = new PagePostRenderContext(PagePath, default, _html, _output);
        _plugin.PostRender(in page);
        return _output.WrittenCount;
    }
}
