// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Export;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures collecting themed chapters and writing a self-contained print document.</summary>
[DebuggerDisplay("PrintExportBenchmarks: ChapterCount={ChapterCount}, TableOfContents={TableOfContents}")]
[ShortRunJob]
[MemoryDiagnoser]
public class PrintExportBenchmarks
{
    /// <summary>Number of chapters in a short guide.</summary>
    private const int SmallGuide = 8;

    /// <summary>Number of chapters in a large guide.</summary>
    private const int LargeGuide = 96;

    /// <summary>Relative path used by the sample's cross-chapter links.</summary>
    private const string SetupPath = "setup.md";

    /// <summary>Plugin used to harvest and combine the chapters.</summary>
    private ExportPlugin _plugin = null!;

    /// <summary>Paths submitted in scan order, with the index last.</summary>
    private FilePath[] _paths = [];

    /// <summary>Plugin lifecycle contexts for the site output.</summary>
    private BuildConfigureContext _configure;

    /// <summary>Finalize context that points to the owned output.</summary>
    private BuildFinalizeContext _finalize;

    /// <summary>Gets or sets the number of submitted chapters.</summary>
    [Params(SmallGuide, LargeGuide)]
    public int ChapterCount { get; set; }

    /// <summary>Gets or sets whether the print document contains a table of contents.</summary>
    [Params(false, true)]
    public bool TableOfContents { get; set; }

    /// <summary>Gets the home chapter with a relative link to the setup guide.</summary>
    private static ReadOnlySpan<byte> HomeHtml =>
        "<html><head><title>Guide home</title></head><body><article><h1>Guide home</h1><p><a href=\"setup/\">Setup</a></p></article></body></html>"u8;

    /// <summary>Gets a themed article with body content and link forms to preserve.</summary>
    private static ReadOnlySpan<byte> ChapterHtml =>
        """
        <html><head><title>Install and configure</title></head><body>
        <nav>Theme navigation only</nav>
        <article><h1>Install and configure</h1><p>Configure the client after running the installer.</p>
        <p>Read the <a href="https://reference.example.test/">API reference</a>.</p>
        <pre><code>dotnet run --project demo</code></pre></article></body></html>
        """u8;

    /// <summary>Prepares the chapters and checks the print document's links and optional contents.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">The emitted print document did not preserve the chapter content and links.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _paths = new FilePath[ChapterCount];
        _paths[0] = new(SetupPath);
        for (var i = 1; i < ChapterCount - 1; i++)
        {
            _paths[i] = new(StringCompose.ConcatInt("guide/chapter-", ChapterCount - i, ".md"));
        }

        _paths[^1] = new("index.md");
        DirectoryPath output = new(Directory.CreateTempSubdirectory("nstd-print-export-").FullName);
        _plugin = new(ExportOptions.Default with { IncludeTableOfContents = TableOfContents });
        IPlugin[] plugins = [_plugin];
        _configure = new(default, output, plugins, new()) { UseDirectoryUrls = true };
        _finalize = new(output, plugins);
        await CollectAndWrite().ConfigureAwait(false);

        var bytes = await output.File("print.html").ReadAllBytesAsync(CancellationToken.None).ConfigureAwait(false);
        var html = bytes.AsSpan();
        if (html.IndexOf("<a href=\"#nd-page-setup\">Setup</a>"u8) < 0
            || html.IndexOf("href=\"https://reference.example.test/\""u8) < 0
            || html.IndexOf("Theme navigation only"u8) >= 0
            || (html.IndexOf("<nav class=\"nd-export-toc\""u8) >= 0) != TableOfContents)
        {
            throw new InvalidDataException("The printed chapters, rewritten links, or table of contents were incorrect.");
        }
    }

    /// <summary>Removes the generated print document and output directory.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _finalize.OutputRoot.DeleteRecursive(true);

    /// <summary>Extracts chapters from HTML and writes a print-ready document.</summary>
    /// <returns>A task representing the scan and finalize passes.</returns>
    [Benchmark]
    public async ValueTask CollectAndWrite()
    {
        await _plugin.ConfigureAsync(_configure, CancellationToken.None).ConfigureAwait(false);
        for (var i = 0; i < _paths.Length; i++)
        {
            PageScanContext page = new(_paths[i], default, i == _paths.Length - 1 ? HomeHtml : ChapterHtml);
            _plugin.Scan(in page);
        }

        await _plugin.FinalizeAsync(_finalize, CancellationToken.None).ConfigureAwait(false);
    }
}
