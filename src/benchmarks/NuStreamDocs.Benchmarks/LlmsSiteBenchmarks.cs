// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Llms;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures collecting documentation and writing the LLM index and optional Markdown exports.</summary>
[DebuggerDisplay("LlmsSiteBenchmarks: PageCount={PageCount}, WriteFullText={WriteFullText}")]
[ShortRunJob]
[MemoryDiagnoser]
public class LlmsSiteBenchmarks
{
    /// <summary>Number of pages in a small documentation collection.</summary>
    private const int SmallSite = 8;

    /// <summary>Number of pages in a larger documentation collection.</summary>
    private const int LargeSite = 64;

    /// <summary>Plugin configured for the output variant.</summary>
    private LlmsPlugin _plugin = null!;

    /// <summary>Reset context for a new plugin lifecycle.</summary>
    private BuildConfigureContext _configure;

    /// <summary>Context identifying the owned site output.</summary>
    private BuildFinalizeContext _finalize;

    /// <summary>Input paths supplied in reverse order.</summary>
    private FilePath[] _paths = [];

    /// <summary>Gets or sets the documentation page count.</summary>
    [Params(SmallSite, LargeSite)]
    public int PageCount { get; set; }

    /// <summary>Gets or sets whether to write full text and individual page copies in addition to the index.</summary>
    [Params(false, true)]
    public bool WriteFullText { get; set; }

    /// <summary>Gets Markdown with authored metadata, a code fence, and linked prose.</summary>
    private static ReadOnlySpan<byte> Source =>
        """
        ---
        title: Integration guide
        description: Connect a client to the application.
        ---
        # Integration guide

        Choose the endpoint for your environment and configure its options.
        A second paragraph has an [example link](./setup.md).

        ```csharp
        var client = new ExampleClient();
        await client.ConnectAsync(cancellationToken);
        ```
        """u8;

    /// <summary>Prepares the scan fixture and verifies the selected export artifacts.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">The plugin did not produce the expected Markdown artifacts.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _paths = new FilePath[PageCount];
        for (var i = 0; i < PageCount; i++)
        {
            _paths[i] = new(StringCompose.ConcatInt("integrations/page-", PageCount - i, ".md"));
        }

        DirectoryPath output = new(Directory.CreateTempSubdirectory("nstd-llms-bench-").FullName);
        _plugin = new(LlmsOptions.Default with { EmitFullText = WriteFullText, EmitMarkdownSiblings = WriteFullText });
        IPlugin[] plugins = [_plugin];
        _configure = new(default, output, plugins, new()) { SiteName = [.. "Example Docs"u8], SiteUrl = [.. "https://docs.example.test"u8], UseDirectoryUrls = true };
        _finalize = new(output, plugins);
        await CollectAndWrite().ConfigureAwait(false);

        var index = await output.File("llms.txt").ReadAllBytesAsync(CancellationToken.None).ConfigureAwait(false);
        var full = output.File("llms-full.txt");
        var sibling = output.File("integrations/page-1.md");
        if (index.AsSpan().IndexOf("https://docs.example.test/integrations/page-1/"u8) < 0
            || index.AsSpan().IndexOf("Connect a client to the application."u8) < 0
            || full.Exists() != WriteFullText || sibling.Exists() != WriteFullText)
        {
            throw new InvalidDataException("The LLM index or export artifact selection was incorrect.");
        }

        if (!WriteFullText)
        {
            return;
        }

        var markdown = await sibling.ReadAllBytesAsync(CancellationToken.None).ConfigureAwait(false);
        var fullText = await full.ReadAllBytesAsync(CancellationToken.None).ConfigureAwait(false);
        if (!markdown.AsSpan().StartsWith("# Integration guide"u8) || markdown.AsSpan().IndexOf("description:"u8) >= 0
            || fullText.AsSpan().IndexOf("Source: https://docs.example.test/integrations/page-1/"u8) < 0)
        {
            throw new InvalidDataException("The Markdown exports retained frontmatter or lost their expected titles and sources.");
        }
    }

    /// <summary>Removes the site's generated benchmark artifacts.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _finalize.OutputRoot.DeleteRecursive(true);

    /// <summary>Scans source pages and writes the enabled LLM outputs for a new build.</summary>
    /// <returns>A task representing the scan and finalize passes.</returns>
    [Benchmark]
    public async ValueTask CollectAndWrite()
    {
        await _plugin.ConfigureAsync(_configure, CancellationToken.None).ConfigureAwait(false);
        for (var i = 0; i < _paths.Length; i++)
        {
            PageScanContext page = new(_paths[i], Source, default);
            _plugin.Scan(in page);
        }

        await _plugin.FinalizeAsync(_finalize, CancellationToken.None).ConfigureAwait(false);
    }
}
