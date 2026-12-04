// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text.Json;
using NuStreamDocs.Common;

namespace NuStreamDocs.Versions;

/// <summary>
/// Reads and writes <c>versions.json</c> in the mike-compatible shape: a
/// JSON array of <c>{ version, title, aliases }</c> objects. Unknown
/// properties are tolerated and skipped on read.
/// </summary>
public static class VersionsManifest
{
    /// <summary>Initial version capacity.</summary>
    private const int InitialVersionCapacity = 8;

    /// <summary>Initial manifest capacity.</summary>
    private const int InitialManifestCapacity = 256;

    /// <summary>Gets the on-disk filename.</summary>
    public static string FileName => "versions.json";

    /// <summary>Reads the manifest at <paramref name="parentDir"/>/<see cref="FileName"/>.</summary>
    /// <param name="parentDir">Parent site directory containing every version's subdirectory.</param>
    /// <returns>The parsed entries; empty when the file is missing.</returns>
    public static VersionEntry[] Read(in DirectoryPath parentDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentDir);
        return ReadCore(parentDir);
    }

    /// <summary>Parses a JSON array of version entries from UTF-8 bytes.</summary>
    /// <param name="bytes">UTF-8 source.</param>
    /// <returns>The parsed entries.</returns>
    /// <exception cref="JsonException">The JSON cannot be parsed.</exception>
    public static VersionEntry[] ReadFromUtf8(ReadOnlySpan<byte> bytes)
    {
        // A final-block reader throws on missing input and on premature end inside the array.
        Utf8JsonReader reader = new(bytes, true, default);
        _ = reader.Read();
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            return [];
        }

        _ = reader.Read();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            return [];
        }

        List<VersionEntry> entries = [with(InitialVersionCapacity)];
        do
        {
            entries.Add(ReadEntry(ref reader));
            _ = reader.Read();
        }
        while (reader.TokenType == JsonTokenType.StartObject);

        return [.. entries];
    }

    /// <summary>Writes the manifest at <paramref name="parentDir"/>/<see cref="FileName"/>.</summary>
    /// <param name="parentDir">Parent site directory.</param>
    /// <param name="entries">Entries to persist.</param>
    public static void Write(in DirectoryPath parentDir, VersionEntry[] entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentDir.Value);
        _ = Directory.CreateDirectory(parentDir);

        ArrayBufferWriter<byte> sink = new(InitialManifestCapacity);
        WriteToUtf8(entries, sink);
        File.WriteAllBytes(Path.Combine(parentDir, FileName), sink.WrittenSpan);
    }

    /// <summary>Serializes the entries into <paramref name="sink"/> as a JSON array.</summary>
    /// <param name="entries">Entries to serialize.</param>
    /// <param name="sink">Buffer writer.</param>
    public static void WriteToUtf8(VersionEntry[] entries, IBufferWriter<byte> sink)
    {
        using Utf8JsonWriter writer = new(sink, new() { Indented = true });
        writer.WriteStartArray();
        for (var i = 0; i < entries.Length; i++)
        {
            WriteEntry(writer, entries[i]);
        }

        writer.WriteEndArray();
        writer.Flush();
    }

    /// <summary>Returns the entries with <paramref name="entry"/> upserted by version.</summary>
    /// <param name="existing">Existing entries.</param>
    /// <param name="entry">New or updated entry.</param>
    /// <returns>Merged entries; ordering preserved with new entries appended.</returns>
    public static VersionEntry[] Upsert(VersionEntry[] existing, in VersionEntry entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.Version);

        var target = existing.Length;
        for (var i = 0; i < existing.Length; i++)
        {
            if (!string.Equals(existing[i].Version, entry.Version, StringComparison.Ordinal))
            {
                continue;
            }

            target = i;
            break;
        }

        var length = target == existing.Length ? existing.Length + 1 : existing.Length;
        var merged = new VersionEntry[length];
        existing.AsSpan().CopyTo(merged);
        merged[target] = entry;
        return merged;
    }

    /// <summary>Reads one <c>{ version, title, aliases }</c> object positioned at its <c>StartObject</c>.</summary>
    /// <param name="reader">Reader positioned at the entry's open brace.</param>
    /// <returns>The parsed entry.</returns>
    private static VersionEntry ReadEntry(ref Utf8JsonReader reader)
    {
        ApiCompatString version = default;
        ApiCompatString title = default;
        byte[][] aliases = [];

        while (true)
        {
            // An incomplete object in a final block throws instead of reporting end of input.
            _ = reader.Read();
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return new(version, title, aliases);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("version"u8))
            {
                _ = reader.Read();
                version = reader.GetString();
            }
            else if (reader.ValueTextEquals("title"u8))
            {
                _ = reader.Read();
                title = reader.GetString();
            }
            else if (reader.ValueTextEquals("aliases"u8))
            {
                aliases = reader.ReadStringArrayAsBytes();
            }
            else
            {
                _ = reader.Read();
                reader.Skip();
            }
        }
    }

    /// <summary>Writes one entry as a <c>{ version, title, aliases }</c> object.</summary>
    /// <param name="writer">Json writer.</param>
    /// <param name="entry">Entry to serialize.</param>
    private static void WriteEntry(Utf8JsonWriter writer, in VersionEntry entry)
    {
        writer.WriteStartObject();
        writer.WriteString("version"u8, entry.Version);
        writer.WriteString("title"u8, entry.Title);
        writer.WritePropertyName("aliases"u8);
        writer.WriteStartArray();
        var aliases = entry.Aliases;
        for (var i = 0; i < aliases.Length; i++)
        {
            writer.WriteStringValue(aliases[i]);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Loads the manifest bytes from disk and delegates to the UTF-8 parser.</summary>
    /// <param name="parentDir">Validated parent directory.</param>
    /// <returns>The parsed entries; empty when the file is missing.</returns>
    private static VersionEntry[] ReadCore(string parentDir)
    {
        var path = Path.Combine(parentDir, FileName);
        if (!File.Exists(path))
        {
            return [];
        }

        var bytes = ((FilePath)path).ReadAllBytes();
        return ReadFromUtf8(bytes);
    }
}
