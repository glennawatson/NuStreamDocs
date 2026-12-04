// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;

namespace NuStreamDocs.Common;

/// <summary>
/// Converts a source-relative markdown path (e.g. <c>guide\intro.md</c>) to the UTF-8 URL bytes
/// the build pipeline emits for that page (<c>guide/intro.html</c> in flat-URL mode,
/// <c>guide/intro/</c> in directory-URL mode; <c>index.md</c> collapses to its directory under
/// directory-URL mode). Backslashes always normalize to forward slashes.
/// </summary>
public static class Utf8MarkdownUrl
{
    /// <summary>Length of the source <c>.md</c> extension stripped before composing the URL.</summary>
    private const int MarkdownExtensionLength = 3;

    /// <summary>Gets the UTF-8 bytes of the <c>.html</c> extension appended in flat-URL mode.</summary>
    private static ReadOnlySpan<byte> HtmlExtension => ".html"u8;

    /// <summary>Gets the UTF-8 bytes of the trailing slash appended in directory-URL mode.</summary>
    private static ReadOnlySpan<byte> TrailingSlash => "/"u8;

    /// <summary>Gets the UTF-8 bytes of the self-directory marker (<c>./</c>) emitted when a bare <c>index.md</c> resolves to its containing directory.</summary>
    private static ReadOnlySpan<byte> SelfDirectory => "./"u8;

    /// <summary>Maps a source path to its rendered-page URL; index filenames are case-insensitive in directory-URL mode.</summary>
    /// <param name="relativePath">Source path relative to the docs root.</param>
    /// <param name="useDirectoryUrls">True for directory-URL mode (<c>foo/bar/</c>); false for flat-URL mode (<c>foo/bar.html</c>).</param>
    /// <returns>UTF-8 URL bytes; an empty array when <paramref name="relativePath"/> is empty.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] FromRelativePath(in FilePath relativePath, bool useDirectoryUrls) =>
        FromRelativePath(relativePath, useDirectoryUrls, default);

    /// <summary>Maps a source path to its rendered URL and prepends an optional URL prefix.</summary>
    /// <param name="relativePath">Source path relative to the docs root.</param>
    /// <param name="useDirectoryUrls">True for directory-URL mode; false for flat-URL mode.</param>
    /// <param name="prefix">URL prefix including any needed trailing slash. Empty returns the relative URL.</param>
    /// <returns>UTF-8 URL bytes. A self-directory route contributes no bytes when the prefix is nonempty.</returns>
    public static byte[] FromRelativePath(in FilePath relativePath, bool useDirectoryUrls, ReadOnlySpan<byte> prefix)
    {
        if (relativePath.IsEmpty)
        {
            return prefix.ToArray();
        }

        var span = relativePath.Value.AsSpan();
        var endsWithMd = span.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        if (!endsWithMd)
        {
            return ComposeRoute(span, default, prefix);
        }

        var stem = span[..^MarkdownExtensionLength];
        if (!useDirectoryUrls)
        {
            return ComposeRoute(stem, HtmlExtension, prefix);
        }

        var lastSep = stem.LastIndexOfAny('/', '\\');
        var fileName = lastSep < 0 ? stem : stem[(lastSep + 1)..];
        if (!fileName.Equals("index", StringComparison.OrdinalIgnoreCase))
        {
            return ComposeRoute(stem, TrailingSlash, prefix);
        }

        if (lastSep < 0)
        {
            return prefix.IsEmpty ? SelfDirectory.ToArray() : prefix.ToArray();
        }

        return ComposeRoute(stem[..(lastSep + 1)], default, prefix);
    }

    /// <summary>Composes a forward-slashed URL from a prefix, path and suffix.</summary>
    /// <param name="path">Source path span.</param>
    /// <param name="suffix">UTF-8 suffix bytes (e.g. <c>.html</c> or <c>/</c>); empty for no suffix.</param>
    /// <param name="prefix">UTF-8 URL prefix, or empty for a relative route.</param>
    /// <returns>The complete UTF-8 URL.</returns>
    private static byte[] ComposeRoute(in ReadOnlySpan<char> path, ReadOnlySpan<byte> suffix, ReadOnlySpan<byte> prefix)
    {
        if (!prefix.IsEmpty && suffix.IsEmpty && path is ['.', '/' or '\\'])
        {
            return prefix.ToArray();
        }

        var isAscii = Ascii.IsValid(path);
        var pathByteCount = isAscii ? path.Length : Encoding.UTF8.GetByteCount(path);
        var pathEnd = checked(prefix.Length + pathByteCount);
        var dst = new byte[checked(pathEnd + suffix.Length)];
        prefix.CopyTo(dst);
        var pathBytes = dst.AsSpan(prefix.Length, pathByteCount);
        if (isAscii)
        {
            for (var i = 0; i < path.Length; i++)
            {
                var character = path[i];
                pathBytes[i] = character is '\\' ? (byte)'/' : (byte)character;
            }
        }
        else
        {
            _ = Encoding.UTF8.GetBytes(path, pathBytes);
            pathBytes.Replace((byte)'\\', (byte)'/');
        }

        suffix.CopyTo(dst.AsSpan(pathEnd));
        return dst;
    }
}
