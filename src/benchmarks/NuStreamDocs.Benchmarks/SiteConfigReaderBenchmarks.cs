// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Config.MkDocs;
using NuStreamDocs.Config.Zensical;
using NuStreamDocs.Nav;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures MkDocs and Zensical metadata parsing and MkDocs navigation parsing.</summary>
[DebuggerDisplay("SiteConfigReaderBenchmarks: EntryCount={EntryCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class SiteConfigReaderBenchmarks
{
    /// <summary>Reserves space for one generated configuration row.</summary>
    private const int BytesPerEntry = 80;

    /// <summary>MkDocs reader used for YAML metadata.</summary>
    private readonly MkDocsConfigReader _yamlReader = new();

    /// <summary>Zensical reader used for TOML metadata.</summary>
    private readonly ZensicalConfigReader _tomlReader = new();

    /// <summary>Prepared UTF-8 YAML reused by the workloads.</summary>
    private byte[] _yaml = [];

    /// <summary>Prepared UTF-8 TOML reused by the workloads.</summary>
    private byte[] _toml = [];

    /// <summary>Gets or sets the number of nested navigation or extra configuration entries.</summary>
    [Params(1, 64)]
    public int EntryCount { get; set; }

    /// <summary>Gets site metadata and a curated MkDocs navigation section.</summary>
    private static ReadOnlySpan<byte> YamlHeader => """
        site_name: "Café SDK Reference"
        site_url: https://docs.example.test/sdk/
        site_author: Documentation Team
        use_directory_urls: false
        theme:
          name: material
          language: en
        plugins:
          - search
        nav:
          - Home: index.md
          - Guides:

        """u8;

    /// <summary>Gets site metadata and Zensical's extra template variables table.</summary>
    private static ReadOnlySpan<byte> TomlHeader => """
        site_name = "Café SDK Reference"
        site_url = 'https://docs.example.test/sdk/'
        site_author = "Documentation Team"
        use_directory_urls = false # Keep the file names in generated links.
        [theme]
        name = "material"
        language = "en"
        [extra]

        """u8;

    /// <summary>Prepares configurations of the requested size.</summary>
    [GlobalSetup]
    public void Setup()
    {
        ArrayBufferWriter<byte> yaml = new(YamlHeader.Length + (EntryCount * BytesPerEntry));
        ArrayBufferWriter<byte> toml = new(TomlHeader.Length + (EntryCount * BytesPerEntry));
        yaml.Write(YamlHeader);
        toml.Write(TomlHeader);

        for (var entry = 0; entry < EntryCount; entry++)
        {
            yaml.Write("      - Guide "u8);
            Utf8StringWriter.WriteInt32(yaml, entry);
            yaml.Write(": guides/feature-"u8);
            Utf8StringWriter.WriteInt32(yaml, entry);
            yaml.Write(".md\n"u8);

            toml.Write("feature_"u8);
            Utf8StringWriter.WriteInt32(toml, entry);
            toml.Write(" = \"SDK guide\"\n"u8);
        }

        _yaml = [.. yaml.WrittenSpan];
        _toml = [.. toml.WrittenSpan];
    }

    /// <summary>Reads site metadata from in-memory MkDocs YAML.</summary>
    /// <returns>The parsed site metadata.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Benchmark]
    public MkDocsConfig ReadMkDocs() => _yamlReader.Read(_yaml);

    /// <summary>Reads MkDocs YAML metadata from a new in-memory stream.</summary>
    /// <returns>A task that yields the parsed site metadata.</returns>
    [Benchmark]
    public async Task<MkDocsConfig> ReadMkDocsAsync()
    {
        await using MemoryStream input = new(_yaml, false);
        return await _yamlReader.ReadAsync(input, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Converts a curated YAML navigation section into a tree.</summary>
    /// <returns>The curated top-level entries.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Benchmark]
    public NavEntry[] ReadMkDocsNavigation() => MkDocsNavParser.FromYaml(_yaml);

    /// <summary>Reads site metadata from in-memory Zensical TOML.</summary>
    /// <returns>The parsed site metadata.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Benchmark]
    public MkDocsConfig ReadZensical() => _tomlReader.Read(_toml);

    /// <summary>Reads Zensical TOML metadata from a new in-memory stream.</summary>
    /// <returns>A task that yields the parsed site metadata.</returns>
    [Benchmark]
    public async Task<MkDocsConfig> ReadZensicalAsync()
    {
        await using MemoryStream input = new(_toml, false);
        return await _tomlReader.ReadAsync(input, CancellationToken.None).ConfigureAwait(false);
    }
}
