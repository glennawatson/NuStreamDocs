// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Blog.Common;
using NuStreamDocs.Common;

namespace NuStreamDocs.Feed;

/// <summary>Renders RSS 2.0 and Atom 1.0 documents from a list of <see cref="BlogPost"/>s as UTF-8 bytes.</summary>
public static class FeedWriter
{
    /// <summary>RFC 1123 date format used in RSS pubDate and lastBuildDate.</summary>
    private const char RssDateFormat = 'R';

    /// <summary>Round-trip date format used in Atom updated elements.</summary>
    private const char AtomDateFormat = 'O';

    /// <summary>Maximum UTF-8 length of a date in either feed format.</summary>
    private const int DateCapacity = 33;

    /// <summary>Length of the <c>.md</c> extension stripped when computing the served URL.</summary>
    private const int MarkdownExtensionLength = 3;

    /// <summary>Initial sink capacity.</summary>
    private const int InitialCapacity = 8 * 1024;

    /// <summary>Initial space for the URL reused between feed items.</summary>
    private const int InitialUrlCapacity = 128;

    /// <summary>Gets the XML element name used for feed and post titles.</summary>
    private static ReadOnlySpan<byte> TitleElement => "title"u8;

    /// <summary>Renders an RSS 2.0 document.</summary>
    /// <param name="options">Feed options.</param>
    /// <param name="posts">Posts to include.</param>
    /// <param name="generatedUtc">Generation timestamp written into the feed metadata.</param>
    /// <returns>UTF-8 XML.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] WriteRss(FeedOptions options, BlogPost[] posts, in DateTimeOffset generatedUtc) =>
        WriteRss(options, posts, in generatedUtc, false);

    /// <summary>Renders an Atom 1.0 document.</summary>
    /// <param name="options">Feed options.</param>
    /// <param name="posts">Posts to include.</param>
    /// <param name="generatedUtc">Generation timestamp.</param>
    /// <returns>UTF-8 XML.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] WriteAtom(FeedOptions options, BlogPost[] posts, in DateTimeOffset generatedUtc) =>
        WriteAtom(options, posts, in generatedUtc, false);

    /// <summary>Renders RSS 2.0 with links matching the site's route format.</summary>
    /// <param name="options">Feed options.</param>
    /// <param name="posts">Posts to include.</param>
    /// <param name="generatedUtc">Generation timestamp.</param>
    /// <param name="useDirectoryUrls">Whether published posts use trailing-slash URLs.</param>
    /// <returns>UTF-8 XML.</returns>
    internal static byte[] WriteRss(FeedOptions options, BlogPost[] posts, in DateTimeOffset generatedUtc, bool useDirectoryUrls)
    {
        using var rental = PageBuilderPool.Rent(InitialCapacity);
        var sink = rental.Writer;
        sink.Write("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"u8);
        sink.Write("<rss version=\"2.0\">\n  <channel>\n"u8);

        WriteElement(sink, "    "u8, TitleElement, options.Title);
        WriteElement(sink, "    "u8, "link"u8, options.SiteUrl);
        WriteElement(sink, "    "u8, "description"u8, options.Description);
        WriteDateElement(sink, "    "u8, "lastBuildDate"u8, in generatedUtc, RssDateFormat);

        var siteUrlBytes = TrimTrailingSlash(options.SiteUrl);
        var limit = ResolveLimit(options, posts.Length);
        using var linkRental = PageBuilderPool.Rent(InitialUrlCapacity);
        for (var i = 0; i < limit; i++)
        {
            WriteRssItem(sink, siteUrlBytes, posts[i], linkRental.Writer, useDirectoryUrls);
        }

        sink.Write("  </channel>\n</rss>"u8);
        return sink.WrittenSpan.ToArray();
    }

