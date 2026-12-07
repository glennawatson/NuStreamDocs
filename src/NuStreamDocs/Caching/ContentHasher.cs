// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.IO.Hashing;
using NuStreamDocs.Common;

namespace NuStreamDocs.Caching;

/// <summary>XxHash3-based content hashing helper. Digests are raw 8-byte arrays; persistence layers encode at the boundary.</summary>
public static class ContentHasher
{
    /// <summary>XxHash3 digest size in bytes; matches <c>System.IO.Hashing.XxHash3.HashLengthInBytes</c>.</summary>
    internal const int DigestSize = sizeof(ulong);

    /// <summary>Bounds the working buffer for streamed file hashing.</summary>
    private const int FileBufferSize = 64 * 1024;

    /// <summary>Gets the length in bytes of an xxHash3 digest.</summary>
    public static int HashByteLength => DigestSize;

    /// <summary>Hashes <paramref name="utf8"/> and returns the raw 8-byte digest.</summary>
    /// <param name="utf8">UTF-8 source bytes.</param>
    /// <returns>The 8-byte xxHash3 digest.</returns>
    public static byte[] Hash(ReadOnlySpan<byte> utf8)
    {
        var digest = new byte[HashByteLength];
        Hash(utf8, digest);
        return digest;
    }

    /// <summary>Hashes the contents of a file and returns the raw 8-byte digest.</summary>
    /// <param name="path">Absolute path to the file.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The 8-byte xxHash3 digest.</returns>
    public static async ValueTask<byte[]> HashFileAsync(FilePath path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path.Value);

        await using var stream = File.OpenRead(path.Value);
        XxHash3 hasher = new();

        // 64 KiB read window; bounded so a multi-MB page doesn't spike
        // working set on the worker thread.
        var buffer = ArrayPool<byte>.Shared.Rent(FileBufferSize);
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
            {
                hasher.Append(buffer.AsSpan(0, read));
            }

            var digest = new byte[HashByteLength];
            _ = hasher.GetCurrentHash(digest);
            return digest;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Returns the canonical empty-content digest.</summary>
    /// <returns>The xxHash3 digest of zero-length input — an 8-byte zero-filled array.</returns>
    public static byte[] Empty() => new byte[HashByteLength];

    /// <summary>Writes the raw xxHash3 digest to the destination.</summary>
    /// <param name="utf8">UTF-8 source bytes.</param>
    /// <param name="destination">Buffer with room for an 8-byte digest.</param>
    internal static void Hash(ReadOnlySpan<byte> utf8, Span<byte> destination) => _ = XxHash3.Hash(utf8, destination);
}
