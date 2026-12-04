// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Bibliography.Model;

namespace NuStreamDocs.Bibliography.Styles.Aglc4;

/// <summary>Australian Guide to Legal Citation (4th ed) formatting rules.</summary>
[System.Diagnostics.DebuggerDisplay("Aglc4Style: {Name}")]
public sealed class Aglc4Style : ICitationStyle
{
    /// <summary>Gets the singleton instance.</summary>
    public static Aglc4Style Instance { get; } = new();

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Name => "AGLC4"u8;

    /// <inheritdoc/>
    public void WriteInText(CitationEntry entry, int footnoteNumber, IBufferWriter<byte> writer)
    {
        Aglc4Writer.WriteBytes("[^bib-"u8, writer);
        Aglc4Writer.WriteString(entry.Id, writer);
        Aglc4Writer.WriteBytes("]"u8, writer);
    }

    /// <inheritdoc/>
    public void WriteFootnote(
        CitationEntry entry,
        CitationLocator locator,
        ReadOnlySpan<byte> source,
        IBufferWriter<byte> writer)
    {
        WriteCore(entry, writer, invertFirstAuthor: false);
        if (!locator.HasValue)
        {
            return;
        }

        Aglc4Writer.WriteBytes(" "u8, writer);
        Aglc4Pinpoint.Write(locator, source, writer);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteBibliography(CitationEntry entry, IBufferWriter<byte> writer) => WriteCore(entry, writer, invertFirstAuthor: true);

    /// <summary>Writes the bare citation (no locator) per AGLC4 rules for the entry's type.</summary>
    /// <param name="entry">Resolved entry.</param>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="invertFirstAuthor">Whether to invert a personal name in the first author position.</param>
    private static void WriteCore(CitationEntry entry, IBufferWriter<byte> writer, bool invertFirstAuthor)
    {
        switch (entry.Type)
        {
            case EntryType.Book or EntryType.Chapter:
                {
                    Aglc4Books.Write(entry, writer, invertFirstAuthor);
                    return;
                }

            case EntryType.ArticleJournal or EntryType.ArticleMagazine or EntryType.ArticleNewspaper or EntryType.Article:
                {
                    Aglc4Articles.Write(entry, writer, invertFirstAuthor);
                    return;
                }

            case EntryType.LegalCase:
                {
                    Aglc4Cases.Write(entry, writer);
                    return;
                }

            case EntryType.Legislation:
                {
                    Aglc4Legislation.Write(entry, writer);
                    return;
                }

            case EntryType.Treaty:
                {
                    Aglc4Treaties.Write(entry, writer);
                    return;
                }

            case EntryType.Report:
                {
                    Aglc4Reports.Write(entry, writer, invertFirstAuthor);
                    return;
                }

            case EntryType.Thesis:
                {
                    Aglc4Thesis.Write(entry, writer, invertFirstAuthor);
                    return;
                }

            case EntryType.Webpage:
                {
                    Aglc4Webpages.Write(entry, writer, invertFirstAuthor);
                    return;
                }

            default:
                {
                    Aglc4Generic.Write(entry, writer, invertFirstAuthor);
                    return;
                }
        }
    }
}
