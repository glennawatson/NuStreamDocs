// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Images;

/// <summary>Rewrites <c>&lt;img&gt;</c> tags in rendered HTML with intrinsic dimensions, lazy/eager loading, async decoding, and optional <c>&lt;figure&gt;</c> captions.</summary>
internal static class ImagesHtmlRewriter
{
    /// <summary>Length of a <c>/&gt;</c> self-closing suffix.</summary>
    private const int SelfCloseSuffixLength = 2;

    /// <summary>Offset where attributes start after <c>&lt;img</c>.</summary>
    private const int ImgTagNameLength = 4;

    /// <summary>Scratch buffer size for integer formatting.</summary>
    private const int IntBufferLength = 16;

    /// <summary>ASCII whitespace bytes separating HTML attributes.</summary>
    private static readonly SearchValues<byte> HtmlWhitespace = SearchValues.Create(" \t\r\n"u8);

    /// <summary>Gets the opening <c>&lt;img </c> prefix bytes.</summary>
    private static ReadOnlySpan<byte> ImgTagOpen => "<img "u8;

    /// <summary>Gets the opening <c>&lt;figure</c> prefix bytes.</summary>
    private static ReadOnlySpan<byte> FigureOpen => "<figure"u8;

    /// <summary>Gets the closing <c>&lt;/figure</c> prefix bytes.</summary>
    private static ReadOnlySpan<byte> FigureClose => "</figure"u8;

    /// <summary>Rewrites all <c>&lt;img &gt;</c> elements in <paramref name="html"/> into <paramref name="output"/>.</summary>
    /// <param name="html">Input UTF-8 HTML.</param>
    /// <param name="options">Active plugin options.</param>
    /// <param name="plugin">Build-scoped image dimension cache and resolver.</param>
    /// <param name="pageDirectory">Source page directory for relative image paths.</param>
    /// <param name="output">Destination buffer writer.</param>
    internal static void Rewrite(
        ReadOnlySpan<byte> html,
        in ImagesOptions options,
        ImagesPlugin plugin,
        ReadOnlySpan<char> pageDirectory,
        IBufferWriter<byte> output)
    {
        var cursor = 0;
        var imageIndex = 0;
        var figureDepth = 0;
        var insideParagraph = false;

        while (cursor < html.Length)
        {
            var rel = html[cursor..].IndexOf(ImgTagOpen);
            if (rel < 0)
            {
                output.Write(html[cursor..]);
                return;
            }

            var imgStart = cursor + rel;
            var tagEndRel = FindTagClose(html[imgStart..]);
            if (tagEndRel < 0)
            {
                output.Write(html[cursor..]);
                return;
            }

            var skipped = html[cursor..imgStart];
            cursor = imgStart + tagEndRel + 1;
            var tag = html[imgStart..cursor];
            var selfClosing = tag.EndsWith("/>"u8);
            var beforeClose = selfClosing ? tag[..^SelfCloseSuffixLength].TrimEnd((byte)' ') : tag[..^1];
            var parsed = ScanImgAttributes(beforeClose[ImgTagNameLength..]);
            var paragraphEnd = 0;
            var wrapFigure = options.WrapTitledInFigure
                && PrepareCaption(ref skipped, html[cursor..], parsed.Title, ref figureDepth, ref insideParagraph, out paragraphEnd);
            cursor += paragraphEnd;

            output.Write(skipped);
            if (wrapFigure)
            {
                output.Write("<figure class=\"nd-figure\">"u8);
            }

            output.Write(beforeClose);
            EmitMissingDimensions(parsed, options.InjectDimensions, plugin, pageDirectory, output);
            EmitLoadingAndDecoding(parsed, imageIndex, options, output);
            output.Write(selfClosing ? " />"u8 : ">"u8);
            if (wrapFigure)
            {
                output.Write("<figcaption class=\"nd-figcaption\">"u8);
                output.Write(parsed.Title);
                output.Write("</figcaption></figure>"u8);
            }

            imageIndex++;
        }
    }

