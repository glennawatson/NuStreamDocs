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

/// <summary>Measures Google stylesheet URL construction without any cache or network work.</summary>
[DebuggerDisplay("Google Fonts URL construction")]
[ShortRunJob]
[MemoryDiagnoser]
public class GoogleFontUrlBenchmarks
{
    /// <summary>Normal weight from the Google CSS example.</summary>
    private const int NormalWeight = 400;

    /// <summary>Bold weight from the Google CSS example.</summary>
    private const int BoldWeight = 700;

    /// <summary>Number of repeated characters in the oversized family.</summary>
    private const int LongNameLength = 4097;

    /// <summary>Small request with one family and one weight.</summary>
    private readonly FontFace _single = FontsOptions.Default.AddGoogleFont("Fixture Sans"u8).Faces[0];

    /// <summary>Request with Unicode characters, both styles and several weights.</summary>
    private readonly FontFace _multiple = FontsOptions.Default.AddGoogleFont("Café 文 Sans"u8).Faces[0] with
    {
        Weights = [BoldWeight, int.MinValue, NormalWeight],
        Styles = [FontStyle.Normal, FontStyle.Italic],
    };

    /// <summary>Request with a large UTF-8 family name, including a malformed sequence.</summary>
    private readonly FontFace _long = FontsOptions.Default.AddGoogleFont("Fixture Sans"u8).Faces[0] with
    {
        FamilyBytes = [.. Encoding.UTF8.GetBytes(new string('漢', LongNameLength)), 0x20, 0xc0],
    };

    /// <summary>Culture to restore after the benchmark.</summary>
    private CultureInfo _previous = null!;

    /// <summary>Sets a stable non-default sign for the negative weight case.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _previous = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NegativeSign = "minus";
        CultureInfo.CurrentCulture = culture;
    }

    /// <summary>Restores the worker's culture.</summary>
    [GlobalCleanup]
    public void Cleanup() => CultureInfo.CurrentCulture = _previous;

    /// <summary>Formats the common one-weight URL.</summary>
    /// <returns>The stylesheet URL.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ApiCompatString SingleWeight() => GoogleFontProvider.BuildStylesheetUrl(_single);

    /// <summary>Formats both styles and the sorted weights with a localized sign.</summary>
    /// <returns>The stylesheet URL.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ApiCompatString MultipleStyles() => GoogleFontProvider.BuildStylesheetUrl(_multiple);

    /// <summary>Decodes a long family name and formats its URL.</summary>
    /// <returns>The stylesheet URL.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ApiCompatString LongFamily() => GoogleFontProvider.BuildStylesheetUrl(_long);
}
