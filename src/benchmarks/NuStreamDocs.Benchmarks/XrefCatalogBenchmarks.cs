// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Autorefs;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Xrefs;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures importing an external xref catalog and exporting a site's registry.</summary>
[DebuggerDisplay("XrefCatalogBenchmarks: ReferenceCount={ReferenceCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class XrefCatalogBenchmarks
{
    /// <summary>Number of references in a small API catalog.</summary>
    private const int SmallCatalog = 32;

    /// <summary>Number of references in a larger API catalog.</summary>
    private const int LargeCatalog = 512;

    /// <summary>Frequency of entries with JSON escapes in the UID.</summary>
    private const int EscapedEntryInterval = 4;

    /// <summary>Site working directory and catalog fixture.</summary>
    private DirectoryPath _root;

    /// <summary>Options used by the consuming site.</summary>
    private XrefsOptions _importOptions = XrefsOptions.Default;

    /// <summary>Options for a catalog with no base URL.</summary>
    private XrefsOptions _importWithoutBaseOptions = XrefsOptions.Default;

    /// <summary>Configure context for the catalog import.</summary>
    private BuildConfigureContext _configure;

    /// <summary>Plugin that exports a populated registry on every invocation.</summary>
    private XrefsPlugin _export = null!;

    /// <summary>Finalize context for the site export.</summary>
    private BuildFinalizeContext _finalize;

    /// <summary>Gets or sets the number of references in the fixture.</summary>
    [Params(SmallCatalog, LargeCatalog)]
    public int ReferenceCount { get; set; }

    /// <summary>Creates and verifies an external xref map and prepares the export registry.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidDataException">The fixture did not import or export the expected references.</exception>
    [GlobalSetup]
    public async Task SetupAsync()
    {
        _root = Directory.CreateTempSubdirectory("nstd-xref-catalog-").FullName;
        var input = _root.File("external-xrefs.json");
        var relativeInput = _root.File("relative-xrefs.json");
        await WriteCatalogAsync(input, ReferenceCount, includeBaseUrl: true).ConfigureAwait(false);
        await WriteCatalogAsync(relativeInput, ReferenceCount, includeBaseUrl: false).ConfigureAwait(false);
        _importOptions = XrefsOptions.Default with { Imports = [new(input)] };
        _importWithoutBaseOptions = XrefsOptions.Default with { Imports = [new(relativeInput)] };
        _configure = new(_root, _root, [], new());
        var registry = await ImportCatalog().ConfigureAwait(false);
        if (!registry.TryResolve("Example.Type0"u8, out var href)
            || !href.AsSpan().SequenceEqual("https://reference.example.test/api/type-0.html"u8))
        {
            throw new InvalidDataException("The xref catalog did not import a reference with its base URL.");
        }

        var relativeRegistry = await ImportCatalogWithoutBase().ConfigureAwait(false);
        if (!relativeRegistry.TryResolve("Example.Type0"u8, out var relativeHref)
            || !relativeHref.AsSpan().SequenceEqual("type-0.html"u8))
        {
            throw new InvalidDataException("The xref catalog did not preserve a relative reference without a base URL.");
        }

        _export = new(registry);
        _finalize = new(_root, [_export]);
        await ExportCatalog().ConfigureAwait(false);
        var output = await _root.File(XrefsOptions.Default.OutputFileName.Value).ReadAllBytesAsync(CancellationToken.None).ConfigureAwait(false);
        using var map = JsonDocument.Parse(output);
        if (map.RootElement.GetProperty("references").GetArrayLength() != ReferenceCount)
        {
            throw new InvalidDataException("The exported xref catalog has an unexpected reference count.");
        }
    }

    /// <summary>Removes the temporary xref map and build output.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => _root.DeleteRecursive(true);

    /// <summary>Imports a local xref map into a fresh site registry.</summary>
    /// <returns>The populated registry.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<AutorefsRegistry> ImportCatalog() => ImportAsync(_importOptions, _configure);

    /// <summary>Imports a local xref map whose hrefs do not need to be joined to a base URL.</summary>
    /// <returns>The populated registry.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<AutorefsRegistry> ImportCatalogWithoutBase() => ImportAsync(_importWithoutBaseOptions, _configure);

    /// <summary>Writes an xref map from the populated registry.</summary>
    /// <returns>A task representing the export.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask ExportCatalog() => _export.FinalizeAsync(_finalize, CancellationToken.None);

    /// <summary>Imports a local xref map into a fresh registry.</summary>
    /// <param name="options">Catalog source.</param>
    /// <param name="context">Configuration context.</param>
    /// <returns>The populated registry.</returns>
    private static async Task<AutorefsRegistry> ImportAsync(XrefsOptions options, BuildConfigureContext context)
    {
        XrefsPlugin importer = new(new(), options);
        await importer.ConfigureAsync(context, CancellationToken.None).ConfigureAwait(false);
        return importer.Registry;
    }

    /// <summary>Writes a catalog fixture with escaped and plain IDs.</summary>
    /// <param name="path">Catalog destination.</param>
    /// <param name="referenceCount">Number of references.</param>
    /// <param name="includeBaseUrl">Whether to include a base URL.</param>
    /// <returns>The asynchronous write.</returns>
    private static async Task WriteCatalogAsync(FilePath path, int referenceCount, bool includeBaseUrl)
    {
        await using var stream = path.Create();
        await using Utf8JsonWriter writer = new(stream);
        writer.WriteStartObject();
        if (includeBaseUrl)
        {
            writer.WriteString("baseUrl"u8, "https://reference.example.test/api/"u8);
        }

        writer.WriteStartArray("references"u8);
        for (var i = 0; i < referenceCount; i++)
        {
            writer.WriteStartObject();
            var prefix = i % EscapedEntryInterval == 0 ? "Example.Type" : "Example.CaféType";
            writer.WriteString("uid", StringCompose.ConcatInt(prefix, i));
            writer.WriteString("href", StringCompose.ConcatInt("type-", i, ".html"));
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
