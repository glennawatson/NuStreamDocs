// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Csp;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures policy insertion on pages with and without inline script and style blocks.</summary>
[DebuggerDisplay("CspBenchmarks: InlinePairs={InlinePairs}, HashStyles={HashStyles}")]
[ShortRunJob]
[MemoryDiagnoser]
public class CspBenchmarks
{
    /// <summary>Capacity reserved for fixed policy markup and directives.</summary>
    private const int PolicyCapacity = 256;

    /// <summary>Capacity reserved for both SHA-256 source tokens from one inline pair.</summary>
    private const int HashPairCapacity = 128;

    /// <summary>Identifies the rendered source page.</summary>
    private static readonly FilePath PagePath = new("guide/customization.md");

    /// <summary>Plugin configured for the selected policy.</summary>
    private CspPlugin _plugin = null!;

    /// <summary>Rendered HTML before policy insertion.</summary>
    private byte[] _html = [];

    /// <summary>Reusable destination for the page and its policy.</summary>
    private ArrayBufferWriter<byte> _output = null!;

    /// <summary>Gets or sets the number of inline script and style pairs in the page.</summary>
    [Params(0, 4, 32)]
    public int InlinePairs { get; set; }

    /// <summary>Gets or sets whether the policy hashes styles as well as scripts.</summary>
    [Params(false, true)]
    public bool HashStyles { get; set; }

    /// <summary>Builds a rendered page with a leading character set and distinct inline blocks.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _plugin = new(CspOptions.Default with { HashInlineStyles = HashStyles });
        var html = new ArrayBufferWriter<byte>();
        html.Write("<html><head><meta charset=\"utf-8\"><title>Customization</title><link rel=\"stylesheet\" href=\"/theme.css\">"u8);
        for (var index = 0; index < InlinePairs; index++)
        {
            html.Write("<style>.section-"u8);
            Utf8StringWriter.WriteInt32(html, index);
            html.Write("{display:block;}</style>"u8);
        }

        html.Write("</head><body><main><h1>Customization</h1><p>Configure the documentation theme.</p></main>"u8);
        for (var index = 0; index < InlinePairs; index++)
        {
            html.Write("<script>configureSection("u8);
            Utf8StringWriter.WriteInt32(html, index);
            html.Write(");</script>"u8);
        }

        html.Write("</body></html>"u8);
        _html = html.WrittenSpan.ToArray();
        _output = new(_html.Length + PolicyCapacity + (InlinePairs * HashPairCapacity));
    }

    /// <summary>Hashes applicable inline blocks and inserts the resulting policy into the head.</summary>
    /// <returns>The length of the updated HTML in bytes.</returns>
    [Benchmark]
    public int InsertPolicy()
    {
        _output.ResetWrittenCount();
        var page = new PagePostRenderContext(PagePath, default, _html, _output);
        _plugin.PostRender(in page);
        return _output.WrittenCount;
    }
}
