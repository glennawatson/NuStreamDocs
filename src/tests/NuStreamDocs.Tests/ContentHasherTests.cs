// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using CsCheck;
using NuStreamDocs.Caching;

namespace NuStreamDocs.Tests;

/// <summary>Tests for the <see cref="ContentHasher"/>.</summary>
public class ContentHasherTests
{
    /// <summary>Largest generated input, spanning the small and large xxHash3 paths.</summary>
    private const int MaximumInputLength = 4096;

    /// <summary>Both hash overloads produce the existing manifest digest for arbitrary source bytes.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void HashMatchesXxHash3ForGeneratedInputs() =>
        Gen.Byte.Array[0, MaximumInputLength].Sample(static source =>
        {
            Span<byte> buffer = stackalloc byte[ContentHasher.DigestSize];
            ContentHasher.Hash(source, buffer);
            var expected = XxHash3.Hash(source);
            return buffer.SequenceEqual(expected) && ContentHasher.Hash(source).AsSpan().SequenceEqual(expected);
        });

    /// <summary>HashFileAsync computes a hash for a file on disk.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HashFileAsync_computes_hash()
    {
        var directory = Directory.CreateTempSubdirectory();
        var path = Path.Combine(directory.FullName, "content.txt");
        try
        {
            await File.WriteAllTextAsync(path, "content");
            var hash = await ContentHasher.HashFileAsync(path, CancellationToken.None);
            await Assert.That(hash.Length).IsEqualTo(ContentHasher.HashByteLength);

            var hash2 = await ContentHasher.HashFileAsync(path, CancellationToken.None);
            await Assert.That(CryptographicOperations.FixedTimeEquals(hash, hash2)).IsTrue();
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
