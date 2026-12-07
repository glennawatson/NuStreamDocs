// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Glossary.Tests;

/// <summary>Checks glossary data, index output, and whole-term prose matching.</summary>
public class GlossaryFuzzTests
{
    /// <summary>Maximum generated term or title component length.</summary>
    private const int NameLength = 16;

    /// <summary>Number of generated markup cases per property.</summary>
    private const int HtmlSamples = 128;

    /// <summary>Number of generated glossary file fixtures.</summary>
    private const int FileSamples = 24;

    /// <summary>Maximum generated slug input size, including arbitrary non-ASCII bytes.</summary>
    private const int SlugInputLength = 384;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Shared initials retain longest-first priority and only consume terms actually linked on this page.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SharedInitialsPreserveMatchingPriority() =>
        Gen.Select(Gen.Int[120, 144], Gen.Bool, Gen.String[Gen.Char.AlphaNumeric, 1, NameLength])
            .Sample(CheckSharedInitials, seed: Seed, iter: HtmlSamples, threads: 1);

    /// <summary>YAML and JSON entries override programmatic definitions, then order by page and matching needs.</summary>
    /// <param name="cancellationToken">Cancellation for local file reads and writes.</param>
    /// <returns>The asynchronous verification.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task FileMergesPreserveIndexOrdering(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Bool)
            .SampleAsync(
                sample => CheckGlossaryFileAsync(sample, cancellationToken),
                seed: Seed,
                iter: FileSamples,
                threads: 1);

