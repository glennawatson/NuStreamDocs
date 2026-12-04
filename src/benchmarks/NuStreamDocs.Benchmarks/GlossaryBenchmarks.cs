// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Glossary;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures loading a YAML glossary and inserting term links into prose.</summary>
[DebuggerDisplay("GlossaryBenchmarks: TermCount={TermCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class GlossaryBenchmarks
{
    /// <summary>Number of terms in a small glossary.</summary>
    private const int SmallGlossary = 16;

    /// <summary>Number of terms in a larger glossary.</summary>
    private const int LargeGlossary = 128;

    /// <summary>Initial space for the rewritten representative page.</summary>
    private const int OutputCapacity = 8192;

    /// <summary>Plugin configured to write a glossary page and link terms.</summary>
    private readonly GlossaryPlugin _plugin = new();

    /// <summary>Reusable HTML rewrite destination.</summary>
    private readonly ArrayBufferWriter<byte> _output = new(OutputCapacity);

    /// <summary>Directory containing the YAML glossary file.</summary>
    private DirectoryPath _root;

    /// <summary>Discover context whose sink is replaced for every operation.</summary>
    private BuildDiscoverContext _discovery;

    /// <summary>Rendered prose with repeated terms, existing links, and code.</summary>
    private byte[] _html = [];

    /// <summary>Gets or sets the number of term definitions to load.</summary>
    [Params(SmallGlossary, LargeGlossary)]
    public int TermCount { get; set; }

    /// <summary>Creates the YAML and HTML fixtures and verifies the synthetic page and rewritten prose.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">The generated page or linked prose did not contain the fixture's terms.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Directory.CreateTempSubdirectory("nstd-glossary-").FullName;
        StringBuilder yaml = new("API: Application programming interface\n");
        StringBuilder html = new("<article><p>API and API clients.</p><code>API</code><a href='/docs/'>API</a>");
        for (var i = 1; i < TermCount; i++)
        {
            _ = yaml.Append("Term ").Append(i).Append(": Plain-language definition.\n");
            _ = html.Append("<p>Term ").Append(i).Append(" belongs to the API.</p>");
        }

        _ = html.Append("</article>");
        _html = Encoding.UTF8.GetBytes(html.ToString());
        await File.WriteAllTextAsync(_root.File("glossary.yml"), yaml.ToString(), CancellationToken.None).ConfigureAwait(false);

        IPlugin[] plugins = [_plugin];
        BuildConfigureContext configure = new(_root, default, plugins, new()) { UseDirectoryUrls = true };
        await _plugin.ConfigureAsync(configure, CancellationToken.None).ConfigureAwait(false);
        _discovery = new(_root, default, plugins, new()) { UseDirectoryUrls = true };
        var sink = await DiscoverGlossary().ConfigureAwait(false);
        if (sink.Snapshot() is not [var generated]
            || generated.RelativePath != new FilePath("glossary/index.md")
            || generated.MarkdownBytes.AsSpan().IndexOf("Application programming interface"u8) < 0)
        {
            throw new InvalidDataException("Glossary discovery did not produce the expected Markdown page.");
        }

        _ = LinkTerms();
        if (_output.WrittenSpan.IndexOf("<abbr"u8) < 0 || _output.WrittenSpan.IndexOf("<code>API</code>"u8) < 0)
        {
            throw new InvalidDataException("Glossary rewriting did not link prose while preserving code.");
        }
    }

    /// <summary>Removes the YAML fixture directory.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Loads definitions and generates the glossary Markdown page.</summary>
    /// <returns>Sink containing the generated page.</returns>
    [Benchmark]
    public async Task<SyntheticPageSink> DiscoverGlossary()
    {
        SyntheticPageSink sink = new();
        await _plugin.DiscoverAsync(_discovery with { SyntheticPages = sink }, CancellationToken.None).ConfigureAwait(false);
        return sink;
    }

    /// <summary>Inserts term links into a rendered page with a loaded glossary.</summary>
    /// <returns>Number of bytes written.</returns>
    [Benchmark]
    public int LinkTerms()
    {
        _output.ResetWrittenCount();
        PagePostRenderContext page = new("guide.md", default, _html, _output);
        _plugin.PostRender(in page);
        return _output.WrittenCount;
    }
}