    /// <summary>Decides if a caption can be emitted and removes an enclosing bare paragraph.</summary>
    /// <param name="beforeImage">HTML since the preceding image.</param>
    /// <param name="afterImage">HTML after the image tag.</param>
    /// <param name="title">Image title to use as the caption.</param>
    /// <param name="figureDepth">Running figure nesting counter.</param>
    /// <param name="insideParagraph">Whether the image is inside a paragraph.</param>
    /// <param name="paragraphEnd">Number of bytes to skip after the image.</param>
    /// <returns>True when a figure can replace the image.</returns>
    private static bool PrepareCaption(
        ref ReadOnlySpan<byte> beforeImage,
        ReadOnlySpan<byte> afterImage,
        ReadOnlySpan<byte> title,
        ref int figureDepth,
        ref bool insideParagraph,
        out int paragraphEnd)
    {
        UpdateContainerState(beforeImage, ref figureDepth, ref insideParagraph);
        paragraphEnd = 0;
        if (title.IsEmpty || figureDepth > 0)
        {
            return false;
        }

        if (!insideParagraph)
        {
            return true;
        }

        // Do not split paragraphs with inline content or discard paragraph attributes.
        if (!TryFindStandaloneParagraph(beforeImage, afterImage, out var opening, out var closing))
        {
            return false;
        }

        beforeImage = beforeImage[..opening];
        paragraphEnd = closing;
        insideParagraph = false;
        return true;
    }

    /// <summary>Tracks figures and paragraphs between images.</summary>
    /// <param name="segment">HTML slice.</param>
    /// <param name="figureDepth">Running <c>&lt;figure&gt;</c> nesting counter.</param>
    /// <param name="insideParagraph">Whether the next image is inside a paragraph.</param>
    private static void UpdateContainerState(ReadOnlySpan<byte> segment, ref int figureDepth, ref bool insideParagraph)
    {
        var pos = 0;
        while (pos < segment.Length)
        {
            var lt = segment[pos..].IndexOf((byte)'<');
            if (lt < 0)
            {
                return;
            }

            var at = pos + lt;
            var rest = segment[at..];
            var tagEnd = FindTagClose(rest);
            if (tagEnd < 0)
            {
                return;
            }

            if (IsTag(rest, FigureOpen))
            {
                figureDepth++;
            }
            else if (IsTag(rest, FigureClose) && figureDepth > 0)
            {
                figureDepth--;
            }
            else if (IsTag(rest, "<p"u8))
            {
                insideParagraph = true;
            }
            else if (IsTag(rest, "</p"u8))
            {
                insideParagraph = false;
            }

            pos = at + tagEnd + 1;
        }
    }

    /// <summary>Matches an HTML tag prefix at a tag-name boundary.</summary>
    /// <param name="source">HTML starting at the opening angle.</param>
    /// <param name="prefix">Lowercase prefix up to the end of the tag name.</param>
    /// <returns>True when the tag name matches.</returns>
    private static bool IsTag(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prefix) =>
        source.Length > prefix.Length
        && (source[prefix.Length] is (byte)'>' || AsciiByteHelpers.IsAsciiWhitespace(source[prefix.Length]))
        && AsciiByteHelpers.StartsWithIgnoreAsciiCase(source, 0, prefix);

    /// <summary>Locates the bare paragraph tags surrounding a standalone image.</summary>
    /// <param name="beforeImage">HTML since the preceding image.</param>
    /// <param name="afterImage">HTML after the image tag.</param>
    /// <param name="paragraphStart">Opening tag offset in <paramref name="beforeImage"/>.</param>
    /// <param name="paragraphEnd">Offset after the closing tag in <paramref name="afterImage"/>.</param>
    /// <returns>True when only whitespace separates the image from its paragraph tags.</returns>
    private static bool TryFindStandaloneParagraph(
        ReadOnlySpan<byte> beforeImage,
        ReadOnlySpan<byte> afterImage,
        out int paragraphStart,
        out int paragraphEnd)
    {
        var opening = "<p>"u8;
        var closing = "</p>"u8;
        paragraphStart = beforeImage.LastIndexOf(opening);
        var closingStart = AsciiByteHelpers.SkipWhitespace(afterImage, 0);
        paragraphEnd = closingStart + closing.Length;
        return paragraphStart >= 0
            && AsciiByteHelpers.TrimAsciiWhitespace(beforeImage[(paragraphStart + opening.Length)..]).IsEmpty
            && afterImage[closingStart..].StartsWith(closing);
    }

