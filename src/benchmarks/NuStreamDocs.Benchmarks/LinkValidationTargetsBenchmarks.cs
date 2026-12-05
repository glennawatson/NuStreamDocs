// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.LinkValidator;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures valid and repeatedly missing internal links and asset references.</summary>
[DebuggerDisplay("LinkValidationTargetsBenchmarks: Missing={Missing}")]
[ShortRunJob]
[MemoryDiagnoser]
public class LinkValidationTargetsBenchmarks
{
    /// <summary>Number of source pages sharing the same destinations.</summary>
    private const int PageCount = 64;

    /// <summary>Query variants of each destination on every page.</summary>
    private const int Repetitions = 96;

    /// <summary>Reserves enough characters for one pair of generated references.</summary>
    private const int CharactersPerPair = 128;

    /// <summary>Maximum parallel page checks.</summary>
    private const int Parallelism = 4;

    /// <summary>Output directory owned by the fixture.</summary>
    private DirectoryPath _outputRoot;

    /// <summary>Pre-scanned pages and files used for validation.</summary>
    private ValidationCorpus _site = null!;

    /// <summary>Gets or sets whether the shared destinations are absent.</summary>
    [Params(false, true)]
    public bool Missing { get; set; }

    /// <summary>Builds the fixture and verifies both validators report the expected diagnostics.</summary>
    /// <returns>A task that completes after setup.</returns>
    /// <exception cref="InvalidDataException">The number of reported destinations did not match the fixture.</exception>
    [GlobalSetup]
    public async Task Setup()
    {
        _outputRoot = Directory.CreateTempSubdirectory("nstd-link-targets-").FullName;
        StringBuilder html = new(Repetitions * CharactersPerPair);
        for (var i = 0; i < Repetitions; i++)
        {
            var query = i.ToString(CultureInfo.InvariantCulture);
            _ = html.Append("<a href=\"target.html?tag=").Append(query).Append("#heading\">Page</a>")
                .Append("<img src=\"/logo.svg?tag=").Append(query).Append("\">");
        }

        var contents = html.ToString();
        for (var i = 0; i < PageCount; i++)
        {
            await File.WriteAllTextAsync(
                Path.Combine(_outputRoot, $"page-{i.ToString(CultureInfo.InvariantCulture)}.html"),
                contents,
                CancellationToken.None).ConfigureAwait(false);
        }

        if (!Missing)
        {
            await File.WriteAllTextAsync(Path.Combine(_outputRoot, "target.html"), "<h2 id=\"heading\">Target</h2>", CancellationToken.None).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(_outputRoot, "logo.svg"), "<svg/>", CancellationToken.None).ConfigureAwait(false);
        }

        _site = await ValidationCorpus.BuildAsync(_outputRoot, Parallelism, CancellationToken.None).ConfigureAwait(false);
        var expected = Missing ? PageCount : 0;
        var links = await ValidateLinks().ConfigureAwait(false);
        var assets = await ValidateAssets().ConfigureAwait(false);
        if (links.Length != expected || assets.Length != expected)
        {
            throw new InvalidDataException("Expected exactly one finding per source page for each missing destination.");
        }
    }

    /// <summary>Removes the generated output directory.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => Directory.Delete(_outputRoot, recursive: true);

    /// <summary>Validates local links and fragments.</summary>
    /// <returns>Link diagnostics.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<LinkDiagnostic[]> ValidateLinks() => InternalLinkValidator.ValidateAsync(_site, Parallelism, CancellationToken.None);

    /// <summary>Validates local asset references.</summary>
    /// <returns>Asset diagnostics.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<LinkDiagnostic[]> ValidateAssets() => AssetReferenceValidator.ValidateAsync(_site, Parallelism, CancellationToken.None);
}
