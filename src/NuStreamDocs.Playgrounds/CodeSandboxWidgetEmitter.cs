// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using System.Text.Unicode;
using NuStreamDocs.Common;

namespace NuStreamDocs.Playgrounds;

/// <summary>Emits lazy-loaded sandboxed <c>&lt;iframe&gt;</c> code playgrounds (<c>dotnetfiddle</c>, <c>stackblitz</c>, <c>codepen</c>, <c>jsfiddle</c>, or custom <c>src</c>).</summary>
internal static class CodeSandboxWidgetEmitter
{
    /// <summary>Renders a <c>playground</c> block into <paramref name="writer"/>.</summary>
    /// <param name="content">Decoded UTF-8 key-value specification.</param>
    /// <param name="writer">Destination buffer.</param>
    internal static void Render(ReadOnlySpan<byte> content, IBufferWriter<byte> writer)
    {
        ParseKeyValues(content, out var provider, out var id, out var title, out var customSrc);
        var resolvedTitle = title.IsEmpty ? "Interactive Code Playground"u8 : title;

        writer.Write("<figure class=\"nd-code-playground\"><iframe class=\"nd-code-playground-frame\" loading=\"lazy\" sandbox=\"allow-scripts allow-forms allow-same-origin\" src=\""u8);
        WriteEmbedUrl(writer, provider, id, customSrc);
        writer.Write("\" title=\""u8);
        XmlEntityEscaper.WriteEscaped(writer, resolvedTitle, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("\"></iframe><figcaption class=\"nd-code-playground-caption\">"u8);
        XmlEntityEscaper.WriteEscaped(writer, resolvedTitle, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write("</figcaption></figure>"u8);
    }

    /// <summary>Parses <c>key=value</c> lines from <paramref name="content"/>.</summary>
    /// <param name="content">UTF-8 lines.</param>
    /// <param name="provider">Provider identifier.</param>
    /// <param name="id">Snippet/fiddle identifier.</param>
    /// <param name="title">Accessible frame title.</param>
    /// <param name="customSrc">Explicit embed URL override.</param>
    private static void ParseKeyValues(
        ReadOnlySpan<byte> content,
        out ReadOnlySpan<byte> provider,
        out ReadOnlySpan<byte> id,
        out ReadOnlySpan<byte> title,
        out ReadOnlySpan<byte> customSrc)
    {
        provider = default;
        id = default;
        title = default;
        customSrc = default;

        var cursor = 0;
        while (cursor < content.Length)
        {
            var nl = content[cursor..].IndexOf((byte)'\n');
            ReadOnlySpan<byte> line;
            if (nl < 0)
            {
                line = content[cursor..].Trim(" \t\r"u8);
                cursor = content.Length;
            }
            else
            {
                line = content.Slice(cursor, nl).Trim(" \t\r"u8);
                cursor += nl + 1;
            }

            var eq = line.IndexOf((byte)'=');
            if (eq <= 0)
            {
                continue;
            }

            var key = line[..eq].Trim(" \t"u8);
            var value = line[(eq + 1)..].Trim(" \t"u8);
            if (key.SequenceEqual("provider"u8))
            {
                provider = value;
            }
            else if (key.SequenceEqual("id"u8))
            {
                id = value;
            }
            else if (key.SequenceEqual("title"u8))
            {
                title = value;
            }
            else if (key.SequenceEqual("src"u8))
            {
                customSrc = value;
            }
        }
    }

    /// <summary>Writes the escaped embed URL attribute.</summary>
    /// <param name="writer">Destination buffer.</param>
    /// <param name="provider">Provider identifier.</param>
    /// <param name="id">Snippet identifier.</param>
    /// <param name="customSrc">Explicit URL override.</param>
    private static void WriteEmbedUrl(IBufferWriter<byte> writer, ReadOnlySpan<byte> provider, ReadOnlySpan<byte> id, ReadOnlySpan<byte> customSrc)
    {
        if (!customSrc.IsEmpty)
        {
            XmlEntityEscaper.WriteEscaped(writer, customSrc, XmlEntityEscaper.Mode.HtmlAttribute);
            return;
        }

        var prefix = GetEmbedUrlParts(provider, out var suffix);
        writer.Write(prefix);

        // Malformed identifiers have always used the UTF-8 decoder's replacement characters.
        var normalizedId = Utf8.IsValid(id) ? id : Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(id));
        XmlEntityEscaper.WriteEscaped(writer, normalizedId, XmlEntityEscaper.Mode.HtmlAttribute);
        writer.Write(suffix);
    }

    /// <summary>Resolves the parts of the provider URL that surround the snippet identifier.</summary>
    /// <param name="provider">Provider identifier.</param>
    /// <param name="suffix">URL text after the identifier.</param>
    /// <returns>URL text before the identifier.</returns>
    private static ReadOnlySpan<byte> GetEmbedUrlParts(ReadOnlySpan<byte> provider, out ReadOnlySpan<byte> suffix)
    {
        // Preserve invariant Unicode casing for non-ASCII input such as a Kelvin sign in StackBlitz.
        if (!Ascii.IsValid(provider))
        {
            provider = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(provider).ToLowerInvariant());
        }

        if (AsciiByteHelpers.EqualsIgnoreAsciiCase(provider, "stackblitz"u8))
        {
            suffix = "?embed=1"u8;
            return "https://stackblitz.com/edit/"u8;
        }

        if (AsciiByteHelpers.EqualsIgnoreAsciiCase(provider, "jsfiddle"u8))
        {
            suffix = "/embedded/"u8;
            return "https://jsfiddle.net/"u8;
        }

        suffix = default;
        return AsciiByteHelpers.EqualsIgnoreAsciiCase(provider, "codepen"u8) ? "https://codepen.io/embed/"u8 : "https://dotnetfiddle.net/Widget/"u8;
    }
}
