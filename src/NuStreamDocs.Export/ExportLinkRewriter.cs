// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Export;

/// <summary>Rewrites internal cross-page <c>href="..."</c> links inside exported chapters to in-document <c>#nd-page-...</c> anchors.</summary>
internal static class ExportLinkRewriter
{
    /// <summary>Length of the Markdown source extension.</summary>
    private const int MarkdownExtensionLength = 3;

    /// <summary>Largest chapter route resolved on the stack.</summary>
    private const int StackRouteLength = 256;

    /// <summary>Length of <c>/index.html</c> suffix.</summary>
    private const int SlashIndexHtmlLength = 11;

    /// <summary>Gets the double-quoted <c>href="</c> marker scanned in chapter HTML.</summary>
    private static ReadOnlySpan<byte> HrefPrefix => "href=\""u8;

    /// <summary>Builds a lookup dictionary mapping normalized served paths to their <c>nd-page-...</c> section anchor IDs.</summary>
    /// <param name="entries">Sorted export chapters.</param>
    /// <returns>Lookup map from normalized path string to section ID bytes.</returns>
    internal static ExportRouteLookup BuildRouteLookup(ReadOnlySpan<ExportPageEntry> entries)
    {
        ExportRouteLookup map = new();
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var served = Encoding.UTF8.GetString(entry.ServedUrl);
            map.Add(NormalizeHrefKey(served), entry.SectionId);

            var stem = entry.SortKey.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                ? entry.SortKey[..^MarkdownExtensionLength]
                : entry.SortKey;
            map.Add(NormalizeHrefKey($"{stem}.html"), entry.SectionId);
            map.Add(NormalizeHrefKey(stem), entry.SectionId);
        }

