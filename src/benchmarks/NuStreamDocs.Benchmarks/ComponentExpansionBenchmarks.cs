// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Components;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures expanding Markdown page components with a plain Markdown control.</summary>
[DebuggerDisplay("ComponentExpansionBenchmarks: SectionCount={SectionCount}, HasComponents={HasComponents}")]
[ShortRunJob]
[MemoryDiagnoser]
public class ComponentExpansionBenchmarks
{
    /// <summary>Section count for a short guide.</summary>
    private const int SmallGuide = 4;

    /// <summary>Section count for a longer reference page.</summary>
    private const int LargeGuide = 32;

    /// <summary>Output space per section, including generated component markup.</summary>
    private const int OutputBytesPerSection = 2048;

    /// <summary>Plugin that claims and rewrites Markdown components.</summary>
    private readonly ComponentsPlugin _plugin = new();

    /// <summary>Prebuilt Markdown input.</summary>
    private byte[] _markdown = [];

    /// <summary>Reusable destination for the rewritten Markdown.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of sections on the page.</summary>
    [Params(SmallGuide, LargeGuide)]
    public int SectionCount { get; set; }

    /// <summary>Gets or sets whether sections use slash components or plain Markdown.</summary>
    [Params(false, true)]
    public bool HasComponents { get; set; }

    /// <summary>Prepares the source and verifies each component kind or the plain Markdown pass-through.</summary>
    /// <exception cref="InvalidDataException">The fixture does not exercise the expected rewrite path.</exception>
    [GlobalSetup]
    public void Setup()
    {
        var components = """
            /// card | Downloads
            **Read** the [setup guide](install.md) for each supported platform.
            ///

            /// stats
            - **570M+**{ data-stat=nuget-total } Package downloads
            - **2019** First release
            ///

            /// verdict | Would we use it?
                rating: 3.5/5
                pros:
                  - Clear examples
                cons:
                  - Limited templates
            Yes, for a first site.
            ///


            """u8;
        var sample = HasComponents ? components : "## Downloads\n\nRead the **setup guide** for each platform.\n\n"u8;
        _markdown = new byte[sample.Length * SectionCount];
        for (var offset = 0; offset < _markdown.Length; offset += sample.Length)
        {
            sample.CopyTo(_markdown.AsSpan(offset));
        }

        _output = new(SectionCount * OutputBytesPerSection);
        var length = Expand();
        var valid = HasComponents
            ? _output.WrittenSpan.IndexOf("nd-card__title"u8) >= 0
              && _output.WrittenSpan.IndexOf("nd-stats"u8) >= 0
              && _output.WrittenSpan.IndexOf("nd-verdict__rating"u8) >= 0
            : length == _markdown.Length && _output.WrittenCount == 0;
        if (!valid)
        {
            throw new InvalidDataException("The component fixture did not produce the expected content.");
        }
    }

    /// <summary>Runs the normal pre-render probe and only expands pages with components.</summary>
    /// <returns>Length of the output passed to the Markdown renderer.</returns>
    [Benchmark]
    public int Expand()
    {
        _output.ResetWrittenCount();
        if (!_plugin.NeedsRewrite(_markdown))
        {
            return _markdown.Length;
        }

        PagePreRenderContext context = new("components.md", _markdown, _output);
        _plugin.PreRender(in context);
        return _output.WrittenCount;
    }
}
