// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;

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
        var path = GetRoutePath(relativePath.AsSpan(), useDirectoryUrls, out var suffix);
        if (path.IsEmpty && suffix.IsEmpty)
        {
            return !relativePath.IsEmpty && prefix.IsEmpty ? SelfDirectory.ToArray() : prefix.ToArray();
        }

        return !prefix.IsEmpty && suffix.IsEmpty && path is ['.', '/' or '\\']
            ? prefix.ToArray()
            : ComposeRoute(path, suffix, prefix);
    }

    /// <summary>Maps a source path to a served URL, preserving explicit dot directories. A bare directory-mode index maps to the root.</summary>
    /// <param name="path">Source path relative to the docs root. Empty input returns no bytes.</param>
    /// <param name="useDirectoryUrls">Whether pages are served from directories.</param>
    /// <param name="leadingSlash">Whether the served URL starts with a slash.</param>
    /// <returns>The UTF-8 URL bytes.</returns>
    public static byte[] FromServedPath(in FilePath path, bool useDirectoryUrls, bool leadingSlash)
    {
        if (path.IsEmpty)
        {
            return [];
        }

        var route = GetRoutePath(path.AsSpan(), useDirectoryUrls, out var suffix);
        var prefix = leadingSlash ? TrailingSlash : default;
        return route.IsEmpty && suffix.IsEmpty ? prefix.ToArray() : ComposeRoute(route, suffix, prefix);
    }

    /// <summary>Returns a rooted flat URL with the source path's extension replaced by <c>.html</c>.</summary>
    /// <param name="path">Source-relative path; an empty path maps to the site root.</param>
    /// <returns>The UTF-8 URL.</returns>
    public static byte[] FromPathWithHtmlExtension(in FilePath path)
    {
        var source = path.AsSpan();
        if (source.IsEmpty)
        {
            return TrailingSlash.ToArray();
        }

        // Match Path.ChangeExtension before normalizing separators for the URL.
        var lastMarker = source.LastIndexOfAny('.', Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var stem = lastMarker >= 0 && source[lastMarker] is '.' ? source[..lastMarker] : source;
        return ComposeRoute(stem, HtmlExtension, TrailingSlash);
    }

    /// <summary>Selects the part of the input to encode and the served suffix to append.</summary>
    /// <param name="source">Source-relative path.</param>
    /// <param name="useDirectoryUrls">Whether pages are served from directories.</param>
    /// <param name="suffix">Served suffix, if any.</param>
    /// <returns>The source path without the replaced extension or index filename.</returns>
    private static ReadOnlySpan<char> GetRoutePath(ReadOnlySpan<char> source, bool useDirectoryUrls, out ReadOnlySpan<byte> suffix)
    {
        suffix = default;
        if (!source.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            return source;
        }

        var stem = source[..^MarkdownExtensionLength];
        if (!useDirectoryUrls)
        {
            suffix = HtmlExtension;
            return stem;
        }

        var nameStart = stem.LastIndexOfAny('/', '\\') + 1;
        if (stem[nameStart..].Equals("index", StringComparison.OrdinalIgnoreCase))
        {
            return stem[..nameStart];
        }

        suffix = TrailingSlash;
        return stem;
    }

    /// <summary>Composes a forward-slashed URL from a prefix, path and suffix.</summary>
    /// <param name="path">Source path span.</param>
    /// <param name="suffix">UTF-8 suffix bytes (e.g. <c>.html</c> or <c>/</c>); empty for no suffix.</param>
    /// <param name="prefix">UTF-8 URL prefix, or empty for a relative route.</param>
    /// <returns>The complete UTF-8 URL.</returns>
    private static byte[] ComposeRoute(in ReadOnlySpan<char> path, ReadOnlySpan<byte> suffix, ReadOnlySpan<byte> prefix)
    {
        var isAscii = Ascii.IsValid(path);
        var pathByteCount = isAscii ? path.Length : GetUnicodeByteCount(path);
        var pathEnd = checked(prefix.Length + pathByteCount);
        var dst = new byte[checked(pathEnd + suffix.Length)];
        prefix.CopyTo(dst);
        var pathBytes = dst.AsSpan(prefix.Length, pathByteCount);
        if (isAscii)
        {
            _ = Ascii.FromUtf16(path, pathBytes, out _);
        }
        else
        {
            _ = Utf8.FromUtf16(path, pathBytes, out _, out _);
        }

        pathBytes.Replace((byte)'\\', (byte)'/');
        suffix.CopyTo(dst.AsSpan(pathEnd));
        return dst;
    }

    /// <summary>Counts an unpaired surrogate as one UTF-8 replacement character without allocating an encoder fallback buffer.</summary>
    /// <param name="path">The non-ASCII path to encode.</param>
    /// <returns>The encoded path length.</returns>
    private static int GetUnicodeByteCount(ReadOnlySpan<char> path)
    {
        var length = 0;
        foreach (var rune in path.EnumerateRunes())
        {
            length = checked(length + rune.Utf8SequenceLength);
        }

        return length;
    }
}
