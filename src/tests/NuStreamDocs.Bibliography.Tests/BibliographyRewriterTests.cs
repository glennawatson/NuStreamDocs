// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using NuStreamDocs.Bibliography.Model;
using NuStreamDocs.Bibliography.Styles;

namespace NuStreamDocs.Bibliography.Tests;

/// <summary>Marker handling independent of citation style.</summary>
public class BibliographyRewriterTests
{
    /// <summary>Number of citations needed to exceed the initial pooled capacities.</summary>
    private const int CitationCount = 64;

    /// <summary>Malformed markers remain literal and do not consume footnote or bibliography slots.</summary>
    /// <param name="marker">Malformed marker.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("[label]")]
    [Arguments("[@first; nope]")]
    [Arguments("[@first extra]")]
    [Arguments("[@first;   ]")]
    [Arguments("[@, 10]")]
    public async Task PreservesMalformedMarkerAndRollsBackReferences(string marker)
    {
        var output = Rewrite($"{marker} [@last]", CreateDatabase(["first", "last"]));

        await Assert.That(output).IsEqualTo($"{marker} last\n\n[^bib-last]: last\n\n\n## Bibliography\n\n1. last\n");
    }

    /// <summary>An incomplete marker at the end of the page stays untouched.</summary>
    /// <param name="marker">Incomplete marker.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("[@")]
    [Arguments("[@last")]
    public async Task PreservesIncompleteMarker(string marker)
    {
        var output = Rewrite($"[@last] {marker}", CreateDatabase(["last"]));

        await Assert.That(output).StartsWith($"last {marker}\n\n");
    }

    /// <summary>A leading code region keeps its marker literal even when a later marker is resolved.</summary>
    /// <param name="code">Markdown code region.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("```text\n[@first]\n```\n")]
    [Arguments("`[@first]` ")]
    public async Task LeavesCodeIntact(string code)
    {
        var output = Rewrite($"{code}[@last]", CreateDatabase(["first", "last"]));

        await Assert.That(output).StartsWith($"{code}last\n\n");
        await Assert.That(output).DoesNotContain("[^bib-first]");
    }

    /// <summary>Missing markers are omitted and duplicate references share a bibliography entry.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreservesReferenceOrderAndDeduplicatesBibliography()
    {
        var output = Rewrite("[@unknown] [@doc:guide.v1/section, 17; @doc:guide.v1/section]", CreateDatabase(["doc:guide.v1/section"]));

        await Assert.That(output).IsEqualTo(
            " doc:guide.v1/section; doc:guide.v1/section\n\n"
            + "[^bib-doc:guide.v1/section]: doc:guide.v1/section\n"
            + "[^bib-doc:guide.v1/section]: doc:guide.v1/section\n\n\n"
            + "## Bibliography\n\n1. doc:guide.v1/section\n");
    }

    /// <summary>A style may emit footnotes without visible in-text references.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WritesFootnotesForSilentStyle()
    {
        var output = Rewrite("[@last,]", CreateDatabase(["last"]), true);

        await Assert.That(output).IsEqualTo("\n\n[^bib-last]: last\n\n\n## Bibliography\n\n1. last\n");
    }

    /// <summary>Citations stay ordered when the per-page state grows beyond its initial size.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PreservesAllReferencesWhenStateGrows()
    {
        var names = new string[CitationCount];
        var markers = new string[CitationCount];
        var notes = new string[CitationCount];
        var bibliography = new string[CitationCount];
        for (var i = 0; i < names.Length; i++)
        {
            var name = $"k{i + 1}";
            names[i] = name;
            markers[i] = $"[@{name}]";
            notes[i] = $"[^bib-{name}]: {name}\n";
            bibliography[i] = $"{i + 1}. {name}\n";
        }

        var output = Rewrite(string.Join(' ', markers), CreateDatabase(names));

        await Assert.That(output).IsEqualTo($"{string.Join(' ', names)}\n\n{string.Concat(notes)}\n\n## Bibliography\n\n{string.Concat(bibliography)}");
    }

    /// <summary>Trimming a bare pinpoint preserves its source-relative offset and value.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LocatorPointsToTrimmedBareNumber()
    {
        const int offset = 18;
        const int padding = 2;
        var locator = BibliographyRewriter.ParseLocator(" \t23  \t"u8, offset);

        await Assert.That(locator).IsEqualTo(new(LocatorKind.None, offset + padding, "23"u8.Length));
        await Assert.That(BibliographyRewriter.ParseLocator(" \t"u8, offset)).IsEqualTo(CitationLocator.None);
    }

    /// <summary>Creates a database with predictable citation keys.</summary>
    /// <param name="names">Citation keys.</param>
    /// <returns>The citation database.</returns>
    private static BibliographyDatabase CreateDatabase(string[] names)
    {
        var entries = new CitationEntry[names.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            entries[i] = new() { Id = Encoding.UTF8.GetBytes(names[i]), Type = EntryType.Other };
        }

        return new(entries);
    }

    /// <summary>Resolves citations with a style that echoes the citation key.</summary>
    /// <param name="source">Markdown source.</param>
    /// <param name="database">Citation keys.</param>
    /// <param name="silent">Whether the style emits nothing inline.</param>
    /// <returns>Rewritten markdown.</returns>
    private static string Rewrite(string source, BibliographyDatabase database, bool silent = false)
    {
        ArrayBufferWriter<byte> writer = new();
        _ = BibliographyRewriter.Rewrite(Encoding.UTF8.GetBytes(source), database, new KeyStyle(silent), null, writer);
        return Encoding.UTF8.GetString(writer.WrittenSpan);
    }

    /// <summary>Style that echoes citation keys and optionally omits in-text references.</summary>
    /// <param name="silent">Whether to suppress in-text references.</param>
    private sealed class KeyStyle(bool silent) : ICitationStyle
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "Key"u8;

        /// <inheritdoc/>
        public void WriteInText(CitationEntry entry, int footnoteNumber, IBufferWriter<byte> writer)
        {
            if (!silent)
            {
                writer.Write(entry.Id);
            }
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteFootnote(CitationEntry entry, CitationLocator locator, ReadOnlySpan<byte> source, IBufferWriter<byte> writer) => writer.Write(entry.Id);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteBibliography(CitationEntry entry, IBufferWriter<byte> writer) => writer.Write(entry.Id);
    }
}