    /// <summary>Renders Atom 1.0 with links matching the site's route format.</summary>
    /// <param name="options">Feed options.</param>
    /// <param name="posts">Posts to include.</param>
    /// <param name="generatedUtc">Generation timestamp.</param>
    /// <param name="useDirectoryUrls">Whether published posts use trailing-slash URLs.</param>
    /// <returns>UTF-8 XML.</returns>
    internal static byte[] WriteAtom(FeedOptions options, BlogPost[] posts, in DateTimeOffset generatedUtc, bool useDirectoryUrls)
    {
        using var rental = PageBuilderPool.Rent(InitialCapacity);
        var sink = rental.Writer;
        sink.Write("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"u8);
        sink.Write("<feed xmlns=\"http://www.w3.org/2005/Atom\">\n"u8);

        var siteUrlBytes = options.SiteUrl;
        WriteElement(sink, "  "u8, "id"u8, siteUrlBytes);
        WriteElement(sink, "  "u8, TitleElement, options.Title);
        WriteElement(sink, "  "u8, "subtitle"u8, options.Description);
        WriteDateElement(sink, "  "u8, "updated"u8, in generatedUtc, AtomDateFormat);

        sink.Write("  <link href=\""u8);
        XmlEntityEscaper.WriteEscaped(sink, siteUrlBytes, XmlEntityEscaper.Mode.HtmlAttribute);
        sink.Write("\" />\n"u8);

        var trimmedSiteUrl = TrimTrailingSlash(options.SiteUrl);
        var limit = ResolveLimit(options, posts.Length);
        using var linkRental = PageBuilderPool.Rent(InitialUrlCapacity);
        for (var i = 0; i < limit; i++)
        {
            WriteAtomEntry(sink, trimmedSiteUrl, posts[i], linkRental.Writer, useDirectoryUrls);
        }

        sink.Write("</feed>"u8);
        return sink.WrittenSpan.ToArray();
    }

    /// <summary>Returns the effective number of items to render given the option cap.</summary>
    /// <param name="options">Feed options.</param>
    /// <param name="postCount">Available post count.</param>
    /// <returns>Effective limit.</returns>
    private static int ResolveLimit(FeedOptions options, int postCount) =>
        options.MaxItems <= 0 ? postCount : Math.Min(options.MaxItems, postCount);

    /// <summary>Returns <paramref name="bytes"/> with one trailing <c>/</c> dropped (if present).</summary>
    /// <param name="bytes">Source UTF-8 bytes.</param>
    /// <returns>Trimmed slice or the original array.</returns>
    private static ReadOnlySpan<byte> TrimTrailingSlash(ReadOnlySpan<byte> bytes) =>
        bytes is [.., (byte)'/'] ? bytes[..^1] : bytes;

    /// <summary>Writes one <c>&lt;name&gt;value&lt;/name&gt;</c> element with the value XML-escaped.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="indent">Leading whitespace bytes.</param>
    /// <param name="elementName">Element local name (UTF-8).</param>
    /// <param name="value">UTF-8 element value.</param>
    private static void WriteElement(
        IBufferWriter<byte> sink,
        ReadOnlySpan<byte> indent,
        ReadOnlySpan<byte> elementName,
        ReadOnlySpan<byte> value)
    {
        sink.Write(indent);
        sink.Write("<"u8);
        sink.Write(elementName);
        sink.Write(">"u8);
        XmlEntityEscaper.WriteEscaped(sink, value, XmlEntityEscaper.Mode.Xml);
        sink.Write("</"u8);
        sink.Write(elementName);
        sink.Write(">\n"u8);
    }

    /// <summary>Writes a date element using the feed's invariant UTF-8 date format.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="indent">Whitespace before the element.</param>
    /// <param name="name">Element name.</param>
    /// <param name="value">Source date.</param>
    /// <param name="format">RSS or Atom date format.</param>
    private static void WriteDateElement(
        IBufferWriter<byte> sink,
        ReadOnlySpan<byte> indent,
        ReadOnlySpan<byte> name,
        in DateTimeOffset value,
        char format)
    {
        // Both formats have fixed lengths within this buffer for any DateTimeOffset.
        Span<byte> date = stackalloc byte[DateCapacity];
        _ = Utf8Formatter.TryFormat(value, date, out var length, new(format));
        WriteElement(sink, indent, name, date[..length]);
    }

    /// <summary>Writes one RSS 2.0 <c>&lt;item&gt;</c> element.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="siteUrlBytes">Trimmed site root.</param>
    /// <param name="post">Post.</param>
    /// <param name="linkWriter">Temporary writer for this post's URL.</param>
    /// <param name="useDirectoryUrls">Whether published posts use trailing-slash URLs.</param>
    private static void WriteRssItem(IBufferWriter<byte> sink, ReadOnlySpan<byte> siteUrlBytes, BlogPost post, ArrayBufferWriter<byte> linkWriter, bool useDirectoryUrls)
    {
        var titleBytes = post.Title;
        var authorBytes = post.Author;
        var excerptBytes = post.Excerpt;
        var tagBytes = post.Tags;
        var linkBytes = BuildLinkBytes(siteUrlBytes, post.RelativePath, linkWriter, useDirectoryUrls);

        sink.Write("    <item>\n"u8);
        WriteElement(sink, "      "u8, TitleElement, titleBytes);
        WriteElement(sink, "      "u8, "link"u8, linkBytes);
        WriteElement(sink, "      "u8, "guid"u8, linkBytes);
        if (!authorBytes.AsSpan().IsEmpty)
        {
            WriteElement(sink, "      "u8, "author"u8, authorBytes);
        }

        WriteDateElement(
            sink,
            "      "u8,
            "pubDate"u8,
            new(post.Published.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)),
            RssDateFormat);

