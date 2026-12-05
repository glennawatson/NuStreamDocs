// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Fonts;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures stylesheet URL construction and offline resolution of a cached web font.</summary>
[DebuggerDisplay("CachedFontProviderBenchmarks: {Provider}")]
[ShortRunJob]
[MemoryDiagnoser]
public class CachedFontProviderBenchmarks
{
    /// <summary>Input family and weight shared by both providers.</summary>
    private FontFace _face;

    /// <summary>Unique directory for this benchmark instance.</summary>
    private DirectoryPath _root;

    /// <summary>Cache that fails on a miss rather than connecting to a server.</summary>
    private FontDownloadCache _cache = null!;

    /// <summary>Provider selected by the benchmark parameter.</summary>
    private IFontProvider _resolver = null!;

    /// <summary>Gets or sets the remote font catalog represented by the cached fixtures.</summary>
    [Params(FontProviderKind.Google, FontProviderKind.Fontsource)]
    public FontProviderKind Provider { get; set; }

    /// <summary>Seeds the two cache entries and checks that the selected provider can resolve them.</summary>
    /// <returns>The asynchronous setup.</returns>
    /// <exception cref="InvalidDataException">The URL or resolved font did not match its fixture.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        const string FontUrl = "https://fonts.example/fixture.woff2";
        const string Css = "/* latin */\n@font-face { font-family: 'Fixture Sans'; font-style: normal; font-weight: 400; src: url(https://fonts.example/fixture.woff2) format('woff2'); }";
        byte[] payload = [1, 2, 3];
        _root = new(Directory.CreateTempSubdirectory("nstd-cached-font-").FullName);
        _cache = new(_root, offline: true);
        var google = Provider == FontProviderKind.Google;
        _face = google
            ? FontsOptions.Default.AddGoogleFont("Fixture Sans"u8).Faces[0]
            : FontsOptions.Default.AddFontsourceFont("Fixture Sans"u8).Faces[0];
        _resolver = google ? GoogleFontProvider.Instance : FontsourceProvider.Instance;
        var expected = google
            ? "https://fonts.googleapis.com/css2?family=Fixture+Sans:wght@400&display=swap"
            : "https://cdn.jsdelivr.net/npm/@fontsource/fixture-sans@latest/latin-400.css";
        if (BuildStylesheetUrl().Value != expected)
        {
            throw new InvalidDataException("Incorrect stylesheet URL.");
        }

        await File.WriteAllTextAsync(_cache.CacheFilePath(expected), Css, CancellationToken.None).ConfigureAwait(false);
        await File.WriteAllBytesAsync(_cache.CacheFilePath(FontUrl), payload, CancellationToken.None).ConfigureAwait(false);
        var resources = await ResolveCachedFace().ConfigureAwait(false);
        if (resources is not [var resource] || resource.SourceUrl.Value != FontUrl || !resource.Woff2Bytes.AsSpan().SequenceEqual(payload))
        {
            throw new InvalidDataException("The cached face did not resolve the expected resource.");
        }
    }

    /// <summary>Removes the private font cache.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Builds the selected provider's stylesheet URL without file access.</summary>
    /// <returns>The complete stylesheet URL.</returns>
    [Benchmark]
    public ApiCompatString BuildStylesheetUrl() => Provider == FontProviderKind.Google
        ? GoogleFontProvider.BuildStylesheetUrl(_face)
        : FontsourceProvider.BuildStylesheetUrl("fixture-sans", "latest", "latin", _face.Weights[0], _face.Styles[0]);

    /// <summary>Resolves the family, stylesheet and font bytes using only the local cache.</summary>
    /// <returns>The resources produced by the provider.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask<FontResource[]> ResolveCachedFace() =>
        _resolver.ResolveAsync(_face, [], _cache, _root, null, CancellationToken.None);
}
