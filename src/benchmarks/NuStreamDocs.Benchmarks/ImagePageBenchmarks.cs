// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Images;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures image-dimension probes and rewriting rendered documentation pages.</summary>
[DebuggerDisplay("ImagePageBenchmarks: ImageCount={ImageCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class ImagePageBenchmarks
{
    /// <summary>Number of illustrations in a short guide.</summary>
    private const int SmallPage = 4;

    /// <summary>Number of illustrations in a longer gallery page.</summary>
    private const int LargePage = 48;

    /// <summary>Number of vector paths that make the SVG exceed a header probe.</summary>
    private const int VectorPathCount = 512;

    /// <summary>Output capacity for the larger rewritten HTML fixture.</summary>
    private const int Capacity = 16 * 1024;

    /// <summary>Plugin configured to load its first image eagerly.</summary>
    private readonly ImagesPlugin _plugin = new(ImagesOptions.Default with { EagerFirstCount = 1 });

    /// <summary>Reusable sink for rewritten HTML.</summary>
    private readonly ArrayBufferWriter<byte> _output = new(Capacity);

    /// <summary>Configure context for the document root and the per-build cache.</summary>
    private BuildConfigureContext _configure;

    /// <summary>HTML with local, root-relative, and remote image URLs.</summary>
    private byte[] _html = [];

    /// <summary>Gets or sets the number of local illustration files referenced by the page.</summary>
    [Params(SmallPage, LargePage)]
    public int ImageCount { get; set; }

    /// <summary>Creates the SVGs and verifies the dimensions, caption, and loading policy.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">The rewrite did not produce the expected image attributes and figure.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        DirectoryPath docs = new(Directory.CreateTempSubdirectory("nstd-image-page-").FullName);
        var guide = docs / "guide";
        _ = guide.Create();
        _configure = new(docs, default, [_plugin], new());
        StringBuilder source = new("<article><h1>Gallery</h1>");
        StringBuilder svg = new("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 800 450\">");
        for (var i = 0; i < VectorPathCount; i++)
        {
            _ = svg.Append("<path fill=\"#253041\" d=\"M0 0 L20 10 L300 450 Z\"/>");
        }

        _ = svg.Append("</svg>");
        var vector = Encoding.UTF8.GetBytes(svg.ToString());
        for (var i = 0; i < ImageCount; i++)
        {
            var parent = i == 0 ? docs : guide;
            FilePath image = new(StringCompose.ConcatInt("screenshot-", i, ".svg"));
            await parent.File(image.Value).WriteAllBytesAsync(vector, CancellationToken.None).ConfigureAwait(false);
            _ = source.Append("<p><img src=\"").Append(i == 0 ? "/" : string.Empty).Append(image.Value)
                .Append("?v=3#detail\" alt=\"Application view\" title=\"Example screenshot\"></p>");
        }

        _ = source.Append("<img src=\"https://assets.example.test/reference.png\" alt=\"Remote image\"></article>");
        _html = Encoding.UTF8.GetBytes(source.ToString());
        await _plugin.ConfigureAsync(_configure, CancellationToken.None).ConfigureAwait(false);
        _ = RewriteCachedImages();
        if (_output.WrittenSpan.IndexOf("width=\"800\" height=\"450\" loading=\"eager\" decoding=\"async\""u8) < 0
            || _output.WrittenSpan.IndexOf("width=\"800\" height=\"450\" loading=\"lazy\" decoding=\"async\""u8) < 0
            || _output.WrittenSpan.IndexOf("<figcaption class=\"nd-figcaption\">Example screenshot</figcaption>"u8) < 0)
        {
            throw new InvalidDataException("The image rewrite did not probe dimensions, apply loading, or preserve its caption.");
        }
    }

    /// <summary>Removes the fixture's image files.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _configure.InputRoot.DeleteRecursive(true);

    /// <summary>Rewrites images when their dimensions have been cached.</summary>
    /// <returns>Number of bytes written.</returns>
    [Benchmark]
    public int RewriteCachedImages()
    {
        _output.ResetWrittenCount();
        PagePostRenderContext page = new("guide/index.md", default, _html, _output);
        _plugin.PostRender(in page);
        return _output.WrittenCount;
    }

    /// <summary>Starts a new build and rewrites images while probing their dimensions from disk.</summary>
    /// <returns>Number of bytes written.</returns>
    [Benchmark]
    public async ValueTask<int> ProbeAndRewriteImages()
    {
        await _plugin.ConfigureAsync(_configure, CancellationToken.None).ConfigureAwait(false);
        return RewriteCachedImages();
    }
}
