// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using System.Text.Json;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Search.Lunr.Tests;

/// <summary>Coverage for the LunrIndexWriter overloads.</summary>
public class LunrIndexWriterTests
{
    /// <summary>Names the index written by each test.</summary>
    private const string IndexFileName = "lunr.json";

    /// <summary>Gets the URL of the indexed sample document.</summary>
    private static ReadOnlySpan<byte> DocumentUrl => "/a.html"u8;

    /// <summary>Gets the configuration property name.</summary>
    private static ReadOnlySpan<byte> ConfigProperty => "config"u8;

    /// <summary>Gets the custom stopword property name.</summary>
    private static ReadOnlySpan<byte> StopwordsProperty => "extra_stopwords"u8;

    /// <summary>Gets the document URL property name.</summary>
    private static ReadOnlySpan<byte> LocationProperty => "location"u8;

    /// <summary>Gets the document title property name.</summary>
    private static ReadOnlySpan<byte> TitleProperty => "title"u8;

    /// <summary>Three-arg Write emits a JSON file with the language tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WriteSimpleOverload()
    {
        using TempDir dir = new();
        var path = Path.Combine(dir.Root, IndexFileName);
        LunrIndexWriter.Write(path, "en"u8, [new([.. DocumentUrl], [.. "A"u8], [.. "body"u8])]);
        await Assert.That(File.Exists(path)).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"lang\":\"en\"");
    }

    /// <summary>An empty language defaults to "en".</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyLanguageDefaultsToEn()
    {
        using TempDir dir = new();
        var path = Path.Combine(dir.Root, IndexFileName);
        LunrIndexWriter.Write(path, default, [new([.. DocumentUrl], [.. "A"u8], [.. "B"u8])]);
        await Assert.That(await File.ReadAllTextAsync(path)).Contains("\"lang\":\"en\"");
    }

    /// <summary>Array callers and borrowed batches produce identical indexes for the same documents.</summary>
    /// <param name="cancellationToken">Cancellation for reading the generated indexes.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task EngineWrite_BorrowedPrefix_MatchesArrayEntryPoint(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        DirectoryPath root = dir.Root;
        ISearchSpanEngine engine = new LunrEngine("en"u8.ToArray(), []);
        SearchDocument[] documents = [new([.. DocumentUrl], [.. "A"u8], [.. "body"u8]), new([.. "/discarded"u8], [], [])];
        var borrowed = engine.Write(root / "borrowed", documents.AsSpan(0, 1));
        var owned = ((ISearchEngine)engine).Write(root / "owned", [documents[0]]);

        var borrowedBytes = await File.ReadAllBytesAsync(borrowed, cancellationToken);
        var ownedBytes = await File.ReadAllBytesAsync(owned, cancellationToken);
        await Assert.That(borrowedBytes.AsSpan().SequenceEqual(ownedBytes)).IsTrue();
    }

    /// <summary>Extra stopwords appear in the config block as an array.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExtraStopwordsEmittedWhenProvided()
    {
        using TempDir dir = new();
        var path = Path.Combine(dir.Root, IndexFileName);
        LunrIndexWriter.Write(
            path,
            "en"u8,
            [new([.. DocumentUrl], [.. "A"u8], [.. "B"u8])],
            [[.. "foo"u8], [.. "bar"u8]]);
        var json = await File.ReadAllTextAsync(path);
        await Assert.That(json).Contains("\"extra_stopwords\"");
        await Assert.That(json).Contains("\"foo\"");
        await Assert.That(json).Contains("\"bar\"");
    }

    /// <summary>Multiple documents are emitted in order.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MultipleDocumentsEmitted()
    {
        using TempDir dir = new();
        var path = Path.Combine(dir.Root, IndexFileName);
        LunrIndexWriter.Write(
            path,
            "en"u8,
            [
                new([.. "/one.html"u8], [.. "T1"u8], [.. "X"u8]),
                new([.. "/two.html"u8], [.. "T2"u8], [.. "Y"u8])
            ]);
        var json = await File.ReadAllTextAsync(path);
        await Assert.That(json).Contains("/one.html");
        await Assert.That(json).Contains("/two.html");
    }

    /// <summary>Large stopword and document arrays preserve all entries and their order across output batches.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Write_MultipleOutputBatches_PreservesEntries()
    {
        const int StopwordCount = 40;
        const int DocumentCount = 80;
        const int EntryLength = 1024;
        using TempDir dir = new();
        var path = Path.Combine(dir.Root, IndexFileName);
        var entry = new string('x', EntryLength);
        var body = $"{entry}\n\"\\café";
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var expectedStopwords = new string[StopwordCount];
        var stopwords = new byte[StopwordCount][];
        for (var i = 0; i < stopwords.Length; i++)
        {
            expectedStopwords[i] = $"{entry}-{i}";
            stopwords[i] = Encoding.UTF8.GetBytes(expectedStopwords[i]);
        }

        var urls = new string[DocumentCount];
        var documents = new SearchDocument[DocumentCount];
        for (var i = 0; i < documents.Length; i++)
        {
            urls[i] = $"/page-{i}.html";
            documents[i] = new(Encoding.UTF8.GetBytes(urls[i]), [.. "Title"u8], bodyBytes);
        }

        LunrIndexWriter.Write(path, "fr"u8, documents, stopwords);

        using var indexJson = JsonDocument.Parse(await File.ReadAllBytesAsync(path, CancellationToken.None));
        var config = indexJson.RootElement.GetProperty(ConfigProperty);
        await Assert.That(config.GetProperty("lang"u8).GetString()).IsEqualTo("fr");
        var actualStopwords = config.GetProperty(StopwordsProperty);
        await Assert.That(actualStopwords.GetArrayLength()).IsEqualTo(StopwordCount);
        for (var i = 0; i < expectedStopwords.Length; i++)
        {
            await Assert.That(actualStopwords[i].GetString()).IsEqualTo(expectedStopwords[i]);
        }

        var docs = indexJson.RootElement.GetProperty("docs"u8);
        await Assert.That(docs.GetArrayLength()).IsEqualTo(DocumentCount);
        for (var i = 0; i < urls.Length; i++)
        {
            await Assert.That(docs[i].GetProperty(LocationProperty).GetString()).IsEqualTo(urls[i]);
            await Assert.That(docs[i].GetProperty("text"u8).GetString()).IsEqualTo(body);
        }
    }

    /// <summary>Generated input round-trips the document and stopword model across JSON batches.</summary>
    /// <param name="cancellationToken">Cancellation for the generated file reads.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GeneratedIndexPreservesOrderAndText(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var path = Path.Combine(dir.Root, IndexFileName);
        await Gen.Select(Gen.Int[0, 48], Gen.Int[0, 20], Gen.Int[0, 1200], Gen.Bool).SampleAsync(
            sample => RoundTripsModelAsync(path, sample, cancellationToken),
            iter: 128,
            threads: 1);
    }

    /// <summary>Large values match the byte output of writing each JSON string in one operation.</summary>
    /// <param name="cancellationToken">Cancellation for the generated file reads.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GeneratedLargeFieldsMatchWholeStringJson(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var path = Path.Combine(dir.Root, "generated", IndexFileName);
        await Gen.Select(Gen.Int[0, 4], Gen.Int[0, 64], Gen.Bool).SampleAsync(
            async sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (overlap, tail, malformed) = sample;
                var text = CreateLargeText(overlap, tail, malformed);
                LunrIndexWriter.Write(path, text, [new(text, text, text), new([.. DocumentUrl], [], [])], [text, []]);

                var expected = WriteUnsegmentedIndex(text);
                var actual = await File.ReadAllBytesAsync(path, cancellationToken);
                return actual.AsSpan().SequenceEqual(expected.WrittenSpan);
            },
            iter: 32,
            threads: 1);
    }

    /// <summary>Builds UTF-8 text with escaping and a character split across segment boundaries.</summary>
    /// <param name="overlap">Bytes of the character that precede each boundary.</param>
    /// <param name="tail">Extra bytes at the end of the final segment.</param>
    /// <param name="malformed">Whether to include an invalid UTF-8 sequence.</param>
    /// <returns>The generated UTF-8 text.</returns>
    private static byte[] CreateLargeText(int overlap, int tail, bool malformed)
    {
        const int SegmentBytes = 8 * 1024;
        const int SegmentCount = 5;
        var text = new byte[(SegmentBytes * SegmentCount) + tail];
        text.AsSpan().Fill((byte)'x');
        var escaped = malformed ? (ReadOnlySpan<byte>)[0xF0, 0x9F, 0x98, (byte)'"'] : "😀"u8;
        for (var offset = SegmentBytes; offset < SegmentBytes * SegmentCount; offset += SegmentBytes)
        {
            escaped.CopyTo(text.AsSpan(offset - overlap));
            "é中\t\n\\\"&"u8.CopyTo(text.AsSpan(offset + escaped.Length));
        }

        return text;
    }

    /// <summary>Writes the reference JSON with whole-value writes, without output batches.</summary>
    /// <param name="text">Large value used in every variable field of the first document.</param>
    /// <returns>Reference bytes.</returns>
    private static ArrayBufferWriter<byte> WriteUnsegmentedIndex(ReadOnlySpan<byte> text)
    {
        ArrayBufferWriter<byte> buffer = new();
        using Utf8JsonWriter writer = new(buffer);
        writer.WriteStartObject();
        writer.WriteStartObject(ConfigProperty);
        writer.WriteString("lang"u8, text);
        writer.WriteString("separator"u8, @"[\s\-]+"u8);
        writer.WriteStartArray(StopwordsProperty);
        writer.WriteStringValue(text);
        writer.WriteStringValue(ReadOnlySpan<byte>.Empty);
        writer.WriteEndArray();
        writer.WriteEndObject();

        writer.WriteStartArray("docs"u8);
        writer.WriteStartObject();
        writer.WriteString(LocationProperty, text);
        writer.WriteString(TitleProperty, text);
        writer.WriteString("text"u8, text);
        writer.WriteEndObject();
        writer.WriteStartObject();
        writer.WriteString(LocationProperty, DocumentUrl);
        writer.WriteString(TitleProperty, ReadOnlySpan<byte>.Empty);
        writer.WriteString("text"u8, ReadOnlySpan<byte>.Empty);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
        return buffer;
    }

    /// <summary>Writes and verifies one generated index against its input values.</summary>
    /// <param name="path">Scratch output file.</param>
    /// <param name="sample">Document count, stopword count, body size, and default-language flag.</param>
    /// <param name="cancellationToken">Cancellation for preparing and reading the index.</param>
    /// <returns>True when every generated value is present in input order.</returns>
    private static async Task<bool> RoundTripsModelAsync(
        FilePath path,
        (int DocumentCount, int StopwordCount, int BodySize, bool DefaultLanguage) sample,
        CancellationToken cancellationToken)
    {
        var (documentCount, stopwordCount, bodySize, defaultLanguage) = sample;
        var body = $"{new string('é', bodySize)}\nquoted \"value\" and \\ slash";
        var utf8Body = Encoding.UTF8.GetBytes(body);
        var documents = new SearchDocument[documentCount];
        var stopwords = new byte[stopwordCount][];
        for (var i = 0; i < documentCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            documents[i] = new(Encoding.UTF8.GetBytes($"/指南/{i}.html"), Encoding.UTF8.GetBytes($"Titre {i}"), utf8Body);
        }

        for (var i = 0; i < stopwordCount; i++)
        {
            stopwords[i] = Encoding.UTF8.GetBytes($"à-{i}");
        }

        LunrIndexWriter.Write(path, defaultLanguage ? [] : "de"u8, documents, stopwords);

        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(path.Value, cancellationToken));
        var config = document.RootElement.GetProperty(ConfigProperty);
        var rows = document.RootElement.GetProperty("docs"u8);
        if (!MatchesConfig(config, defaultLanguage, stopwords) || rows.GetArrayLength() != documentCount)
        {
            return false;
        }

        for (var i = 0; i < documentCount; i++)
        {
            if (!rows[i].GetProperty(LocationProperty).ValueEquals(documents[i].RelativeUrl)
                || !rows[i].GetProperty(TitleProperty).ValueEquals(documents[i].Title)
                || rows[i].GetProperty("text"u8).GetString() != body)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks the language fallback and stopword contents against the model.</summary>
    /// <param name="config">Index config object.</param>
    /// <param name="defaultLanguage">Whether no language was provided.</param>
    /// <param name="stopwords">Expected stopwords in order.</param>
    /// <returns>True when the JSON config represents the supplied settings.</returns>
    private static bool MatchesConfig(JsonElement config, bool defaultLanguage, byte[][] stopwords)
    {
        if (config.GetProperty("lang"u8).GetString() != (defaultLanguage ? "en" : "de"))
        {
            return false;
        }

        if (!config.TryGetProperty(StopwordsProperty, out var words))
        {
            return stopwords.Length is 0;
        }

        if (words.GetArrayLength() != stopwords.Length || stopwords.Length is 0)
        {
            return false;
        }

        for (var i = 0; i < stopwords.Length; i++)
        {
            if (!words[i].ValueEquals(stopwords[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class TempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TempDir"/> class.</summary>
        public TempDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-lunr-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path to the scratch root.</summary>
        public string Root { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // already gone
            }
        }
    }
}
