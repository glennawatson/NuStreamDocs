// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tags;

/// <summary>Shared helpers used by the tag plugin and the index writer.</summary>
internal static class TagsCommon
{
    /// <summary>Initial byte-capacity hint for an emitted page.</summary>
    public const int PageInitialCapacity = 2 * 1024;

    /// <summary>Length of the <c>.md</c> source extension stripped before composing slugs / URLs.</summary>
    public const int MarkdownExtensionLength = 3;

    /// <summary>Length of the <c>.html</c> output extension.</summary>
    public const int HtmlExtensionLength = 5;

    /// <summary>OR-mask that maps an ASCII uppercase letter to its lowercase form.</summary>
    private const byte AsciiCaseBit = 0x20;

    /// <summary>Maximum tag length that fits in a stack slug buffer.</summary>
    private const int StackSlugLimit = 256;

    /// <summary>Lowercases <paramref name="tag"/> and replaces non-alphanumeric ASCII runs with single hyphens for use as a filename.</summary>
    /// <param name="tag">UTF-8 tag display bytes.</param>
    /// <param name="indexFile">Landing filename reserved for the all-tags page.</param>
    /// <returns>UTF-8 filesystem-safe slug bytes; <c>"tag"</c> when the input has no slug-safe bytes.</returns>
    internal static byte[] SlugifyTag(ReadOnlySpan<byte> tag, ReadOnlySpan<char> indexFile = default)
    {
        var stack = tag.Length <= StackSlugLimit ? stackalloc byte[tag.Length] : new byte[tag.Length];
        var written = SlugifyInto(tag, stack);
        var slug = written is 0 ? "tag"u8 : stack[..written];

        // Ordinary tag slugs never contain an underscore, so this cannot steal another tag's path.
        return Ascii.EqualsIgnoreCase(slug, Path.GetFileNameWithoutExtension(indexFile))
            ? [(byte)'_', .. slug]
            : slug.ToArray();
    }

    /// <summary>Builds a slug filename from the slug and extension.</summary>
    /// <param name="slug">ASCII slug bytes (alphanumeric / hyphen only).</param>
    /// <param name="extensionWithDot">Extension bytes to append, including the leading dot (e.g. <c>".md"u8</c>, <c>".html"u8</c>); ASCII.</param>
    /// <returns>The slug followed by the extension as a URL-shaped path component (no separators, ASCII-only by construction).</returns>
    internal static UrlPath BuildSlugFileName(ReadOnlySpan<byte> slug, ReadOnlySpan<byte> extensionWithDot)
    {
        var parts = new SlugFileNameParts(slug, extensionWithDot);
        var fileName = string.Create(slug.Length + extensionWithDot.Length, parts, static (dst, src) =>
        {
            var slugBytes = src.Slug;
            var extBytes = src.Extension;
            for (var i = 0; i < slugBytes.Length; i++)
            {
                dst[i] = (char)slugBytes[i];
            }

            for (var i = 0; i < extBytes.Length; i++)
            {
                dst[slugBytes.Length + i] = (char)extBytes[i];
            }
        });
        return UrlPath.FromString(fileName);
    }

    /// <summary>Writes the slug form of <paramref name="tag"/> into <paramref name="dst"/> and returns the count.</summary>
    /// <param name="tag">UTF-8 source bytes.</param>
    /// <param name="dst">Destination span.</param>
    /// <returns>Number of bytes written.</returns>
    private static int SlugifyInto(ReadOnlySpan<byte> tag, in Span<byte> dst)
    {
        var count = 0;
        var pendingHyphen = false;
        for (var i = 0; i < tag.Length; i++)
        {
            var b = tag[i];
            switch (b)
            {
                case >= (byte)'A' and <= (byte)'Z':
                    {
                        count = FlushHyphen(dst, count, pendingHyphen);
                        var lowercaseIndex = count++;
                        dst[lowercaseIndex] = (byte)(b | AsciiCaseBit);
                        pendingHyphen = false;
                        continue;
                    }

                case >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9':
                    {
                        count = FlushHyphen(dst, count, pendingHyphen);
                        var literalIndex = count++;
                        dst[literalIndex] = b;
                        pendingHyphen = false;
                        continue;
                    }

                default:
                    {
                        pendingHyphen = count is not 0;
                        break;
                    }
            }
        }

        return count;
    }

    /// <summary>Appends a queued hyphen when one is pending and the buffer is non-empty.</summary>
    /// <param name="dst">Destination span.</param>
    /// <param name="count">Current count.</param>
    /// <param name="pendingHyphen">Whether a hyphen is queued.</param>
    /// <returns>Updated count.</returns>
    private static int FlushHyphen(in Span<byte> dst, int count, bool pendingHyphen)
    {
        if (!pendingHyphen || count is 0)
        {
            return count;
        }

        dst[count] = (byte)'-';
        return count + 1;
    }

    /// <summary>The ASCII slug and extension that form a generated filename.</summary>
    /// <param name="slug">Normalized tag slug.</param>
    /// <param name="extension">Extension including its dot.</param>
    private readonly ref struct SlugFileNameParts(ReadOnlySpan<byte> slug, ReadOnlySpan<byte> extension)
    {
        /// <summary>Gets the normalized tag slug.</summary>
        public ReadOnlySpan<byte> Slug { get; } = slug;

        /// <summary>Gets the filename extension including its dot.</summary>
        public ReadOnlySpan<byte> Extension { get; } = extension;
    }
}
