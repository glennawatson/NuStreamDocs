// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Text;
using System.Runtime.CompilerServices;
using NuStreamDocs.Bibliography.Model;

namespace NuStreamDocs.Bibliography.Styles.Aglc4;

/// <summary>Byte-writing helpers shared across the AGLC4 formatters.</summary>
internal static class Aglc4Writer
{
    /// <summary>Maximum decimal digits and sign needed for a signed 32-bit integer.</summary>
    private const int MaxInt32Bytes = 11;

    /// <summary>Writes a UTF-8 byte literal to the sink.</summary>
    /// <param name="bytes">UTF-8 bytes (typically a <c>"..."u8</c> literal).</param>
    /// <param name="writer">Sink.</param>
    internal static void WriteBytes(ReadOnlySpan<byte> bytes, IBufferWriter<byte> writer)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        var dst = writer.GetSpan(bytes.Length);
        bytes.CopyTo(dst);
        writer.Advance(bytes.Length);
    }

    /// <summary>Writes UTF-8 entry-field bytes to the sink.</summary>
    /// <param name="value">UTF-8 source bytes.</param>
    /// <param name="writer">Sink.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteString(ReadOnlySpan<byte> value, IBufferWriter<byte> writer) =>
        WriteBytes(value, writer);

    /// <summary>Writes an integer as ASCII (invariant culture).</summary>
    /// <param name="value">Integer value.</param>
    /// <param name="writer">Sink.</param>
    internal static void WriteInt(int value, IBufferWriter<byte> writer)
    {
        Span<byte> buffer = stackalloc byte[MaxInt32Bytes];
        _ = Utf8Formatter.TryFormat(value, buffer, out var written);
        WriteBytes(buffer[..written], writer);
    }

    /// <summary>Writes a parenthesized year suffix when the year is non-zero (e.g. <c> (1992)</c>).</summary>
    /// <param name="year">Year value; 0 means unknown.</param>
    /// <param name="writer">Sink.</param>
    internal static void WriteParenthesizedYear(int year, IBufferWriter<byte> writer)
    {
        if (year is 0)
        {
            return;
        }

        WriteBytes(" ("u8, writer);
        WriteInt(year, writer);
        WriteBytes(")"u8, writer);
    }

    /// <summary>Writes the AGLC4 author list — joined as <c>A, B and C</c>.</summary>
    /// <param name="authors">Author list.</param>
    /// <param name="writer">Sink.</param>
    /// <param name="invertFirstAuthor">Whether to invert a personal name in the first author position.</param>
    internal static void WriteAuthors(PersonName[] authors, IBufferWriter<byte> writer, bool invertFirstAuthor)
    {
        for (var i = 0; i < authors.Length; i++)
        {
            switch (i)
            {
                case > 0 when i == authors.Length - 1:
                    {
                        WriteBytes(" and "u8, writer);
                        break;
                    }

                case > 0:
                    {
                        WriteBytes(", "u8, writer);
                        break;
                    }
            }

            WriteName(authors[i], writer, invertFirstAuthor && i is 0);
        }
    }

    /// <summary>Writes a personal or institutional name.</summary>
    /// <param name="name">Name.</param>
    /// <param name="writer">Sink.</param>
    /// <param name="invert">Whether to render a two-part personal name surname first.</param>
    private static void WriteName(PersonName name, IBufferWriter<byte> writer, bool invert)
    {
        if (name.IsInstitutional)
        {
            WriteString(name.Literal, writer);
            return;
        }

        if (name.Given.Length is 0)
        {
            WriteString(name.Family, writer);
            return;
        }

        if (invert && name.Family.Length is not 0)
        {
            WriteString(name.Family, writer);
            WriteBytes(", "u8, writer);
            WriteString(name.Given, writer);
            return;
        }

        WriteString(name.Given, writer);
        WriteBytes(" "u8, writer);
        WriteString(name.Family, writer);
    }
}
