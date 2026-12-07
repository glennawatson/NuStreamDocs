// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Fonts;

namespace NuStreamDocs.Benchmarks;

/// <summary>Separates the package ID allocation from both stylesheet URL shapes.</summary>
[DebuggerDisplay("Fontsource paths: {FamilyLength} bytes")]
[ShortRunJob]
[MemoryDiagnoser]
public class FontsourcePathBenchmarks
{
    /// <summary>Normal weight in the stylesheet fixture.</summary>
    private const int NormalWeight = 400;

    /// <summary>Weight that exercises the custom negative sign.</summary>
    private const int NegativeWeight = -700;

    /// <summary>ASCII family before provider normalization.</summary>
    private byte[] _family = [];

    /// <summary>Precomputed package ID for URL-only benchmarks.</summary>
    private string _id = string.Empty;

    /// <summary>Culture to restore after profiling the custom weight format.</summary>
    private CultureInfo _originalCulture = null!;

    /// <summary>Gets or sets the length of the empty, typical, or oversized family.</summary>
    [Params(0, 14, 4097)]
    public int FamilyLength { get; set; }

    /// <summary>Prepares all inputs outside the measured operations.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var family = FamilyLength == "JetBrains Mono".Length ? "JetBrains Mono" : new string('A', FamilyLength);
        _family = Encoding.ASCII.GetBytes(family);
        _id = FontsourceProvider.FamilyId(_family);
        _originalCulture = CultureInfo.CurrentCulture;
        var custom = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        custom.NumberFormat.NegativeSign = "~minus~";
        CultureInfo.CurrentCulture = custom;
    }

    /// <summary>Restores the culture of the benchmark host.</summary>
    [GlobalCleanup]
    public void Cleanup() => CultureInfo.CurrentCulture = _originalCulture;

    /// <summary>Builds the normalized ID.</summary>
    /// <returns>The package ID.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string FamilyId() => FontsourceProvider.FamilyId(_family);

    /// <summary>Builds the normal-weight URL.</summary>
    /// <returns>The stylesheet URL.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ApiCompatString NormalUrl() => FontsourceProvider.BuildStylesheetUrl(_id, "5.2.8", "latin", NormalWeight, FontStyle.Normal);

    /// <summary>Builds an italic URL with a culture-specific negative weight.</summary>
    /// <returns>The stylesheet URL.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ApiCompatString NegativeItalicUrl() => FontsourceProvider.BuildStylesheetUrl(_id, "5.2.8", "latin", NegativeWeight, FontStyle.Italic);
}
