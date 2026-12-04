// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Yaml;

/// <summary>Reads a page's front-matter <c>title:</c> by peeking only the first ~1 KiB of the file.</summary>
public static class FrontmatterTitleReader
{
    /// <summary>Returns the front-matter <c>title:</c> bytes for <paramref name="absolutePath"/> when present.</summary>
    /// <param name="absolutePath">Absolute path to a markdown page.</param>
    /// <returns>The UTF-8 title bytes, or <see langword="null"/> when absent or unreadable.</returns>
    public static byte[]? ReadBytes(in FilePath absolutePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(absolutePath.Value);
        Span<byte> buffer = stackalloc byte[YamlByteScanner.FrontmatterPeekBytes];
        var prefix = buffer[..YamlByteScanner.ReadFrontmatterHead(absolutePath, buffer)];
        var scalar = FrontmatterValueExtractor.GetScalar(prefix, "title"u8);
        if (scalar.IsEmpty)
        {
            scalar = FrontmatterValueExtractor.GetScalar(prefix, "Title"u8);
        }

        return scalar.IsEmpty ? null : YamlByteScanner.Unquote(scalar).ToArray();
    }
}
