// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Search.Pagefind.Logging;

namespace NuStreamDocs.Search.Pagefind;

/// <summary>
/// Injects <c>data-pagefind-ignore</c> on the <c>body</c> tag of HTML files whose site-relative path begins with one of the supplied prefixes,
/// so the Pagefind CLI skips them when it indexes the site.
/// </summary>
public static class PagefindIgnoreInjector
{
    /// <summary>Number of quote delimiters around a quoted attribute value.</summary>
    private const int QuotedValueDelimiters = 2;

    /// <summary>Largest relative path encoded on the stack.</summary>
    private const int StackPathByteLimit = 256;

    /// <summary>Bytes separating an attribute name from its value or the next attribute.</summary>
    private static readonly SearchValues<byte> AttributeNameDelimiters = SearchValues.Create(" \t\r\n\f=/"u8);

    /// <summary>Bytes terminating an unquoted attribute value.</summary>
    private static readonly SearchValues<byte> AttributeWhitespace = SearchValues.Create(" \t\r\n\f"u8);

    /// <summary>Gets the attribute injected on matching body tags.</summary>
    private static ReadOnlySpan<byte> IgnoreAttribute => " data-pagefind-ignore"u8;

    /// <summary>Walks <paramref name="siteRoot"/> and injects the ignore attribute on every matching HTML file.</summary>
    /// <param name="siteRoot">Absolute path to the rendered site.</param>
    /// <param name="excludePrefixes">UTF-8 site-relative path prefixes (e.g. <c>"api/"u8</c>) to mark as ignored.</param>
    /// <param name="logger">Diagnostic logger.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of files modified.</returns>
    public static async Task<int> InjectAsync(
        DirectoryPath siteRoot,
        byte[][] excludePrefixes,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(siteRoot.Value);

        if (excludePrefixes is null || excludePrefixes.Length == 0 || !Directory.Exists(siteRoot.Value))
        {
            return 0;
        }

        var rootLength = NormalizedRootLength(siteRoot);
        var modified = 0;

        foreach (var file in Directory.EnumerateFiles(siteRoot.Value, "*.html", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!RelativePathMatches(file, rootLength, excludePrefixes))
            {
                continue;
            }

            if (await InjectFileAsync(file, cancellationToken).ConfigureAwait(false))
            {
                modified++;
            }
        }

        PagefindIgnoreInjectorLogging.LogInjected(logger, modified);
        return modified;
    }

