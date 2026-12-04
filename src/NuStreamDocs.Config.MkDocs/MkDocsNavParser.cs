// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text.Json;
using NuStreamDocs.Common;
using NuStreamDocs.Nav;

namespace NuStreamDocs.Config.MkDocs;

/// <summary>Parses an mkdocs.yml document's <c>nav:</c> tree into a dialect-neutral <see cref="NavEntry"/> array.</summary>
public static class MkDocsNavParser
{
    /// <summary>Initial JSON buffer capacity for a small navigation tree.</summary>
    private const int JsonBufferCapacity = 256;

    /// <summary>Reads the <c>nav</c> field from <paramref name="utf8Json"/> and returns the curated tree.</summary>
    /// <param name="utf8Json">UTF-8 JSON bytes (post YAML→JSON conversion).</param>
    /// <returns>Curated entries; empty when no <c>nav:</c> block was present.</returns>
    public static NavEntry[] FromJson(ReadOnlySpan<byte> utf8Json)
    {
        Utf8JsonReader reader = new(utf8Json, true, default);
        using var doc = JsonDocument.ParseValue(ref reader);
        return !doc.RootElement.TryGetProperty("nav"u8, out var nav) || nav.ValueKind != JsonValueKind.Array
            ? []
            : ReadNavArray(nav);
    }

    /// <summary>Reads the YAML bytes of an mkdocs.yml file and returns its curated nav tree.</summary>
    /// <param name="utf8Yaml">UTF-8 YAML bytes.</param>
    /// <returns>Curated entries.</returns>
    public static NavEntry[] FromYaml(ReadOnlySpan<byte> utf8Yaml)
    {
        using var rental = PageBuilderPool.Rent(JsonBufferCapacity);
        using (Utf8JsonWriter writer = new(rental.Writer))
        {
            YamlToJson.Convert(utf8Yaml, writer);
        }

        return FromJson(rental.Writer.WrittenSpan);
    }

    /// <summary>Recursive nav-array reader.</summary>
    /// <param name="array">JSON array element.</param>
    /// <returns>Right-sized entry array.</returns>
    private static NavEntry[] ReadNavArray(in JsonElement array)
    {
        var capacity = array.GetArrayLength();
        if (capacity == 0)
        {
            return [];
        }

        var buffer = ArrayPool<NavEntry>.Shared.Rent(capacity);
        try
        {
            var count = 0;
            var items = array.EnumerateArray();
            while (items.MoveNext())
            {
                if (!TryReadEntry(items.Current, out var entry))
                {
                    continue;
                }

                buffer[count] = entry;
                count++;
            }

            return NavBuilder.ToArray(buffer, count);
        }
        finally
        {
            ArrayPool<NavEntry>.Shared.Return(buffer, true);
        }
    }

    /// <summary>Tries to decode one nav entry from a JSON element.</summary>
    /// <param name="item">Candidate item.</param>
    /// <param name="entry">The decoded entry on success.</param>
    /// <returns>True when the item was a recognized shape.</returns>
    private static bool TryReadEntry(in JsonElement item, out NavEntry entry)
    {
        if (item.ValueKind is JsonValueKind.String)
        {
            // Bare path — empty title means "derive from the file".
            var path = Utf8Encoder.Encode(item.GetString());
            entry = new([], path, []);
            return path.Length > 0;
        }

        if (item.ValueKind is not JsonValueKind.Object)
        {
            entry = default;
            return false;
        }

        return TryReadDictEntry(item, out entry);
    }

    /// <summary>Tries to decode a single-key object entry (mkdocs' <c>{Title: ...}</c> shape).</summary>
    /// <param name="obj">The object element.</param>
    /// <param name="entry">The decoded entry on success.</param>
    /// <returns>True on success.</returns>
    private static bool TryReadDictEntry(in JsonElement obj, out NavEntry entry)
    {
        var props = obj.EnumerateObject();
        if (!props.MoveNext())
        {
            entry = default;
            return false;
        }

        var prop = props.Current;
        switch (prop.Value.ValueKind)
        {
            case JsonValueKind.String:
                {
                    entry = new(Utf8Encoder.Encode(prop.Name), Utf8Encoder.Encode(prop.Value.GetString()), []);
                    return true;
                }

            case JsonValueKind.Array:
                {
                    entry = new(Utf8Encoder.Encode(prop.Name), [], ReadNavArray(prop.Value));
                    return true;
                }

            default:
                {
                    entry = default;
                    return false;
                }
        }
    }
}
