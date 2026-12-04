// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using NuStreamDocs.Common;

namespace NuStreamDocs.Toc;

/// <summary>
/// Maps heading text to ASCII identifier-safe slug bytes (matching the python-markdown
/// <c>toc</c> default) and resolves duplicates within a page with a numeric <c>_N</c>
/// suffix starting at <c>1</c>.
/// </summary>
/// <remarks>
/// Lowercase ASCII letters, digits, hyphens, and underscores are retained; whitespace
/// and hyphen runs collapse to a single hyphen; other punctuation is dropped without a
/// separator (so <c>Sequencing/Flow</c> becomes <c>sequencingflow</c>); leading/trailing
/// hyphens are trimmed.
/// </remarks>
internal static class HeadingSlugifier
{
    /// <summary>Initial heading text capacity.</summary>
    private const int InitialHeadingTextCapacity = 64;

    /// <summary>The hyphen byte used as the only allowed punctuation in slugs.</summary>
    private const byte HyphenByte = (byte)'-';

    /// <summary>The underscore byte used as the duplicate-suffix separator (matches python-markdown's <c>toc</c> default).</summary>
    private const byte SuffixSeparatorByte = (byte)'_';

    /// <summary>ASCII offset to convert an upper-case letter to its lower-case counterpart.</summary>
    private const int AsciiUpperToLowerOffset = 32;

    /// <summary>Stack-buffer size used by <see cref="SlugifyToBytes"/> before falling back to the heap.</summary>
    private const int StackSlugBufferSize = 256;

    /// <summary>Byte form of the slug used when a heading reduces to nothing.</summary>
    private static readonly byte[] FallbackSlugBytes = [.. "section"u8];

    /// <summary>Copies the heading records and assigns slugs to the copy.</summary>
    /// <param name="html">Original HTML snapshot, used to read each heading's existing-id span and inner text bytes.</param>
    /// <param name="headings">Heading records to copy.</param>
    /// <returns>A tuple of <c>(headings with slug populated, collisionCount)</c>.</returns>
    internal static (Heading[] Slugged, int Collisions) AssignSlugs(ReadOnlySpan<byte> html, Heading[] headings)
    {
        var result = headings.AsSpan().ToArray();
        return (result, AssignSlugsInPlace(html, result));
    }

    /// <summary>Assigns slugs to the supplied heading records and deduplicates them within the page.</summary>
    /// <param name="html">Original HTML snapshot.</param>
    /// <param name="headings">Heading records to populate.</param>
    /// <returns>The number of duplicate slugs.</returns>
    internal static int AssignSlugsInPlace(ReadOnlySpan<byte> html, Span<Heading> headings)
    {
        if (headings.IsEmpty)
        {
            return 0;
        }

        Dictionary<byte[], int> seen = [with(headings.Length, ByteArrayComparer.Instance)];
        var collisions = 0;

        // One reusable text-decode buffer for the whole page; reset between headings.
        using var textRental = PageBuilderPool.Rent(InitialHeadingTextCapacity);
        var textBuffer = textRental.Writer;

        for (var i = 0; i < headings.Length; i++)
        {
            var h = headings[i];
            byte[] baseSlug;
            if (h.HasExistingId)
            {
                baseSlug = h.ExistingIdBytes(html).ToArray();
            }
            else
            {
                textBuffer.ResetWrittenCount();
                HeadingScanner.DecodeTextInto(html, in h, textBuffer);
                baseSlug = SlugifyToBytes(textBuffer.WrittenSpan);
            }

            var finalSlug = baseSlug;
            if (seen.TryGetValue(baseSlug, out var hit))
            {
                collisions++;
                finalSlug = AppendSuffix(baseSlug, hit);
                seen[baseSlug] = hit + 1;
            }
            else
            {
                seen[baseSlug] = 1;
            }

            headings[i] = h with { Slug = finalSlug };
        }

        return collisions;
    }