    /// <summary>Tests whether <paramref name="relativePath"/> (any separator style) begins with any UTF-8 prefix.</summary>
    /// <param name="relativePath">Site-relative path.</param>
    /// <param name="excludePrefixes">Prefix list.</param>
    /// <returns>True on match.</returns>
    internal static bool MatchesPrefix(ReadOnlySpan<char> relativePath, byte[][] excludePrefixes)
    {
        if (excludePrefixes is null || excludePrefixes.Length == 0)
        {
            return false;
        }

        var byteCount = Encoding.UTF8.GetByteCount(relativePath);
        byte[]? rented = null;
        Span<byte> relativeBytes = byteCount <= StackPathByteLimit
            ? stackalloc byte[byteCount]
            : (rented = ArrayPool<byte>.Shared.Rent(byteCount)).AsSpan(0, byteCount);
        try
        {
            _ = Encoding.UTF8.GetBytes(relativePath, relativeBytes);
            relativeBytes.Replace((byte)'\\', (byte)'/');
            for (var i = 0; i < excludePrefixes.Length; i++)
            {
                if (relativeBytes.StartsWith(excludePrefixes[i]))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Returns the rewritten bytes when <paramref name="input"/>'s body tag needs the ignore attribute injected.</summary>
    /// <param name="input">Source HTML bytes.</param>
    /// <param name="output">Rewritten bytes when the method returns true; otherwise the original array.</param>
    /// <returns>True when injection happened.</returns>
    internal static bool TryInject(byte[] input, out byte[] output)
    {
        if (!Utf8HtmlScanner.TryFindBodyTag(input, out var insertAt, out var tagEnd) || HasIgnoreAttribute(input.AsSpan(insertAt, tagEnd - insertAt)))
        {
            output = input;
            return false;
        }

        output = new byte[input.Length + IgnoreAttribute.Length];
        input.AsSpan(0, insertAt).CopyTo(output);
        IgnoreAttribute.CopyTo(output.AsSpan(insertAt));
        input.AsSpan(insertAt).CopyTo(output.AsSpan(insertAt + IgnoreAttribute.Length));
        return true;
    }

    /// <summary>Computes the slice index just past the site root (and its trailing separator).</summary>
    /// <param name="root">Site root path.</param>
    /// <returns>Index into a child path where the site-relative portion begins.</returns>
    internal static int NormalizedRootLength(in DirectoryPath root) =>
        Path.EndsInDirectorySeparator(root.Value) ? root.Value.Length : root.Value.Length + 1;

    /// <summary>Tests whether <paramref name="absolutePath"/>'s site-relative form begins with any prefix.</summary>
    /// <param name="absolutePath">Absolute file path.</param>
    /// <param name="rootLength">Length of the site-root portion (including trailing separator).</param>
    /// <param name="excludePrefixes">Prefix list.</param>
    /// <returns>True on match.</returns>
    internal static bool RelativePathMatches(in FilePath absolutePath, int rootLength, byte[][] excludePrefixes) =>
        absolutePath.Value.Length > rootLength && MatchesPrefix(absolutePath.Value.AsSpan(rootLength), excludePrefixes);

    /// <summary>Reads <paramref name="path"/>, injects the ignore attribute on the first body tag, writes it back.</summary>
    /// <param name="path">Absolute file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when the file was rewritten; false when no body tag was found or the attribute was already present.</returns>
    private static async Task<bool> InjectFileAsync(FilePath path, CancellationToken cancellationToken)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        if (!TryInject(bytes, out var output))
        {
            return false;
        }

        await File.WriteAllBytesAsync(path, output, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Checks whether the body already carries the ignore attribute.</summary>
    /// <param name="attributes">Bytes between the body tag name and the closing bracket.</param>
    /// <returns>True when the marker is an attribute name, not part of a value.</returns>
    private static bool HasIgnoreAttribute(ReadOnlySpan<byte> attributes)
    {
        var cursor = AsciiByteHelpers.SkipWhitespace(attributes, 0);
        while (cursor < attributes.Length)
        {
            var tail = attributes[cursor..];
            var delimiter = tail.IndexOfAny(AttributeNameDelimiters);
            if (delimiter is 0)
            {
                cursor++;
                continue;
            }

            var name = delimiter < 0 ? tail : tail[..delimiter];
            if (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "data-pagefind-ignore"u8))
            {
                return true;
            }

            cursor = AsciiByteHelpers.SkipWhitespace(attributes, cursor + name.Length);
            if (cursor < attributes.Length && attributes[cursor] is (byte)'=')
            {
                cursor = SkipAttributeValue(attributes, cursor + 1);
            }
        }

        return false;
    }

    /// <summary>Skips an attribute value of either quote style or no quotes.</summary>
    /// <param name="attributes">Body tag attributes.</param>
    /// <param name="start">Offset after the equals sign.</param>
    /// <returns>Offset of the next attribute or the end of the tag.</returns>
    private static int SkipAttributeValue(ReadOnlySpan<byte> attributes, int start)
    {
        var cursor = AsciiByteHelpers.SkipWhitespace(attributes, start);
        var value = attributes[cursor..];
        if (value is [(byte)'\'' or (byte)'"', ..])
        {
            var delimiter = value[1..].IndexOf(value[0]);
            return delimiter < 0 ? attributes.Length : cursor + delimiter + QuotedValueDelimiters;
        }

        var end = value.IndexOfAny(AttributeWhitespace);
        return end < 0 ? attributes.Length : AsciiByteHelpers.SkipWhitespace(attributes, cursor + end);
    }
}
