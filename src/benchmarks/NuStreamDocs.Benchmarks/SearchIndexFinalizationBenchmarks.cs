// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Search;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures search finalization without the cost of an index engine's own output.</summary>
[DebuggerDisplay("SearchIndexFinalizationBenchmarks: {Pages}, {MinimumLength}")]
[ShortRunJob]
[MemoryDiagnoser]
public class SearchIndexFinalizationBenchmarks
{
    /// <summary>Page count of the local documentation site fixture.</summary>
    private const int SitePages = 337;

    /// <summary>Page count of the larger API site fixture.</summary>
    private const int ApiPages = 10_000;

    /// <summary>Minimum retained text length that keeps half the fixture pages.</summary>
    private const int LongDocuments = 8;

    /// <summary>Minimum text length that rejects every fixture page.</summary>
    private const int NoDocuments = 64;

    /// <summary>The directory used by both index writers.</summary>
    private DirectoryPath _root;

    /// <summary>The configured plugin backed by the legacy array writer.</summary>
    private SearchPluginBase _arrayPlugin = null!;

    /// <summary>The configured plugin backed by a span writer.</summary>
    private SearchPluginBase _spanPlugin = null!;

    /// <summary>Gets or sets the number of pages scanned before finalization.</summary>
    [Params(SitePages, ApiPages)]
    public int Pages { get; set; }

    /// <summary>Gets or sets the cutoff for retaining a search document.</summary>
    [Params(0, LongDocuments, NoDocuments)]
    public int MinimumLength { get; set; }

    /// <summary>Prepares equivalent page batches for both engine contracts.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _root = Directory.CreateTempSubdirectory("nstd-search-finalize-").FullName;
        _arrayPlugin = new FixturePlugin(new ArraySink(), MinimumLength);
        _spanPlugin = new FixturePlugin(new SpanSink(), MinimumLength);
        for (var i = 0; i < Pages; i++)
        {
            FilePath path = StringCompose.ConcatInt("guide/page-", i, ".md");
            var body = (i & 1) is 0 ? "<h1>Short</h1>"u8 : "<h1>Searchable page content and keywords</h1>"u8;
            PageScanContext context = new(path, [], body);
            _arrayPlugin.Scan(in context);
            _spanPlugin.Scan(in context);
        }
    }

    /// <summary>Removes the temporary index directory.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Finalizes through the owned-array engine contract.</summary>
    /// <returns>The finalization operation.</returns>
    [Benchmark(Baseline = true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask Owned() => _arrayPlugin.FinalizeAsync(new(_root, []), CancellationToken.None);

    /// <summary>Finalizes through the borrowed-span engine contract.</summary>
    /// <returns>The finalization operation.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask Borrowed() => _spanPlugin.FinalizeAsync(new(_root, []), CancellationToken.None);

    /// <summary>Exposes the search lifecycle with fixture settings.</summary>
    /// <param name="engine">Engine contract exercised by the fixture.</param>
    /// <param name="minimumLength">Text length cutoff.</param>
    private sealed class FixturePlugin(ISearchEngine engine, int minimumLength) : SearchPluginBase(engine, NullLogger.Instance)
    {
        /// <inheritdoc/>
        protected override PathSegment OutputSubdirectory => "search";

        /// <inheritdoc/>
        protected override int MinTokenLength => minimumLength;

        /// <inheritdoc/>
        protected override byte[][] SearchableFrontmatterKeys => [];

        /// <inheritdoc/>
        protected override byte[] SectionPriorities => [];
    }

    /// <summary>Receives the array contract without writing an index.</summary>
    private class ArraySink : ISearchEngine
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> FormatName => "fixture"u8;

        /// <inheritdoc/>
        public ReadOnlySpan<byte> ManifestFileName => [];

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FilePath Write(DirectoryPath searchRoot, SearchDocument[] documents) => default;
    }

    /// <summary>Receives the span contract without writing an index.</summary>
    private sealed class SpanSink : ArraySink, ISearchSpanEngine
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FilePath Write(DirectoryPath searchRoot, ReadOnlySpan<SearchDocument> documents) => default;
    }
}
