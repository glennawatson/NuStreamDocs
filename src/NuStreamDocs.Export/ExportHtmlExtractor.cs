// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Export;

/// <summary>Extracts chapter content, plain-text title, and deterministic section IDs from rendered HTML pages.</summary>
internal static class ExportHtmlExtractor
{
    /// <summary>Length of the <c>.md</c> file extension.</summary>
    private const int MarkdownExtensionLength = 3;

    /// <summary>Largest source path normalized in a single pass on the stack.</summary>
    private const int StackPathLength = 1024;

    /// <summary>ASCII bit that lowercases letters and leaves decimal digits unchanged.</summary>
    private const int AsciiCaseBit = 0x20;

    /// <summary>Largest heading stripped of nested markup on the stack.</summary>
    private const int StackHeadingLength = 256;

    /// <summary>Gets the UTF-8 pilcrow sequence (<c>U+00B6</c>) appended by permalink renderers.</summary>
    private static ReadOnlySpan<byte> Utf8Pilcrow => [0xC2, 0xB6];

    /// <summary>Extracts an <see cref="ExportPageEntry"/> from a rendered page.</summary>
    /// <param name="relativePath">Relative Markdown source path.</param>
    /// <param name="servedUrl">Served URL bytes owned by the chapter.</param>
    /// <param name="html">Rendered page HTML bytes.</param>
    /// <returns>Harvested page entry.</returns>
    internal static ExportPageEntry Extract(string relativePath, byte[] servedUrl, ReadOnlySpan<byte> html)
    {
        var normalizedKey = relativePath.Replace('\\', '/');
        var sectionId = BuildSectionId(normalizedKey);
        var bodySlice = ExtractElementInner(html, "<article"u8, "</article>"u8);
        if (bodySlice.IsEmpty)
        {
            bodySlice = ExtractElementInner(html, "<body"u8, "</body>"u8);
        }

        if (bodySlice.IsEmpty)
        {
            bodySlice = html;
        }

        var title = ExtractHeadingText(bodySlice);
        if (title.Length == 0)
        {
            title = ExtractHeadingText(ExtractElementInner(html, "<title"u8, "</title>"u8));
        }

        if (title.Length == 0)
        {
            title = Encoding.UTF8.GetBytes(normalizedKey);
        }

        return new(normalizedKey, servedUrl, sectionId, title, bodySlice.Trim(" \t\r\n"u8).ToArray());
    }

    /// <summary>Builds a lowercase ASCII anchor ID (<c>nd-page-...</c>) from <paramref name="relativePath"/>.</summary>
    /// <param name="relativePath">Forward-slashed relative path.</param>
    /// <returns>UTF-8 anchor ID bytes.</returns>
    internal static byte[] BuildSectionId(string relativePath)
    {
        var stem = relativePath.AsSpan();
        if (stem.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            stem = stem[..^MarkdownExtensionLength];
        }

        var prefix = "nd-page-"u8;
        if (stem.Length <= StackPathLength)
        {
            Span<byte> scratch = stackalloc byte[stem.Length];
            var length = WriteSectionSlug(stem, scratch);
            return Utf8Concat.Concat(prefix, length == 0 ? "root"u8 : scratch[..length]);
        }

        var slugLength = SectionSlugLength(stem);
        if (slugLength == 0)
        {
            return "nd-page-root"u8.ToArray();
        }

        var result = new byte[prefix.Length + slugLength];
        prefix.CopyTo(result);
        _ = WriteSectionSlug(stem, result.AsSpan(prefix.Length));
        return result;
    }

