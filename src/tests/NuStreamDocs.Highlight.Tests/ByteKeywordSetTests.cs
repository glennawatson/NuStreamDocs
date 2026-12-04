// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Tests the first-byte dispatch of case-insensitive keywords.</summary>
public class ByteKeywordSetTests
{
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
