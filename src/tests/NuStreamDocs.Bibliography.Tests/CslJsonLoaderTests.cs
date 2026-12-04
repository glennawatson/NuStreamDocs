// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using NuStreamDocs.Bibliography.Csl;
using NuStreamDocs.Bibliography.Model;

namespace NuStreamDocs.Bibliography.Tests;

/// <summary>CSL-JSON parser — round-trips canonical CSL fields into <see cref="CitationEntry"/>.</summary>
public class CslJsonLoaderTests
{
    /// <summary>Publication year of the book fixture.</summary>
    private const int BookYear = 2018;

    /// <summary>A book entry round-trips through the loader.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BookEntryParses()
    {
        var json =
            """[{"id":"g","type":"book","title":"Change and Continuity","author":[{"family":"Gummow","given":"William"}],"issued":{"date-parts":[[2018]]},"publisher":"Federation Press"}]"""u8;
        var entries = CslJsonLoader.Parse(json.ToArray());
        await Assert.That(entries).HasSingleItem();
        var e = entries[0];
        await Assert.That(e.Id.AsSpan().SequenceEqual("g"u8)).IsTrue();
        await Assert.That(e.Type).IsEqualTo(EntryType.Book);
        await Assert.That(e.Title.AsSpan().SequenceEqual("Change and Continuity"u8)).IsTrue();
        await Assert.That(e.Year).IsEqualTo(BookYear);
        await Assert.That(e.Authors).HasSingleItem();
        await Assert.That(e.Authors[0].Family.AsSpan().SequenceEqual("Gummow"u8)).IsTrue();
    }

    /// <summary>A legal case entry maps the CSL <c>legal_case</c> + <c>references</c> fields.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LegalCaseEntryParses()
    {
        var json = """
                   [{"id":"mabo","type":"legal_case","title":"Mabo v Queensland (No 2)","references":"(1992) 175 CLR 1","issued":{"date-parts":[[1992]]}}]
                   """u8;
        var entries = CslJsonLoader.Parse(json.ToArray());
        await Assert.That(entries[0].Type).IsEqualTo(EntryType.LegalCase);
        await Assert.That(entries[0].LawReportSeries.AsSpan().SequenceEqual("(1992) 175 CLR 1"u8)).IsTrue();
    }

    /// <summary>Entries without an id are dropped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingIdIsDropped()
    {
        var json = """[{"type":"book","title":"No Id"}]"""u8;
        var entries = CslJsonLoader.Parse(json.ToArray());
        await Assert.That(entries).IsEmpty();
    }

    /// <summary>An empty array yields an empty list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyArrayYieldsEmpty()
    {
        var entries = CslJsonLoader.Parse((byte[])[.. "[]"u8]);
        await Assert.That(entries).IsEmpty();
    }

    /// <summary>Only object items in the root array represent citation entries.</summary>
    /// <returns>A task representing the test.</returns>
    [Test]
    public async Task Parse_MixedRootItems_SkipsNonObjects()
    {
        var entries = CslJsonLoader.Parse((byte[])[.. """[null,[{"id":"nested"}],{"id":"kept"}]"""u8]);

        await Assert.That(entries).HasSingleItem();
        await Assert.That(entries[0].Id.AsSpan().SequenceEqual("kept"u8)).IsTrue();
    }

    /// <summary>A non-array document has no CSL entries.</summary>
    /// <returns>A task representing the test.</returns>
    [Test]
    public async Task Parse_ObjectRoot_ReturnsNoEntries() =>
        await Assert.That(CslJsonLoader.Parse((byte[])[.. "{}"u8])).IsEmpty();

    /// <summary>A truncated array is diagnosed rather than returning a partial bibliography.</summary>
    /// <returns>A task representing the test.</returns>
    [Test]
    public async Task Parse_TruncatedInput_ThrowsJsonException()
    {
        var truncated = "[{\"id\":\"broken\""u8.ToArray();
        var error = await Assert.That(() => CslJsonLoader.Parse(truncated)).Throws<Exception>();

        await Assert.That(error is JsonException).IsTrue();
    }

    /// <summary>Malformed date parts do not consume the following citation or unrelated fields.</summary>
    /// <param name="parts">Date parts without a valid initial year.</param>
    /// <returns>A task representing the test.</returns>
    [Test]
    [Arguments("false")]
    [Arguments("[]")]
    [Arguments("[[]]")]
    [Arguments("[false,[2001]]")]
    [Arguments("[[null]]")]
    [Arguments("[[2147483648]]")]
    public async Task Parse_MissingOrInvalidYear_PreservesFollowingFields(string parts)
    {
        const int CitationCount = 2;
        var json = $$"""[{"id":"one","issued":{"date-parts":{{parts}},"extra":[0]},"title":"First"},{"id":"two","title":"Second"}]""";
        var entries = CslJsonLoader.Parse(Encoding.UTF8.GetBytes(json));

        await Assert.That(entries.Count).IsEqualTo(CitationCount);
        await Assert.That(entries[0].Year).IsEqualTo(0);
        await Assert.That(entries[0].Title.AsSpan().SequenceEqual("First"u8)).IsTrue();
    }

    /// <summary>Later month, day, and date-range values do not replace the first year.</summary>
    /// <returns>A task representing the test.</returns>
    [Test]
    public async Task Parse_DateRange_UsesFirstYear()
    {
        var json = """[{"id":"dated","issued":{"circa":true,"date-parts":[[2018,3,12],[2020]]}}]"""u8;
        var entries = CslJsonLoader.Parse(json.ToArray());

        await Assert.That(entries[0].Year).IsEqualTo(BookYear);
    }

