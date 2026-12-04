// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using CsCheck;

namespace NuStreamDocs.Xrefs.Tests;

/// <summary>Checks the decoded xref map, shared lookup, and emitted reference catalog.</summary>
public class XrefsPluginModelTests
{
    /// <summary>Relative hrefs join the chosen base at a single separator and export in UID order.</summary>
    /// <param name="cancellationToken">Cancellation for generated local maps, imports, and output reads.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task LocalCatalog_GeneratedEntries_UsesOverrideAndExportsSortedReferences(CancellationToken cancellationToken)
    {
        const int Samples = 96;
        const int MaxWordSize = 16;
        const int ExpectedReferences = 2;
        var words = Gen.String[Gen.Char['a', 'z'], 1, MaxWordSize];
        var bases = Gen.OneOf(string.Empty, "https://embedded.example.test/docs", "https://embedded.example.test/docs/");
        var overrides = Gen.OneOf(string.Empty, "https://override.example.test/reference", "https://override.example.test/reference/");
        await Gen.Select(words, bases, overrides, Gen.Bool).SampleAsync(
            async (word, embedded, urlOverride, leadingSlash) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var temp = TempDir.Create();
                var inputPath = Path.Combine(temp.Root, "external.json");
                var lastUid = $"Zéta.{word}";
                var firstUid = $"Alpha.\"{word}\"";
                var relativeUrl = $"guide/{word}.html?mode=a&mode=b#section";
                var sourceHref = leadingSlash ? $"/{relativeUrl}" : relativeUrl;
                var json = $$"""
                    {"baseUrl":"{{embedded}}","references":[
                    {"href":"{{sourceHref}}","name":{"extra":[null]},"uid":"{{JsonEncodedText.Encode(lastUid)}}"},
                    {"uid":"MissingHref"},
                    {"uid":"{{JsonEncodedText.Encode(firstUid)}}","href":"{{sourceHref}}"}]}
                    """;
                await File.WriteAllTextAsync(inputPath, json, cancellationToken);
                var plugin = new XrefsPlugin(new(), XrefsOptions.Default with { Imports = [new XrefImport(inputPath, urlOverride)] });
                await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()), cancellationToken);

                var effectiveBase = urlOverride.Length == 0 ? embedded : urlOverride;
                var expected = effectiveBase.Length == 0 ? sourceHref : $"{effectiveBase.TrimEnd('/')}/{relativeUrl}";
                await Assert.That(plugin.Registry.Count).IsEqualTo(ExpectedReferences);
                await Assert.That(plugin.Registry.TryResolve(Encoding.UTF8.GetBytes(lastUid), out var url)).IsTrue();
                await Assert.That(Encoding.UTF8.GetString(url)).IsEqualTo(expected);
                await plugin.FinalizeAsync(new(temp.Root, []), cancellationToken);

                var output = await File.ReadAllBytesAsync(Path.Combine(temp.Root, XrefsOptions.Default.OutputFileName), cancellationToken);
                using var exported = JsonDocument.Parse(output);
                var references = exported.RootElement.GetProperty("references");
                await Assert.That(references.GetArrayLength()).IsEqualTo(ExpectedReferences);
                await Assert.That(references[0].GetProperty("uid").GetString()).IsEqualTo(firstUid);
                await Assert.That(references[1].GetProperty("uid").GetString()).IsEqualTo(lastUid);
                await Assert.That(references[0].GetProperty("href").GetString()).IsEqualTo(expected);
                await Assert.That(references[1].GetProperty("href").GetString()).IsEqualTo(expected);
            },
            iter: Samples);
    }

    /// <summary>Large generated imports update duplicate UIDs without losing unrelated site anchors.</summary>
    /// <param name="cancellationToken">Cancellation for writing and importing each generated catalog.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task LocalCatalog_LargeBatch_UpdatesDuplicatesAndPreservesSiteAnchors(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MinLargeCatalog = 65;
        const int MaxLargeCatalog = 160;
        await Gen.Select(Gen.Int[MinLargeCatalog, MaxLargeCatalog], Gen.Bool).SampleAsync(
            async (referenceCount, presized) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var temp = TempDir.Create();
                var path = Path.Combine(temp.Root, "external.json");
                await using (var stream = File.Create(path))
                await using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WriteStartArray("references");
                    for (var i = 0; i < referenceCount; i++)
                    {
                        WriteReference(writer, $"api-{i}", $"/guide/{i}");
                    }

                    WriteReference(writer, "api-0", "/latest/");
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                    await writer.FlushAsync(cancellationToken);
                }

                var registry = presized ? new Autorefs.AutorefsRegistry(referenceCount + 1) : new();
                var localUrl = "/local/"u8.ToArray();
                registry.Register("local"u8, localUrl, default);
                var plugin = new XrefsPlugin(registry, XrefsOptions.Default with { Imports = [new(path)] });
                await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()), cancellationToken);

                await Assert.That(plugin.Registry).IsSameReferenceAs(registry);
                await Assert.That(registry.Count).IsEqualTo(referenceCount + 1);
                await Assert.That(registry.TryResolve("local"u8, out var local)).IsTrue();
                await Assert.That(local).IsSameReferenceAs(localUrl);
                await Assert.That(registry.TryResolve("api-0"u8, out var updated)).IsTrue();
                await Assert.That(updated.AsSpan().SequenceEqual("/latest/"u8)).IsTrue();
                for (var i = 1; i < referenceCount; i++)
                {
                    await Assert.That(registry.TryResolve(Encoding.UTF8.GetBytes($"api-{i}"), out var destination)).IsTrue();
                    await Assert.That(Encoding.UTF8.GetString(destination)).IsEqualTo($"/guide/{i}");
                }
            },
            iter: Samples);
    }

    /// <summary>Writes one reference fixture without using reflection-based serialization.</summary>
    /// <param name="writer">Catalog writer.</param>
    /// <param name="identifier">Reference ID.</param>
    /// <param name="destination">Reference URL.</param>
    private static void WriteReference(Utf8JsonWriter writer, string identifier, string destination)
    {
        writer.WriteStartObject();
        writer.WriteString("uid"u8, identifier);
        writer.WriteString("href"u8, destination);
        writer.WriteEndObject();
    }
}
