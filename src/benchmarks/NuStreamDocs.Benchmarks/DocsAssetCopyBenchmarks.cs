// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Building;
using NuStreamDocs.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures copying static documentation assets with and without configured path rules.</summary>
[System.Diagnostics.DebuggerDisplay("DocsAssetCopyBenchmarks: Files={Files}")]
[ShortRunJob]
[MemoryDiagnoser]
public class DocsAssetCopyBenchmarks
{
    /// <summary>Number of source files for a small documentation site.</summary>
    private const int SmallFileCount = 128;

    /// <summary>Number of source files for a site with a larger asset tree.</summary>
    private const int LargeFileCount = 1024;

    /// <summary>Number of fixture categories: two asset classes, dotfiles and Markdown.</summary>
    private const int CategoryCount = 4;

    /// <summary>Fixture category for hidden directories that should not be copied.</summary>
    private const int HiddenCategory = 2;

    /// <summary>Filter that keeps assets in the icons directory.</summary>
    private readonly PathFilter _iconsOnly = new(["icons/**"], []);

    /// <summary>Scratch root for the input and output.</summary>
    private DirectoryPath _root;

    /// <summary>Directory holding source files.</summary>
    private DirectoryPath _input;

    /// <summary>Directory receiving copied assets.</summary>
    private DirectoryPath _output;

    /// <summary>Gets or sets the number of source files, including files that should not be copied.</summary>
    [Params(SmallFileCount, LargeFileCount)]
    public int Files { get; set; }

    /// <summary>Creates the input tree before iterations run.</summary>
    [GlobalSetup]
    public void GlobalSetup()
    {
        _root = Path.Combine(Path.GetTempPath(), $"nustreamdocs-asset-bench-{Guid.NewGuid():N}");
        _input = _root / "source";
        _output = _root / "output";

        for (var i = 0; i < Files; i++)
        {
            var category = i % CategoryCount;
            var directory = category switch
            {
                0 => _input / "icons",
                1 => _input / "images",
                HiddenCategory => _input / ".hidden",
                _ => _input / "guides"
            };

            _ = Directory.CreateDirectory(directory);
            var extension = category is CategoryCount - 1 ? ".md" : ".png";
            var filename = StringCompose.Concat(i.ToString("D4", CultureInfo.InvariantCulture), extension);
            File.WriteAllBytes(directory.File(filename), "asset bytes"u8);
        }
    }

    /// <summary>Removes the input and output directories.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [GlobalCleanup]
    public void GlobalCleanup() => Directory.Delete(_root, true);

    /// <summary>Copies every eligible file without invoking the glob matcher.</summary>
    /// <returns>Number of copied assets.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark(Baseline = true)]
    public int WithoutFilter() => DocsAssetCopier.Copy(_input, _output, PathFilter.Empty);

    /// <summary>Copies assets that match an include rule.</summary>
    /// <returns>Number of copied assets.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int WithFilter() => DocsAssetCopier.Copy(_input, _output, _iconsOnly);
}
