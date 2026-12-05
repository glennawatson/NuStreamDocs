// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using NuStreamDocs.Highlight.Languages.Common.Builders;

namespace NuStreamDocs.Highlight;

/// <summary>
/// Read-only ASCII keyword set keyed by UTF-8 bytes. Both case-sensitive and
/// case-insensitive variants are supported; case-insensitive entries must be
/// supplied lowercase.
/// </summary>
[System.Diagnostics.DebuggerDisplay("ByteKeywordSet: {FirstByteSet}")]
public sealed class ByteKeywordSet
{
    /// <summary>Maximum number of length counters kept on the stack (512 bytes).</summary>
    private const int StackLengthSlots = 128;

    /// <summary>Number of possible leading byte values.</summary>
    private const int ByteValueCount = 256;

    /// <summary>Empty bucket used as a sentinel for unused length slots.</summary>
    private static readonly byte[][] EmptyBucket = [];

    /// <summary>Length-indexed bucket table (<c>_byLength[len]</c>).</summary>
    private readonly byte[][][] _byLength;

    /// <summary>Whether <see cref="Contains"/> uses the ASCII case-fold compare.</summary>
    private readonly bool _ignoreCase;

    /// <summary>Initializes a new instance of the <see cref="ByteKeywordSet"/> class.</summary>
    /// <param name="byLength">Length-indexed bucket table.</param>
    /// <param name="ignoreCase">Whether to use ASCII case-fold compare.</param>
    /// <param name="firstByteSet">First-byte dispatch set covering every entry's leading byte.</param>
    private ByteKeywordSet(byte[][][] byLength, bool ignoreCase, SearchValues<byte> firstByteSet)
    {
        _byLength = byLength;
        _ignoreCase = ignoreCase;
        FirstByteSet = firstByteSet;
    }

    /// <summary>Gets a first-byte dispatch set covering every keyword's leading byte (and the case-flipped variant for case-insensitive sets).</summary>
    public SearchValues<byte> FirstByteSet { get; }

    /// <summary>Builds a case-sensitive set from the supplied UTF-8 keywords. Pass <c>[.. "name"u8]</c> or <c>[.. "name"u8]</c> per entry.</summary>
    /// <param name="keywords">Keyword bytes; each entry must be non-empty.</param>
    /// <returns>Built set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ByteKeywordSet Create(params byte[][] keywords) => Build(keywords, false);

    /// <summary>Builds a case-insensitive set; entries must already be lowercase ASCII.</summary>
    /// <param name="lowercaseKeywords">Lowercase UTF-8 keyword bytes.</param>
    /// <returns>Built set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ByteKeywordSet CreateIgnoreCase(params byte[][] lowercaseKeywords) => Build(lowercaseKeywords, true);

    /// <summary>Builds a case-sensitive set from a single UTF-8 byte literal whose entries are separated by ASCII space or tab.</summary>
    /// <param name="spaceSeparated">Whitespace-delimited UTF-8 keyword bytes (e.g. <c>"if else for"u8</c>).</param>
    /// <returns>Built set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ByteKeywordSet CreateFromSpaceSeparated(ReadOnlySpan<byte> spaceSeparated) =>
        BuildFromChunks(false, spaceSeparated);

