// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using CsCheck;
using NuStreamDocs.Caching;

namespace NuStreamDocs.Tests;

/// <summary>Parameterized tests for BuildManifest.LoadAsync's parse-rejection branches.</summary>
public class BuildManifestParseTests
{
    /// <summary>Schema version used by the manifest writer.</summary>
    private const int CurrentSchema = 2;

    /// <summary>Valid Entry Count used by the test cases.</summary>
    private const int ValidEntryCount = 2;

    /// <summary>Parameterized cases covering every shape that must yield an empty manifest.</summary>
    /// <param name="json">On-disk manifest contents.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("{}")]
    [Arguments("{\"schema\":\"bad\",\"build\":\"x\",\"entries\":[]}")]
    [Arguments("{\"schema\":99,\"build\":\"x\",\"entries\":[]}")]
    [Arguments("{\"schema\":2,\"entries\":\"not an array\"}")]
    [Arguments("{\"schema\":2,\"build\":\"x\",\"entries\":[{}]}")]
    [Arguments("{\"schema\":2,\"build\":\"x\",\"entries\":[{\"path\":\"a\"}]}")]
    [Arguments("{\"schema\":2,\"build\":\"x\",\"entries\":[{\"hash\":\"a\"}]}")]
    [Arguments("{\"schema\":2,\"build\":\"x\",\"entries\":[{\"path\":null,\"hash\":\"x\",\"len\":0}]}")]
    [Arguments("{\"schema\":2,\"build\":\"x\",\"entries\":[\"not an object\"]}")]
    public async Task RejectedShapesReturnEmpty(string json)
    {
        using ScratchDir temp = new();
        var path = Path.Combine(temp.Root, BuildManifest.FileName);
        await File.WriteAllTextAsync(path, json);
        var manifest = await BuildManifest.LoadAsync(temp.Root, CancellationToken.None);
        await Assert.That(manifest.Count).IsEqualTo(0);
    }

