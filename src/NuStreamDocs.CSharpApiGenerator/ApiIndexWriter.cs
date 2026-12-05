// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;

namespace NuStreamDocs.CSharpApiGenerator;

/// <summary>Renders the landing-page <c>index.md</c> bytes that the streaming generator pushes through the synthetic-page sink.</summary>
internal static class ApiIndexWriter
{
    /// <summary>Initial buffer capacity.</summary>
    private const int InitialBufferCapacity = 1024;

    /// <summary>Gets the default page title bytes used when the caller doesn't override it.</summary>
    private static ReadOnlySpan<byte> DefaultTitleBytes => "API Reference"u8;

    /// <summary>Renders the index page bytes for a caller-supplied namespace list.</summary>
    /// <param name="namespaces">Ordered namespace landing-page links.</param>
    /// <param name="title">UTF-8 page title bytes; falls back to <c>API Reference</c> when empty.</param>
    /// <param name="introduction">Optional UTF-8 intro paragraph rendered between the title and the namespace list.</param>
    /// <param name="order">Optional <c>Order:</c> integer; emitted as a YAML frontmatter block at the top of the page when set.</param>
    /// <returns>The rendered UTF-8 page bytes, or an empty array when <paramref name="namespaces"/> is empty.</returns>
    internal static byte[] BuildBytes(
        NamespaceLink[] namespaces,
        ReadOnlySpan<byte> title,
        ReadOnlySpan<byte> introduction,
        int? order)
    {
        if (namespaces.Length is 0)
        {
            return [];
        }

        ArrayBufferWriter<byte> sink = new(InitialBufferCapacity);
        if (order is { } o)
        {
            WriteOrderFrontmatter(sink, o);
        }

        WriteTitle(sink, title);
        WriteIntroduction(sink, introduction);
        WriteNamespaceList(sink, namespaces);
        return sink.WrittenSpan.ToArray();
    }

    /// <summary>Recognizes a namespace landing page from its emitted path and heading.</summary>
    /// <param name="path">Forward-slashed path relative to the API output root.</param>
    /// <param name="markdown">Emitted page contents.</param>
    /// <param name="link">The displayed namespace and its source page.</param>
    /// <returns>True for a namespace landing page, not a package or type page.</returns>
    internal static bool TryGetNamespaceLink(in UrlPath path, byte[] markdown, out NamespaceLink link)
    {
        link = default;

        // The emitter writes package/index.md and package/namespace/path/index.md.
        var indexSuffix = "/index.md".AsSpan();
        if (!path.EndsWith(indexSuffix) || !path.AsSpan()[..^indexSuffix.Length].Contains('/'))
        {
            return false;
        }

        var headingPrefix = "# "u8;
        var headingSuffix = " namespace"u8;
        var firstLineEnd = markdown.AsSpan().IndexOf((byte)'\n');
        var firstLine = markdown.AsSpan(0, firstLineEnd < 0 ? markdown.Length : firstLineEnd);
        var heading = firstLine.TrimEnd((byte)'\r');
        var nameLength = heading.Length - headingPrefix.Length - headingSuffix.Length;
        if (nameLength <= 0 || !heading.StartsWith(headingPrefix) || !heading.EndsWith(headingSuffix))
        {
            return false;
        }

        link = new(markdown.AsMemory(headingPrefix.Length, nameLength), path);
        return true;
    }

    /// <summary>Writes a minimal YAML frontmatter block carrying just <c>Order: N</c>.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="order">Order integer.</param>
    private static void WriteOrderFrontmatter(IBufferWriter<byte> sink, int order)
    {
        sink.Write("---\nOrder: "u8);
        Utf8StringWriter.WriteInt32(sink, order);
        sink.Write("\n---\n\n"u8);
    }

    /// <summary>Writes the <c># title</c> heading followed by a blank line.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="title">Caller-supplied UTF-8 title bytes; falls back to <see cref="DefaultTitleBytes"/> when empty.</param>
    private static void WriteTitle(IBufferWriter<byte> sink, ReadOnlySpan<byte> title)
    {
        sink.Write("# "u8);
        sink.Write(title.IsEmpty ? DefaultTitleBytes : title);
        sink.Write("\n\n"u8);
    }

    /// <summary>Writes the intro paragraph (if any) followed by a blank line.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="introduction">Caller-supplied UTF-8 intro bytes; nothing is written when empty.</param>
    private static void WriteIntroduction(IBufferWriter<byte> sink, ReadOnlySpan<byte> introduction)
    {
        if (introduction.IsEmpty)
        {
            return;
        }

        sink.Write(introduction);
        sink.Write("\n\n"u8);
    }

    /// <summary>Writes the <c>## Namespaces</c> section followed by one bullet per namespace.</summary>
    /// <param name="sink">UTF-8 sink.</param>
    /// <param name="namespaces">Sorted namespace landing-page links.</param>
    private static void WriteNamespaceList(IBufferWriter<byte> sink, NamespaceLink[] namespaces)
    {
        sink.Write("## Namespaces\n\n"u8);
        for (var i = 0; i < namespaces.Length; i++)
        {
            sink.Write("- [`"u8);
            sink.Write(namespaces[i].Name.Span);
            sink.Write("`]("u8);
            Utf8StringWriter.Write(sink, namespaces[i].Path.Value);
            sink.Write(")\n"u8);
        }
    }

    /// <summary>A link to an emitted namespace landing page.</summary>
    /// <param name="Name">UTF-8 namespace name as displayed by the emitter.</param>
    /// <param name="Path">Source path relative to the API landing page.</param>
    internal readonly record struct NamespaceLink(ReadOnlyMemory<byte> Name, UrlPath Path);
}
