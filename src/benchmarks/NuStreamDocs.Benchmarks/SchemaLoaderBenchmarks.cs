// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.ContentLoader;
using NuStreamDocs.ContentLoader.Schemas;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the public schema loaders generating Markdown from JSON Schema, AsyncAPI YAML, and GraphQL SDL.</summary>
[DebuggerDisplay("SchemaLoaderBenchmarks: EntryCount={EntryCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class SchemaLoaderBenchmarks
{
    /// <summary>Entry count for a small schema.</summary>
    private const int SmallSchema = 8;

    /// <summary>Entry count for a larger schema.</summary>
    private const int LargeSchema = 128;

    /// <summary>Estimated input bytes per generated entry.</summary>
    private const int EntryCapacity = 100;

    /// <summary>In-memory loaders do not resolve paths relative to a source folder.</summary>
    private readonly ContentLoaderContext _context = new(default);

    /// <summary>Loader configured for the JSON fixture.</summary>
    private JsonSchemaContentLoader _json = null!;

    /// <summary>Loader configured for the AsyncAPI fixture.</summary>
    private AsyncApiContentLoader _events = null!;

    /// <summary>Loader configured for the GraphQL fixture.</summary>
    private GraphQlSchemaContentLoader _graph = null!;

    /// <summary>Gets or sets the number of properties, channels, or types.</summary>
    [Params(SmallSchema, LargeSchema)]
    public int EntryCount { get; set; }

    /// <summary>Constructs valid documents and verifies that the loaders render the last generated entry.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">A generated reference does not include the final entry.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        StringBuilder json = new(EntryCount * EntryCapacity);
        StringBuilder yaml = new(EntryCount * EntryCapacity);
        StringBuilder graph = new(EntryCount * EntryCapacity);
        _ = json.Append("{\"title\":\"Widget Settings\",\"type\":\"object\",\"properties\":{");
        _ = yaml.Append("asyncapi: 2.6.0\ninfo:\n  title: Widget Events\n  version: 1.0.0\nchannels:\n");
        _ = graph.Append("type Query {\n  widget(id: ID!): Widget0\n}\n");
        for (var i = 0; i < EntryCount; i++)
        {
            if (i is not 0)
            {
                _ = json.Append(',');
            }

            _ = json.Append("\"option").Append(i).Append("\":{\"type\":\"string\",\"description\":\"Widget configuration\"}");
            _ = yaml.Append("  widgets/changed-").Append(i).Append(":\n    publish:\n      message: {}\n");
            _ = graph.Append("type Widget").Append(i).Append(" {\n  id: ID!\n  name: String\n}\n");
        }

        _ = json.Append("}}");
        _json = new(Encode(json), "settings", "reference/schemas");
        _events = new(Encode(yaml), "events", "reference/asyncapi");
        _graph = new(Encode(graph), "Widget Graph", "reference/graphql");
        var last = EntryCount - 1;
        Verify(await JsonSchema().ConfigureAwait(false), StringCompose.ConcatInt("option", last));
        Verify(await AsyncApiYaml().ConfigureAwait(false), StringCompose.ConcatInt("widgets/changed-", last));
        Verify(await GraphQl().ConfigureAwait(false), StringCompose.ConcatInt("Widget", last));
    }

    /// <summary>Builds a Markdown property reference from JSON Schema.</summary>
    /// <returns>Generated reference pages.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask<SyntheticPage[]> JsonSchema() => _json.LoadAsync(_context, CancellationToken.None);

    /// <summary>Converts AsyncAPI YAML and builds a channel reference.</summary>
    /// <returns>Generated reference pages.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask<SyntheticPage[]> AsyncApiYaml() => _events.LoadAsync(_context, CancellationToken.None);

    /// <summary>Parses SDL and builds a Markdown type reference.</summary>
    /// <returns>Generated reference pages.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask<SyntheticPage[]> GraphQl() => _graph.LoadAsync(_context, CancellationToken.None);

    /// <summary>Encodes a generated input once outside the measured operations.</summary>
    /// <param name="source">Generated input text.</param>
    /// <returns>UTF-8 source bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[] Encode(StringBuilder source) => Encoding.UTF8.GetBytes(source.ToString());

    /// <summary>Checks that the generated reference includes its last entry.</summary>
    /// <param name="pages">Generated Markdown pages.</param>
    /// <param name="entry">Last entry that must be documented.</param>
    /// <exception cref="InvalidDataException">The reference did not include the expected entry.</exception>
    private static void Verify(SyntheticPage[] pages, string entry)
    {
        if (pages is not [var page] || page.MarkdownBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(entry)) < 0)
        {
            throw new InvalidDataException($"The schema reference did not include '{entry}'.");
        }
    }
}