    /// <summary>CSL editors accept personal names and organizations in order.</summary>
    /// <returns>A task representing the test.</returns>
    [Test]
    public async Task Parse_EditorsAndUnexpectedItems_KeepsValidNamesInOrder()
    {
        const int EditorCount = 2;
        var json = """
                   [{"id":"team","type":"b\u006fok","title":"","author":false,
                     "editor":[null,{"family":"López","given":"","suffix":"Jr","unsupported":{"value":1}},
                               false,{"literal":"Research Group"}],"issued":[],"unused":{"id":"other"}}]
                   """u8;
        var entry = CslJsonLoader.Parse(json.ToArray())[0];

        await Assert.That(entry.Editors.Length).IsEqualTo(EditorCount);
        await Assert.That(entry.Type).IsEqualTo(EntryType.Book);
        await Assert.That(entry.Editors[0].Suffix.AsSpan().SequenceEqual("Jr"u8)).IsTrue();
        await Assert.That(entry.Editors[1].Literal.AsSpan().SequenceEqual("Research Group"u8)).IsTrue();
        await Assert.That(entry.Authors).IsEmpty();
        await Assert.That(entry.Title).IsEmpty();
    }

    /// <summary>Non-string field values do not masquerade as nested citation fields.</summary>
    /// <returns>A task representing the test.</returns>
    [Test]
    public async Task Parse_NestedInvalidStringValues_DoesNotReadThemAsTopLevelFields()
    {
        var json = """[{"id":"outer","type":7,"title":{"id":"nested"},"author":[{"given":[1],"family":"Li"}],"note":"keep"}]"""u8;
        var entry = CslJsonLoader.Parse(json.ToArray())[0];

        await Assert.That(entry.Id.AsSpan().SequenceEqual("outer"u8)).IsTrue();
        await Assert.That(entry.Authors[0].Family.AsSpan().SequenceEqual("Li"u8)).IsTrue();
        await Assert.That(entry.Note.AsSpan().SequenceEqual("keep"u8)).IsTrue();
    }

    /// <summary>Optional publication details are available to citation styles.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Parse_PublicationDetails_PreservesFields()
    {
        var entries = CslJsonLoader.Parse("""
            [{"id":"x","title-short":"Guide","container-title":"Journal","publisher-place":"Melbourne","volume":"4","issue":"2",
              "page":"12–18","URL":"https://example.test/guide","DOI":"10.1000/guide","note":"Second edition"}]
            """u8.ToArray());
        var entry = entries[0];

        await Assert.That(entry.ShortTitle.AsSpan().SequenceEqual("Guide"u8)).IsTrue();
        await Assert.That(entry.ContainerTitle.AsSpan().SequenceEqual("Journal"u8)).IsTrue();
        await Assert.That(entry.PublisherPlace.AsSpan().SequenceEqual("Melbourne"u8)).IsTrue();
        await Assert.That(entry.Volume.AsSpan().SequenceEqual("4"u8)).IsTrue();
        await Assert.That(entry.Issue.AsSpan().SequenceEqual("2"u8)).IsTrue();
        await Assert.That(entry.Page.AsSpan().SequenceEqual("12–18"u8)).IsTrue();
        await Assert.That(entry.Url.AsSpan().SequenceEqual("https://example.test/guide"u8)).IsTrue();
        await Assert.That(entry.Doi.AsSpan().SequenceEqual("10.1000/guide"u8)).IsTrue();
        await Assert.That(entry.Note.AsSpan().SequenceEqual("Second edition"u8)).IsTrue();
    }

    /// <summary>Legal details remain separate and empty name arrays stay empty.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Parse_LegalDetails_PreservesFields()
    {
        var entries = CslJsonLoader.Parse("""
            [{"id":"x","type":"legal_case","authority":"High Court","jurisdiction":"Cth",
              "references":"CLR","number":"[2025] HCA 1","author":[]}]
            """u8.ToArray());
        var entry = entries[0];

        await Assert.That(entry.Court.AsSpan().SequenceEqual("High Court"u8)).IsTrue();
        await Assert.That(entry.Jurisdiction.AsSpan().SequenceEqual("Cth"u8)).IsTrue();
        await Assert.That(entry.LawReportSeries.AsSpan().SequenceEqual("CLR"u8)).IsTrue();
        await Assert.That(entry.MediumNeutralCitation.AsSpan().SequenceEqual("[2025] HCA 1"u8)).IsTrue();
        await Assert.That(entry.Authors).IsEmpty();
    }

    /// <summary>An unknown CSL type falls through to <see cref="EntryType.Other"/>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnknownTypeBecomesOther()
    {
        var json = """[{"id":"x","type":"some-future-type","title":"T"}]"""u8;
        var entries = CslJsonLoader.Parse(json.ToArray());
        await Assert.That(entries[0].Type).IsEqualTo(EntryType.Other);
    }

    /// <summary>LoadFile reads from disk.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LoadFile_reads_from_disk()
    {
        var directory = Directory.CreateTempSubdirectory();
        var path = Path.Combine(directory.FullName, "bibliography.json");
        try
        {
            await File.WriteAllTextAsync(path, """[{"id":"f","type":"book","title":"File"}]""");
            var entries = CslJsonLoader.LoadFile(path);
            await Assert.That(entries).HasSingleItem();
            await Assert.That(entries[0].Id.AsSpan().SequenceEqual("f"u8)).IsTrue();
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