        for (var i = 0; i < tagBytes.Length; i++)
        {
            WriteElement(sink, "      "u8, "category"u8, tagBytes[i]);
        }

        if (!excerptBytes.AsSpan().IsEmpty)
        {
            WriteElement(sink, "      "u8, "description"u8, excerptBytes);
        }

        sink.Write("    </item>\n"u8);
    }

    /// <summary>Writes one Atom 1.0 <c>&lt;entry&gt;</c> element.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="siteUrlBytes">Trimmed site root.</param>
    /// <param name="post">Post.</param>
    /// <param name="linkWriter">Temporary writer for this post's URL.</param>
    /// <param name="useDirectoryUrls">Whether published posts use trailing-slash URLs.</param>
    private static void WriteAtomEntry(IBufferWriter<byte> sink, ReadOnlySpan<byte> siteUrlBytes, BlogPost post, ArrayBufferWriter<byte> linkWriter, bool useDirectoryUrls)
    {
        var titleBytes = post.Title;
        var authorBytes = post.Author;
        var excerptBytes = post.Excerpt;
        var linkBytes = BuildLinkBytes(siteUrlBytes, post.RelativePath, linkWriter, useDirectoryUrls);

        sink.Write("  <entry>\n"u8);
        WriteElement(sink, "    "u8, "id"u8, linkBytes);
        WriteElement(sink, "    "u8, TitleElement, titleBytes);

        sink.Write("    <link href=\""u8);
        XmlEntityEscaper.WriteEscaped(sink, linkBytes, XmlEntityEscaper.Mode.HtmlAttribute);
        sink.Write("\" />\n"u8);

        WriteDateElement(
            sink,
            "    "u8,
            "updated"u8,
            new(post.Published.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)),
            AtomDateFormat);

        if (!authorBytes.AsSpan().IsEmpty)
        {
            sink.Write("    <author>\n"u8);
            WriteElement(sink, "      "u8, "name"u8, authorBytes);
            sink.Write("    </author>\n"u8);
        }

        if (!excerptBytes.AsSpan().IsEmpty)
        {
            WriteElement(sink, "    "u8, "summary"u8, excerptBytes);
        }

        sink.Write("  </entry>\n"u8);
    }

    /// <summary>Builds an absolute URL from the trimmed site root and the post's relative <c>.md</c> path, as UTF-8 bytes.</summary>
    /// <param name="siteUrlBytes">Trimmed site root (no trailing <c>/</c>).</param>
    /// <param name="relativePath">Post relative path.</param>
    /// <param name="writer">Destination, reset before writing the URL.</param>
    /// <param name="useDirectoryUrls">Whether Markdown post URLs end in a slash instead of <c>.html</c>.</param>
    /// <returns>Absolute URL bytes, valid until the next write to <paramref name="writer"/>.</returns>
    private static ReadOnlySpan<byte> BuildLinkBytes(ReadOnlySpan<byte> siteUrlBytes, in FilePath relativePath, ArrayBufferWriter<byte> writer, bool useDirectoryUrls)
    {
        var path = relativePath.Value.AsSpan();
        ReadOnlySpan<byte> suffix = [];
        if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^MarkdownExtensionLength];
            suffix = useDirectoryUrls ? "/"u8 : ".html"u8;
        }

        var pathStart = siteUrlBytes.Length + 1;
        var pathLength = Encoding.UTF8.GetByteCount(path);
        var length = pathStart + pathLength + suffix.Length;
        writer.ResetWrittenCount();
        var url = writer.GetSpan(length);
        siteUrlBytes.CopyTo(url);
        url[siteUrlBytes.Length] = (byte)'/';
        _ = Encoding.UTF8.GetBytes(path, url.Slice(pathStart, pathLength));
        suffix.CopyTo(url[(pathStart + pathLength)..]);
        writer.Advance(length);
        return writer.WrittenSpan;
    }
}
