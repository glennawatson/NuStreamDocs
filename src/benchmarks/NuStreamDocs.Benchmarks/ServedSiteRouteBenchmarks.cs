// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Links;

namespace NuStreamDocs.Benchmarks;

/// <summary>Encodes all documentation and asset paths from the real-site benchmark input.</summary>
[DebuggerDisplay("Site paths: {_paths.Length}")]
[ShortRunJob]
[MemoryDiagnoser]
public class ServedSiteRouteBenchmarks
{
    /// <summary>Stable source-relative paths prepared before measurement.</summary>
    private FilePath[] _paths = [];

    /// <summary>Loads the same ordered file set for each run against this checkout.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var root = RxuiCorpusBenchmarks.ResolveDocsRoot();
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.Ordinal);
        _paths = new FilePath[files.Length];
        for (var i = 0; i < files.Length; i++)
        {
            _paths[i] = Path.GetRelativePath(root, files[i]);
        }
    }

    /// <summary>Encodes each path in both URL styles with and without a leading slash.</summary>
    /// <returns>Bytes in the four results for every input.</returns>
    [Benchmark]
    public int EncodeSiteRoutes()
    {
        var bytes = 0;
        foreach (var path in _paths)
        {
            bytes += ServedUrlBytes.FromPath(path, false, false).Length;
            bytes += ServedUrlBytes.FromPath(path, true, false).Length;
            bytes += ServedUrlBytes.FromPath(path, false, true).Length;
            bytes += ServedUrlBytes.FromPath(path, true, true).Length;
        }

        return bytes;
    }
}
