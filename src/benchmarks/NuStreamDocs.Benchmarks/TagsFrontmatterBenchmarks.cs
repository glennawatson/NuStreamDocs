// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Tags;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures UTF-8 tag parsing apart from file discovery and page synthesis.</summary>
[DebuggerDisplay("Tags per frontmatter list: {TagCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class TagsFrontmatterBenchmarks
{
    /// <summary>Inline frontmatter prepared before measurement.</summary>
    private byte[] _inline = [];

    /// <summary>Block frontmatter prepared before measurement.</summary>
    private byte[] _block = [];

    /// <summary>Gets or sets the number of tags in each source document.</summary>
    [Params(0, 1, 4, 64, 1100, 2600)]
    public int TagCount { get; set; }

    /// <summary>Builds both forms with alternating plain and quoted values.</summary>
    [GlobalSetup]
    public void Setup()
    {
        var values = new string[TagCount];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = (i & 1) == 0 ? StringCompose.ConcatInt("tag-", i, string.Empty) : StringCompose.ConcatInt("'café, topic ", i, "'");
        }

        _inline = Encoding.UTF8.GetBytes($"---\ntags: [{string.Join(", ", values)}]\n---\nbody");
        var block = new StringBuilder("---\ntags:\n");
        foreach (var value in values)
        {
            _ = block.Append("  - ").Append(value).Append('\n');
        }

        _block = Encoding.UTF8.GetBytes(block.Append("---\nbody").ToString());
    }

    /// <summary>Parses a bracketed inline list.</summary>
    /// <returns>Owned arrays containing the tags.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte[][] Inline() => TagsFrontmatterReader.Read(_inline, out _);

    /// <summary>Parses a block list.</summary>
    /// <returns>Owned arrays containing the tags.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte[][] Block() => TagsFrontmatterReader.Read(_block, out _);
}
