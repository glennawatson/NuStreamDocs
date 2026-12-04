// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Building;

namespace NuStreamDocs.Tests;

/// <summary>Verifies that the page reader uses only the bytes actually read from a file.</summary>
public class BuildPipelineSourceReadTests
{
    /// <summary>Reads the remainder at the correct file offset, even when the destination is larger than the file.</summary>
    /// <param name="oversized">Whether the destination has space past the end of the file.</param>
    /// <param name="cancellationToken">Cancellation for file I/O.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ResumesShortReadWithoutReturningUnusedBytes(bool oversized, CancellationToken cancellationToken)
    {
        const byte UnusedByte = 0xff;
        const int ExtraSpace = 16;
        var path = Path.Join(Path.GetTempPath(), $"nustreamdocs-page-read-{Guid.NewGuid():N}.md");
        byte[] content = [.. "# Actual current source"u8];
        var buffer = new byte[content.Length + (oversized ? ExtraSpace : 0)];
        buffer.AsSpan().Fill(UnusedByte);
        try
        {
            await File.WriteAllBytesAsync(path, content, cancellationToken);
            using var file = File.OpenHandle(path, options: FileOptions.Asynchronous);
            var first = await RandomAccess.ReadAsync(file, buffer.AsMemory(0, 1), 0, cancellationToken);
            var total = await BuildPipelinePageProcessor.CompleteSourceReadAsync(file, buffer, first, cancellationToken);

            await Assert.That(total).IsEqualTo(content.Length);
            await Assert.That(buffer.AsSpan(0, total).SequenceEqual(content)).IsTrue();
            await Assert.That(buffer.AsSpan(total).ContainsAnyExcept(UnusedByte)).IsFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A complete first read is reused, and a read at the end does not restart the file.</summary>
    /// <param name="wasEmpty">Whether the observed first read reached the end immediately.</param>
    /// <param name="cancellationToken">Cancellation for file I/O.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task KeepsConclusiveReadLength(bool wasEmpty, CancellationToken cancellationToken)
    {
        var path = Path.Join(Path.GetTempPath(), $"nustreamdocs-page-read-{Guid.NewGuid():N}.md");
        byte[] data = [.. "page"u8];
        try
        {
            await File.WriteAllBytesAsync(path, data, cancellationToken);
            using var file = File.OpenHandle(path, options: FileOptions.Asynchronous);
            var observedCount = wasEmpty ? 0 : data.Length;

            var length = await BuildPipelinePageProcessor.CompleteSourceReadAsync(file, data, observedCount, cancellationToken);

            await Assert.That(length).IsEqualTo(observedCount);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
