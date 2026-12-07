// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.IO.Compression;
using NuStreamDocs.Autorefs;
using NuStreamDocs.Common;

namespace NuStreamDocs.SphinxInventory;

/// <summary>Emits a Sphinx v2 <c>objects.inv</c> inventory for an autorefs snapshot — plain UTF-8 header, zlib-compressed body of <c>NAME std:label -1 URI -</c> lines.</summary>
internal static class SphinxInventoryWriter
{
    /// <summary>Maximum staging space for small inventory entries.</summary>
    private const int CompressionBufferSize = 4096;

    /// <summary>Gets the fixed header bytes before the project name.</summary>
    private static ReadOnlySpan<byte> HeaderPrefix => "# Sphinx inventory version 2\n# Project: "u8;

    /// <summary>Gets header prefix for the version line.</summary>
    private static ReadOnlySpan<byte> HeaderVersionPrefix => "\n# Version: "u8;

    /// <summary>Gets header line 4 — fixed string Sphinx tooling looks for verbatim.</summary>
    private static ReadOnlySpan<byte> HeaderCompressNote =>
        "\n# The remainder of this file is compressed using zlib.\n"u8;

    /// <summary>Gets the per-entry middle field — <c>std:label</c> domain/role with priority <c>-1</c>.</summary>
    private static ReadOnlySpan<byte> EntryMiddle => " std:label -1 "u8;

    /// <summary>Gets the per-entry trailer — <c>"-"</c> (DISPNAME = use NAME) plus newline.</summary>
    private static ReadOnlySpan<byte> EntryTrailer => " -\n"u8;

    /// <summary>Writes the inventory file at <paramref name="outputPath"/>.</summary>
    /// <param name="outputPath">Absolute output path.</param>
    /// <param name="options">Header options (project, version, file name).</param>
    /// <param name="registry">Registry to snapshot before writing the inventory.</param>
    internal static void Write(in FilePath outputPath, SphinxInventoryOptions options, AutorefsRegistry registry)
    {
        var entries = registry.CaptureReferences();
        _ = Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        // The header is written in one call and zlib buffers the body.
        using FileStream stream = new(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 0);
        WriteHeader(stream, options);
        WriteCompressedBody(stream, entries);
    }

    /// <summary>Writes the four header lines plus the trailing newline.</summary>
    /// <param name="stream">Output stream.</param>
    /// <param name="options">Header options.</param>
    private static void WriteHeader(Stream stream, SphinxInventoryOptions options)
    {
        using var rental = PageBuilderPool.Rent(HeaderPrefix.Length + HeaderVersionPrefix.Length + HeaderCompressNote.Length);
        var writer = rental.Writer;
        writer.Write(HeaderPrefix);
        Utf8StringWriter.Write(writer, options.ProjectName);
        writer.Write(HeaderVersionPrefix);
        Utf8StringWriter.Write(writer, options.Version);
        writer.Write(HeaderCompressNote);
        stream.Write(writer.WrittenSpan);
    }

    /// <summary>Writes every entry into <paramref name="stream"/>, zlib-compressed.</summary>
    /// <param name="stream">Output stream (the compressed bytes are written directly to it).</param>
    /// <param name="entries">Snapshot entries.</param>
    private static void WriteCompressedBody(Stream stream, in AutorefsRegistry.ReferenceSnapshot entries)
    {
        using ZLibStream zlib = new(stream, CompressionLevel.Optimal, true);
        Span<byte> buffer = stackalloc byte[CompressionBufferSize];
        var bufferedBytes = 0;
        var middle = EntryMiddle;
        var trailer = EntryTrailer;
        var count = entries.Count;
        for (var i = 0; i < count; i++)
        {
            var (nameBytes, pageBytes, fragmentBytes) = entries[i];
            var name = nameBytes.Span;
            var pageUrl = pageBytes.Span;
            var fragment = fragmentBytes.Span;
            var fragmentSize = fragment.IsEmpty ? 0 : 1L + fragment.Length;
            var entrySize = (long)name.Length + middle.Length + pageUrl.Length + fragmentSize + trailer.Length;
            if (entrySize > buffer.Length - bufferedBytes)
            {
                zlib.Write(buffer[..bufferedBytes]);
                bufferedBytes = 0;
            }

            if (entrySize > buffer.Length)
            {
                zlib.Write(name);
                zlib.Write(middle);
                zlib.Write(pageUrl);
                if (!fragment.IsEmpty)
                {
                    zlib.Write("#"u8);
                    zlib.Write(fragment);
                }

                zlib.Write(trailer);
                continue;
            }

            WriteEntry(buffer[bufferedBytes..], name, middle, pageUrl, fragment, trailer);
            bufferedBytes += (int)entrySize;
        }

        zlib.Write(buffer[..bufferedBytes]);
    }

    /// <summary>Copies an inventory line to the remaining space in the compression buffer.</summary>
    /// <param name="destination">Remaining space.</param>
    /// <param name="name">UID.</param>
    /// <param name="middle">Delimiter, role, and priority.</param>
    /// <param name="pageUrl">Page URL.</param>
    /// <param name="fragment">Optional fragment without its separator.</param>
    /// <param name="trailer">Display name field and line ending.</param>
    private static void WriteEntry(
        Span<byte> destination,
        ReadOnlySpan<byte> name,
        ReadOnlySpan<byte> middle,
        ReadOnlySpan<byte> pageUrl,
        ReadOnlySpan<byte> fragment,
        ReadOnlySpan<byte> trailer)
    {
        name.CopyTo(destination);
        middle.CopyTo(destination[name.Length..]);
        pageUrl.CopyTo(destination[(name.Length + middle.Length)..]);
        var afterUrl = name.Length + middle.Length + pageUrl.Length;
        if (!fragment.IsEmpty)
        {
            destination[afterUrl] = (byte)'#';
            afterUrl++;
            fragment.CopyTo(destination[afterUrl..]);
            afterUrl += fragment.Length;
        }

        trailer.CopyTo(destination[afterUrl..]);
    }
}
