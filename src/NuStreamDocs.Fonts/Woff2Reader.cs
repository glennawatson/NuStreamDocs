// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;

namespace NuStreamDocs.Fonts;

/// <summary>Reads vertical metrics from a woff2 font.</summary>
public static class Woff2Reader
{
    /// <summary>Woff2 signature <c>wOF2</c>.</summary>
    private const uint Woff2Signature = 0x774F4632;

    /// <summary>Size in bytes of the woff2 header.</summary>
    private const int HeaderSize = 48;

    /// <summary>Offset of <c>numTables</c> in the woff2 header.</summary>
    private const int NumTablesOffset = 12;

    /// <summary>Offset of <c>totalCompressedSize</c> in the woff2 header.</summary>
    private const int TotalCompressedSizeOffset = 20;

    /// <summary>Byte length of the 4-byte arbitrary-tag field.</summary>
    private const int ArbitraryTagSize = 4;

    /// <summary>Sentinel known-tag index meaning a 4-byte tag follows the flags byte.</summary>
    private const int ArbitraryTagIndex = 63;

    /// <summary>Mask for the known-tag-index bits of the flags byte.</summary>
    private const int KnownIndexMask = 0x3F;

    /// <summary>Right-shift to extract the transform-version bits of the flags byte.</summary>
    private const int TransformVersionShift = 6;

    /// <summary>Known-tag index of the <c>head</c> table.</summary>
    private const int HeadIndex = 1;

    /// <summary>Known-tag index of the <c>hhea</c> table.</summary>
    private const int HheaIndex = 2;

    /// <summary>Known-tag index of the <c>OS/2</c> table.</summary>
    private const int Os2Index = 6;

    /// <summary>Known-tag index of the <c>glyf</c> table.</summary>
    private const int GlyfIndex = 10;

    /// <summary>Known-tag index of the <c>loca</c> table.</summary>
    private const int LocaIndex = 11;

    /// <summary>The null-transform version for <c>glyf</c>/<c>loca</c> (no <c>transformLength</c> field follows).</summary>
    private const int GlyfLocaNullTransform = 3;

    /// <summary>Maximum number of bytes in a UIntBase128-encoded value.</summary>
    private const int MaxBase128Bytes = 5;

    /// <summary>Number of payload bits in one UIntBase128 byte.</summary>
    private const int Base128PayloadBits = 7;

    /// <summary>Payload mask for one UIntBase128 byte.</summary>
    private const int Base128PayloadMask = 0x7F;

    /// <summary>Continuation-bit mask for one UIntBase128 byte.</summary>
    private const int Base128ContinuationBit = 0x80;

    /// <summary>Mask of the high 7 bits of a <see cref="uint"/>; a non-zero result before a left-shift-by-7 means overflow.</summary>
    private const uint Base128OverflowMask = 0xFE000000;

