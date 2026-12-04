// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.IO.Compression;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.SphinxInventory;

/// <summary>Emits a Sphinx v2 <c>objects.inv</c> inventory for an autorefs snapshot — plain UTF-8 header, zlib-compressed body of <c>NAME std:label -1 URI -</c> lines.</summary>
internal static class SphinxInventoryWriter
{
    /// <summary>Maximum staging space for small inventory entries.</summary>
    private const int CompressionBufferSize = 4096;

    /// <summary>Gets header line 1 — Sphinx version marker (must be byte-exact).</summary>
    private static ReadOnlySpan<byte> HeaderLine1 => "# Sphinx inventory version 2\n"u8;

    /// <summary>Gets header prefix for the project line.</summary>
    private static ReadOnlySpan<byte> HeaderProjectPrefix => "# Project: "u8;

    /// <summary>Gets header prefix for the version line.</summary>
    private static ReadOnlySpan<byte> HeaderVersionPrefix => "# Version: "u8;

    /// <summary>Gets header line 4 — fixed string Sphinx tooling looks for verbatim.</summary>
    private static ReadOnlySpan<byte> HeaderCompressNote =>
        "# The remainder of this file is compressed using zlib.\n"u8;

    /// <summary>Gets the per-entry middle field — <c>std:label</c> domain/role with priority <c>-1</c>.</summary>
    private static ReadOnlySpan<byte> EntryMiddle => " std:label -1 "u8;

    /// <summary>Gets the per-entry trailer — <c>"-"</c> (DISPNAME = use NAME) plus newline.</summary>
    private static ReadOnlySpan<byte> EntryTrailer => " -\n"u8;

    /// <summary>Writes the inventory file at <paramref name="outputPath"/>.</summary>
    /// <param name="outputPath">Absolute output path.</param>
    /// <param name="options">Header options (project, version, file name).</param>
    /// <param name="entries">Snapshot from the autorefs registry — <c>(uid, href)</c> pairs.</param>
    internal static void Write(in FilePath outputPath, SphinxInventoryOptions options, (byte[] Id, byte[] Url)[] entries)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using var stream = File.Create(outputPath);
        WriteHeader(stream, options);
        WriteCompressedBody(stream, entries);
    }

    /// <summary>Writes the four header lines plus the trailing newline.</summary>
    /// <param name="stream">Output stream.</param>
    /// <param name="options">Header options.</param>
    private static void WriteHeader(Stream stream, SphinxInventoryOptions options)
    {
        stream.Write(HeaderLine1);
        stream.Write(HeaderProjectPrefix);
        WriteUtf8Line(stream, options.ProjectName);
        stream.Write(HeaderVersionPrefix);
        WriteUtf8Line(stream, options.Version);
        stream.Write(HeaderCompressNote);
    }

    /// <summary>Encodes <paramref name="value"/> as UTF-8 and appends a single newline.</summary>
    /// <param name="stream">Output stream.</param>
    /// <param name="value">Source string.</param>
    private static void WriteUtf8Line(Stream stream, ApiCompatString value)
    {
        if (value.Value is { Length: > 0 } headerText)
        {
            var max = Encoding.UTF8.GetMaxByteCount(headerText.Length);
            var buffer = ArrayPool<byte>.Shared.Rent(max);
            try
            {
                var written = Encoding.UTF8.GetBytes(headerText, buffer);
                stream.Write(buffer.AsSpan(0, written));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        stream.WriteByte((byte)'\n');
    }

    /// <summary>Writes every entry into <paramref name="stream"/>, zlib-compressed.</summary>
    /// <param name="stream">Output stream (the compressed bytes are written directly to it).</param>
    /// <param name="entries">Snapshot entries.</param>
    private static void WriteCompressedBody(Stream stream, (byte[] Id, byte[] Url)[] entries)
    {
        using ZLibStream zlib = new(stream, CompressionLevel.Optimal, true);
        Span<byte> buffer = stackalloc byte[CompressionBufferSize];
        var bufferedBytes = 0;
        var middle = EntryMiddle;
        var trailer = EntryTrailer;
        for (var i = 0; i < entries.Length; i++)
        {
            var (name, url) = entries[i];
            var entrySize = (long)name.Length + middle.Length + url.Length + trailer.Length;
            if (entrySize > buffer.Length - bufferedBytes)
            {
                zlib.Write(buffer[..bufferedBytes]);
                bufferedBytes = 0;
            }

            if (entrySize > buffer.Length)
            {
                zlib.Write(name);
                zlib.Write(middle);
                zlib.Write(url);
                zlib.Write(trailer);
                continue;
            }

            WriteEntry(buffer[bufferedBytes..], name, middle, url, trailer);
            bufferedBytes += (int)entrySize;
        }

        zlib.Write(buffer[..bufferedBytes]);
    }

    /// <summary>Copies an inventory line to the remaining space in the compression buffer.</summary>
    /// <param name="destination">Remaining space.</param>
    /// <param name="name">UID.</param>
    /// <param name="middle">Delimiter, role, and priority.</param>
    /// <param name="url">Resolved URL.</param>
    /// <param name="trailer">Display name field and line ending.</param>
    private static void WriteEntry(
        Span<byte> destination,
        ReadOnlySpan<byte> name,
        ReadOnlySpan<byte> middle,
        ReadOnlySpan<byte> url,
        ReadOnlySpan<byte> trailer)
    {
        name.CopyTo(destination);
        middle.CopyTo(destination[name.Length..]);
        url.CopyTo(destination[(name.Length + middle.Length)..]);
        trailer.CopyTo(destination[(name.Length + middle.Length + url.Length)..]);
    }
}
