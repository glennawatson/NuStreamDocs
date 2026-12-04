// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace NuStreamDocs.Common;

/// <summary>UTF-16 string → UTF-8 byte sink helpers for HTML / JSON emit.</summary>
public static class Utf8StringWriter
{
    /// <summary>Longest invariant decimal encoding of an integer, including its sign.</summary>
    private const int MaxInt32Length = 11;

    /// <summary>UTF-8 encodes <paramref name="value"/> directly into <paramref name="writer"/>.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="value">Source text; null/empty is a no-op.</param>
    public static void Write(IBufferWriter<byte> writer, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        var max = Encoding.UTF8.GetMaxByteCount(value.Length);
        var dst = writer.GetSpan(max);
        var written = Encoding.UTF8.GetBytes(value, dst);
        writer.Advance(written);
    }

    /// <summary>Bulk-copies <paramref name="bytes"/> into <paramref name="writer"/>, skipping the empty case so backing implementations are not asked for a zero-length span.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="bytes">Bytes to copy; an empty span is a no-op.</param>
    public static void Write(IBufferWriter<byte> writer, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        var dst = writer.GetSpan(bytes.Length);
        bytes.CopyTo(dst);
        writer.Advance(bytes.Length);
    }

    /// <summary>Copies a byte run to a contiguous or segmented sink.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="bytes">Bytes to copy; an empty span is a no-op.</param>
    /// <param name="hasContinuation">Whether the caller will write more output after this run.</param>
    public static void Write(IBufferWriter<byte> writer, ReadOnlySpan<byte> bytes, bool hasContinuation)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        if (writer is not ArrayBufferWriter<byte> buffer)
        {
            writer.Write(bytes);
            return;
        }

        var hint = hasContinuation ? GetContinuationSizeHint(buffer, bytes.Length) : bytes.Length;
        bytes.CopyTo(buffer.GetSpan(hint));
        buffer.Advance(bytes.Length);
    }

    /// <summary>Returns a size hint for appending a batch before more output will be written.</summary>
    /// <param name="writer">In-memory destination.</param>
    /// <param name="size">Number of bytes in the batch.</param>
    /// <returns>A size hint including headroom if the writer needs to grow.</returns>
    public static int GetContinuationSizeHint(ArrayBufferWriter<byte> writer, int size)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        if (size <= writer.FreeCapacity)
        {
            return size;
        }

        // Preserve the headroom from stepwise doubling without the intermediate copies.
        var capacity = (uint)Math.Max(1, writer.Capacity);
        var growthFactor = BitOperations.RoundUpToPowerOf2(
            (((ulong)writer.WrittenCount + (uint)size - 1) / capacity) + 1);
        var target = (int)Math.Min((ulong)Array.MaxLength, growthFactor * capacity);
        return Math.Max(size, target - writer.Capacity);
    }

    /// <summary>Writes a single byte into <paramref name="writer"/>.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="value">Byte to write.</param>
    public static void WriteByte(IBufferWriter<byte> writer, byte value)
    {
        var dst = writer.GetSpan(1);
        dst[0] = value;
        writer.Advance(1);
    }

    /// <summary>Writes <paramref name="value"/> as ASCII digits into <paramref name="writer"/>.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="value">Integer to format.</param>
    public static void WriteInt32(IBufferWriter<byte> writer, int value)
    {
        Span<byte> buffer = stackalloc byte[MaxInt32Length];
        _ = value.TryFormat(buffer, out var written, default, CultureInfo.InvariantCulture);

        var dst = writer.GetSpan(written);
        buffer[..written].CopyTo(dst);
        writer.Advance(written);
    }

    /// <summary>Grows a contiguous writer once for a known append without requesting space it already owns.</summary>
    /// <param name="writer">Contiguous destination.</param>
    /// <param name="length">Additional bytes the caller will write.</param>
    internal static void ReserveContiguousAppend(ArrayBufferWriter<byte> writer, int length)
    {
        var free = writer.FreeCapacity;
        if (length <= free)
        {
            return;
        }

        // The writer adds the hint to its current capacity on a large growth.
        // Ask for the missing bytes, but make the hint large enough to trigger growth.
        _ = writer.GetSpan(Math.Max(free + 1, length - free));
    }
}
