// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Playgrounds;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures rendering HTTP examples and sandbox embeds without issuing requests.</summary>
[DebuggerDisplay("PlaygroundWidgetBenchmarks: ExampleCount={ExampleCount}, Interactive={Interactive}")]
[ShortRunJob]
[MemoryDiagnoser]
public class PlaygroundWidgetBenchmarks
{
    /// <summary>Size of a short tutorial.</summary>
    private const int SmallPage = 4;

    /// <summary>Size of an API examples page.</summary>
    private const int LargePage = 32;

    /// <summary>Room for generated tab and widget markup per example pair.</summary>
    private const int OutputBytesPerExample = 4096;

    /// <summary>Configured playground plugin.</summary>
    private PlaygroundsPlugin _plugin = null!;

    /// <summary>Rendered HTML containing the two code block shapes.</summary>
    private byte[] _source = [];

    /// <summary>Reusable output sink.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of example pairs on the page.</summary>
    [Params(SmallPage, LargePage)]
    public int ExampleCount { get; set; }

    /// <summary>Gets or sets whether Try-It markup is rendered alongside request examples.</summary>
    [Params(false, true)]
    public bool Interactive { get; set; }

    /// <summary>Prepares and checks the two widget types and the interactive option.</summary>
    /// <exception cref="InvalidDataException">A widget is missing or the interactive control does not match the configuration.</exception>
    [GlobalSetup]
    public void Setup()
    {
        var sample = """
            <pre><code class="language-http-request">GET https://api.example.test/widgets?size=small&amp;limit=3
            Accept: application/json
            </code></pre>
            <pre><code class="language-playground">provider=codesandbox
            id=example-widget
            title=Widget demo
            </code></pre>
            """u8;
        _plugin = new(PlaygroundsOptions.Default with { EnableInteractiveTryIt = Interactive });
        _source = new byte[sample.Length * ExampleCount];
        for (var offset = 0; offset < _source.Length; offset += sample.Length)
        {
            sample.CopyTo(_source.AsSpan(offset));
        }

        _output = new(ExampleCount * OutputBytesPerExample);
        _ = Rewrite();
        var output = _output.WrittenSpan;
        if (output.IndexOf("class=\"nd-http-playground\""u8) < 0
            || output.IndexOf("class=\"nd-code-playground\""u8) < 0
            || (output.IndexOf("class=\"nd-http-tryit\""u8) >= 0) != Interactive)
        {
            throw new InvalidDataException("Expected playground markup was not generated.");
        }
    }

    /// <summary>Rewrites rendered fenced blocks through the page plugin.</summary>
    /// <returns>Length of the page with widgets.</returns>
    [Benchmark]
    public int Rewrite()
    {
        _output.ResetWrittenCount();
        PagePostRenderContext context = new("examples.md", default, _source, _output);
        _plugin.PostRender(in context);
        return _output.WrittenCount;
    }
}
