// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Icons.FontAwesome;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures emitting the Font Awesome stylesheet tag into a page head without fetching assets.</summary>
[DebuggerDisplay("FontAwesomeHeadBenchmarks: IncludeAttributes={IncludeAttributes}")]
[ShortRunJob]
[MemoryDiagnoser]
public class FontAwesomeHeadBenchmarks
{
    /// <summary>Reusable destination for the generated link tag.</summary>
    private readonly ArrayBufferWriter<byte> _head = new();

    /// <summary>Plugin configured for the site-local fixture URL.</summary>
    private FontAwesomePlugin _plugin = null!;

    /// <summary>Gets or sets whether to emit the optional link attributes.</summary>
    [Params(false, true)]
    public bool IncludeAttributes { get; set; }

    /// <summary>Configures a local stylesheet URL and verifies the exact rendered link.</summary>
    /// <exception cref="InvalidDataException">The stylesheet link did not match the selected options.</exception>
    [GlobalSetup]
    public void Setup()
    {
        var options = FontAwesomeOptions.Default with { StylesheetUrl = [.. "/assets/icons/fontawesome.css"u8] };
        _plugin = new(IncludeAttributes ? options : options with { Crossorigin = [], ReferrerPolicy = [] });
        _ = WriteStylesheetLink();
        var expected = IncludeAttributes
            ? "<link rel=\"stylesheet\" href=\"/assets/icons/fontawesome.css\" crossorigin=\"anonymous\" referrerpolicy=\"no-referrer\">\n"u8
            : "<link rel=\"stylesheet\" href=\"/assets/icons/fontawesome.css\">\n"u8;
        if (!_head.WrittenSpan.SequenceEqual(expected))
        {
            throw new InvalidDataException("The Font Awesome link did not match its local URL and options.");
        }
    }

    /// <summary>Writes the stylesheet link using the site's configured options.</summary>
    /// <returns>Number of bytes written.</returns>
    [Benchmark]
    public int WriteStylesheetLink()
    {
        _head.ResetWrittenCount();
        _plugin.WriteHeadExtra(_head);
        return _head.WrittenCount;
    }
}
