// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Search;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the search batch prepared before an engine starts writing its index.</summary>
[System.Diagnostics.DebuggerDisplay("SearchDocumentBatchBenchmarks: {Documents}, {MinimumLength}")]
[ShortRunJob]
[MemoryDiagnoser]
public class SearchDocumentBatchBenchmarks
{
    /// <summary>Number of pages in the local documentation build fixture.</summary>
    private const int SiteDocuments = 337;

    /// <summary>Number of pages in the larger API documentation fixture.</summary>
    private const int LargeSiteDocuments = 10_000;

    /// <summary>Cutoff that retains only the longer documents.</summary>
    private const int LongerDocuments = 8;

    /// <summary>Cutoff that rejects all documents in this fixture.</summary>
    private const int NoDocuments = 64;

    /// <summary>Documents collected before the measured call.</summary>
    private readonly ConcurrentBag<SearchDocument> _documents = [];

    /// <summary>Gets or sets the number of collected search documents.</summary>
    [Params(SiteDocuments, LargeSiteDocuments)]
    public int Documents { get; set; }

    /// <summary>Gets or sets the minimum indexed text length.</summary>
    [Params(0, LongerDocuments, NoDocuments)]
    public int MinimumLength { get; set; }

    /// <summary>Populates the input without measuring rendering or plugin startup.</summary>
    [GlobalSetup]
    public void Setup()
    {
        byte[] title = [.. "Page title"u8];
        byte[] shortText = [.. "Short"u8];
        byte[] longText = [.. "Searchable page content and keywords"u8];
        for (var i = 0; i < Documents; i++)
        {
            var uri = Encoding.UTF8.GetBytes(StringCompose.ConcatInt("/page-", i, ".html"));
            _documents.Add(new(uri, title, (i & 1) is 0 ? shortText : longText));
        }
    }

    /// <summary>Takes a stable snapshot, filters the documents, and sorts the result by URL.</summary>
    /// <returns>The documents passed to the index engine.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Benchmark]
    public ReadOnlyMemory<SearchDocument> Prepare()
    {
        var documents = SearchPluginBase.FilterAndSort(_documents, MinimumLength, out var count);
        return documents.AsMemory(0, count);
    }
}
