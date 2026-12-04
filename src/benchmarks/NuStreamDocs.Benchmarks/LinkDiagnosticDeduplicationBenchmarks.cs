// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.LinkValidator;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures validating pages with unique or repeated references to the same missing targets.</summary>
[DebuggerDisplay("LinkDiagnosticDeduplicationBenchmarks: Repetitions={Repetitions}, FragmentLength={FragmentLength}")]
[ShortRunJob]
[MemoryDiagnoser]
public class LinkDiagnosticDeduplicationBenchmarks
{
    /// <summary>Number of source pages in the validation workload.</summary>
    private const int SourcePageCount = 32;

    /// <summary>Number of distinct diagnostic keys per page.</summary>
    private const int DiagnosticsPerPage = 3;

    /// <summary>Offset of the same-page link in each group.</summary>
    private const int LocalFragmentOffset = 2;

    /// <summary>Number of occurrences of each diagnostic in the repeated case.</summary>
    private const int RepeatedLinks = 32;

    /// <summary>Length of a representative fragment.</summary>
    private const int ShortFragmentLength = 16;

    /// <summary>Fragment length that exceeds the usual per-page scratch buffer.</summary>
    private const int LongFragmentLength = 1200;

    /// <summary>Validated source and destination pages, reused between invocations.</summary>
    private ValidationCorpus _site = null!;

    /// <summary>Gets or sets the number of query variants of each missing target.</summary>
    [Params(1, RepeatedLinks)]
    public int Repetitions { get; set; }

    /// <summary>Gets or sets the UTF-8 fragment length.</summary>
    [Params(ShortFragmentLength, LongFragmentLength)]
    public int FragmentLength { get; set; }

    /// <summary>Builds the site and verifies the number of diagnostics before measuring.</summary>
    /// <returns>The asynchronous setup.</returns>
    /// <exception cref="InvalidDataException">The fixture did not emit one diagnostic per key and source page.</exception>
    [GlobalSetup]
    public async Task Setup()
    {
        var fragment = new string('x', FragmentLength);
        var links = new byte[Repetitions * DiagnosticsPerPage][];
        for (var i = 0; i < Repetitions; i++)
        {
            var offset = i * DiagnosticsPerPage;
            links[offset] = Encoding.UTF8.GetBytes($"missing.html?variant={i}");
            links[offset + 1] = Encoding.UTF8.GetBytes($"target.html?variant={i}#{fragment}");
            links[offset + LocalFragmentOffset] = Encoding.UTF8.GetBytes($"?variant={i}#{fragment}");
        }

        var pages = new Dictionary<byte[], PageLinks>(SourcePageCount + 1, ByteArrayComparer.Instance);
        for (var i = 0; i < SourcePageCount; i++)
        {
            var path = Encoding.UTF8.GetBytes($"guide/page-{i}.html");
            pages.Add(path, ValidationCorpus.Scan(path, []) with { InternalLinks = links });
        }

        var targetPath = "guide/target.html"u8.ToArray();
        pages.Add(targetPath, ValidationCorpus.Scan(targetPath, []));
        _site = ValidationCorpus.FromPages(pages);

        var diagnostics = await ValidateAsync().ConfigureAwait(false);
        if (diagnostics.Length != SourcePageCount * DiagnosticsPerPage)
        {
            throw new InvalidDataException("Expected three distinct diagnostics on every source page.");
        }
    }

    /// <summary>Validates links and reports each canonical diagnostic once per page.</summary>
    /// <returns>Validation diagnostics.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<LinkDiagnostic[]> ValidateAsync() => InternalLinkValidator.ValidateAsync(_site, 1, CancellationToken.None);
}
