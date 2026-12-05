// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Plugins;
using NuStreamDocs.Privacy;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures a clean site's publication of a previously downloaded privacy asset and its audit manifest.</summary>
[DebuggerDisplay("PrivacyCachePublicationBenchmarks")]
[ShortRunJob]
[MemoryDiagnoser]
public class PrivacyCachePublicationBenchmarks
{
    /// <summary>Root containing separate artifact cache and site directories.</summary>
    private DirectoryInfo _root = null!;

    /// <summary>Published local file removed before each iteration.</summary>
    private string _asset = string.Empty;

    /// <summary>Plugin that registered the asset while rewriting the page.</summary>
    private PrivacyPlugin _plugin = null!;

    /// <summary>Finalization context pointing at the site.</summary>
    private BuildFinalizeContext _context;

    /// <summary>Seeds a cache entry and verifies a full rewrite and offline publication.</summary>
    /// <returns>The setup operation.</returns>
    /// <exception cref="InvalidDataException">Cached bytes are missing or the emitted page references a different path.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        var url = "https://cdn.example.invalid/docs/brand.svg"u8;
        byte[] html = [.. "<img src=\""u8, .. url, .. "\">"u8];
        const string Payload = "<svg><title>Offline logo</title></svg>";
        _root = Directory.CreateTempSubdirectory("nstd-privacy-cache-");
        var cache = _root.CreateSubdirectory("cache");
        var site = _root.CreateSubdirectory("site");
        var options = PrivacyOptions.Default with { CacheDirectory = Encoding.UTF8.GetBytes(cache.FullName), FailOnError = true };
        var registry = new ExternalAssetRegistry(options.AssetDirectory);
        var relative = Encoding.UTF8.GetString(registry.GetOrAdd(url));
        var source = Path.Combine(cache.FullName, relative);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, Payload, CancellationToken.None).ConfigureAwait(false);
        _asset = Path.Combine(site.FullName, relative);
        _context = new(site.FullName, []);
        _plugin = new(options);
        await _plugin.ConfigureAsync(new(_root.FullName, site.FullName, [], new()), CancellationToken.None).ConfigureAwait(false);
        var output = new ArrayBufferWriter<byte>();
        PagePostRenderContext page = new("brand.md", [], html, output);
        _plugin.PostRender(in page);
        await PublishCachedAsset().ConfigureAwait(false);
        var actual = await File.ReadAllTextAsync(_asset, CancellationToken.None).ConfigureAwait(false);
        if (actual != Payload || !Encoding.UTF8.GetString(output.WrittenSpan).Contains(relative, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Privacy did not publish the asset referenced by the rewritten page.");
        }
    }

    /// <summary>Starts with no local copy so every measured operation publishes into the site.</summary>
    [IterationSetup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RemovePublishedAsset() => File.Delete(_asset);

    /// <summary>Removes the isolated cache and output tree.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.Delete(recursive: true);

    /// <summary>Publishes from cache without making an HTTP request and writes the audit manifest.</summary>
    /// <returns>The finalization operation.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask PublishCachedAsset() => _plugin.FinalizeAsync(_context, CancellationToken.None);
}
