// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using CsCheck;
using NuStreamDocs.Bibliography.Model;
using NuStreamDocs.Bibliography.Styles.Aglc4;

namespace NuStreamDocs.Bibliography.Tests;

/// <summary>End-to-end shape tests for AGLC4 byte-writing formatters.</summary>
public class Aglc4StyleTests
{
    /// <summary>Publication year of the book fixture.</summary>
    private const int BookYear = 2018;

    /// <summary>Decision year of the Mabo fixture.</summary>
    private const int CaseYear = 1992;

    /// <summary>Publication year of the article and case fixtures.</summary>
    private const int PublicationYear = 2020;

    /// <summary>Year of the legislation fixture.</summary>
    private const int LegislationYear = 1979;

    /// <summary>Initial capacity for a short footnote.</summary>
    private const int FootnoteBufferCapacity = 64;

    /// <summary>Initial capacity for a bibliography entry.</summary>
    private const int BibliographyBufferCapacity = 128;

    /// <summary>Chapter title used for fallback type and locator assertions.</summary>
    private const string SampleTitle = "Public Archives";

    /// <summary>Book citations invert only the first personal author in bibliography order, never in footnotes.</summary>
    /// <returns>The generated citation checks.</returns>
    [Test]
    public async Task GeneratedBookCitationsKeepAuthorsInTheirOwnContext()
    {
        const int Samples = 64;
        const int MaximumWord = 18;
        var word = Gen.String[Gen.Char['a', 'z'], 1, MaximumWord];
        await Gen.Select(word, word, word, Gen.Bool).SampleAsync(
            static async (first, last, institution, corporate) =>
            {
                var named = PersonName.Of(first, last);
                var group = PersonName.Institutional(institution);
                var catalog = corporate ? $"{institution} and {first} {last}" : $"{last}, {first} and {institution}";
                var footnote = corporate ? $"{institution} and {first} {last}" : $"{first} {last} and {institution}";
                var entry = CreateEntry(EntryType.Book, SampleTitle) with { Authors = corporate ? [group, named] : [named, group] };
                await Assert.That(RenderBibliography(entry)).IsEqualTo($"{catalog}, *{SampleTitle}*");
                await Assert.That(RenderFootnote(entry)).IsEqualTo($"{footnote}, *{SampleTitle}*");
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>Book bibliographies invert the author; footnotes keep the author's name in its usual order.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BookRendersAglc4Form()
    {
        CitationEntry entry = new()
        {
            Id = [.. "x"u8],
            Type = EntryType.Book,
            Title = [.. "Change and Continuity"u8],
            Authors = [PersonName.Of("William", "Gummow")],
            Year = BookYear,
            Publisher = [.. "Federation Press"u8],
        };
        await Assert.That(RenderBibliography(entry))
            .IsEqualTo("Gummow, William, *Change and Continuity* (Federation Press, 2018)");
        await Assert.That(RenderFootnote(entry)).IsEqualTo("William Gummow, *Change and Continuity* (Federation Press, 2018)");
    }

    /// <summary>Cases italicize the case name and append the law-report series.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CaseRendersWithSeries()
    {
        CitationEntry entry = new()
        {
            Id = [.. "mabo"u8],
            Type = EntryType.LegalCase,
            Title = [.. "Mabo v Queensland (No 2)"u8],
            Year = CaseYear,
            LawReportSeries = [.. "(1992) 175 CLR 1"u8],
            MediumNeutralCitation = [.. "alternate reference"u8],
        };
        await Assert.That(RenderBibliography(entry)).IsEqualTo("*Mabo v Queensland (No 2)* (1992) 175 CLR 1");
    }

    /// <summary>Unreported cases use the neutral citation when available and otherwise use the supplied year.</summary>
    /// <param name="neutral">Optional medium-neutral citation.</param>
    /// <param name="expected">Expected rendered citation.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("[2020] HCA 1", "*Example v Agency* [2020] HCA 1")]
    [Arguments("", "*Example v Agency* (2020)")]
    public async Task WriteBibliography_UnreportedCase_UsesAvailableReference(string neutral, string expected)
    {
        var entry = CreateEntry(EntryType.LegalCase, "Example v Agency") with
        {
            Year = PublicationYear,
            MediumNeutralCitation = Encoding.UTF8.GetBytes(neutral),
        };

        await Assert.That(RenderBibliography(entry)).IsEqualTo(expected);
    }

    /// <summary>Articles wrap title in single quotes and italicize the journal.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ArticleRendersWithSingleQuotedTitle()
    {
        CitationEntry entry = new()
        {
            Id = [.. "smith"u8],
            Type = EntryType.ArticleJournal,
            Title = [.. "On Federalism"u8],
            Authors = [PersonName.Of("Anne", "Smith")],
            Year = PublicationYear,
            ContainerTitle = [.. "Australian Law Journal"u8],
            Volume = [.. "94"u8],
            Page = [.. "200"u8],
        };
        var output = RenderBibliography(entry);
        await Assert.That(output).StartsWith("Smith, Anne, ");
        await Assert.That(output).Contains("'On Federalism'");
        await Assert.That(output).Contains("*Australian Law Journal*");
        await Assert.That(output).Contains("94");
        await Assert.That(output).Contains("200");
        await Assert.That(RenderFootnote(entry)).StartsWith("Anne Smith, ");
    }

    /// <summary>Articles with no publication details keep the title without extra punctuation.</summary>
    /// <param name="type">Article category.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(EntryType.ArticleJournal)]
    [Arguments(EntryType.ArticleMagazine)]
    [Arguments(EntryType.ArticleNewspaper)]
    [Arguments(EntryType.Article)]
    public async Task WriteBibliography_ArticleWithoutDetails_QuotesTitle(EntryType type) =>
        await Assert.That(RenderBibliography(CreateEntry(type, SampleTitle))).IsEqualTo("'Public Archives'");

    /// <summary>Chapters, reports, and fallback entry types keep their book-style output.</summary>
    /// <param name="type">Entry category.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(EntryType.Chapter)]
    [Arguments(EntryType.Report)]
    [Arguments(EntryType.PaperConference)]
    [Arguments(EntryType.Manuscript)]
    [Arguments(EntryType.Other)]
    public async Task WriteBibliography_BookStyleEntry_JoinsDistinctAuthorShapes(EntryType type)
    {
        var entry = CreateEntry(type, SampleTitle) with
        {
            Authors = [PersonName.Institutional("Archive Office"), PersonName.Of(string.Empty, "Singh"), PersonName.Of("Chloë", "Pérez")],
            Publisher = [.. "City Press"u8],
        };

        await Assert.That(RenderBibliography(entry)).IsEqualTo("Archive Office, Singh and Chloë Pérez, *Public Archives* (City Press)");
    }

    /// <summary>Only the first personal author is inverted in a bibliography with multiple authors.</summary>
    /// <param name="includeInstitution">Whether an institution is between the first and last author.</param>
    /// <param name="bibliographyAuthors">Expected author text in the bibliography.</param>
    /// <param name="footnoteAuthors">Expected author text in a footnote.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false, "Pérez, Chloë and Ina Singh", "Chloë Pérez and Ina Singh")]
    [Arguments(true, "Pérez, Chloë, Archive Office and Ina Singh", "Chloë Pérez, Archive Office and Ina Singh")]
    public async Task WriteBibliography_MultipleAuthors_InvertsOnlyFirst(bool includeInstitution, string bibliographyAuthors, string footnoteAuthors)
    {
        var first = PersonName.Of("Chloë", "Pérez");
        var last = PersonName.Of("Ina", "Singh");
        var entry = CreateEntry(EntryType.Book, SampleTitle) with
        {
            Authors = includeInstitution ? [first, PersonName.Institutional("Archive Office"), last] : [first, last],
        };

        await Assert.That(RenderBibliography(entry)).IsEqualTo($"{bibliographyAuthors}, *Public Archives*");
        await Assert.That(RenderFootnote(entry)).IsEqualTo($"{footnoteAuthors}, *Public Archives*");
    }

    /// <summary>A name with just one part does not gain a name separator in a bibliography.</summary>
    /// <param name="given">Given name.</param>
    /// <param name="family">Surname.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("", "Singh")]
    [Arguments("Chloë", "")]
    public async Task WriteBibliography_OnePartName_PreservesFootnoteName(string given, string family)
    {
        var entry = CreateEntry(EntryType.Report, SampleTitle) with { Authors = [PersonName.Of(given, family)] };

        await Assert.That(RenderBibliography(entry)).IsEqualTo(RenderFootnote(entry));
    }

    /// <summary>Any supplied integer year renders in invariant decimal without a publisher.</summary>
    /// <param name="year">Value at the edge of the input type.</param>
    /// <param name="expected">Expected bibliography output.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(int.MinValue, "*Public Archives* (-2147483648)")]
    [Arguments(int.MaxValue, "*Public Archives* (2147483647)")]
    public async Task WriteBibliography_YearAtIntegerLimit_PreservesValue(int year, string expected) =>
        await Assert.That(RenderBibliography(CreateEntry(EntryType.Book, SampleTitle) with { Year = year })).IsEqualTo(expected);

    /// <summary>Thesis context joins only the supplied note, institution, and year.</summary>
    /// <param name="note">Optional degree information.</param>
    /// <param name="publisher">Optional institution.</param>
    /// <param name="year">Year, or zero for unknown.</param>
    /// <param name="expected">Expected suffix after the title.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("", "", 0, "")]
    [Arguments("PhD Thesis", "", 0, " (PhD Thesis)")]
    [Arguments("", "State University", 0, " (State University)")]
    [Arguments("", "", PublicationYear, " (2020)")]
    [Arguments("PhD Thesis", "State University", PublicationYear, " (PhD Thesis, State University, 2020)")]
    public async Task WriteBibliography_ThesisWithOptionalContext_JoinsPresentFields(string note, string publisher, int year, string expected)
    {
        var entry = CreateEntry(EntryType.Thesis, SampleTitle) with
        {
            Note = Encoding.UTF8.GetBytes(note),
            Publisher = Encoding.UTF8.GetBytes(publisher),
            Year = year,
        };
        var author = entry with { Authors = [PersonName.Of("Anne", "Riley")] };

        await Assert.That(RenderBibliography(entry)).IsEqualTo($"'*Public Archives*'{expected}");
        await Assert.That(RenderBibliography(author)).IsEqualTo($"Riley, Anne, '*Public Archives*'{expected}");
    }

    /// <summary>Webpage formatting keeps the site name, date, and URL only when supplied.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteBibliography_Webpage_FormatsAvailableDetails()
    {
        var bare = CreateEntry(EntryType.Webpage, SampleTitle);
        var full = bare with
        {
            Authors = [PersonName.Institutional("State Library")],
            ContainerTitle = [.. "Library News"u8],
            Url = [.. "https://library.example.test/archives"u8],
            Year = PublicationYear,
        };

        await Assert.That(RenderBibliography(bare)).IsEqualTo("'Public Archives' (Web Page)");
        await Assert.That(RenderBibliography(full)).IsEqualTo("State Library, 'Public Archives', *Library News* (Web Page, 2020) <https://library.example.test/archives>");
        await Assert.That(RenderBibliography(bare with { Authors = [PersonName.Of("Anne", "Riley")] })).IsEqualTo("Riley, Anne, 'Public Archives' (Web Page)");
    }

    /// <summary>A treaty leaves missing details out and retains any caller-supplied note.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteBibliography_Treaty_FormatsAvailableDetails()
    {
        var bare = CreateEntry(EntryType.Treaty, "Coastal Convention");
        var withDetails = bare with { Year = PublicationYear, Note = [.. "signed in Example City"u8] };

        await Assert.That(RenderBibliography(bare)).IsEqualTo("*Coastal Convention*");
        await Assert.That(RenderBibliography(withDetails)).IsEqualTo("*Coastal Convention* (2020), signed in Example City");
    }

    /// <summary>Legislation italicizes the title and includes jurisdiction.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LegislationRendersAglc4Form()
    {
        CitationEntry entry = new() { Id = [.. "hca-act"u8], Type = EntryType.Legislation, Title = [.. "High Court of Australia Act 1979"u8], Jurisdiction = [.. "Cth"u8], Year = LegislationYear };
        var output = RenderBibliography(entry);
        await Assert.That(output).IsEqualTo("*High Court of Australia Act 1979* (Cth)");
        await Assert.That(RenderBibliography(entry with { Jurisdiction = [] })).IsEqualTo("*High Court of Australia Act 1979*");
    }

    /// <summary>Pinpoint locator on a footnote emits the AGLC4 prefix.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FootnoteAppendsLocator()
    {
        CitationEntry entry = new() { Id = [.. "x"u8], Type = EntryType.Book, Title = [.. "T"u8] };
        byte[] source = [.. "23"u8];
        CitationLocator locator = new(LocatorKind.Page, 0, source.Length);
        ArrayBufferWriter<byte> sink = new(FootnoteBufferCapacity);
        Aglc4Style.Instance.WriteFootnote(entry, locator, source, sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).EndsWith(" 23");
    }

    /// <summary>Paragraph locator wraps the value in square brackets.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FootnoteParagraphLocatorIsBracketed()
    {
        CitationEntry entry = new() { Id = [.. "x"u8], Type = EntryType.Book, Title = [.. "T"u8] };
        byte[] source = [.. "12"u8];
        CitationLocator locator = new(LocatorKind.Paragraph, 0, source.Length);
        ArrayBufferWriter<byte> sink = new(FootnoteBufferCapacity);
        Aglc4Style.Instance.WriteFootnote(entry, locator, source, sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).EndsWith(" [12]");
    }

    /// <summary>Each locator reads only its value slice and adds the matching prefix.</summary>
    /// <param name="kind">Locator category.</param>
    /// <param name="expected">Expected value with prefix, if any.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(LocatorKind.None, "23")]
    [Arguments(LocatorKind.Page, "23")]
    [Arguments(LocatorKind.Paragraph, "[23]")]
    [Arguments(LocatorKind.Line, "l 23")]
    [Arguments(LocatorKind.Chapter, "ch 23")]
    [Arguments(LocatorKind.Section, "s 23")]
    [Arguments(LocatorKind.Schedule, "sch 23")]
    [Arguments(LocatorKind.Article, "art 23")]
    [Arguments(LocatorKind.Other, "23")]
    public async Task WriteFootnote_LocatorWithOffset_WritesOnlyItsValue(LocatorKind kind, string expected)
    {
        const int ValueLength = 2;
        var entry = CreateEntry(EntryType.Book, SampleTitle);
        ArrayBufferWriter<byte> sink = new(FootnoteBufferCapacity);
        Aglc4Style.Instance.WriteFootnote(entry, new(kind, 1, ValueLength), "(23), 99"u8, sink);

        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo($"*Public Archives* {expected}");
    }

    /// <summary>A footnote with no locator emits no trailing space or source bytes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteFootnote_EmptyLocator_WritesOnlyCitation()
    {
        ArrayBufferWriter<byte> sink = new(FootnoteBufferCapacity);
        Aglc4Style.Instance.WriteFootnote(CreateEntry(EntryType.Book, SampleTitle), CitationLocator.None, "unrelated"u8, sink);

        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo("*Public Archives*");
    }

    /// <summary>Style name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StyleNameIsAglc4() =>
        await Assert.That(Aglc4Style.Instance.Name.SequenceEqual("AGLC4"u8)).IsTrue();

    /// <summary>Creates a minimal citation with no optional fields set.</summary>
    /// <param name="type">Entry category.</param>
    /// <param name="title">Citation title.</param>
    /// <returns>The test entry.</returns>
    private static CitationEntry CreateEntry(EntryType type, string title) =>
        new() { Id = [.. "fixture"u8], Type = type, Title = Encoding.UTF8.GetBytes(title) };

    /// <summary>Renders <paramref name="entry"/> via <see cref="Aglc4Style"/>'s bibliography path and decodes the UTF-8 result.</summary>
    /// <param name="entry">Resolved entry.</param>
    /// <returns>Decoded markdown line.</returns>
    private static string RenderBibliography(CitationEntry entry)
    {
        ArrayBufferWriter<byte> sink = new(BibliographyBufferCapacity);
        Aglc4Style.Instance.WriteBibliography(entry, sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }

    /// <summary>Renders a footnote without a locator.</summary>
    /// <param name="entry">Resolved entry.</param>
    /// <returns>Decoded Markdown line.</returns>
    private static string RenderFootnote(CitationEntry entry)
    {
        ArrayBufferWriter<byte> sink = new(FootnoteBufferCapacity);
        Aglc4Style.Instance.WriteFootnote(entry, CitationLocator.None, default, sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
