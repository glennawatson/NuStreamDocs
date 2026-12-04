// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Social;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures collecting metadata, emitting social head tags, and writing SVG cards.</summary>
[DebuggerDisplay("SocialCardsBenchmarks: PageCount={PageCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class SocialCardsBenchmarks
{
    /// <summary>Page count for a small documentation section.</summary>
    private const int SmallSite = 4;

    /// <summary>Page count for a larger documentation section.</summary>
    private const int LargeSite = 32;

    /// <summary>Expected space for a page's combined head tags and HTML.</summary>
    private const int OutputCapacity = 4096;

    /// <summary>Plugin reused across fresh builds.</summary>
    private readonly SocialPlugin _plugin = new();

    /// <summary>Writer for one rendered page.</summary>
    private readonly ArrayBufferWriter<byte> _output = new(OutputCapacity);

    /// <summary>Document routes used for unique card names and canonical links.</summary>
    private FilePath[] _pages = [];

    /// <summary>Context describing the configured site URL and name.</summary>
    private BuildConfigureContext _configure;

    /// <summary>Context describing the destination for generated cards.</summary>
    private BuildFinalizeContext _finalize;

    /// <summary>Gets or sets the number of pages with generated social cards.</summary>
    [Params(SmallSite, LargeSite)]
    public int PageCount { get; set; }

    /// <summary>Gets the sample page's metadata and title.</summary>
    private static ReadOnlySpan<byte> Markdown => "---\ntitle: Widgets & examples\ndescription: Learn to configure widgets.\n---\n# Widgets\n"u8;

    /// <summary>Gets the HTML into which the plugin inserts social metadata.</summary>
    private static ReadOnlySpan<byte> Html => "<html><head><title>Widgets</title></head><body><main>Widgets</main></body></html>"u8;

    /// <summary>Prepares a site and checks the social tags and generated SVG files.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">A social tag or generated card is missing.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _pages = new FilePath[PageCount];
        for (var i = 0; i < _pages.Length; i++)
        {
            _pages[i] = new(StringCompose.ConcatInt("guide/section-", i, ".md"));
        }

        DirectoryPath root = new(Directory.CreateTempSubdirectory("nstd-social-").FullName);
        IPlugin[] plugins = [_plugin];
        _configure = new(default, root, plugins, new()) { SiteName = [.. "Widget Manual"u8], SiteUrl = [.. "https://docs.example.test/"u8], UseDirectoryUrls = true };
        _finalize = new(root, plugins);
        await BuildCardsAsync().ConfigureAwait(false);
        var cards = Directory.GetFiles((root / "assets" / "social").Value, "*.svg");
        if (_output.WrittenSpan.IndexOf("property=\"og:title\""u8) < 0 || cards.Length != PageCount)
        {
            throw new InvalidDataException("Expected social tags and a card for each page.");
        }
    }

    /// <summary>Removes the benchmark output directory.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _finalize.OutputRoot.DeleteRecursive(true);

    /// <summary>Executes the plugin's configure, page, and finalize phases.</summary>
    /// <returns>A task representing the completed write.</returns>
    [Benchmark]
    public async ValueTask BuildCardsAsync()
    {
        await _plugin.ConfigureAsync(_configure, CancellationToken.None).ConfigureAwait(false);
        for (var i = 0; i < _pages.Length; i++)
        {
            _output.ResetWrittenCount();
            PagePostRenderContext page = new(_pages[i], Markdown, Html, _output);
            _plugin.PostRender(in page);
        }

        await _plugin.FinalizeAsync(_finalize, CancellationToken.None).ConfigureAwait(false);
    }
}
