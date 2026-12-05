// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Bibliography.Model;
using NuStreamDocs.Bibliography.Styles.Aglc4;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Bibliography.Tests;

/// <summary>Pandoc-style citation marker grammar — single, multi, locator-bearing, escape-into-code — verified end-to-end through the rewriter so the single-pass walker stays honest.</summary>
public class CitationMarkerScannerTests
{
    /// <summary>Footnote reference emitted when the Mabo citation resolves.</summary>
    private const string MaboReference = "[^bib-mabo]";

    /// <summary>Decision year of the Mabo fixture.</summary>
    private const int CaseYear = 1992;

    /// <summary>Publication year of the article and case fixtures.</summary>
    private const int PublicationYear = 2020;

    /// <summary>Capacity multiplier for expanded citation output.</summary>
    private const int OutputCapacityMultiplier = 4;

    /// <summary>Minimum initial capacity for rendered output.</summary>
    private const int MinimumBufferCapacity = 16;

    /// <summary>A bare <c>[@key]</c> marker resolves into a footnote reference and emits a Bibliography section with a single entry.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SingleKeyIsRecognized()
    {
        var output = Render("see [@mabo] for context");
        await Assert.That(output).Contains(MaboReference);
        await Assert.That(output).Contains("## Bibliography");
    }

    /// <summary>A locator label and value are split correctly and the AGLC4 prefix appears in the footnote definition.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LocatorWithLabelIsClassified()
    {
        var output = Render("[@mabo, p 23]");
        await Assert.That(output).Contains("[^bib-mabo]:");
        await Assert.That(output).Contains(" 23");
    }

    /// <summary>Multi-cite <c>[@a; @b]</c> emits two footnote references separated by <c>"; "</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MultiCiteSplitsOnSemicolon()
    {
        var output = Render("[@one; @two]");
        await Assert.That(output).Contains("[^bib-one]");
        await Assert.That(output).Contains("[^bib-two]");
        await Assert.That(output).Contains("; ");
    }

    /// <summary>Markers inside fenced code blocks are skipped — only the outside marker resolves.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FencedCodeIsSkipped()
    {
        var output = Render("Example:\n~~~md\n[@mabo]\n~~~\n[@yes]\n");
        await Assert.That(output).Contains("~~~md\n[@mabo]\n~~~");
        await Assert.That(output).DoesNotContain(MaboReference);
        await Assert.That(output).Contains("[^bib-yes]");
    }

    /// <summary>Markers inside inline code spans are skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InlineCodeIsSkipped()
    {
        var output = Render("See ~@mabo] and `[@mabo]` and [@real]");
        await Assert.That(output).Contains("~@mabo] and `[@mabo]`");
        await Assert.That(output).DoesNotContain(MaboReference);
        await Assert.That(output).Contains("[^bib-real]");
    }

    /// <summary>Locator value with a hyphen range is preserved in the footnote definition.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LocatorRangeIsPreserved()
    {
        var output = Render("[@mabo, pp 23-25]");
        await Assert.That(output).Contains("23-25");
    }

    /// <summary>An unrecognized label round-trips through <see cref="LocatorKind.Other"/> — both label and value land verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnknownLabelIsOther()
    {
        var output = Render("[@mabo, foo 9]");
        await Assert.That(output).Contains("foo 9");
    }

    /// <summary>An empty source produces no markers and no Bibliography section.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptySourceProducesNothing()
    {
        var output = Render(string.Empty);
        await Assert.That(output).IsEqualTo(string.Empty);
        await Assert.That(output).DoesNotContain("Bibliography");
    }

    /// <summary>Renders <paramref name="markdown"/> through the bibliography plugin against a fixed three-entry database and returns the UTF-8 result as a string.</summary>
    /// <param name="markdown">Source markdown.</param>
    /// <returns>Rendered output.</returns>
    private static string Render(string markdown)
    {
        var db = new BibliographyDatabaseBuilder()
            .AddCase([.. "mabo"u8], [.. "Mabo v Queensland (No 2)"u8], [.. "(1992) 175 CLR 1"u8], CaseYear)
            .AddCase([.. "one"u8], [.. "Case One"u8], [.. "[2020] 1"u8], PublicationYear)
            .AddCase([.. "two"u8], [.. "Case Two"u8], [.. "[2020] 2"u8], PublicationYear)
            .AddCase([.. "yes"u8], [.. "Case Yes"u8], [.. "[2020] 3"u8], PublicationYear)
            .AddCase([.. "real"u8], [.. "Case Real"u8], [.. "[2020] 4"u8], PublicationYear)
            .Build();
        BibliographyOptions options = new(db, Aglc4Style.Instance, false);
        BibliographyPlugin plugin = new(options);
        ArrayBufferWriter<byte> sink = new(Math.Max(markdown.Length * OutputCapacityMultiplier, MinimumBufferCapacity));
        PagePreRenderContext ctx = new("p.md", Encoding.UTF8.GetBytes(markdown), sink);
        plugin.PreRender(in ctx);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
