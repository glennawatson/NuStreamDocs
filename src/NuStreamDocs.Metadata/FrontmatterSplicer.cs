// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Metadata;

/// <summary>Splices inherited frontmatter keys into a page's UTF-8 source; keys already declared by the page are not overwritten.</summary>
internal static class FrontmatterSplicer
{
    /// <summary>Gets UTF-8 bytes of the YAML frontmatter delimiter <c>---\n</c>.</summary>
    private static ReadOnlySpan<byte> DelimiterLine => "---\n"u8;

    /// <summary>Writes <paramref name="source"/> into <paramref name="writer"/>, splicing any inherited keys from <paramref name="extra"/> that the page hasn't already defined.</summary>
    /// <param name="source">UTF-8 page bytes (frontmatter + body, or just body).</param>
    /// <param name="extra">Merged inherited-keys body (no surrounding <c>---</c>); empty for a no-op pass-through.</param>
    /// <param name="writer">UTF-8 sink.</param>
    internal static void Splice(ReadOnlySpan<byte> source, ReadOnlySpan<byte> extra, IBufferWriter<byte> writer)
    {
        if (extra.IsEmpty)
        {
            Write(writer, source);
            return;
        }

        if (!YamlByteScanner.TryFindFrontmatter(source, out var closingLineStart, out _))
        {
            // No existing frontmatter — wrap the inherited block.
            Write(writer, DelimiterLine);
            Write(writer, extra);
            EnsureTrailingNewline(writer, extra);
            Write(writer, DelimiterLine);
            Write(writer, source);
            return;
        }

        // Existing frontmatter: copy it through up to the closing `---` line,
        // append any inherited keys the page didn't declare, then close.
        var existing = source[..closingLineStart];
        Write(writer, existing);

        AppendFreshKeys(existing, extra, writer);
        Write(writer, source[closingLineStart..]);
    }

    /// <summary>Appends every top-level key from <paramref name="extra"/> to <paramref name="writer"/> that <paramref name="existingFrontmatter"/> hasn't already defined.</summary>
    /// <param name="existingFrontmatter">Page's own frontmatter bytes (including opening <c>---</c>).</param>
    /// <param name="extra">Inherited-keys body.</param>
    /// <param name="writer">UTF-8 sink.</param>
    private static void AppendFreshKeys(
        ReadOnlySpan<byte> existingFrontmatter,
        ReadOnlySpan<byte> extra,
        IBufferWriter<byte> writer)
    {
        var existingKeys = CollectKeys(existingFrontmatter);
        try
        {
            var cursor = 0;
            while (cursor < extra.Length)
            {
                var lineStart = cursor;
                var lineEnd = Utf8LineSpan.LfLineEnd(extra, cursor);
                var line = extra[lineStart..lineEnd];
                if (!YamlByteScanner.IsTopLevelKey(line))
                {
                    cursor = lineEnd;
                    continue;
                }

                var key = YamlByteScanner.KeyOf(line);
                if (existingKeys.ContainsByUtf8(key))
                {
                    cursor = YamlByteScanner.AdvancePastValue(extra, lineEnd);
                    continue;
                }

                var valueEnd = YamlByteScanner.AdvancePastValue(extra, lineEnd);
                Write(writer, extra[lineStart..valueEnd]);
                EnsureTrailingNewline(writer, extra[lineStart..valueEnd]);

                cursor = valueEnd;
            }
        }
        finally
        {
            existingKeys.Clear();
        }
    }

    /// <summary>Collects every top-level key from <paramref name="frontmatter"/>.</summary>
    /// <param name="frontmatter">Page frontmatter bytes including the opening <c>---</c>.</param>
    /// <returns>Set of top-level UTF-8 key bytes, ordinal-compared.</returns>
    private static HashSet<byte[]> CollectKeys(ReadOnlySpan<byte> frontmatter)
    {
        HashSet<byte[]> keys = [with(ByteArrayComparer.Instance)];
        var cursor = Utf8LineSpan.LfLineEnd(frontmatter, 0);
        while (cursor < frontmatter.Length)
        {
            var lineEnd = Utf8LineSpan.LfLineEnd(frontmatter, cursor);
            var line = frontmatter[cursor..lineEnd];
            if (YamlByteScanner.IsTopLevelKey(line))
            {
                var key = YamlByteScanner.KeyOf(line);
                _ = keys.Add(key.ToArray());
            }

            cursor = lineEnd;
        }

        return keys;
    }

    /// <summary>Bulk-writes <paramref name="bytes"/> into <paramref name="writer"/>.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="bytes">Bytes.</param>
    private static void Write(IBufferWriter<byte> writer, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return;
        }

        var dst = writer.GetSpan(bytes.Length);
        bytes.CopyTo(dst);
        writer.Advance(bytes.Length);
    }

    /// <summary>Writes a single newline when a nonempty field or block doesn't already end with one.</summary>
    /// <param name="writer">UTF-8 sink.</param>
    /// <param name="extra">Nonempty bytes written before this call.</param>
    private static void EnsureTrailingNewline(IBufferWriter<byte> writer, ReadOnlySpan<byte> extra)
    {
        if (extra[^1] is (byte)'\n')
        {
            return;
        }

        Write(writer, "\n"u8);
    }
}
