// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using NuStreamDocs.Common;

namespace NuStreamDocs.Search.Lunr;

/// <summary>Writes a Lunr-compatible <c>search_index.json</c>.</summary>
public static class LunrIndexWriter
{
    /// <summary>Target size for writes to the index file.</summary>
    private const int WriteBatchBytes = 32 * 1024;

    /// <summary>Limits the escaping scratch space required by one JSON string segment.</summary>
    private const int StringSegmentBytes = 8 * 1024;

    /// <summary>Initial buffer size for an index with no documents or extra stopwords.</summary>
    private const int InitialBufferBytes = 256;

    /// <summary>JSON writer options reused across emits.</summary>
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = false, SkipValidation = true };

    /// <summary>Writes <paramref name="documents"/> as Lunr-compatible JSON to <paramref name="path"/>.</summary>
    /// <param name="path">Absolute output path.</param>
    /// <param name="language">UTF-8 language code emitted in the <c>config</c> block; empty falls back to <c>en</c>.</param>
    /// <param name="documents">Documents to index.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Write(in FilePath path, ReadOnlySpan<byte> language, SearchDocument[] documents) =>
        Write(path, language, documents, []);

    /// <summary>Writes <paramref name="documents"/> as Lunr-compatible JSON, including an <c>extra_stopwords</c> array.</summary>
    /// <param name="path">Absolute output path.</param>
    /// <param name="language">UTF-8 language code emitted in the <c>config</c> block; empty falls back to <c>en</c>.</param>
    /// <param name="documents">Documents to index.</param>
    /// <param name="extraStopwords">UTF-8 stopwords advertised in the <c>config</c> block.</param>
    public static void Write(
        in FilePath path,
        ReadOnlySpan<byte> language,
        SearchDocument[] documents,
        byte[][] extraStopwords)
    {
        ArgumentNullException.ThrowIfNull(documents);
        WriteIndex(path, language, documents, extraStopwords);
    }

    /// <summary>Writes a borrowed batch as Lunr-compatible JSON.</summary>
    /// <param name="path">Absolute output path.</param>
    /// <param name="language">UTF-8 language code for the index.</param>
    /// <param name="documents">Documents to index.</param>
    /// <param name="extraStopwords">UTF-8 stopwords advertised in the index.</param>
    internal static void WriteIndex(
        in FilePath path,
        ReadOnlySpan<byte> language,
        ReadOnlySpan<SearchDocument> documents,
        byte[][] extraStopwords)
    {
        ArgumentException.ThrowIfNullOrEmpty(path.Value);

        _ = path.Directory.Create();
        using var file = File.OpenHandle(path.Value, FileMode.Create, FileAccess.Write, FileShare.None);
        using var rental = PageBuilderPool.Rent(InitialBufferBytes);
        var buffer = rental.Writer;
        using Utf8JsonWriter writer = new(buffer, WriterOptions);

        writer.WriteStartObject();

        writer.WritePropertyName("config"u8);
        writer.WriteStartObject();
        WriteTextProperty(writer, buffer, file, "lang"u8, language.IsEmpty ? "en"u8 : language);
        writer.WriteString("separator"u8, @"[\s\-]+"u8);
        if (extraStopwords.Length > 0)
        {
            writer.WritePropertyName("extra_stopwords"u8);
            writer.WriteStartArray();
            for (var i = 0; i < extraStopwords.Length; i++)
            {
                var word = (ReadOnlySpan<byte>)extraStopwords[i];
                if (word.Length <= StringSegmentBytes)
                {
                    writer.WriteStringValue(word);
                }
                else
                {
                    WriteLongString(writer, buffer, file, word);
                }

                WriteBatchIfFull(writer, buffer, file);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();

        writer.WritePropertyName("docs"u8);
        writer.WriteStartArray();
        for (var i = 0; i < documents.Length; i++)
        {
            var doc = documents[i];
            writer.WriteStartObject();
            WriteTextProperty(writer, buffer, file, "location"u8, doc.RelativeUrl);
            WriteTextProperty(writer, buffer, file, "title"u8, doc.Title);
            WriteTextProperty(writer, buffer, file, "text"u8, doc.Text);
            writer.WriteEndObject();
            WriteBatchIfFull(writer, buffer, file);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        WriteBatch(writer, buffer, file);
    }

    /// <summary>Writes a UTF-8 text property to the index.</summary>
    /// <param name="writer">JSON writer for the index.</param>
    /// <param name="buffer">Current batch.</param>
    /// <param name="file">Index output file.</param>
    /// <param name="name">UTF-8 property name.</param>
    /// <param name="value">UTF-8 text value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteTextProperty(
        Utf8JsonWriter writer,
        ArrayBufferWriter<byte> buffer,
        SafeFileHandle file,
        ReadOnlySpan<byte> name,
        ReadOnlySpan<byte> value)
    {
        if (value.Length <= StringSegmentBytes)
        {
            writer.WriteString(name, value);
            return;
        }

        writer.WritePropertyName(name);
        WriteLongString(writer, buffer, file, value);
    }

    /// <summary>Writes one large UTF-8 value as a single JSON string.</summary>
    /// <param name="writer">JSON writer for the index.</param>
    /// <param name="buffer">Current batch.</param>
    /// <param name="file">Index output file.</param>
    /// <param name="value">UTF-8 text that exceeds one segment.</param>
    private static void WriteLongString(
        Utf8JsonWriter writer,
        ArrayBufferWriter<byte> buffer,
        SafeFileHandle file,
        ReadOnlySpan<byte> value)
    {
        // Keep the JSON writer's state across flushes so partial UTF-8 sequences are
        // joined across segment boundaries and the result is still one JSON string.
        do
        {
            writer.WriteStringValueSegment(value[..StringSegmentBytes], isFinalSegment: false);
            WriteBatchIfFull(writer, buffer, file);
            value = value[StringSegmentBytes..];
        }
        while (value.Length > StringSegmentBytes);

        writer.WriteStringValueSegment(value, isFinalSegment: true);
    }

    /// <summary>Writes a batch once it reaches the target size.</summary>
    /// <param name="writer">JSON writer for the index.</param>
    /// <param name="buffer">Current batch.</param>
    /// <param name="file">Index output file.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteBatchIfFull(Utf8JsonWriter writer, ArrayBufferWriter<byte> buffer, SafeFileHandle file)
    {
        if (buffer.WrittenCount + writer.BytesPending >= WriteBatchBytes)
        {
            WriteBatch(writer, buffer, file);
        }
    }

    /// <summary>Writes the current batch without ending an open JSON value.</summary>
    /// <param name="writer">JSON writer for the index.</param>
    /// <param name="buffer">Current batch.</param>
    /// <param name="file">Index output file.</param>
    private static void WriteBatch(Utf8JsonWriter writer, ArrayBufferWriter<byte> buffer, SafeFileHandle file)
    {
        // Flush releases the writer's view before reset. Its committed count includes earlier batches.
        writer.Flush();
        RandomAccess.Write(file, buffer.WrittenSpan, writer.BytesCommitted - buffer.WrittenCount);
        buffer.ResetWrittenCount();
    }
}
