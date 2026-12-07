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

/// <summary>Measures resolution of relative asset aliases on a nested page.</summary>
[DebuggerDisplay("RelativeAssetPathBenchmarks: SegmentLength={SegmentLength}")]
[ShortRunJob]
[MemoryDiagnoser]
public class RelativeAssetPathBenchmarks
{
    /// <summary>Links which resolve to the same missing asset.</summary>
    private const int References = 96;

    /// <summary>Page and links prepared outside the timed operation.</summary>
    private ValidationCorpus _site = null!;

    /// <summary>Gets or sets the length of the directory removed by the parent segment.</summary>
    [Params(24, 700, 1300)]
    public int SegmentLength { get; set; }

    /// <summary>Builds one page with repeated references, without including HTML parsing in validation time.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var url = "guide/index.html"u8.ToArray();
        var asset = Encoding.UTF8.GetBytes($"{new string('x', SegmentLength)}/../images/icon.svg");
        var assets = new byte[References][];
        Array.Fill(assets, asset);
        var page = ValidationCorpus.Scan(url, []) with { InternalAssets = assets };
        _site = ValidationCorpus.FromPages(new Dictionary<byte[], PageLinks>(ByteArrayComparer.Instance) { [url] = page });
    }

    /// <summary>Validates every alias and returns the one diagnostic for their shared destination.</summary>
    /// <returns>Diagnostics emitted for the nested page.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<LinkDiagnostic[]> Validate() => AssetReferenceValidator.ValidateAsync(_site, 1, CancellationToken.None);
}