    /// <summary>Finds the closing <c>&gt;</c> of an HTML tag while skipping quoted attribute values.</summary>
    /// <param name="fromTagStart">HTML starting at <c>&lt;img </c>.</param>
    /// <returns>Relative offset of <c>&gt;</c>, or <c>-1</c> if unclosed.</returns>
    private static int FindTagClose(ReadOnlySpan<byte> fromTagStart)
    {
        byte activeQuote = 0;
        for (var i = 0; i < fromTagStart.Length; i++)
        {
            var current = fromTagStart[i];
            if (activeQuote != 0)
            {
                if (current == activeQuote)
                {
                    activeQuote = 0;
                }

                continue;
            }

            if (current is (byte)'"' or (byte)'\'')
            {
                activeQuote = current;
            }
            else if (current == (byte)'>')
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Appends missing width and height when a local image's dimensions are available.</summary>
    /// <param name="parsed">Scanned image attributes.</param>
    /// <param name="injectDimensions">Whether dimension lookup is enabled.</param>
    /// <param name="plugin">Build-scoped image dimension cache and resolver.</param>
    /// <param name="pageDirectory">Source page directory for relative image paths.</param>
    /// <param name="output">Destination buffer.</param>
    private static void EmitMissingDimensions(
        ImgAttributeSummary parsed,
        bool injectDimensions,
        ImagesPlugin plugin,
        ReadOnlySpan<char> pageDirectory,
        IBufferWriter<byte> output)
    {
        if (!injectDimensions || parsed.HasWidth || parsed.HasHeight || IsRemoteOrDataUri(parsed.Src))
        {
            return;
        }

        if (plugin.ResolveDimensions(parsed.Src, pageDirectory) is not ImageDimensions dims)
        {
            return;
        }

        output.Write(" width=\""u8);
        WriteInt(output, dims.Width);
        output.Write("\" height=\""u8);
        WriteInt(output, dims.Height);
        output.Write("\""u8);
    }

    /// <summary>Appends <c>loading</c> and <c>decoding</c> attributes when enabled and not already declared.</summary>
    /// <param name="parsed">Scanned image attributes.</param>
    /// <param name="imageIndex">Zero-based image index on the page.</param>
    /// <param name="options">Plugin options.</param>
    /// <param name="output">Destination buffer.</param>
    private static void EmitLoadingAndDecoding(
        ImgAttributeSummary parsed,
        int imageIndex,
        in ImagesOptions options,
        IBufferWriter<byte> output)
    {
        if (!parsed.HasLoading)
        {
            if (imageIndex < options.EagerFirstCount || parsed.HasHighFetchPriority)
            {
                output.Write(" loading=\"eager\""u8);
            }
            else if (options.LazyLoading)
            {
                output.Write(" loading=\"lazy\""u8);
            }
        }

        if (options.AsyncDecoding && !parsed.HasDecoding)
        {
            output.Write(" decoding=\"async\""u8);
        }
    }

    /// <summary>Walks all attributes inside an <c>&lt;img&gt;</c> tag once in a quote-aware pass.</summary>
    /// <param name="attrs">Attribute slice after <c>&lt;img</c>.</param>
    /// <returns>Collected attribute summary.</returns>
    private static ImgAttributeSummary ScanImgAttributes(ReadOnlySpan<byte> attrs)
    {
        ImgAttributeSummary summary = default;
        var cursor = 0;
        while (TryReadNextAttribute(attrs, ref cursor, out var name, out var value))
        {
            ApplyAttribute(name, value, ref summary);
        }

        return summary;
    }

    /// <summary>Records one parsed attribute into <paramref name="summary"/>.</summary>
    /// <param name="name">Attribute name bytes.</param>
    /// <param name="value">Attribute value bytes.</param>
    /// <param name="summary">Current summary.</param>
    private static void ApplyAttribute(
        scoped ReadOnlySpan<byte> name,
        ReadOnlySpan<byte> value,
        ref ImgAttributeSummary summary)
    {
        if (name.SequenceEqual("src"u8))
        {
            summary.Src = value;
            return;
        }

        if (name.SequenceEqual("title"u8))
        {
            summary.Title = value;
            return;
        }

        if (name.SequenceEqual("width"u8))
        {
            summary.HasWidth = true;
            return;
        }

        if (name.SequenceEqual("height"u8))
        {
            summary.HasHeight = true;
            return;
        }

        if (name.SequenceEqual("loading"u8))
        {
            summary.HasLoading = true;
            return;
        }

        if (name.SequenceEqual("decoding"u8))
        {
            summary.HasDecoding = true;
            return;
        }

        if (AsciiByteHelpers.EqualsIgnoreAsciiCase(name, "fetchpriority"u8)
            && AsciiByteHelpers.EqualsIgnoreAsciiCase(value, "high"u8))
        {
            summary.HasHighFetchPriority = true;
        }
    }

    /// <summary>Reads the next HTML attribute name and optional value from <paramref name="attrs"/>.</summary>
    /// <param name="attrs">Tag attribute slice.</param>
    /// <param name="cursor">Current byte offset.</param>
    /// <param name="name">Attribute name slice.</param>
    /// <param name="value">Attribute value slice (empty for boolean attributes).</param>
    /// <returns><c>true</c> when an attribute was read.</returns>
    private static bool TryReadNextAttribute(
        ReadOnlySpan<byte> attrs,
        scoped ref int cursor,
        out ReadOnlySpan<byte> name,
        out ReadOnlySpan<byte> value)
    {
        while (cursor < attrs.Length && HtmlWhitespace.Contains(attrs[cursor]))
        {
            cursor++;
        }

        if (cursor >= attrs.Length)
        {
            name = default;
            value = default;
            return false;
        }

        var nameStart = cursor;
        while (cursor < attrs.Length && attrs[cursor] != (byte)'=' && !HtmlWhitespace.Contains(attrs[cursor]))
        {
            cursor++;
        }

        name = attrs[nameStart..cursor];
        if (cursor >= attrs.Length || attrs[cursor] != (byte)'=')
        {
            value = default;
            return true;
        }

        cursor++;
        value = ReadAttrValue(attrs, ref cursor);
        return true;
    }

    /// <summary>Reads a quoted or unquoted attribute value starting right past <c>=</c>.</summary>
    /// <param name="attrs">Attribute buffer.</param>
    /// <param name="cursor">Offset immediately after <c>=</c>.</param>
    /// <returns>Attribute value slice.</returns>
    private static ReadOnlySpan<byte> ReadAttrValue(ReadOnlySpan<byte> attrs, scoped ref int cursor)
    {
        if (cursor >= attrs.Length)
        {
            return default;
        }

        var first = attrs[cursor];
        if (first is (byte)'"' or (byte)'\'')
        {
            cursor++;
            var start = cursor;
            var closeRel = attrs[start..].IndexOf(first);
            cursor = start + closeRel + 1;
            return attrs.Slice(start, closeRel);
        }

        var bareStart = cursor;
        while (cursor < attrs.Length && !HtmlWhitespace.Contains(attrs[cursor]))
        {
            cursor++;
        }

        return attrs[bareStart..cursor];
    }

    /// <summary>Checks whether <paramref name="src"/> is an external URL or inline data URI.</summary>
    /// <param name="src">UTF-8 <c>src</c> attribute value.</param>
    /// <returns><c>true</c> when non-local.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsRemoteOrDataUri(ReadOnlySpan<byte> src) =>
        src.IsEmpty
        || src.StartsWith("https://"u8)
        || src.StartsWith("http://"u8)
        || src.StartsWith("//"u8)
        || src.StartsWith("data:"u8);

    /// <summary>Formats an integer as ASCII digits into <paramref name="output"/>.</summary>
    /// <param name="output">Destination buffer.</param>
    /// <param name="value">Integer value.</param>
    private static void WriteInt(IBufferWriter<byte> output, int value)
    {
        Span<byte> scratch = stackalloc byte[IntBufferLength];
        _ = value.TryFormat(scratch, out var written, provider: CultureInfo.InvariantCulture);
        output.Write(scratch[..written]);
    }

    /// <summary>Attributes declared on a single <c>&lt;img&gt;</c> tag.</summary>
    private ref struct ImgAttributeSummary
    {
        /// <summary>Gets or sets the UTF-8 <c>src</c> attribute value.</summary>
        public ReadOnlySpan<byte> Src { get; set; }

        /// <summary>Gets or sets the UTF-8 <c>title</c> attribute value.</summary>
        public ReadOnlySpan<byte> Title { get; set; }

        /// <summary>Gets or sets whether <c>width</c> is present.</summary>
        public bool HasWidth { get; set; }

        /// <summary>Gets or sets whether <c>height</c> is present.</summary>
        public bool HasHeight { get; set; }

        /// <summary>Gets or sets whether <c>loading</c> is present.</summary>
        public bool HasLoading { get; set; }

        /// <summary>Gets or sets whether <c>decoding</c> is present.</summary>
        public bool HasDecoding { get; set; }

        /// <summary>Gets or sets whether <c>fetchpriority="high"</c> is present.</summary>
        public bool HasHighFetchPriority { get; set; }
    }
}