    /// <summary>A malformed cache document triggers a rebuild rather than breaking it.</summary>
    /// <param name="json">Invalid manifest document.</param>
    /// <param name="cancellationToken">Cancellation for fixture I/O.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("[]")]
    [Arguments("null")]
    [Arguments("{\"schema\":2147483648,\"build\":\"YWJj\",\"entries\":[]}")]
    [Arguments("{\"schema\":2.5,\"build\":\"YWJj\",\"entries\":[]}")]
    [Arguments("{\"schema\":2,\"build\":\"not base64\",\"entries\":[]}")]
    [Arguments("{\"schema\":2,\"build\":\"\",\"entries\":[]}")]
    [Arguments("{\"schema\":2,\"build\":20,\"entries\":[]}")]
    [Arguments("{\"schema\":2,\"build\":\"YWJj\"}")]
    [Arguments("{\"schema\":2,\"build\":\"YWJj\",\"entries\":false}")]
    [Arguments("{\"schema\":2,\"build\":\"YWJj\",\"entries\":[{\"path\":\"page.md\",\"hash\":\"AQID\",\"len\":1}]} true")]
    public async Task MalformedDocumentIsDiscarded(string json, CancellationToken cancellationToken)
    {
        using ScratchDir temp = new();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, BuildManifest.FileName), json, cancellationToken);

        var manifest = await BuildManifest.LoadAsync(temp.Root, cancellationToken);

        await Assert.That(manifest.Count).IsEqualTo(0);
    }

    /// <summary>An invalid entry does not make another entry or a recorded output path unusable.</summary>
    /// <param name="badEntry">One invalid entry object.</param>
    /// <param name="cancellationToken">Cancellation for fixture I/O.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("{\"path\":12,\"hash\":\"AQID\",\"len\":1}")]
    [Arguments("{\"path\":\"bad.md\",\"hash\":12,\"len\":1}")]
    [Arguments("{\"path\":\"bad.md\",\"hash\":\"not base64\",\"len\":1}")]
    [Arguments("{\"path\":\"bad.md\",\"hash\":\"AQID\",\"len\":\"unknown\"}")]
    [Arguments("{\"path\":\"bad.md\",\"hash\":\"AQID\",\"len\":9223372036854775808}")]
    [Arguments("{\"path\":\"bad.md\",\"hash\":\"AQID\",\"len\":-1}")]
    [Arguments("{\"path\":\"\",\"hash\":\"AQID\",\"len\":1}")]
    public async Task MalformedEntryDoesNotInvalidateGoodEntries(string badEntry, CancellationToken cancellationToken)
    {
        using ScratchDir temp = new();
        var json = $$"""
            {"schema":2,"build":"YWJj","entries":[{{badEntry}},{"path":"ok.md","hash":"AQID","len":1}],"outputs":[false,"","ok.html"]}
            """;
        await File.WriteAllTextAsync(Path.Combine(temp.Root, BuildManifest.FileName), json, cancellationToken);

        var manifest = await BuildManifest.LoadAsync(temp.Root, cancellationToken);

        await Assert.That(manifest.Count).IsEqualTo(1);
        await Assert.That(manifest.TryGet("ok.md", out var valid)).IsTrue();
        await Assert.That(valid.OutputLengthBytes).IsEqualTo(1);
        var outputs = manifest.GetOutputPaths();
        await Assert.That(outputs.Length).IsEqualTo(1);
        await Assert.That(outputs[0].Value).IsEqualTo("ok.html");
    }

    /// <summary>A valid manifest with mixed good/bad entries keeps only the good ones.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SkipsBadEntriesKeepsGood()
    {
        using ScratchDir temp = new();
        var path = Path.Combine(temp.Root, BuildManifest.FileName);

        // The "build" fingerprint and per-entry "hash" fields are both base64-encoded byte arrays.
        // "YWJj" decodes to "abc"; "AQIDBAUGBwg=" decodes to {1,2,3,4,5,6,7,8}.
        const string Json = "{\"schema\":2,\"build\":\"YWJj\",\"entries\":["
                            + "{\"path\":\"good.md\",\"hash\":\"AQIDBAUGBwg=\",\"len\":1},"
                            + "{\"path\":\"missing-hash.md\",\"len\":2},"
                            + "\"not an object\","
                            + "{\"path\":\"second-good.md\",\"hash\":\"CQoLDA0ODxA=\",\"len\":3}]}";
        await File.WriteAllTextAsync(path, Json);
        var manifest = await BuildManifest.LoadAsync(temp.Root, CancellationToken.None);
        await Assert.That(manifest.Count).IsEqualTo(ValidEntryCount);
        await Assert.That(manifest.TryGet("good.md", out _)).IsTrue();
        await Assert.That(manifest.TryGet("second-good.md", out _)).IsTrue();
    }

    /// <summary>Generated duplicate entries keep the most recent bytes for each path.</summary>
    /// <param name="cancellationToken">Cancellation for generating and parsing the document.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void LastValidEntryWins(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[1, 24], Gen.Int[1, 5], Gen.Bool).Sample(
            sample => KeepsLastEntries(sample.Item1, sample.Item2, sample.Item3, cancellationToken),
            iter: 256);

    /// <summary>Creates a manifest with duplicate paths and verifies the final entry for each path.</summary>
    /// <param name="paths">Distinct paths in each revision.</param>
    /// <param name="revisions">Times each path occurs in the input.</param>
    /// <param name="includeMalformed">Whether to follow each good entry with an invalid one.</param>
    /// <param name="cancellationToken">Cancellation for writing and reading the document.</param>
    /// <returns>True when all paths have their last valid output lengths and content hashes.</returns>
    private static bool KeepsLastEntries(int paths, int revisions, bool includeMalformed, CancellationToken cancellationToken)
    {
        ArrayBufferWriter<byte> json = new();
        using (Utf8JsonWriter writer = new(json))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema"u8, CurrentSchema);
            writer.WriteBase64String("build"u8, "a"u8);
            writer.WriteStartArray("entries"u8);
            Span<byte> hash = stackalloc byte[2];
            for (var revision = 0; revision < revisions; revision++)
            {
                for (var page = 0; page < paths; page++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    hash[0] = (byte)revision;
                    hash[1] = (byte)page;
                    writer.WriteStartObject();
                    writer.WriteString("path"u8, $"guide/édition-{page}.md");
                    writer.WriteBase64String("hash"u8, hash);
                    writer.WriteNumber("len"u8, (revision * paths) + page);
                    writer.WriteEndObject();

                    if (includeMalformed)
                    {
                        writer.WriteRawValue("{\"path\":false,\"hash\":\"YWJj\",\"len\":0}"u8);
                    }
                }
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        var read = BuildManifest.Parse(json.WrittenMemory, cancellationToken);
        if (read.Count != paths)
        {
            return false;
        }

        var lastRevision = revisions - 1;
        Span<byte> expectedHash = [(byte)lastRevision, 0];
        for (var page = 0; page < paths; page++)
        {
            expectedHash[1] = (byte)page;
            if (!read.TryGet($"guide/édition-{page}.md", out var entry)
                || entry.OutputLengthBytes != (lastRevision * paths) + page
                || !CryptographicOperations.FixedTimeEquals(entry.ContentHash, expectedHash))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-bm2-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path of the scratch directory.</summary>
        public string Root { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // already gone
            }
        }
    }
}
