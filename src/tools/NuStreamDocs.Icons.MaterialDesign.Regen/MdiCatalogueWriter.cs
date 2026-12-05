// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Icons.MaterialDesign.Regen;

/// <summary>Writes the catalogue as constant spans backed by assembly data.</summary>
internal static class MdiCatalogueWriter
{
    /// <summary>Groups literals to keep the compiler's expression tree shallow.</summary>
    private const int LiteralsPerGroup = 64;

    /// <summary>Number of offsets written to one source line.</summary>
    private const int OffsetsPerLine = 16;

    /// <summary>Rejects invalid UTF-8 rather than emitting text with different byte offsets.</summary>
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Writes an index followed by concatenated UTF-8 names and paths.</summary>
    /// <param name="outputPath">Destination for the generated source.</param>
    /// <param name="entries">Names and paths in ordinal name order.</param>
    /// <param name="cancellationToken">Cancellation for source generation.</param>
    /// <returns>The asynchronous write.</returns>
    internal static async Task WriteAsync(FilePath outputPath, List<(ApiCompatString Name, byte[] Svg)> entries, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = outputPath.Directory;
        _ = directory.Create();
        var staged = directory.File(Path.GetRandomFileName());
        var stream = new FileStream(staged, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous });
        try
        {
            await using (var writer = new StreamWriter(stream, Utf8) { NewLine = "\n" })
            {
                await WriteTablesAsync(writer, entries, cancellationToken).ConfigureAwait(false);
            }

            // Only replace the previous catalogue after all its bytes have reached the staged file.
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(staged, outputPath, overwrite: true);
        }
        catch
        {
            staged.Delete();
            throw;
        }
    }

    /// <summary>Appends a C# UTF-8 literal, escaping quotes, backslashes and controls.</summary>
    /// <param name="line">Generated source line.</param>
    /// <param name="bytes">UTF-8 input.</param>
    internal static void AppendUtf8Literal(StringBuilder line, ReadOnlySpan<byte> bytes)
    {
        _ = line.Append('"');
        foreach (var character in Utf8.GetString(bytes))
        {
            if (character is '"' or '\\')
            {
                _ = line.Append('\\').Append(character);
            }
            else if (char.IsControl(character) || character is '\u2028' or '\u2029')
            {
                _ = line.Append(CultureInfo.InvariantCulture, $"\\u{(int)character:X4}");
            }
            else
            {
                _ = line.Append(character);
            }
        }

        _ = line.Append("\"u8");
    }

    /// <summary>Orders entries by bucket, then writes their offsets, names and paths.</summary>
    /// <param name="writer">Generated source writer.</param>
    /// <param name="entries">Input entries in ordinal name order.</param>
    /// <param name="cancellationToken">Cancellation for writing.</param>
    /// <returns>The asynchronous write.</returns>
    private static async Task WriteTablesAsync(TextWriter writer, List<(ApiCompatString Name, byte[] Svg)> entries, CancellationToken cancellationToken)
    {
        var names = new byte[entries.Count][];
        var paths = new byte[entries.Count][];
        var buckets = new int[entries.Count];
        var maxLength = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            names[i] = Utf8.GetBytes((string)entries[i].Name);
            paths[i] = entries[i].Svg;
            buckets[i] = MdiNameBucket.Get(names[i]);
            maxLength = Math.Max(maxLength, names[i].Length);
        }

        var starts = new int[checked(((maxLength + 1) * MdiNameBucket.BucketsPerLength) + 1)];
        for (var i = 0; i < buckets.Length; i++)
        {
            starts[buckets[i] + 1]++;
        }

        for (var i = 1; i < starts.Length; i++)
        {
            starts[i] += starts[i - 1];
        }

        // Counting sort keeps entries in each bucket contiguous and in ordinal name order.
        var next = (int[])starts.Clone();
        var order = new int[entries.Count];
        for (var i = 0; i < buckets.Length; i++)
        {
            var bucket = buckets[i];
            order[next[bucket]] = i;
            next[bucket]++;
        }

        var preamble = string.Create(CultureInfo.InvariantCulture, $$"""
            // Copyright (c) Glenn Watson and Contributors. All rights reserved.
            // Glenn Watson and Contributors licenses this file to you under the MIT license.
            // See the LICENSE file in the project root for full license information.

            // <auto-generated>
            // Regenerate with tools/NuStreamDocs.Icons.MaterialDesign.Regen.
            // </auto-generated>

            namespace NuStreamDocs.Icons.MaterialDesign;

            /// <summary>Compiled name and SVG path tables for the bundled Material Design Icons.</summary>
            internal static class MdiIconData
            {
                internal const int Count = {{entries.Count}};
                internal const int MaxNameLength = {{maxLength}};
            """);
        await writer.WriteLineAsync(preamble.AsMemory(), cancellationToken).ConfigureAwait(false);
        await WriteOffsetsAsync(writer, "BucketStarts", starts, cancellationToken).ConfigureAwait(false);
        await WriteBlobAsync(writer, "Names", "NameOffsets", names, order, cancellationToken).ConfigureAwait(false);
        await WriteBlobAsync(writer, "Paths", "PathOffsets", paths, order, cancellationToken).ConfigureAwait(false);
        await writer.WriteLineAsync("}".AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes integer offsets as a constant span.</summary>
    /// <param name="writer">Generated source writer.</param>
    /// <param name="property">Table name.</param>
    /// <param name="offsets">Offsets to write.</param>
    /// <param name="cancellationToken">Cancellation for writing.</param>
    /// <returns>The asynchronous write.</returns>
    private static async Task WriteOffsetsAsync(TextWriter writer, ApiCompatString property, int[] offsets, CancellationToken cancellationToken)
    {
        await writer.WriteLineAsync($"\n    internal static ReadOnlySpan<int> {property} =>\n    [".AsMemory(), cancellationToken).ConfigureAwait(false);
        StringBuilder line = new();
        for (var i = 0; i < offsets.Length;)
        {
            _ = line.Clear().Append("       ");
            var end = Math.Min(i + OffsetsPerLine, offsets.Length);
            while (i < end)
            {
                _ = line.Append(CultureInfo.InvariantCulture, $" {offsets[i]},");
                i++;
            }

            await writer.WriteLineAsync(line, cancellationToken).ConfigureAwait(false);
        }

        await writer.WriteLineAsync("    ];".AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes one UTF-8 literal per entry and offsets into their concatenation.</summary>
    /// <param name="writer">Generated source writer.</param>
    /// <param name="property">Byte span name.</param>
    /// <param name="offsetProperty">Offset span name.</param>
    /// <param name="values">Original entries.</param>
    /// <param name="order">Bucket order.</param>
    /// <param name="cancellationToken">Cancellation for writing.</param>
    /// <returns>The asynchronous write.</returns>
    private static async Task WriteBlobAsync(TextWriter writer, ApiCompatString property, ApiCompatString offsetProperty, byte[][] values, int[] order, CancellationToken cancellationToken)
    {
        await writer.WriteLineAsync($"\n    internal static ReadOnlySpan<byte> {property} =>".AsMemory(), cancellationToken).ConfigureAwait(false);
        var offsets = new int[order.Length + 1];
        StringBuilder line = new();
        for (var i = 0; i < order.Length; i++)
        {
            var value = values[order[i]];
            offsets[i + 1] = checked(offsets[i] + value.Length);
            _ = line.Clear().Append("        ");
            if (i % LiteralsPerGroup == 0)
            {
                _ = line.Append('(');
            }

            AppendUtf8Literal(line, value);
            if ((i + 1) % LiteralsPerGroup == 0 || i + 1 == order.Length)
            {
                _ = line.Append(')');
            }

            _ = line.Append(i + 1 == order.Length ? ";" : " +");
            await writer.WriteLineAsync(line, cancellationToken).ConfigureAwait(false);
        }

        if (order.Length == 0)
        {
            await writer.WriteLineAsync("        \"\"u8;".AsMemory(), cancellationToken).ConfigureAwait(false);
        }

        await WriteOffsetsAsync(writer, offsetProperty, offsets, cancellationToken).ConfigureAwait(false);
    }
}
