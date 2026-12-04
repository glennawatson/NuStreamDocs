// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using NuStreamDocs.Common;

namespace NuStreamDocs.Xrefs;

/// <summary>
/// Writes a DocFX-compatible <c>xrefmap.json</c> covering every <c>(uid, href)</c> pair in
/// <see cref="Autorefs.AutorefsRegistry"/>; entries are sorted ordinal-by-uid for deterministic
/// diffs.
/// </summary>
internal static class XrefMapWriter
{
    /// <summary>Reserves output space for small catalogs before growth is needed.</summary>
    private const int InitialOutputCapacity = 1024;

    /// <summary>Writes the snapshot to <paramref name="outputPath"/>.</summary>
    /// <param name="outputPath">Absolute path to write to.</param>
    /// <param name="baseUrl">Optional base URL embedded as the <c>baseUrl</c> field; empty omits the field.</param>
    /// <param name="snapshot">Owned entries to sort in place before writing.</param>
    internal static void Write(in FilePath outputPath, byte[] baseUrl, (byte[] Id, byte[] Url)[] snapshot)
    {
        Array.Sort(snapshot, static (a, b) => a.Id.AsSpan().SequenceCompareTo(b.Id.AsSpan()));

        using var rental = PageBuilderPool.Rent(InitialOutputCapacity);
        var sink = rental.Writer;
        using (Utf8JsonWriter writer = new(sink, new() { Indented = false }))
        {
            writer.WriteStartObject();

            if (baseUrl.Length > 0)
            {
                writer.WriteString("baseUrl"u8, baseUrl);
            }

            writer.WritePropertyName("references"u8);
            writer.WriteStartArray();
            for (var i = 0; i < snapshot.Length; i++)
            {
                var (id, url) = snapshot[i];
                writer.WriteStartObject();
                writer.WriteString("uid"u8, (ReadOnlySpan<byte>)id);
                writer.WriteString("href"u8, (ReadOnlySpan<byte>)url);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteEndObject();
        }

        File.WriteAllBytes(outputPath, sink.WrittenSpan);
    }
}