    /// <summary>Parses the metrics from <paramref name="woff2"/>.</summary>
    /// <param name="woff2">Raw woff2 bytes.</param>
    /// <returns>The metrics, or <see langword="null"/> when the data is malformed, the table block fails to decompress, or a required table is missing/transformed.</returns>
    public static FontMetrics? TryRead(ReadOnlySpan<byte> woff2)
    {
        if (woff2.Length < HeaderSize || BinaryPrimitives.ReadUInt32BigEndian(woff2) != Woff2Signature)
        {
            return null;
        }

        var numTables = BinaryPrimitives.ReadUInt16BigEndian(woff2[NumTablesOffset..]);
        var totalCompressedSize = BinaryPrimitives.ReadUInt32BigEndian(woff2[TotalCompressedSizeOffset..]);
        var tables = new Woff2Table[numTables];
        if (!TryReadDirectory(woff2, tables, out var directoryEnd, out var blockSize)
            || totalCompressedSize > (uint)(woff2.Length - directoryEnd))
        {
            return null;
        }

        var rented = ArrayPool<byte>.Shared.Rent(blockSize);
        try
        {
            var block = rented.AsSpan(0, blockSize);
            return BrotliDecoder.TryDecompress(
                woff2.Slice(directoryEnd, (int)totalCompressedSize),
                block,
                out var written) && written >= blockSize
                ? SfntTableReader.ReadTables(
                    FindTable(block, tables, HeadIndex),
                    FindTable(block, tables, HheaIndex),
                    FindTable(block, tables, Os2Index))
                : null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Parses the whole table directory, computing each table's offset within the decompressed block.</summary>
    /// <param name="woff2">Raw woff2 bytes.</param>
    /// <param name="tables">Destination array (length = number of tables).</param>
    /// <param name="directoryEnd">On success, the byte offset just past the directory.</param>
    /// <param name="blockSize">On success, the total size of the decompressed block.</param>
    /// <returns><see langword="true"/> on success.</returns>
    private static bool TryReadDirectory(
        ReadOnlySpan<byte> woff2,
        Woff2Table[] tables,
        out int directoryEnd,
        out int blockSize)
    {
        var pos = HeaderSize;
        var offset = 0;
        for (var i = 0; i < tables.Length; i++)
        {
            if (!TryReadDirectoryEntry(woff2, ref pos, offset, out tables[i])
                || tables[i].OnDiskLength > (uint)(int.MaxValue - offset))
            {
                directoryEnd = 0;
                blockSize = 0;
                return false;
            }

            offset += (int)tables[i].OnDiskLength;
        }

        directoryEnd = pos;
        blockSize = offset;
        return true;
    }

    /// <summary>Reads one table-directory entry, advancing <paramref name="pos"/> past it.</summary>
    /// <param name="woff2">Raw woff2 bytes.</param>
    /// <param name="pos">Cursor; advanced past the entry.</param>
    /// <param name="blockOffset">This table's offset within the decompressed block.</param>
    /// <param name="table">On success, the parsed entry.</param>
    /// <returns><see langword="true"/> on success.</returns>
    private static bool TryReadDirectoryEntry(
        ReadOnlySpan<byte> woff2,
        ref int pos,
        int blockOffset,
        out Woff2Table table)
    {
        table = default;
        if (pos >= woff2.Length)
        {
            return false;
        }

        var flags = woff2[pos];
        pos++;
        var knownIndex = flags & KnownIndexMask;
        var transformVersion = flags >> TransformVersionShift;
        if (knownIndex == ArbitraryTagIndex)
        {
            pos += ArbitraryTagSize;
        }

        if (pos > woff2.Length || !TryReadUIntBase128(woff2, ref pos, out var originalLength))
        {
            return false;
        }

        var transformed = knownIndex is GlyfIndex or LocaIndex
            ? transformVersion != GlyfLocaNullTransform
            : transformVersion != 0;
        var onDiskLength = originalLength;
        if (transformed && !TryReadUIntBase128(woff2, ref pos, out onDiskLength))
        {
            return false;
        }

        table = new(knownIndex, blockOffset, onDiskLength, transformed);
        return true;
    }

    /// <summary>Finds the first untransformed table for the requested known tag.</summary>
    /// <param name="block">Decompressed table block.</param>
    /// <param name="tables">Parsed table directory.</param>
    /// <param name="knownIndex">Known-tag index to look for.</param>
    /// <returns>The table bytes, or an empty span if the tag is absent or invalid.</returns>
    private static ReadOnlySpan<byte> FindTable(ReadOnlySpan<byte> block, Woff2Table[] tables, int knownIndex)
    {
        for (var i = 0; i < tables.Length; i++)
        {
            if (tables[i].KnownIndex != knownIndex || tables[i].Transformed)
            {
                continue;
            }

            return block.Slice(tables[i].Offset, (int)tables[i].OnDiskLength);
        }

        return [];
    }

    /// <summary>Reads a woff2 UIntBase128 value (big-endian, 7 bits per byte, high bit = continuation, at most 5 bytes, no leading-zero byte).</summary>
    /// <param name="data">Source bytes.</param>
    /// <param name="pos">Cursor; advanced past the value.</param>
    /// <param name="value">The decoded value.</param>
    /// <returns><see langword="true"/> on success.</returns>
    private static bool TryReadUIntBase128(ReadOnlySpan<byte> data, ref int pos, out uint value)
    {
        value = 0;
        for (var i = 0; i < MaxBase128Bytes; i++)
        {
            if (pos >= data.Length)
            {
                return false;
            }

            var b = data[pos];
            pos++;
            if ((i == 0 && b == Base128ContinuationBit) || (value & Base128OverflowMask) != 0)
            {
                return false;
            }

            value = (value << Base128PayloadBits) | (uint)(b & Base128PayloadMask);
            if ((b & Base128ContinuationBit) == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>One parsed woff2 table-directory entry.</summary>
    /// <param name="KnownIndex">Known-tag index, or 63 for an arbitrary tag.</param>
    /// <param name="Offset">Byte offset of the table within the decompressed block.</param>
    /// <param name="OnDiskLength">The table's length within the decompressed block (transformed length when transformed).</param>
    /// <param name="Transformed">Whether the table is stored in a transformed form.</param>
    private readonly record struct Woff2Table(
        int KnownIndex,
        int Offset,
        uint OnDiskLength,
        bool Transformed);
}
