// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Icons.MaterialDesign;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures building and resolving custom icon lookups, separate from the generated catalogue benchmarks.</summary>
[DebuggerDisplay("CustomMdiLookupBenchmarks: IconCount={IconCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class CustomMdiLookupBenchmarks
{
    /// <summary>Number of icons in a small project set.</summary>
    private const int SmallSet = 16;

    /// <summary>Number of icons in a larger organizational set.</summary>
    private const int LargeSet = 512;

    /// <summary>Number of SVG path variants fixture names map to.</summary>
    private const int PathVariants = 2;

    /// <summary>Reusable destination for wrapped inline SVG.</summary>
    private readonly ArrayBufferWriter<byte> _output = new();

    /// <summary>Identities supplied to the public builder.</summary>
    private byte[][] _names = [];

    /// <summary>Resolver using the custom dictionary and concatenated path data.</summary>
    private MdiIconResolver _resolver = null!;

    /// <summary>Gets or sets the number of icons added to the custom lookup.</summary>
    [Params(SmallSet, LargeSet)]
    public int IconCount { get; set; }

    /// <summary>Prepares the icon identities and verifies hit, miss, and SVG output semantics.</summary>
    /// <exception cref="InvalidDataException">The custom catalogue did not contain and resolve the fixture paths.</exception>
    [GlobalSetup]
    public void Setup()
    {
        _names = new byte[IconCount][];
        for (var i = 0; i < _names.Length; i++)
        {
            _names[i] = Encoding.UTF8.GetBytes(StringCompose.ConcatInt("project-icon-", i));
        }

        var lookup = BuildCustomLookup();
        if (lookup.Count != IconCount || !lookup.TryGet(_names[0], out var path) || !path.SequenceEqual("M4 4H20V20H4Z"u8))
        {
            throw new InvalidDataException("The custom icon lookup did not contain its expected paths.");
        }

        _resolver = new(lookup);
        var length = ResolveCustomIcons();
        if (length <= 0 || !_output.WrittenSpan.EndsWith("<path d=\"M4 12L12 4L20 12L12 20Z\"/></svg>"u8))
        {
            throw new InvalidDataException("The custom resolver did not wrap the expected icon path in SVG.");
        }
    }

    /// <summary>Builds a custom icon catalogue from the project's names and paths.</summary>
    /// <returns>The populated lookup.</returns>
    [Benchmark]
    public MdiIconLookup BuildCustomLookup()
    {
        MdiIconLookupBuilder builder = new();
        for (var i = 0; i < _names.Length; i++)
        {
            _ = builder.Add(_names[i], i % PathVariants == 0 ? "M4 4H20V20H4Z"u8 : "M4 12L12 4L20 12L12 20Z"u8);
        }

        return builder.Build();
    }

    /// <summary>Resolves a requested custom icon and an unmatched icon name.</summary>
    /// <returns>Number of bytes written for the hit, minus one if either result was unexpected.</returns>
    [Benchmark]
    public int ResolveCustomIcons()
    {
        _output.ResetWrittenCount();
        var hit = _resolver.TryResolve(_names[^1], _output);
        var miss = _resolver.TryResolve("project-icon-missing"u8, _output);
        return hit && !miss ? _output.WrittenCount : -1;
    }
}
