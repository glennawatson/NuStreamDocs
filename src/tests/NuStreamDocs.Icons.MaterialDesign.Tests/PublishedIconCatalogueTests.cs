// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;

namespace NuStreamDocs.Icons.MaterialDesign.Tests;

/// <summary>Checks the bundled catalogue against its published names and SVG paths.</summary>
public sealed class PublishedIconCatalogueTests
{
    /// <summary>SHA-256 over each ordinally sorted name, NUL, its published path, and LF.</summary>
    private const string CatalogueDigest = "EFBE9FEAC1B20D4CA23D6B50E25131F9AE88534593E2050A4C91E23092977A9B";

    /// <summary>Every published name resolves to its original path. Near misses return no path.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task AllPublishedPathsMatch(CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(typeof(PublishedIconCatalogueTests).Assembly.GetManifestResourceStream("PublishedIconNames")!);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var count = 0;
        var longestName = 0;
        while (await reader.ReadLineAsync(cancellationToken) is { } name)
        {
            var key = Encoding.UTF8.GetBytes(name);
            var found = MdiIconBundle.TryGet(key, out var path);
            digest.AppendData(key);
            digest.AppendData("\0"u8);
            digest.AppendData(path);
            digest.AppendData("\n"u8);
            await Assert.That(found).IsTrue().Because(name);

            key[^1] = (byte)'_';
            await Assert.That(IsMiss(key)).IsTrue().Because(name);
            longestName = Math.Max(longestName, key.Length);
            count++;
        }

        await Assert.That(count).IsEqualTo(MdiIconBundle.Count);
        await Assert.That(Convert.ToHexString(digest.GetHashAndReset())).IsEqualTo(CatalogueDigest);
        await Assert.That(RejectsUnknownNamesForEveryPrefix(longestName, cancellationToken)).IsTrue();
    }

    /// <summary>Checks every leading byte against unknown names at each published length.</summary>
    /// <param name="maxLength">Longest published UTF-8 name.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>True when all the names miss without returning path data.</returns>
    private static bool RejectsUnknownNamesForEveryPrefix(int maxLength, CancellationToken cancellationToken)
    {
        var key = new byte[maxLength + 1];
        key.AsSpan().Fill((byte)'_');
        for (var length = 2; length <= key.Length; length++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var first = 0; first <= byte.MaxValue; first++)
            {
                key[0] = (byte)first;
                if (!IsMiss(key.AsSpan(0, length)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Checks both parts of the lookup contract for an unknown name.</summary>
    /// <param name="key">Unregistered UTF-8 name.</param>
    /// <returns>True when the lookup misses and returns no path bytes.</returns>
    private static bool IsMiss(ReadOnlySpan<byte> key) => !MdiIconBundle.TryGet(key, out var path) && path.IsEmpty;
}
