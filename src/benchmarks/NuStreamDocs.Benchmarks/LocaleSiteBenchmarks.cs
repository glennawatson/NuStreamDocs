// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.I18n;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures locale discovery, localized HTML, and sitemap alternates.</summary>
[DebuggerDisplay("LocaleSiteBenchmarks: PageCount={PageCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class LocaleSiteBenchmarks
{
    /// <summary>Number of default-language pages in a small site.</summary>
    private const int SmallSite = 8;

    /// <summary>Number of default-language pages in a larger site.</summary>
    private const int LargeSite = 64;

    /// <summary>Interval between authored French translations.</summary>
    private const int TranslationInterval = 2;

    /// <summary>Reusable writer for the localized HTML.</summary>
    private readonly ArrayBufferWriter<byte> _output = new();

    /// <summary>Owned directory containing the docs and the output tree.</summary>
    private DirectoryPath _root;

    /// <summary>Plugin that holds the loaded route table for rendering.</summary>
    private I18nPlugin _plugin = null!;

    /// <summary>Configure context used to reset the per-build route table.</summary>
    private BuildConfigureContext _configure;

    /// <summary>Discover context with the source site and generated-page sink.</summary>
    private BuildDiscoverContext _discovery;

    /// <summary>Finalize context that locates the sitemap to enrich.</summary>
    private BuildFinalizeContext _finalize;

    /// <summary>Fresh XML without alternate links, reset before each finalize run.</summary>
    private byte[] _sitemap = [];

    /// <summary>Gets or sets the number of documents written in the default language.</summary>
    [Params(SmallSite, LargeSite)]
    public int PageCount { get; set; }

    /// <summary>Gets the canonical base URL shared by the fixture and the generated XML.</summary>
    private static ApiCompatString SiteUrl => "https://docs.example.test";

    /// <summary>Gets the representative themed HTML document.</summary>
    private static ReadOnlySpan<byte> PageHtml =>
        "<!doctype html><html lang=\"en\"><head><title>Guide</title></head><body><main>Overview</main></body></html>"u8;

    /// <summary>Creates a documentation tree with authored and missing translations.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">The fixture did not produce its expected localized output.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Directory.CreateTempSubdirectory("nstd-locale-site-").FullName;
        var docs = _root / "docs";
        var output = _root / "site";
        _ = docs.Create();
        _ = output.Create();
        _ = (docs / "fr").Create();

        var markdown = "---\ntitle: Guide\n---\n# Overview\n\nThis guide introduces the site.\n"u8.ToArray();
        StringBuilder sitemap = new("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">");
        for (var i = 0; i < PageCount; i++)
        {
            FilePath neutral = new(StringCompose.ConcatInt("guide-", i, ".md"));
            docs.File(neutral.Value).WriteAllBytes(markdown);
            docs.File(StringCompose.ConcatInt("guide-", i, ".es.md")).WriteAllBytes(markdown);
            if (i % TranslationInterval == 0)
            {
                docs.File(StringCompose.Concat("fr/", neutral.Value)).WriteAllBytes(markdown);
            }

            _ = sitemap.Append("<url><loc>").Append(SiteUrl.Value).Append("/guide-").Append(i).Append("/</loc></url>");
        }

        _ = sitemap.Append("</urlset>");
        _sitemap = Encoding.UTF8.GetBytes(sitemap.ToString());
        var options = I18nOptions.Default
            .AddLocale("fr", "Français"u8)
            .AddLocale("es", "Español"u8)
            .WithUntranslatedNotice("This page is not yet translated."u8);
        _plugin = new(options);
        IPlugin[] plugins = [_plugin];
        _configure = new(docs, output, plugins, new()) { SiteUrl = Encoding.UTF8.GetBytes(SiteUrl), UseDirectoryUrls = true };
        _discovery = new(docs, output, plugins, new()) { UseDirectoryUrls = true };
        _finalize = new(output, plugins);

        var discovery = await DiscoverLocales().ConfigureAwait(false);
        _ = LocalizePage();
        PrepareSitemap();
        await EnrichSitemap().ConfigureAwait(false);
        var enriched = await output.File("sitemap.xml").ReadAllBytesAsync(CancellationToken.None).ConfigureAwait(false);
        if (discovery.Count != PageCount / TranslationInterval
            || _output.WrittenSpan.IndexOf("<html lang=\"fr\">"u8) < 0
            || _output.WrittenSpan.IndexOf("hreflang=\"es\""u8) < 0
            || enriched.AsSpan().IndexOf("<xhtml:link"u8) < 0)
        {
            throw new InvalidDataException("The locale fixture did not generate fallbacks, localized HTML, and sitemap alternates.");
        }
    }

    /// <summary>Resets the sitemap so the benchmark always starts without alternate links.</summary>
    [IterationSetup(Target = nameof(EnrichSitemap))]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PrepareSitemap() => _finalize.OutputRoot.File("sitemap.xml").WriteAllBytes(_sitemap);

    /// <summary>Removes the fixture's documentation and output directories.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Discovers locale routes and synthesizes missing translations.</summary>
    /// <returns>Sink containing the synthesized fallback pages.</returns>
    [Benchmark]
    public async Task<SyntheticPageSink> DiscoverLocales()
    {
        SyntheticPageSink sink = new();
        await _plugin.ConfigureAsync(_configure, CancellationToken.None).ConfigureAwait(false);
        await _plugin.DiscoverAsync(_discovery with { SyntheticPages = sink }, CancellationToken.None).ConfigureAwait(false);
        return sink;
    }

    /// <summary>Injects the French document language, switcher, and localized links.</summary>
    /// <returns>Number of bytes written.</returns>
    [Benchmark]
    public int LocalizePage()
    {
        _output.ResetWrittenCount();
        PagePostRenderContext page = new("fr/guide-0.md", default, PageHtml, _output);
        _plugin.PostRender(in page);
        return _output.WrittenCount;
    }

    /// <summary>Adds alternate-language links to a site's XML sitemap.</summary>
    /// <returns>A task representing sitemap enrichment.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask EnrichSitemap() => _plugin.FinalizeAsync(_finalize, CancellationToken.None);
}