    /// <summary>A greater-than sign inside a quoted attribute does not expose its contents to prose matching.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void QuotedAttributesDoNotConsumeFirstProseOccurrence() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, NameLength], Gen.Bool, Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (name, singleQuote, firstOnly) = sample;
                    var term = $"Term{name}";
                    var quote = singleQuote ? '\'' : '"';
                    var opener = $"<p title={quote}{name} > {term} detail{quote}>";
                    var input = $"{opener}{term} and {term} plus pre{term}.</p><code>{term}</code>";
                    var definition = $"{name} & \"value\"";
                    var slug = term.ToLowerInvariant();
                    var options = GlossaryOptions.Default.AddTerm(Encoding.UTF8.GetBytes(term), Encoding.UTF8.GetBytes(definition));
                    var sink = new ArrayBufferWriter<byte>();
                    GlossaryHtmlRewriter.Rewrite(Encoding.UTF8.GetBytes(input), options.Terms, "/glossary/"u8, firstOnly, sink);
                    var link = $"<abbr class=\"nd-glossary-term\" tabindex=\"0\" title=\"{name} &amp; &quot;value&quot;\" data-glossary-href=\"/glossary/#{slug}\">{term}</abbr>";
                    var second = firstOnly ? term : link;
                    return Encoding.UTF8.GetString(sink.WrittenSpan) == $"{opener}{link} and {second} plus pre{term}.</p><code>{term}</code>";
                },
                seed: Seed,
                iter: HtmlSamples,
                threads: 1);

    /// <summary>Slug normalization groups ASCII words and returns independent writable bytes, even for the fallback.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SlugsCollapseSeparatorsAndOwnTheirBytes() =>
        Gen.Select(Gen.Byte.Array[0, SlugInputLength], Gen.Bool).Sample(
            static sample =>
            {
                const byte NonAsciiBit = 0x80;
                var (generated, separatorsOnly) = sample;
                var bytes = new byte[generated.Length];
                var text = new char[bytes.Length];
                for (var i = 0; i < text.Length; i++)
                {
                    bytes[i] = separatorsOnly ? (byte)(generated[i] | NonAsciiBit) : generated[i];
                    var letter = (char)bytes[i];
                    text[i] = char.IsAsciiLetterOrDigit(letter) ? char.ToLowerInvariant(letter) : ' ';
                }

                var words = new string(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var expected = words is [] ? "term" : string.Join('-', words);
                var first = GlossaryLoader.Slugify(bytes);
                var second = GlossaryLoader.Slugify(bytes);
                if (Encoding.UTF8.GetString(first) != expected)
                {
                    return false;
                }

                first[0] = 0;
                return Encoding.UTF8.GetString(second) == expected;
            },
            seed: Seed,
            iter: HtmlSamples,
            threads: 1);

    /// <summary>Checks overlapping phrases, colliding initials and an empty term in both storage ranges.</summary>
    /// <param name="sample">Entry count, matching mode and unique word suffix.</param>
    /// <returns>Whether the rewritten page matches the expected sequence.</returns>
    private static bool CheckSharedInitials((int Count, bool FirstOnly, string Suffix) sample)
    {
        const string ShortDefinition = "short";
        const string Pastry = "éclair";
        var (count, firstOnly, suffix) = sample;
        var shortTerm = $"Term{suffix}";
        var mixed = $"tERM{suffix}";
        var phrase = $"{mixed} plus";
        var entries = new GlossaryEntry[count];
        entries[0] = new(Encoding.UTF8.GetBytes($"{shortTerm} plus"), "phrase"u8.ToArray(), []);
        entries[1] = new(Encoding.UTF8.GetBytes(shortTerm), "short"u8.ToArray(), []);
        entries[2] = new([], [], []);
        entries[3] = new("éclair"u8.ToArray(), "food"u8.ToArray(), []);
        for (var index = 4; index < entries.Length; index++)
        {
            entries[index] = new(Encoding.UTF8.GetBytes($"T{index}"), "number"u8.ToArray(), []);
        }

        var tail = $"T{count - 1}";
        var input = $"<code>{phrase}</code>{tail}|{phrase}|{phrase}|{mixed}|{Pastry}|{Pastry}!";
        var phraseLink = Wrap(phrase, "phrase");
        var food = Wrap(Pastry, "food");
        var shortLink = Wrap(mixed, ShortDefinition);
        var secondPhrase = firstOnly ? $"{shortLink} plus" : phraseLink;
        var single = firstOnly ? mixed : shortLink;
        var expected = $"<code>{phrase}</code>{Wrap(tail, "number")}|{phraseLink}|{secondPhrase}|{single}|{food}|{(firstOnly ? Pastry : food)}!";
        var sink = new ArrayBufferWriter<byte>();
        GlossaryHtmlRewriter.Rewrite(Encoding.UTF8.GetBytes(input), entries, [], firstOnly, sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan) == expected;

        static string Wrap(string text, string title) => $"<abbr class=\"nd-glossary-term\" tabindex=\"0\" title=\"{title}\">{text}</abbr>";
    }

    /// <summary>Verifies one generated glossary file and the resulting index Markdown.</summary>
    /// <param name="sample">The generated term suffix and file format.</param>
    /// <param name="cancellationToken">Cancellation for local file I/O.</param>
    /// <returns>True when both sort orders and the written index match.</returns>
    private static async Task<bool> CheckGlossaryFileAsync((string Name, bool Json) sample, CancellationToken cancellationToken)
    {
        var (name, json) = sample;
        var directory = Directory.CreateTempSubdirectory("nstd-glossary-fuzz-");
        try
        {
            var shortTerm = $"A{name}";
            var longTerm = $"Zulu {name} handbook";
            var file = json ? "terms.json" : "terms.yml";
            var data = json
                ? $"{{\"{longTerm}\":\"Other\",\"{shortTerm}\":\"File definition\"}}"
                : $"{longTerm}: Other\n{shortTerm}: File definition\n";
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, file), data, cancellationToken);
            var title = $"Index \"{name}\"";
            var empty = GlossaryOptions.Default.WithGlossaryFile(file).WithPageTitle(Encoding.UTF8.GetBytes(title));
            var options = empty.AddTerm(Encoding.UTF8.GetBytes(shortTerm.ToLowerInvariant()), "Programmatic"u8);
            var (page, matching) = await GlossaryLoader.LoadAsync(options, directory.FullName, cancellationToken);
            var sink = new ArrayBufferWriter<byte>();
            GlossaryPageWriter.WriteMarkdown(sink, options.PageTitle, page);
            return empty.Terms is []
                && matching is [var longest, _]
                && Encoding.UTF8.GetString(longest.Slug) == $"zulu-{name.ToLowerInvariant()}-handbook"
                && Encoding.UTF8.GetString(sink.WrittenSpan)
                    == $"---\ntitle: \"Index \\\"{name}\\\"\"\n---\n\n# {title}\n\n## {shortTerm}\n\nFile definition\n\n## {longTerm}\n\nOther\n\n";
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