    /// <summary>Reduces <paramref name="text"/> bytes to a slug byte array.</summary>
    /// <param name="text">Raw heading text bytes (UTF-8). May contain leading/trailing whitespace and inline punctuation.</param>
    /// <returns>ASCII slug bytes; never empty (returns the fallback when input strips to nothing).</returns>
    internal static byte[] SlugifyToBytes(ReadOnlySpan<byte> text)
    {
        if (text.IsEmpty)
        {
            return FallbackSlugBytes;
        }

        // Output is bounded by input — each byte either emits one byte
        // or a hyphen, but the hyphen is only flushed after at least one
        // slug byte was already written, so length never exceeds input.
        var maxLen = text.Length;
        if (maxLen <= StackSlugBufferSize)
        {
            Span<byte> tmp = stackalloc byte[StackSlugBufferSize];
            var len = WriteSlugCore(text, tmp);
            return len is 0 ? FallbackSlugBytes : tmp[..len].ToArray();
        }

        var rented = ArrayPool<byte>.Shared.Rent(maxLen);
        try
        {
            var len = WriteSlugCore(text, rented);
            return len is 0 ? FallbackSlugBytes : rented.AsSpan(0, len).ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Writes the slug derived from <paramref name="text"/> into <paramref name="dst"/>; returns the byte count written.</summary>
    /// <param name="text">Source UTF-8 text.</param>
    /// <param name="dst">Destination buffer; must be at least <c>text.Length</c> long.</param>
    /// <returns>Bytes written (0 when the slug is empty).</returns>
    private static int WriteSlugCore(ReadOnlySpan<byte> text, in Span<byte> dst)
    {
        var len = 0;
        var pendingHyphen = false;
        for (var i = 0; i < text.Length; i++)
        {
            var b = text[i];
            if (IsSeparator(b))
            {
                pendingHyphen = len > 0;
                continue;
            }

            var slugByte = ToSlugByte(b);
            if (slugByte is 0)
            {
                continue;
            }

            if (pendingHyphen)
            {
                var separatorIndex = len++;
                dst[separatorIndex] = HyphenByte;
            }

            var slugIndex = len++;
            dst[slugIndex] = slugByte;
            pendingHyphen = false;
        }

        return len;
    }

    /// <summary>Folds a UTF-8 byte to its slug byte (lowercase letter, digit, underscore) or <c>0</c> when not slug-eligible.</summary>
    /// <param name="b">Source byte.</param>
    /// <returns>The slug byte, or <c>0</c>.</returns>
    private static byte ToSlugByte(byte b) => b switch
    {
        >= (byte)'A' and <= (byte)'Z' => (byte)(b + AsciiUpperToLowerOffset),
        >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9' or (byte)'_' => b,
        _ => 0
    };

    /// <summary>True for ASCII whitespace and literal hyphen (collapse to a single hyphen separator).</summary>
    /// <param name="b">Source byte.</param>
    /// <returns>True for separator bytes.</returns>
    private static bool IsSeparator(byte b) =>
        b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'-';

    /// <summary>Allocates a fresh <c>{baseSlug}_{n}</c> byte array.</summary>
    /// <param name="baseSlug">The base slug bytes.</param>
    /// <param name="n">Suffix integer (1-based; the first duplicate gets <c>_1</c>).</param>
    /// <returns>The combined slug bytes.</returns>
    private static byte[] AppendSuffix(byte[] baseSlug, int n)
    {
        // A decimal Int32 needs at most 10 digits and a sign.
        const int MaxInt32TextLength = 11;
        Span<byte> digits = stackalloc byte[MaxInt32TextLength];
        _ = n.TryFormat(digits, out var digitCount, default, CultureInfo.InvariantCulture);

        var combined = new byte[baseSlug.Length + 1 + digitCount];
        baseSlug.CopyTo(combined, 0);
        combined[baseSlug.Length] = SuffixSeparatorByte;
        digits[..digitCount].CopyTo(combined.AsSpan(baseSlug.Length + 1));
        return combined;
    }
}
