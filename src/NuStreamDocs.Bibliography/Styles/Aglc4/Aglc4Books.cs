// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Bibliography.Model;

namespace NuStreamDocs.Bibliography.Styles.Aglc4;

/// <summary>AGLC4 formatter for <see cref="EntryType.Book"/> and <see cref="EntryType.Chapter"/>.</summary>
/// <remarks>Form: <c>Author, *Title* (Publisher, Year)</c>.</remarks>
internal static class Aglc4Books
{
    /// <summary>Writes the citation per AGLC4 book rules directly to <paramref name="writer"/>.</summary>
    /// <param name="entry">Resolved entry.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="invertFirstAuthor">Whether to invert a personal name in the first author position.</param>
    internal static void Write(CitationEntry entry, IBufferWriter<byte> writer, bool invertFirstAuthor)
    {
        if (entry.Authors.Length > 0)
        {
            Aglc4Writer.WriteAuthors(entry.Authors, writer, invertFirstAuthor);
            Aglc4Writer.WriteBytes(", "u8, writer);
        }

        Aglc4Writer.WriteBytes("*"u8, writer);
        Aglc4Writer.WriteString(entry.Title, writer);
        Aglc4Writer.WriteBytes("*"u8, writer);

        WritePublisherBlock(entry, writer);
    }

    /// <summary>Writes the trailing <c> (Publisher, Year)</c> block.</summary>
    /// <param name="entry">Resolved entry.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void WritePublisherBlock(CitationEntry entry, IBufferWriter<byte> writer)
    {
        var hasPublisher = entry.Publisher.Length > 0;
        var hasYear = entry.Year is not 0;
        if (!hasPublisher && !hasYear)
        {
            return;
        }

        Aglc4Writer.WriteBytes(" ("u8, writer);
        if (hasPublisher)
        {
            Aglc4Writer.WriteString(entry.Publisher, writer);
            if (hasYear)
            {
                Aglc4Writer.WriteBytes(", "u8, writer);
            }
        }

        if (hasYear)
        {
            Aglc4Writer.WriteInt(entry.Year, writer);
        }

        Aglc4Writer.WriteBytes(")"u8, writer);
    }
}