    /// <summary>Builds a case-sensitive set from two space-delimited UTF-8 chunks (the second is appended after a synthetic separator).</summary>
    /// <param name="spaceSeparatedFirst">First chunk of whitespace-delimited UTF-8 keyword bytes.</param>
    /// <param name="spaceSeparatedSecond">Second chunk of whitespace-delimited UTF-8 keyword bytes.</param>
    /// <returns>Built set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ByteKeywordSet CreateFromSpaceSeparated(
        ReadOnlySpan<byte> spaceSeparatedFirst,
        ReadOnlySpan<byte> spaceSeparatedSecond) =>
        BuildFromChunks(false, spaceSeparatedFirst, spaceSeparatedSecond);

    /// <summary>Builds a case-sensitive set from three space-delimited UTF-8 chunks (each is appended after a synthetic separator).</summary>
    /// <param name="spaceSeparatedFirst">First chunk.</param>
    /// <param name="spaceSeparatedSecond">Second chunk.</param>
    /// <param name="spaceSeparatedThird">Third chunk.</param>
    /// <returns>Built set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ByteKeywordSet CreateFromSpaceSeparated(
        ReadOnlySpan<byte> spaceSeparatedFirst,
        ReadOnlySpan<byte> spaceSeparatedSecond,
        ReadOnlySpan<byte> spaceSeparatedThird) =>
        BuildFromChunks(false, spaceSeparatedFirst, spaceSeparatedSecond, spaceSeparatedThird);

    /// <summary>Builds a case-sensitive set from four space-delimited UTF-8 chunks.</summary>
    /// <param name="spaceSeparatedFirst">First chunk.</param>
    /// <param name="spaceSeparatedSecond">Second chunk.</param>
    /// <param name="spaceSeparatedThird">Third chunk.</param>
    /// <param name="spaceSeparatedFourth">Fourth chunk.</param>
    /// <returns>Built set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ByteKeywordSet CreateFromSpaceSeparated(
        ReadOnlySpan<byte> spaceSeparatedFirst,
        ReadOnlySpan<byte> spaceSeparatedSecond,
        ReadOnlySpan<byte> spaceSeparatedThird,
        ReadOnlySpan<byte> spaceSeparatedFourth) =>
        BuildFromChunks(false, spaceSeparatedFirst, spaceSeparatedSecond, spaceSeparatedThird, spaceSeparatedFourth);

    /// <summary>Builds a case-insensitive set from a single UTF-8 byte literal whose entries are separated by ASCII space or tab; entries must already be lowercase ASCII.</summary>
    /// <param name="spaceSeparatedLowercase">Whitespace-delimited lowercase UTF-8 keyword bytes (e.g. <c>"select from where"u8</c>).</param>
    /// <returns>Built set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ByteKeywordSet CreateFromSpaceSeparatedIgnoreCase(ReadOnlySpan<byte> spaceSeparatedLowercase) =>
        BuildFromChunks(true, spaceSeparatedLowercase);

    /// <summary>Builds a case-insensitive set from two space-delimited UTF-8 chunks (entries must already be lowercase ASCII).</summary>
    /// <param name="spaceSeparatedLowercaseFirst">First chunk of whitespace-delimited lowercase UTF-8 keyword bytes.</param>
    /// <param name="spaceSeparatedLowercaseSecond">Second chunk of whitespace-delimited lowercase UTF-8 keyword bytes.</param>
    /// <returns>Built set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ByteKeywordSet CreateFromSpaceSeparatedIgnoreCase(
        ReadOnlySpan<byte> spaceSeparatedLowercaseFirst,
        ReadOnlySpan<byte> spaceSeparatedLowercaseSecond) =>
        BuildFromChunks(true, spaceSeparatedLowercaseFirst, spaceSeparatedLowercaseSecond);

    /// <summary>Builds a case-insensitive set from three space-delimited UTF-8 chunks (entries must already be lowercase ASCII).</summary>
    /// <param name="spaceSeparatedLowercaseFirst">First chunk.</param>
    /// <param name="spaceSeparatedLowercaseSecond">Second chunk.</param>
    /// <param name="spaceSeparatedLowercaseThird">Third chunk.</param>
    /// <returns>Built set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ByteKeywordSet CreateFromSpaceSeparatedIgnoreCase(
        ReadOnlySpan<byte> spaceSeparatedLowercaseFirst,
        ReadOnlySpan<byte> spaceSeparatedLowercaseSecond,
        ReadOnlySpan<byte> spaceSeparatedLowercaseThird) =>
        BuildFromChunks(true, spaceSeparatedLowercaseFirst, spaceSeparatedLowercaseSecond, spaceSeparatedLowercaseThird);

    /// <summary>Returns true when <paramref name="word"/> matches one of the registered keywords.</summary>
    /// <param name="word">Candidate word (UTF-8 bytes).</param>
    /// <returns>True on match.</returns>
    public bool Contains(ReadOnlySpan<byte> word)
    {
        if ((uint)word.Length >= (uint)_byLength.Length)
        {
            return false;
        }

        var bucket = _byLength[word.Length];
        for (var i = 0; i < bucket.Length; i++)
        {
            if (_ignoreCase ? AsciiByteHelpers.EqualsIgnoreAsciiCase(word, bucket[i]) : word.SequenceEqual(bucket[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Matches a leading identifier against this keyword set.</summary>
    /// <param name="slice">Source bytes starting at the token.</param>
    /// <returns>The matched identifier length, or zero.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int MatchKeyword(ReadOnlySpan<byte> slice) => TokenMatchers.MatchKeyword(slice, this);

    /// <summary>Copies delimited input straight into the final buckets, without a temporary array of keywords per chunk.</summary>
    /// <param name="ignoreCase">Whether to fold ASCII letters.</param>
    /// <param name="first">First chunk.</param>
    /// <param name="second">Second chunk.</param>
    /// <param name="third">Third chunk.</param>
    /// <param name="fourth">Fourth chunk.</param>
    /// <returns>The keyword set.</returns>
    private static ByteKeywordSet BuildFromChunks(
        bool ignoreCase,
        ReadOnlySpan<byte> first,
        ReadOnlySpan<byte> second = default,
        ReadOnlySpan<byte> third = default,
        ReadOnlySpan<byte> fourth = default)
    {
        Span<int> counts = stackalloc int[StackLengthSlots];
        Span<bool> leading = stackalloc bool[ByteValueCount];
        counts.Clear();
        leading.Clear();
        var longest = CountChunk(first, counts, leading, ignoreCase);
        longest = Math.Max(longest, CountChunk(second, counts, leading, ignoreCase));
        longest = Math.Max(longest, CountChunk(third, counts, leading, ignoreCase));
        longest = Math.Max(longest, CountChunk(fourth, counts, leading, ignoreCase));
        if (longest == 0)
        {
            return new([], ignoreCase, SearchValues.Create(ReadOnlySpan<byte>.Empty));
        }

        int[]? rented = null;
        try
        {
            if (longest >= counts.Length)
            {
                rented = ArrayPool<int>.Shared.Rent(longest + 1);
                var allCounts = rented.AsSpan(0, longest + 1);
                allCounts.Clear();
                counts.CopyTo(allCounts);
                CountLongWords(first, allCounts);
                CountLongWords(second, allCounts);
                CountLongWords(third, allCounts);
                CountLongWords(fourth, allCounts);
                counts = allCounts;
            }

            counts = counts[..(longest + 1)];
            var buckets = AllocateBuckets(counts);
            counts.Clear();
            CopyChunk(first, counts, buckets);
            CopyChunk(second, counts, buckets);
            CopyChunk(third, counts, buckets);
            CopyChunk(fourth, counts, buckets);
            return new(buckets, ignoreCase, MaterializeFlags(leading));
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<int>.Shared.Return(rented);
            }
        }
    }

    /// <summary>Counts common lengths and records possible first bytes for every word.</summary>
    /// <param name="chunk">Delimited input.</param>
    /// <param name="counts">Stack-backed length counts.</param>
    /// <param name="leading">First-byte flags.</param>
    /// <param name="ignoreCase">Whether to include the opposite ASCII case.</param>
    /// <returns>The longest word in the chunk, or zero for empty input.</returns>
    private static int CountChunk(ReadOnlySpan<byte> chunk, Span<int> counts, Span<bool> leading, bool ignoreCase)
    {
        var longest = 0;
        while (WhitespaceSplitter.TryNextToken(ref chunk, out var word))
        {
            longest = Math.Max(longest, word.Length);
            if (word.Length < counts.Length)
            {
                counts[word.Length]++;
            }

            leading[word[0]] = true;
            if (ignoreCase)
            {
                leading[CaseFlip(word[0])] = true;
            }
        }

        return longest;
    }

    /// <summary>Completes counts for lengths outside the stack-backed table.</summary>
    /// <param name="chunk">Delimited input.</param>
    /// <param name="counts">Length counts including the entries already counted on the stack.</param>
    private static void CountLongWords(ReadOnlySpan<byte> chunk, Span<int> counts)
    {
        while (WhitespaceSplitter.TryNextToken(ref chunk, out var word))
        {
            if (word.Length >= StackLengthSlots)
            {
                counts[word.Length]++;
            }
        }
    }

    /// <summary>Copies each span into its final length bucket.</summary>
    /// <param name="chunk">Delimited input.</param>
    /// <param name="positions">Next index in each bucket.</param>
    /// <param name="buckets">Final length buckets.</param>
    private static void CopyChunk(ReadOnlySpan<byte> chunk, Span<int> positions, byte[][][] buckets)
    {
        while (WhitespaceSplitter.TryNextToken(ref chunk, out var word))
        {
            ref var position = ref positions[word.Length];
            buckets[word.Length][position] = word.ToArray();
            position++;
        }
    }

    /// <summary>Allocates exactly one reference per entry of each occupied length.</summary>
    /// <param name="counts">Number of words in each length bucket.</param>
    /// <returns>The final length buckets.</returns>
    private static byte[][][] AllocateBuckets(ReadOnlySpan<int> counts)
    {
        var buckets = new byte[counts.Length][][];
        for (var length = 0; length < counts.Length; length++)
        {
            buckets[length] = counts[length] == 0 ? EmptyBucket : new byte[counts[length]][];
        }

        return buckets;
    }

    /// <summary>Builds the length-indexed bucket table from the supplied keywords.</summary>
    /// <param name="keywords">Keyword bytes.</param>
    /// <param name="ignoreCase">Whether to use ASCII case-fold compare.</param>
    /// <returns>Built set.</returns>
    /// <exception cref="ArgumentException">Thrown when <c>kw is null or []</c>.</exception>
    private static ByteKeywordSet Build(byte[][] keywords, bool ignoreCase)
    {
        if (keywords.Length is 0)
        {
            return new([], ignoreCase, SearchValues.Create(ReadOnlySpan<byte>.Empty));
        }

        var maxLen = 0;
        for (var i = 0; i < keywords.Length; i++)
        {
            var kw = keywords[i];
            if (kw is null or [])
            {
                throw new ArgumentException("Keyword bytes must be non-null and non-empty.", nameof(keywords));
            }

            if (kw.Length > maxLen)
            {
                maxLen = kw.Length;
            }
        }

        return new(BuildLengthBuckets(keywords, maxLen + 1), ignoreCase, BuildFirstByteSet(keywords, ignoreCase));
    }

    /// <summary>Groups keywords of the same length without changing their lookup order.</summary>
    /// <param name="keywords">Validated keywords.</param>
    /// <param name="lengthSlots">Number of distinct lengths from zero through the maximum.</param>
    /// <returns>One bucket per keyword length.</returns>
    private static byte[][][] BuildLengthBuckets(byte[][] keywords, int lengthSlots)
    {
        int[]? rental = null;
        Span<int> counts = lengthSlots <= StackLengthSlots
            ? stackalloc int[lengthSlots]
            : (rental = ArrayPool<int>.Shared.Rent(lengthSlots)).AsSpan(0, lengthSlots);
        try
        {
            counts.Clear();
            foreach (var keyword in keywords)
            {
                counts[keyword.Length]++;
            }

            var byLength = AllocateBuckets(counts);

            // Fill from the end to preserve input order while reusing the counts as write positions.
            for (var i = keywords.Length - 1; i >= 0; i--)
            {
                var keyword = keywords[i];
                counts[keyword.Length]--;
                byLength[keyword.Length][counts[keyword.Length]] = keyword;
            }

            return byLength;
        }
        finally
        {
            if (rental is not null)
            {
                ArrayPool<int>.Shared.Return(rental);
            }
        }
    }

    /// <summary>Builds a <see cref="SearchValues{T}"/> covering every <paramref name="keywords"/> entry's leading byte; for case-insensitive sets the case-flipped variant is included too.</summary>
    /// <param name="keywords">Keyword bytes.</param>
    /// <param name="ignoreCase">Whether to include the case-flipped variant of each ASCII-letter first byte.</param>
    /// <returns>First-byte dispatch set.</returns>
    private static SearchValues<byte> BuildFirstByteSet(byte[][] keywords, bool ignoreCase)
    {
        Span<bool> seen = stackalloc bool[ByteValueCount];
        seen.Clear();
        for (var i = 0; i < keywords.Length; i++)
        {
            var first = keywords[i][0];
            seen[first] = true;
            if (ignoreCase)
            {
                seen[CaseFlip(first)] = true;
            }
        }

        return MaterializeFlags(seen);
    }

    /// <summary>Returns the case-flipped variant for ASCII letters; non-letters pass through unchanged.</summary>
    /// <param name="b">Byte to flip.</param>
    /// <returns>Flipped byte (or original).</returns>
    private static byte CaseFlip(byte b) =>
        AsciiByteHelpers.IsAsciiLetter(b) ? (byte)(b ^ AsciiByteHelpers.AsciiCaseBit) : b;

    /// <summary>Builds a <see cref="SearchValues{T}"/> from a 256-slot bool flag table.</summary>
    /// <param name="seen">Per-byte flag array.</param>
    /// <returns>Search values covering every set byte.</returns>
    private static SearchValues<byte> MaterializeFlags(in ReadOnlySpan<bool> seen)
    {
        Span<byte> result = stackalloc byte[ByteValueCount];
        var idx = 0;
        for (var b = 0; b < seen.Length; b++)
        {
            if (!seen[b])
            {
                continue;
            }

            result[idx] = (byte)b;
            idx++;
        }

        return SearchValues.Create(result[..idx]);
    }
}
