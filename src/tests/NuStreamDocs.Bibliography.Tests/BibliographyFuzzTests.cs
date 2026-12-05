// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Bibliography.Csl;
using NuStreamDocs.Bibliography.Model;
using NuStreamDocs.Bibliography.Styles.Aglc4;

namespace NuStreamDocs.Bibliography.Tests;

/// <summary>Checks synthetic CSL records and AGLC4 output from generated citation markers.</summary>
public class BibliographyFuzzTests
{
    /// <summary>Maximum generated citation key component length.</summary>
    private const int NameLength = 18;

    /// <summary>Number of generated cases per property.</summary>
    private const int Samples = 128;

    /// <summary>Earliest year in the synthetic publication dates.</summary>
    private const int FirstYear = 1900;

    /// <summary>Latest year in the synthetic publication dates.</summary>
    private const int LastYear = 2100;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>A CSL book's date, UTF-8 title and personal or institutional author survive database lookup and formatting.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CslRecordsPreserveAuthorDateAndEscapedTitle() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Int[FirstYear, LastYear], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, year, institutional, escaped) = sample;
                    var id = $"book-{name}";
                    var title = escaped ? $"Caf\\u00E9 {name}" : $"Café {name}";
                    var author = institutional
                        ? $$"""{"literal":"Archive {{name}}"}"""
                        : $$"""{"given":"Alex","family":"Reader{{name}}"}""";
                    var json = $$"""[{"id":"{{id}}","type":"book","title":"{{title}}","author":[{{author}}],"issued":{"date-parts":[[{{year}}]]},"publisher":"Local Press"}]""";
                    var entries = CslJsonLoader.Parse(Encoding.UTF8.GetBytes(json));
                    var lookup = new BibliographyDatabase(entries);
                    if (!lookup.TryGet(Encoding.UTF8.GetBytes(id), out var book) || book.Year != year
                        || book.Type != EntryType.Book || book.Authors is not [var first] || first.IsInstitutional != institutional)
                    {
                        return false;
                    }

                    var writer = new ArrayBufferWriter<byte>();
                    Aglc4Style.Instance.WriteBibliography(book, writer);
                    var expected = institutional ? $"Archive {name}" : $"Reader{name}, Alex";
                    return Encoding.UTF8.GetString(writer.WrittenSpan) == $"{expected}, *Café {name}* (Local Press, {year})";
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Multi-citation order, pinpoints, code literals and the missing-citation callback are kept distinct.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CitationRewritePreservesSourceOrderAndPinpoints() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Int[1, int.MaxValue], Gen.Bool)
            .Sample(
                static sample =>
                {
                    const int Date = 2000;
                    var (name, pinpoint, reverse) = sample;
                    var caseKey = $"case-{name}";
                    var bookKey = $"book-{name}";
                    var missing = $"missing-{name}";
                    var database = new BibliographyDatabaseBuilder()
                        .AddBook(Encoding.UTF8.GetBytes(bookKey), "Local Archives"u8.ToArray(), PersonName.Of("Alex", "Reader"), Date, "Local Press"u8.ToArray())
                        .AddCase(Encoding.UTF8.GetBytes(caseKey), "Example v Archive"u8.ToArray(), "[2000] HCA 1"u8.ToArray(), Date)
                        .Build();
                    var caseCitation = $"@{caseKey}, para {pinpoint}";
                    var bookCitation = $"@{bookKey}, p {pinpoint}";
                    var citations = reverse ? $"{bookCitation}; {caseCitation}" : $"{caseCitation}; {bookCitation}";
                    var code = $"Example {name}: `[@{missing}]`";
                    var source = Encoding.UTF8.GetBytes($"{code} [{citations}] [@{missing}]");
                    var output = new ArrayBufferWriter<byte>();
                    List<string> notFound = [];
                    return BibliographyRewriter.Rewrite(source, database, Aglc4Style.Instance, notFound.Add, output)
                        && notFound is [var reported] && reported == missing
                        && CheckCitations(Encoding.UTF8.GetString(output.WrittenSpan), code, caseKey, bookKey, pinpoint, reverse);
                },
                seed: Seed,
                iter: Samples,
                threads: 1);

    /// <summary>Checks the resolved in-text markers and their separately formatted footnotes and bibliography.</summary>
    /// <param name="output">The rewritten Markdown.</param>
    /// <param name="code">The original inline-code citation literal.</param>
    /// <param name="caseKey">Key of the generated case.</param>
    /// <param name="bookKey">Key of the generated book.</param>
    /// <param name="pinpoint">Number used in paragraph and page locators.</param>
    /// <param name="reverse">Whether the book was cited first.</param>
    /// <returns>True when the entries retain the expected shape and order.</returns>
    private static bool CheckCitations(string output, string code, string caseKey, string bookKey, int pinpoint, bool reverse)
    {
        var caseMarker = $"[^bib-{caseKey}]";
        var bookMarker = $"[^bib-{bookKey}]";
        var refs = reverse ? $"{bookMarker}; {caseMarker}" : $"{caseMarker}; {bookMarker}";
        var first = reverse ? "Reader, Alex," : "*Example v Archive*";
        return output.StartsWith($"{code} {refs}", StringComparison.Ordinal)
            && output.Contains($"{caseMarker}: *Example v Archive* [2000] HCA 1 [{pinpoint}]", StringComparison.Ordinal)
            && output.Contains($"{bookMarker}: Alex Reader, *Local Archives* (Local Press, 2000) {pinpoint}", StringComparison.Ordinal)
            && output.Contains($"## Bibliography\n\n1. {first}", StringComparison.Ordinal);
    }
}
