// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Theme.Common;
using NuStreamDocs.Theme.Material;
using NuStreamDocs.Theme.Material3;

namespace NuStreamDocs.Benchmarks;

/// <summary>Reads existing theme resources without the theme's parsed model cache.</summary>
[DebuggerDisplay("Embedded theme asset reads")]
[ShortRunJob]
[MemoryDiagnoser]
public class EmbeddedThemeAssetBenchmarks
{
    /// <summary>Checks that the benchmark paths point to the expected theme assets.</summary>
    /// <exception cref="InvalidDataException">The resources did not contain the expected Markdown and SVG.</exception>
    [GlobalSetup]
    public void VerifyAssets()
    {
        if (ReadTopLevel().AsSpan().IndexOf("# Page not found"u8) < 0 || !ReadNested().AsSpan().StartsWith("<svg "u8))
        {
            throw new InvalidDataException("Embedded theme asset fixtures did not return the expected content.");
        }
    }

    /// <summary>Reads Material's shipped 404 Markdown.</summary>
    /// <returns>The resource bytes.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte[] ReadTopLevel() => EmbeddedAssetLoader.ReadBytes(typeof(MaterialThemePlugin).Assembly, "NuStreamDocs.Theme.Material.", "404.md");

    /// <summary>Reads the bundled Material 3 favicon beneath the nested asset directories.</summary>
    /// <returns>The resource bytes.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte[] ReadNested() => EmbeddedAssetLoader.ReadBytes(typeof(Material3ThemePlugin).Assembly, "NuStreamDocs.Theme.Material3.", "assets/images/favicon.svg");
}
