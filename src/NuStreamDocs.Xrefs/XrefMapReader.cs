// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using NuStreamDocs.Common;

namespace NuStreamDocs.Xrefs;

/// <summary>Parses a DocFX-compatible <c>xrefmap.json</c> into <c>(uid, href)</c> UTF-8 byte pairs. Unknown fields are ignored; entries missing either field are skipped.</summary>
internal static class XrefMapReader
{
    /// <summary>Reserves entries for small imported catalogs before growth is needed.</summary>
    private const int InitialReferenceCapacity = 64;

    /// <summary>Decodes <paramref name="bytes"/> into a list of <c>(uid, href)</c> UTF-8 byte pairs and the document's <c>baseUrl</c> bytes (empty when absent).</summary>
    /// <param name="bytes">UTF-8 file contents.</param>
    /// <returns>Parsed result.</returns>
    internal static XrefMapPayload Read(ReadOnlySpan<byte> bytes)
    {
        List<(byte[] Uid, byte[] Href)> entries = [with(InitialReferenceCapacity)];
        byte[] baseUrl = [];

        Utf8JsonReader reader = new(bytes, true, default);
        if (ReadNextToken(ref reader) is not JsonTokenType.StartObject)
        {
            return new(baseUrl, []);
        }

        while (ReadNextToken(ref reader) is not JsonTokenType.EndObject)
        {
            if (reader.TokenType is not JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("baseUrl"u8))
            {
                baseUrl = ReadStringValue(ref reader);
                continue;
            }

            if (reader.ValueTextEquals("references"u8))
            {
                _ = reader.Read();
                ReadReferences(ref reader, entries);
                continue;
            }

            // Unknown top-level key: skip its value.
            _ = reader.Read();
            reader.Skip();
        }

        return new(baseUrl, [.. entries]);
    }

    /// <summary>Reads the <c>references</c> array into <paramref name="entries"/>.</summary>
    /// <param name="reader">Reader positioned on <see cref="JsonTokenType.StartArray"/>.</param>
    /// <param name="entries">Destination list.</param>
    private static void ReadReferences(ref Utf8JsonReader reader, List<(byte[] Uid, byte[] Href)> entries)
    {
        if (reader.TokenType is not JsonTokenType.StartArray)
        {
            return;
        }

        while (ReadNextToken(ref reader) is not JsonTokenType.EndArray)
        {
            if (reader.TokenType is not JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            if (TryReadReference(ref reader, out var entry))
            {
                entries.Add(entry);
            }
        }
    }

    /// <summary>Reads a single <c>{ uid, href, ... }</c> object; returns <see langword="false"/> when either required field is missing.</summary>
    /// <param name="reader">Reader positioned on <see cref="JsonTokenType.StartObject"/>.</param>
    /// <param name="entry">Set to the parsed pair on success.</param>
    /// <returns>True when the object had both <c>uid</c> and <c>href</c>.</returns>
    private static bool TryReadReference(ref Utf8JsonReader reader, out (byte[] Uid, byte[] Href) entry)
    {
        byte[] uid = [];
        byte[] href = [];

        while (ReadNextToken(ref reader) is not JsonTokenType.EndObject)
        {
            if (reader.TokenType is not JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("uid"u8))
            {
                uid = ReadStringValue(ref reader);
                continue;
            }

            if (reader.ValueTextEquals("href"u8))
            {
                href = ReadStringValue(ref reader);
                continue;
            }

            // Unknown key (name, fullName, commentId, etc.) — skip.
            _ = reader.Read();
            reader.Skip();
        }

        if (uid.Length is 0 || href.Length is 0)
        {
            entry = default;
            return false;
        }

        entry = (uid, href);
        return true;
    }

    /// <summary>Advances past a property-name token and returns the immediately-following string value as fresh UTF-8 bytes, or empty when the next token isn't a string.</summary>
    /// <param name="reader">Reader positioned on the property-name token.</param>
    /// <returns>UTF-8 bytes of the string value, or an empty array.</returns>
    /// <remarks>
    /// Uses <see cref="Utf8JsonReader.CopyString(Span{byte})"/> so escape sequences
    /// (<c>\n</c>, <c>\u00A0</c>, …) are decoded without round-tripping through a UTF-16
    /// <see cref="string"/>.
    /// </remarks>
    private static byte[] ReadStringValue(ref Utf8JsonReader reader)
    {
        _ = reader.Read();
        if (reader.TokenType is not JsonTokenType.String)
        {
            return [];
        }

        var length = reader.ValueSpan.Length;
        if (length is 0)
        {
            return [];
        }

        if (reader.ValueIsEscaped)
        {
            return Utf8JsonReaderByteExtensions.DecodeStringValue(ref reader);
        }

        var bytes = new byte[length];
        _ = reader.CopyString(bytes);
        return bytes;
    }

    /// <summary>Advances to the next token in a complete JSON buffer.</summary>
    /// <param name="reader">Reader over a complete JSON buffer.</param>
    /// <returns>The next token type.</returns>
    private static JsonTokenType ReadNextToken(ref Utf8JsonReader reader)
    {
        // Inside a container, a final-block reader throws on incomplete JSON rather than reaching EOF normally.
        _ = reader.Read();
        return reader.TokenType;
    }
}
