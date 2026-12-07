// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Links;

namespace NuStreamDocs.Benchmarks;

/// <summary>Encodes the same edge paths as file and directory URLs, rooted and relative.</summary>
[DebuggerDisplay("Served routes: directory={DirectoryUrls}, leading slash={LeadingSlash}")]
[ShortRunJob]
[MemoryDiagnoser]
public class ServedRouteBenchmarks
{
    /// <summary>Includes empty, malformed UTF-16, mixed separators and oversized paths.</summary>
    private readonly FilePath[] _paths =
    [
        string.Empty, "index.md", "INDEX.MD", ".md", ".", "./", "./index.md", @".\index.md", "x.md",
        @"docs\INDEX.MD", "assets/site.svg", "é/👋.Md", @"A\路径\iNdEx.mD", "x\uD800.md",
        "bad\uDC00/", ".md.md", $"{new string('漢', 170)}/index.md", $"{new string('x', 90)}.md",
        $"{new string('x', 4096)}.Md"
    ];

    /// <summary>Gets or sets whether Markdown becomes a directory URL.</summary>
    [Params(false, true)]
    public bool DirectoryUrls { get; set; }

    /// <summary>Gets or sets whether the URL starts with a slash.</summary>
    [Params(false, true)]
    public bool LeadingSlash { get; set; }

    /// <summary>Encodes one batch and returns its byte count.</summary>
    /// <returns>Total bytes in the generated URLs.</returns>
    [Benchmark]
    public int EncodeEdgePaths()
    {
        var bytes = 0;
        foreach (var path in _paths)
        {
            bytes += ServedUrlBytes.FromPath(path, DirectoryUrls, LeadingSlash).Length;
        }

        return bytes;
    }
}
