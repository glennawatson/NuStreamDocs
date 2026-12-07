// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.IO.Hashing;
using System.Runtime.InteropServices;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Checks the exact automatic navigation fingerprint against individual file metadata.</summary>
public class NavFingerprintTests
{
    /// <summary>Enough paths to grow the temporary metadata buffer more than once.</summary>
    private const int PageCount = 80;

    /// <summary>File names representing both source groups and ignored files.</summary>
    private static readonly string[] SourceNames = ["page.md", ".pages", "upper.MD", ".PAGES", "guide.md.bak", "asset.txt", ".md"];

    /// <summary>Generates mixed trees and checks the absolute and caller-relative path forms.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous check.</returns>
    [Test]
    public Task GeneratedTreeMatchesPathAndMetadataModel(CancellationToken cancellationToken)
    {
        const string Seed = "0000007mYRGG";
        const int Samples = 8;
        return Gen.Int[0, SourceNames.Length - 1].Array[PageCount].SampleAsync(
            files => VerifyFingerprintAsync(files, cancellationToken),
            seed: Seed,
            iter: Samples,
            threads: 1);
    }

    /// <summary>Checks cancellation at the fingerprint entry point independently of discovery.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous check.</returns>
    [Test]
    public async Task StopsWhenEnumerationIsCancelled(CancellationToken cancellationToken)
    {
        using var fixture = TempDocsTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "page.md"), "# Page", cancellationToken);
        await Assert.That(() => NavPlugin.ComputeTreeFingerprint(fixture.Root, [], new(true))).Throws<OperationCanceledException>();
    }

    /// <summary>Builds a generated source tree and compares the hash for both root forms.</summary>
    /// <param name="files">Indexes into the candidate file names.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>Whether both hashes agree.</returns>
    private static async Task<bool> VerifyFingerprintAsync(int[] files, CancellationToken cancellationToken)
    {
        using var fixture = TempDocsTree.Create();
        for (var i = 0; i < files.Length; i++)
        {
            var section = i.ToString(CultureInfo.InvariantCulture);
            var directory = Directory.CreateDirectory(Path.Combine(fixture.Root, section, "directory.md")).FullName;
            await File.WriteAllTextAsync(Path.Combine(directory, SourceNames[files[i]]), section, cancellationToken);
        }

        DirectoryPath root = fixture.Root;
        DirectoryPath relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), fixture.Root);
        return NavPlugin.ComputeTreeFingerprint(in root, [], cancellationToken) == ExpectedHash(root, cancellationToken)
            && NavPlugin.ComputeTreeFingerprint(in relative, [], cancellationToken) == ExpectedHash(relative, cancellationToken);
    }

    /// <summary>Hashes matching filenames in two independently sorted groups using individual file stats.</summary>
    /// <param name="root">Path passed to file enumeration.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The expected automatic fingerprint without synthetic entries.</returns>
    private static ulong ExpectedHash(DirectoryPath root, CancellationToken cancellationToken)
    {
        XxHash3 hash = new();
        Span<long> metadata = stackalloc long[3];
        string[] patterns = ["*.md", ".pages"];
        foreach (var pattern in patterns)
        {
            var files = Directory.GetFiles(root, pattern, SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var path in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FileInfo info = new(path);
                metadata[0] = path.Length;
                metadata[1] = info.LastWriteTimeUtc.Ticks;
                metadata[2] = info.Length;
                hash.Append(MemoryMarshal.AsBytes(metadata));
                hash.Append(MemoryMarshal.AsBytes(path.AsSpan()));
            }
        }

        return hash.GetCurrentHashAsUInt64();
    }
}
