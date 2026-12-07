// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Security.Cryptography;
using NuStreamDocs.Caching;

namespace NuStreamDocs.Tests;

/// <summary>Branch-coverage tests for BuildManifest.</summary>
public class BuildManifestBranchTests
{
    /// <summary>First Output Length used by the test cases.</summary>
    private const int FirstOutputLength = 10;

    /// <summary>Second Output Length used by the test cases.</summary>
    private const int SecondOutputLength = 20;

    /// <summary>Expected Entry Count used by the test cases.</summary>
    private const int ExpectedEntryCount = 2;

    /// <summary>Round Trip Output Length used by the test cases.</summary>
    private const int RoundTripOutputLength = 99;

    /// <summary>An omitted output root is rejected before the manifest can be read or written.</summary>
    /// <param name="cancellationToken">Cancellation for manifest I/O.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyOutputRootCannotBeReadOrWritten(CancellationToken cancellationToken)
    {
        var manifest = BuildManifest.Empty();

        await Assert.That(() => BuildManifest.LoadAsync(default, cancellationToken).AsTask()).Throws<ArgumentException>();
        await Assert.That(() => manifest.SaveAsync(default, cancellationToken)).Throws<ArgumentException>();
    }

    /// <summary>LoadAsync returns Empty when no manifest file exists.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LoadAsyncMissingFile()
    {
        using ScratchDir temp = new();
        var manifest = await BuildManifest.LoadAsync(temp.Root, CancellationToken.None);
        await Assert.That(manifest.Count).IsEqualTo(0);
    }

    /// <summary>LoadAsync returns Empty for a corrupt manifest file.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LoadAsyncCorruptFile()
    {
        using ScratchDir temp = new();
        var path = Path.Combine(temp.Root, BuildManifest.FileName);
        await File.WriteAllTextAsync(path, "{not json");
        var manifest = await BuildManifest.LoadAsync(temp.Root, CancellationToken.None);
        await Assert.That(manifest.Count).IsEqualTo(0);
    }

    /// <summary>Replacing from a queue keeps the last duplicate without consuming the caller's entries.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReplaceFromQueue()
    {
        var manifest = BuildManifest.Empty();
        ConcurrentQueue<ManifestEntry> queue = new();
        byte[] firstHash = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] secondHash = [9, 10, 11, 12, 13, 14, 15, 16];
        queue.Enqueue(new("a.md", firstHash, FirstOutputLength));
        queue.Enqueue(new("b.md", secondHash, SecondOutputLength));
        queue.Enqueue(new("a.md", secondHash, SecondOutputLength));
        var queueLength = queue.Count;
        manifest.Replace(queue);
        await Assert.That(queue.Count).IsEqualTo(queueLength);
        queue.Clear();
        await Assert.That(manifest.Count).IsEqualTo(ExpectedEntryCount);
        await Assert.That(manifest.TryGet("a.md", out var entry)).IsTrue();
        await Assert.That(CryptographicOperations.FixedTimeEquals(entry.ContentHash, secondHash)).IsTrue();
        await Assert.That(entry.OutputLengthBytes).IsEqualTo(SecondOutputLength);
        manifest.Replace(queue);
        await Assert.That(manifest.Count).IsEqualTo(0);
    }

    /// <summary>An empty replacement array removes every previously indexed page.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyArrayClearsPreviousEntries()
    {
        var manifest = BuildManifest.Empty();
        manifest.Replace([new("a.md", [1], FirstOutputLength)]);
        ManifestEntry[] empty = [];
        manifest.Replace(empty);
        await Assert.That(manifest.Count).IsEqualTo(0);
        await Assert.That(manifest.TryGet("a.md", out _)).IsFalse();
    }

    /// <summary>TryGet returns false for unknown paths.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TryGetMiss()
    {
        var manifest = BuildManifest.Empty();
        await Assert.That(manifest.TryGet("missing.md", out _)).IsFalse();
    }

    /// <summary>SaveAsync + LoadAsync round-trip preserves entries.</summary>
    /// <param name="cancellationToken">Cancellation for manifest I/O.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SaveLoadRoundTrip(CancellationToken cancellationToken)
    {
        using ScratchDir temp = new();
        var manifest = BuildManifest.Empty([.. "test-build"u8]);
        byte[] hash = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04];
        manifest.Replace([new("p.md", hash, RoundTripOutputLength)]);
        RecordingDiagnosticLogger logger = new();
        await manifest.SaveAsync(temp.Root, cancellationToken, logger);
        var loaded = await BuildManifest.LoadAsync(temp.Root, cancellationToken, logger);
        await Assert.That(logger.Messages[0]).StartsWith("Saved build manifest to ");
        await Assert.That(logger.Messages[1]).EndsWith("(1 entry/entries)");
        await Assert.That(loaded.Count).IsEqualTo(1);
        await Assert.That(loaded.TryGet("p.md", out var entry)).IsTrue();
        await Assert.That(CryptographicOperations.FixedTimeEquals(entry.ContentHash, hash)).IsTrue();
        await Assert.That(entry.OutputLengthBytes).IsEqualTo(RoundTripOutputLength);
    }

    /// <summary>A build fingerprint mismatch forces a cold-cache manifest.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LoadAsyncRejectsDifferentBuildFingerprint()
    {
        using ScratchDir temp = new();
        var manifest = BuildManifest.Empty([.. "build-a"u8]);
        byte[] hash = [1, 2, 3, 4];
        manifest.Replace([new("p.md", hash, FirstOutputLength)]);
        await manifest.SaveAsync(temp.Root, CancellationToken.None);

        var loaded = await BuildManifest.LoadAsync(temp.Root, [.. "build-b"u8], CancellationToken.None);
        await Assert.That(loaded.Count).IsEqualTo(0);
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class ScratchDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchDir"/> class.</summary>
        public ScratchDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-bm-{Guid.NewGuid():N}");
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
