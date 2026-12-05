// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.CSharpApiGenerator;
using NuStreamDocs.Common;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures building the assembly resolver index before any API extraction.</summary>
[DebuggerDisplay("Local assembly fallback index: {Inputs} inputs")]
[ShortRunJob]
[MemoryDiagnoser]
public class LocalAssemblyFallbackBenchmarks
{
    /// <summary>Number of file names present in both directories.</summary>
    private const int SharedFiles = 32;

    /// <summary>Number of additional dependencies supplied by the fallback directory.</summary>
    private const int ExtraFiles = 8;

    /// <summary>Root for the source and fallback directories.</summary>
    private DirectoryPath _root;

    /// <summary>Input and fallback paths prepared before measurement.</summary>
    private LocalAssemblySource _source = null!;

    /// <summary>Gets or sets how many explicit inputs share the source directory.</summary>
    [Params(1, 24)]
    public int Inputs { get; set; }

    /// <summary>Creates both directories and their partly overlapping managed assemblies.</summary>
    /// <returns>The asynchronous setup.</returns>
    /// <exception cref="InvalidDataException">The fixture returns a different number of dependencies than expected.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Directory.CreateTempSubdirectory("nstd-local-fallback-").FullName;
        var primary = _root / "inputs";
        var fallback = _root / "fallback";
        _ = Directory.CreateDirectory(primary);
        _ = Directory.CreateDirectory(fallback);

        // Both revisions probe the same package binary, not their own build output.
        var payload = typeof(BenchmarkAttribute).Assembly.Location;
        var paths = new FilePath[Inputs];
        for (var i = 0; i < SharedFiles; i++)
        {
            var name = StringCompose.ConcatInt("Dependency", i, ".dll");
            var path = primary.File(name);
            File.Copy(payload, path);
            File.Copy(payload, fallback.File(name));
            if (i < paths.Length)
            {
                paths[i] = path;
            }
        }

        for (var i = 0; i < ExtraFiles; i++)
        {
            File.Copy(payload, fallback.File(StringCompose.ConcatInt("Extra", i, ".dll")));
        }

        _source = new("bench", paths, [fallback]);
        if (await DiscoverAsync().ConfigureAwait(false) != SharedFiles + ExtraFiles)
        {
            throw new InvalidDataException("The source did not resolve the expected dependencies.");
        }
    }

    /// <summary>Deletes the fixture directories.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Builds a fresh index through the actual assembly source.</summary>
    /// <returns>Number of distinct dependency names.</returns>
    [Benchmark]
    public async ValueTask<int> DiscoverAsync()
    {
        await using var groups = _source.DiscoverAsync(CancellationToken.None).GetAsyncEnumerator();
        _ = await groups.MoveNextAsync().ConfigureAwait(false);
        return groups.Current.FallbackIndex.Count;
    }
}