    /// <summary>Counts ASCII letters, digits and the separators between words in a long path.</summary>
    /// <param name="stem">Source path without the Markdown extension.</param>
    /// <returns>Normalized length.</returns>
    private static int SectionSlugLength(ReadOnlySpan<char> stem)
    {
        var length = 0;
        var inWord = false;
        foreach (var ch in stem)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                if (!inWord && length != 0)
                {
                    length++;
                }

                length++;
                inWord = true;
            }
            else
            {
                inWord = false;
            }
        }

        return length;
    }

    /// <summary>Writes lowercase ASCII words separated by one dash.</summary>
    /// <param name="stem">Source path without the Markdown extension.</param>
    /// <param name="destination">Output storage large enough for the normalized slug.</param>
    /// <returns>Normalized length.</returns>
    private static int WriteSectionSlug(ReadOnlySpan<char> stem, Span<byte> destination)
    {
        var written = 0;
        var separated = false;
        foreach (var ch in stem)
        {
            if (!char.IsAsciiLetterOrDigit(ch))
            {
                separated = written != 0;
                continue;
            }

            if (separated)
            {
                destination[written] = (byte)'-';
                written++;
                separated = false;
            }

            destination[written] = (byte)(ch | AsciiCaseBit);
            written++;
        }

        return written;
    }

    /// <summary>Extracts the inner slice between an opening tag prefix (such as <c>&lt;article</c>) and <paramref name="closeTag"/>.</summary>
    /// <param name="html">Source HTML bytes.</param>
    /// <param name="openPrefix">Opening tag prefix without <c>&gt;</c>.</param>
    /// <param name="closeTag">Closing tag bytes.</param>
    /// <returns>Inner HTML slice, or empty when absent.</returns>
    private static ReadOnlySpan<byte> ExtractElementInner(
        ReadOnlySpan<byte> html,
        ReadOnlySpan<byte> openPrefix,
        ReadOnlySpan<byte> closeTag)
    {
        var openIdx = html.IndexOf(openPrefix);
        if (openIdx < 0)
        {
            return default;
        }

        var afterPrefix = openIdx + openPrefix.Length;
        if (afterPrefix < html.Length && AsciiByteHelpers.IsAsciiLetter(html[afterPrefix]))
        {
            return default;
        }

        var closeAngleOffset = Utf8HtmlScanner.FindClosingAngle(html[afterPrefix..]);
        if (closeAngleOffset < 0)
        {
            return default;
        }

        var innerStart = afterPrefix + closeAngleOffset + 1;
        var closeRel = html[innerStart..].LastIndexOf(closeTag);
        return closeRel < 0 ? default : html.Slice(innerStart, closeRel);
    }

    /// <summary>Extracts stripped text from the first <c>&lt;h1&gt;</c> element (or directly from <paramref name="fragment"/> when plain text).</summary>
    /// <param name="fragment">HTML fragment.</param>
    /// <returns>Trimmed UTF-8 plain text.</returns>
    private static byte[] ExtractHeadingText(ReadOnlySpan<byte> fragment)
    {
        if (fragment.IsEmpty)
        {
            return [];
        }

        var h1Inner = ExtractElementInner(fragment, "<h1"u8, "</h1>"u8);
        var source = ResolveTextSource(fragment, h1Inner);
        if (source.IsEmpty)
        {
            return [];
        }

        if (source.IndexOfAny((byte)'<', (byte)'>') < 0)
        {
            return CopyHeadingText(source);
        }

        byte[]? rented = null;
        Span<byte> plain = source.Length <= StackHeadingLength
            ? stackalloc byte[source.Length]
            : (rented = ArrayPool<byte>.Shared.Rent(source.Length));
        try
        {
            var written = 0;
            var inTag = false;
            foreach (var b in source)
            {
                if (b is (byte)'<' or (byte)'>')
                {
                    inTag = b == (byte)'<';
                }
                else if (!inTag)
                {
                    plain[written] = b;
                    written++;
                }
            }

            return CopyHeadingText(plain[..written]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Copies the visible title without edge whitespace or a trailing permalink marker.</summary>
    /// <param name="plain">Heading text with no markup.</param>
    /// <returns>Owned UTF-8 title.</returns>
    private static byte[] CopyHeadingText(ReadOnlySpan<byte> plain)
    {
        var cleaned = plain.Trim(" \t\r\n"u8);
        if (cleaned.EndsWith(Utf8Pilcrow))
        {
            cleaned = cleaned[..^Utf8Pilcrow.Length].TrimEnd(" \t"u8);
        }

        return cleaned.ToArray();
    }

    /// <summary>Chooses <paramref name="h1Inner"/> when present, otherwise plain untagged <paramref name="fragment"/>.</summary>
    /// <param name="fragment">Candidate fragment.</param>
    /// <param name="h1Inner">Extracted <c>&lt;h1&gt;</c> inner slice.</param>
    /// <returns>Selected slice.</returns>
    private static ReadOnlySpan<byte> ResolveTextSource(ReadOnlySpan<byte> fragment, ReadOnlySpan<byte> h1Inner)
    {
        if (!h1Inner.IsEmpty)
        {
            return h1Inner;
        }

        return fragment.IndexOf((byte)'<') < 0 ? fragment : default;
    }
}
