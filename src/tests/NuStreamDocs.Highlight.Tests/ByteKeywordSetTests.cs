// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Tests the first-byte dispatch of case-insensitive keywords.</summary>
public class ByteKeywordSetTests
{
    /// <summary>Span inputs own their bytes; array inputs retain each caller-owned keyword.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task SpaceSeparatedKeywordsOwnTheirBytesButArrayInputsBorrowEntries()
    {
        byte[] word = [byte.MaxValue, 0, (byte)'k'];
        var owned = ByteKeywordSet.CreateFromSpaceSeparated("first"u8, [], word, "fourth"u8);
        var borrowed = ByteKeywordSet.Create(word);
        word[^1] = (byte)'z';
        await Assert.That(owned.Contains([byte.MaxValue, 0, (byte)'k'])).IsTrue();
        await Assert.That(owned.Contains(word)).IsFalse();
        await Assert.That(borrowed.Contains(word)).IsTrue();
        await Assert.That(owned.Contains("fourth"u8)).IsTrue();
    }

    /// <summary>Long keywords of differing lengths remain distinct in both matching modes.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task LongWordsInDifferentChunksKeepTheirLengths()
    {
        const int Boundary = 128;
        var first = new byte[Boundary];
        var next = new byte[Boundary + 1];
        var longer = new byte[next.Length + 1];
        first.AsSpan().Fill((byte)'a');
        next.AsSpan().Fill((byte)'b');
        longer.AsSpan().Fill((byte)'b');
        var folded = ByteKeywordSet.CreateFromSpaceSeparatedIgnoreCase(first, "short"u8, next);
        var exact = ByteKeywordSet.CreateFromSpaceSeparated(first, next);
        await Assert.That(exact.Contains(longer)).IsFalse();
        await Assert.That(exact.Contains(next)).IsTrue();
        next.AsSpan().Fill((byte)'B');
        await Assert.That(folded.Contains(next)).IsTrue();
        await Assert.That(folded.Contains(longer)).IsFalse();
        await Assert.That(ByteKeywordSet.CreateFromSpaceSeparated(" \t "u8).Contains([])).IsFalse();
    }

    /// <summary>Case-insensitive dispatch flips ASCII letters but never other bytes.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task CaseInsensitiveDispatchPreservesEveryByteAndOnlyFoldsAsciiLetters()
    {
        for (var value = 0; value <= byte.MaxValue; value++)
        {
            var keyword = (byte)value;
            var firstBytes = ByteKeywordSet.CreateIgnoreCase([keyword]).FirstByteSet;
            var character = (char)value;
            var asciiLetter = char.IsAsciiLetter(character);
            var lower = asciiLetter ? (byte)char.ToLowerInvariant(character) : keyword;
            var upper = asciiLetter ? (byte)char.ToUpperInvariant(character) : keyword;
            var mismatch = -1;
            for (var candidate = 0; candidate <= byte.MaxValue; candidate++)
            {
                if (firstBytes.Contains((byte)candidate) == (candidate == lower || candidate == upper))
                {
                    continue;
                }

                mismatch = candidate;
                break;
            }

            await Assert.That(mismatch).IsEqualTo(-1);
        }
    }
}
