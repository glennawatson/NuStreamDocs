// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Components;
using NuStreamDocs.MarkdownExtensions.AttrList;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures rewriting layouts with image badges and prose with attributed spans.</summary>
[DebuggerDisplay("MarkdownAuthoringBenchmarks: SectionCount={SectionCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class MarkdownAuthoringBenchmarks
{
    /// <summary>Section count for a short landing page.</summary>
    private const int SmallPage = 4;

    /// <summary>Section count for a larger reference page.</summary>
    private const int LargePage = 32;

    /// <summary>Output capacity for one expanded section.</summary>
    private const int OutputBytesPerSection = 2048;

    /// <summary>The layout and badge pre-render plugin.</summary>
    private readonly ComponentsPlugin _components = new();

    /// <summary>The attributed-span pre-render plugin.</summary>
    private readonly IPagePreRenderPlugin _attributes = new AttrListPlugin();

    /// <summary>A page with layouts and badge images.</summary>
    private byte[] _layoutPage = [];

    /// <summary>A page with attributed spans and ordinary Markdown inline elements.</summary>
    private byte[] _spanPage = [];

    /// <summary>Reused output buffer for one complete page.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of authored sections.</summary>
    [Params(SmallPage, LargePage)]
    public int SectionCount { get; set; }

    /// <summary>Creates the two pages and checks that the fixtures exercise the intended rewrites.</summary>
    /// <exception cref="InvalidDataException">A fixture does not produce the expected markup.</exception>
    [GlobalSetup]
    public void Setup()
    {
        var layout = """
                     ///// container
                         attributes: .landing
                     //// section
                         attributes: .projects
                     /// hero
                         image: mark.svg
                         image-alt: Project mark
                         media-pills:
                           - ![Flag](flag.svg) Melbourne
                     A reference site.
                     ///

                     /// card | Downloads
                         icon-image: mark.svg
                         icon-size: 48
                         pills:
                           - [![Release](release.svg) Release notes](release.md)
                     The [setup guide](install.md) covers every platform.
                     ///
                     ////
                     /////


                     """u8;
        var span = """
                   Downloads: **[570 *million*]{ data-stat="nuget-total" }**.
                   Read the [guide](install.md) and leave `[example]{ .literal }` unchanged.


                   """u8;
        _layoutPage = CreatePage(layout, SectionCount);
        _spanPage = CreatePage(span, SectionCount);
        _output = new(SectionCount * OutputBytesPerSection);

        _ = ExpandLayoutsWithBadges();
        if (_output.WrittenSpan.IndexOf("<section class=\"projects\">"u8) < 0
            || _output.WrittenSpan.IndexOf("width=\"48\" height=\"48\" data-no-lightbox"u8) < 0
            || _output.WrittenSpan.IndexOf("src=\"release.svg\""u8) < 0)
        {
            throw new InvalidDataException("Expected a section, a sized badge and a linked pill image.");
        }

        _ = RewriteAttributedSpans();
        if (_output.WrittenSpan.IndexOf("<span data-stat=\"nuget-total\">570 *million*</span>"u8) < 0
            || _output.WrittenSpan.IndexOf("[guide](install.md)"u8) < 0
            || _output.WrittenSpan.IndexOf("`[example]{ .literal }`"u8) < 0)
        {
            throw new InvalidDataException("Expected a span with Markdown and unchanged link and code syntax.");
        }
    }

    /// <summary>Expands nested layout wrappers and writes image badges.</summary>
    /// <returns>Bytes written.</returns>
    [Benchmark]
    public int ExpandLayoutsWithBadges()
    {
        _output.ResetWrittenCount();
        PagePreRenderContext context = new("guide.md", _layoutPage, _output);
        _components.PreRender(in context);
        return _output.WrittenCount;
    }

    /// <summary>Rewrites attributed spans without rewriting ordinary links or code.</summary>
    /// <returns>Bytes written.</returns>
    [Benchmark]
    public int RewriteAttributedSpans()
    {
        _output.ResetWrittenCount();
        PagePreRenderContext context = new("guide.md", _spanPage, _output);
        _attributes.PreRender(in context);
        return _output.WrittenCount;
    }

    /// <summary>Repeats an authored section to make a page.</summary>
    /// <param name="section">Markdown section.</param>
    /// <param name="count">Sections on the page.</param>
    /// <returns>UTF-8 page bytes.</returns>
    private static byte[] CreatePage(ReadOnlySpan<byte> section, int count)
    {
        var markdown = new byte[section.Length * count];
        for (var offset = 0; offset < markdown.Length; offset += section.Length)
        {
            section.CopyTo(markdown.AsSpan(offset));
        }

        return markdown;
    }
}
