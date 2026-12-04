// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Icons.Material;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures Material icon family selection and page-head emission without fetching stylesheets.</summary>
[DebuggerDisplay("MaterialIconStylesheetBenchmarks: {_head.WrittenCount} bytes last emitted")]
[ShortRunJob]
[MemoryDiagnoser]
public class MaterialIconStylesheetBenchmarks
{
    /// <summary>Reusable sink for the rendered link elements.</summary>
    private readonly ArrayBufferWriter<byte> _head = new();

    /// <summary>Configured plugin for each supported icon family in enum order.</summary>
    private readonly MaterialIconsPlugin[] _styles =
    [
        new(MaterialIconsOptions.Default with { Style = MaterialIconStyle.Classic }),
        new(),
        new(MaterialIconsOptions.Default with { Style = MaterialIconStyle.SymbolsRounded }),
        new(MaterialIconsOptions.Default with { Style = MaterialIconStyle.SymbolsSharp })
    ];

    /// <summary>Configured plugin for sites that supply their own stylesheet.</summary>
    private readonly MaterialIconsPlugin _local = new(MaterialIconsOptions.Default with { StylesheetUrlOverride = [.. "/assets/icons/material.css"u8] });

    /// <summary>Configured plugin for sites that use remote CSS without preconnect.</summary>
    private readonly MaterialIconsPlugin _noPreconnect = new(MaterialIconsOptions.Default with { Preconnect = false });

    /// <summary>Checks the generated link for each family and both preconnect opt-out paths.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _ = WriteSelectedFamily(MaterialIconStyle.Classic);
        VerifyHead("/icon?family=Material+Icons\">\n"u8, true);
        _ = WriteSelectedFamily(MaterialIconStyle.SymbolsOutlined);
        VerifyHead("/css2?family=Material+Symbols+Outlined\">\n"u8, true);
        _ = WriteSelectedFamily(MaterialIconStyle.SymbolsRounded);
        VerifyHead("/css2?family=Material+Symbols+Rounded\">\n"u8, true);
        _ = WriteSelectedFamily(MaterialIconStyle.SymbolsSharp);
        VerifyHead("/css2?family=Material+Symbols+Sharp\">\n"u8, true);
        _ = WriteLocalOverride();
        VerifyHead("/assets/icons/material.css\">\n"u8, false);
        _ = WriteWithoutPreconnect();
        VerifyHead("/css2?family=Material+Symbols+Outlined\">\n"u8, false);
    }

    /// <summary>Writes the selected Material icon family's remote stylesheet with preconnect links.</summary>
    /// <param name="style">Configured icon family.</param>
    /// <returns>Number of link bytes emitted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Benchmark]
    [Arguments(MaterialIconStyle.Classic)]
    [Arguments(MaterialIconStyle.SymbolsOutlined)]
    [Arguments(MaterialIconStyle.SymbolsRounded)]
    [Arguments(MaterialIconStyle.SymbolsSharp)]
    public int WriteSelectedFamily(MaterialIconStyle style) => Write(_styles[(int)style]);

    /// <summary>Writes a site-local stylesheet link without remote preconnect hints.</summary>
    /// <returns>Number of link bytes emitted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Benchmark]
    public int WriteLocalOverride() => Write(_local);

    /// <summary>Writes a remote stylesheet link with preconnect explicitly disabled.</summary>
    /// <returns>Number of link bytes emitted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Benchmark]
    public int WriteWithoutPreconnect() => Write(_noPreconnect);

    /// <summary>Emits links for a single page into a reusable buffer.</summary>
    /// <param name="plugin">Plugin configured for the page.</param>
    /// <returns>Number of link bytes emitted.</returns>
    private int Write(MaterialIconsPlugin plugin)
    {
        _head.ResetWrittenCount();
        plugin.WriteHeadExtra(_head);
        return _head.WrittenCount;
    }

    /// <summary>Checks the configured stylesheet and whether both asset hosts receive preconnect hints.</summary>
    /// <param name="expectedSuffix">Expected end of the stylesheet link.</param>
    /// <param name="preconnect">Whether the head should contain hints for both hosts.</param>
    /// <exception cref="InvalidDataException">The generated head did not match the fixture configuration.</exception>
    private void VerifyHead(ReadOnlySpan<byte> expectedSuffix, bool preconnect)
    {
        var output = _head.WrittenSpan;
        if (!output.EndsWith(expectedSuffix) || output.IndexOf("<link rel=\"stylesheet\""u8) < 0
            || preconnect != (output.IndexOf("rel=\"preconnect\" href=\"https://fonts.googleapis.com\""u8) >= 0)
            || preconnect != (output.IndexOf("rel=\"preconnect\" href=\"https://fonts.gstatic.com\" crossorigin"u8) >= 0))
        {
            throw new InvalidDataException("The Material icon stylesheet or preconnect links did not match the fixture configuration.");
        }
    }
}