        return map;
    }

    /// <summary>Rewrites matching internal <c>href="..."</c> attributes in <paramref name="bodyHtml"/> into <paramref name="output"/>.</summary>
    /// <param name="bodyHtml">Chapter HTML bytes.</param>
    /// <param name="routeLookup">Normalized route-to-anchor lookup.</param>
    /// <param name="output">Destination buffer.</param>
    /// <param name="chapter">Original source path and served URL of the page containing these links.</param>
    internal static void RewriteLinks(
        ReadOnlySpan<byte> bodyHtml,
        ExportRouteLookup routeLookup,
        IBufferWriter<byte> output,
        in ExportPageEntry chapter = default)
    {
        var chapterUrl = chapter.ServedUrl.AsSpan();
        var chapterDirectory = chapterUrl[..(chapterUrl.LastIndexOf((byte)'/') + 1)];
        var sourcePath = chapter.SortKey.AsSpan();
        var sourceDirectory = sourcePath[..(sourcePath.LastIndexOf('/') + 1)];
        var cursor = 0;
        while (cursor < bodyHtml.Length)
        {
            var rel = bodyHtml[cursor..].IndexOf(HrefPrefix);
            if (rel < 0)
            {
                output.Write(bodyHtml[cursor..]);
                break;
            }

            var valStart = cursor + rel + HrefPrefix.Length;
            output.Write(bodyHtml.Slice(cursor, rel + HrefPrefix.Length));

            var quoteRel = bodyHtml[valStart..].IndexOf((byte)'"');
            if (quoteRel < 0)
            {
                output.Write(bodyHtml[valStart..]);
                break;
            }

            var hrefVal = bodyHtml.Slice(valStart, quoteRel);
            if (TryResolveSectionAnchor(hrefVal, chapterDirectory, sourceDirectory, routeLookup, out var anchorBytes))
            {
                output.Write("#"u8);
                output.Write(anchorBytes);
            }
            else
            {
                output.Write(hrefVal);
            }

            output.Write("\""u8);
            cursor = valStart + quoteRel + 1;
        }
    }

    /// <summary>Normalizes a relative or root-relative URL path for dictionary lookup.</summary>
    /// <param name="raw">Raw URL path without fragment.</param>
    /// <returns>Trimmed path key (<c>index</c> for root).</returns>
    private static ReadOnlySpan<char> NormalizeHrefKey(ReadOnlySpan<char> raw)
    {
        var trimmed = raw.Trim().Trim('/');
        if (trimmed.EndsWith("/index.html", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^SlashIndexHtmlLength];
        }
        else if (trimmed.Equals("index.html", StringComparison.OrdinalIgnoreCase) || trimmed.SequenceEqual("."))
        {
            return "index";
        }

        return trimmed.IsEmpty ? "index" : trimmed;
    }

    /// <summary>Attempts to resolve an internal <paramref name="href"/> to a chapter anchor.</summary>
    /// <param name="href">Raw <c>href</c> attribute value.</param>
    /// <param name="chapterDirectory">Site-relative directory of the served chapter.</param>
    /// <param name="sourceDirectory">Site-relative directory of its Markdown source.</param>
    /// <param name="routeLookup">Route lookup map.</param>
    /// <param name="sectionId">Resolved anchor ID bytes.</param>
    /// <returns><c>true</c> when rewritten.</returns>
    private static bool TryResolveSectionAnchor(
        ReadOnlySpan<byte> href,
        ReadOnlySpan<byte> chapterDirectory,
        ReadOnlySpan<char> sourceDirectory,
        ExportRouteLookup routeLookup,
        out byte[] sectionId)
    {
        href = href[Ascii.Trim(href)];
        if (href.IsEmpty || href[0] == (byte)'#' || href.IndexOf((byte)':') >= 0 || href.StartsWith("//"u8))
        {
            sectionId = [];
            return false;
        }

        var hashIdx = href.IndexOf((byte)'#');
        var pathPart = hashIdx < 0 ? href : href[..hashIdx];
        if (pathPart[0] == (byte)'/')
        {
            chapterDirectory = default;
            sourceDirectory = default;
        }

        // Without the Markdown link plugin, the URL still refers to the source file rather than its served location.
        return pathPart.Length >= MarkdownExtensionLength && Ascii.EqualsIgnoreCase(pathPart[^MarkdownExtensionLength..], ".md"u8)
            ? ResolvePath(default, sourceDirectory.Trim('/'), pathPart[..^MarkdownExtensionLength], routeLookup, out sectionId)
            : ResolvePath(chapterDirectory, default, pathPart, routeLookup, out sectionId);
    }

    /// <summary>Looks up a URL path relative to its source or served directory.</summary>
    /// <param name="urlBase">UTF-8 served directory for rendered links.</param>
    /// <param name="sourceBase">Source directory for unconverted Markdown links.</param>
    /// <param name="path">Link path.</param>
    /// <param name="routeLookup">Chapter routes.</param>
    /// <param name="sectionId">Resolved chapter anchor.</param>
    /// <returns>Whether the resolved path identifies one chapter.</returns>
    private static bool ResolvePath(
        ReadOnlySpan<byte> urlBase,
        ReadOnlySpan<char> sourceBase,
        ReadOnlySpan<byte> path,
        ExportRouteLookup routeLookup,
        out byte[] sectionId)
    {
        var capacity = checked(urlBase.Length + sourceBase.Length + path.Length + 1);
        char[]? rented = null;
        Span<char> buffer = capacity <= StackRouteLength ? stackalloc char[capacity] : (rented = ArrayPool<char>.Shared.Rent(capacity));
        try
        {
            sourceBase.CopyTo(buffer);
            var written = AppendSegments(urlBase, buffer, sourceBase.Length);
            written = AppendSegments(path, buffer, written);
            return routeLookup.TryGetValue(NormalizeHrefKey(buffer[..written]), out sectionId);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<char>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Applies slash-separated URL segments to a site-relative path without escaping the site root.</summary>
    /// <param name="source">URL bytes.</param>
    /// <param name="route">Normalized path buffer.</param>
    /// <param name="written">Number of characters in the path prefix.</param>
    /// <returns>New path length in characters.</returns>
    private static int AppendSegments(ReadOnlySpan<byte> source, Span<char> route, int written)
    {
        foreach (var range in source.Split((byte)'/'))
        {
            var segment = source[range];
            if (segment.SequenceEqual(".."u8))
            {
                written = Math.Max(0, route[..written].LastIndexOf('/'));
            }
            else if (!segment.IsEmpty && !segment.SequenceEqual("."u8))
            {
                if (written != 0)
                {
                    route[written] = '/';
                    written++;
                }

                written += Encoding.UTF8.GetChars(segment, route[written..]);
            }
        }

        return written;
    }
}
