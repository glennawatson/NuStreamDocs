// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace NuStreamDocs.Versions.Tests;

/// <summary>Branch-coverage tests for VersionsManifest read/write/upsert paths.</summary>
public class VersionsManifestBranchTests
{
    /// <summary>Read returns empty when the parent directory has no versions.json.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadMissingFile()
    {
        using ScratchDir temp = new();
        await Assert.That(VersionsManifest.Read(temp.Root).Length).IsEqualTo(0);
    }

    /// <summary>ReadFromUtf8 returns empty when the JSON isn't an array.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReadFromUtf8NonArray()
    {
        byte[] bytes = [.. "{\"x\":1}"u8];
        await Assert.That(VersionsManifest.ReadFromUtf8(bytes).Length).IsEqualTo(0);
    }

    /// <summary>Returns no versions when the array does not begin with a version entry.</summary>
    /// <param name="json">An empty array or an array starting with a non-object.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("[]")]
    [Arguments("[null, {\"version\":\"1.0\"}]")]
    public async Task ReadFromUtf8_NoLeadingEntry_ReturnsEmpty(string json) =>
        await Assert.That(VersionsManifest.ReadFromUtf8(Encoding.UTF8.GetBytes(json))).IsEmpty();

    /// <summary>Rejects a truncated manifest instead of returning partially read entries.</summary>
    /// <param name="json">Incomplete JSON.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("[")]
    [Arguments("[{\"version\":\"1.0\"")]
    [Arguments("[{\"version\":\"1.0\"}")]
    public async Task ReadFromUtf8_IncompleteJson_Throws(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        await Assert.That(() => VersionsManifest.ReadFromUtf8(bytes)).Throws<JsonException>();
    }

    /// <summary>Normalizes null version and title fields to empty strings.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReadFromUtf8_NullFields_UsesEmptyStrings()
    {
        var entries = VersionsManifest.ReadFromUtf8("""[{"version":null,"title":null}]"""u8);

        await Assert.That(entries).HasSingleItem();
        await Assert.That(entries[0].Version).IsEmpty();
        await Assert.That(entries[0].Title).IsEmpty();
    }

    /// <summary>Keeps reading the version entry after an empty nested alias list.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReadFromUtf8_EmptyNestedAliasList_ContinuesReadingEntry()
    {
        var entries = VersionsManifest.ReadFromUtf8("""[{"aliases":[[]],"version":"1.0","title":"Stable"}]"""u8);

        await Assert.That(entries).HasSingleItem();
        await Assert.That(entries[0].Version).IsEqualTo("1.0");
        await Assert.That(entries[0].Title).IsEqualTo("Stable");
        await Assert.That(entries[0].Aliases).IsEmpty();
    }

    /// <summary>Write + Read round-trip preserves entries.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RoundTrip()
    {
        using ScratchDir temp = new();
        VersionEntry[] entries = [new("1.0", "Stable", [[.. "latest"u8]]), new("2.0", "Next", [])];
        VersionsManifest.Write(temp.Root, entries);
        var roundTripped = VersionsManifest.Read(temp.Root);
        await Assert.That(roundTripped.Length).IsEqualTo(entries.Length);
        await Assert.That(roundTripped[0].Version).IsEqualTo("1.0");
        await Assert.That(roundTripped[0].Aliases.Length).IsEqualTo(1);
        await Assert.That(roundTripped[1].Version).IsEqualTo("2.0");
    }

    /// <summary>Upsert appends a new version when not already present.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UpsertAppendsNew()
    {
        VersionEntry[] existing = [new("1.0", "A", [])];
        var merged = VersionsManifest.Upsert(existing, new("2.0", "B", []));
        await Assert.That(merged.Length).IsEqualTo(existing.Length + 1);
        await Assert.That(merged[1].Version).IsEqualTo("2.0");
    }

    /// <summary>Upsert replaces in place when version matches.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UpsertReplaces()
    {
        VersionEntry[] existing = [new("1.0", "Old", []), new("2.0", "Untouched", [])];
        var merged = VersionsManifest.Upsert(existing, new("1.0", "New", [[.. "latest"u8]]));
        await Assert.That(merged.Length).IsEqualTo(existing.Length);
        await Assert.That(merged[0].Title).IsEqualTo("New");
        await Assert.That(merged[1].Title).IsEqualTo("Untouched");
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-vm-{Guid.NewGuid():N}");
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
