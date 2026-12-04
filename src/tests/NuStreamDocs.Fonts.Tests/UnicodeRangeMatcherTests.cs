// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Fonts.Tests;

/// <summary>Coverage for <see cref="UnicodeRangeMatcher"/>.</summary>
public class UnicodeRangeMatcherTests
{
    /// <summary>Gets the Unicode range covering Latin Extended characters.</summary>
    private static ReadOnlySpan<byte> LatinExtendedRangeBytes => "U+0100-024F"u8;

    /// <summary>A fresh bitset has only block 0 (ASCII) set; <c>MarkSeen</c> sets the blocks the text touches.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MarkSeenSetsTouchedBlocks()
    {
        var ascii = UnicodeRangeMatcher.NewSeenBlocks();
        UnicodeRangeMatcher.MarkSeen("Hello, world!"u8, ascii);
        await Assert.That(ascii[0]).IsTrue();
        await Assert.That(ascii[4]).IsFalse(); // U+0400 block — no Cyrillic seen.

        var withCyrillic = UnicodeRangeMatcher.NewSeenBlocks();
        UnicodeRangeMatcher.MarkSeen("Привет"u8, withCyrillic); // П = U+041F → block 4.
        await Assert.That(withCyrillic[0]).IsTrue();
        await Assert.That(withCyrillic[4]).IsTrue();
    }

    /// <summary>An ASCII-only bitset overlaps the Latin range but not the Cyrillic range.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OverlapsRespectsSeenBlocks()
    {
        var ascii = UnicodeRangeMatcher.NewSeenBlocks();
        await Assert.That(UnicodeRangeMatcher.Overlaps("U+0000-00FF, U+0131, U+0152-0153"u8, ascii)).IsTrue();
        await Assert.That(UnicodeRangeMatcher.Overlaps("U+00??"u8, ascii)).IsTrue();
        await Assert.That(UnicodeRangeMatcher.Overlaps("U+0400-045F"u8, ascii)).IsFalse();
        await Assert.That(UnicodeRangeMatcher.Overlaps(LatinExtendedRangeBytes, ascii)).IsFalse();

        var withCyrillic = UnicodeRangeMatcher.NewSeenBlocks();
        UnicodeRangeMatcher.MarkSeen("Привет"u8, withCyrillic);
        await Assert.That(UnicodeRangeMatcher.Overlaps("U+0400-045F"u8, withCyrillic)).IsTrue();

        var withLatinExt = UnicodeRangeMatcher.NewSeenBlocks();
        UnicodeRangeMatcher.MarkSeen(
            "café"u8,
            withLatinExt); // é = U+00E9 → block 0, but ē U+0113 would be block 1; here only block 0.
        await Assert.That(UnicodeRangeMatcher.Overlaps(LatinExtendedRangeBytes, withLatinExt)).IsFalse();
        UnicodeRangeMatcher.MarkSeen("Tōkyō"u8, withLatinExt); // ō = U+014D → block 1.
        await Assert.That(UnicodeRangeMatcher.Overlaps(LatinExtendedRangeBytes, withLatinExt)).IsTrue();
    }

    /// <summary>A garbled range value never throws and simply doesn't overlap.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GarbledRangeDoesNotOverlap()
    {
        var ascii = UnicodeRangeMatcher.NewSeenBlocks();
        await Assert.That(UnicodeRangeMatcher.Overlaps("not a range"u8, ascii)).IsFalse();
        await Assert.That(UnicodeRangeMatcher.Overlaps([], ascii)).IsFalse();
        await Assert.That(UnicodeRangeMatcher.Overlaps("U+04ZZ"u8, ascii)).IsFalse();
    }

    /// <summary>Malformed bytes and supplemental Unicode characters do not hide later BMP characters.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task MarksBmpTextAfterMalformedUtf8AndEmoji()
    {
        var withoutBmp = UnicodeRangeMatcher.NewSeenBlocks();
        UnicodeRangeMatcher.MarkSeen([0xFF, .. "😀"u8, 0xC2], withoutBmp);
        await Assert.That(UnicodeRangeMatcher.Overlaps("U+1F600,U+0400"u8, withoutBmp)).IsFalse();

        UnicodeRangeMatcher.MarkSeen([0xFF, .. "😀Ж"u8, 0xC2], withoutBmp);
        await Assert.That(UnicodeRangeMatcher.Overlaps("u+0400-04ff"u8, withoutBmp)).IsTrue();
    }

    /// <summary>Invalid list parts are skipped and do not interfere with later entries.</summary>
    /// <param name="range">A CSS range list.</param>
    /// <param name="overlaps">Whether the expected entry covers ASCII.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("U+-0123", false)]
    [Arguments("U+0200-", false)]
    [Arguments("U+10000-10FFFE", false)]
    [Arguments("U+0080-0040", false)]
    [Arguments("U-0041, u+ab,", true)]
    [Arguments("U+_0,U+000a,U+4321", true)]
    [Arguments("U+0/3,U+00@,U+00G,U+00g", false)]
    public async Task AppliesUnicodeRangeBoundaries(string range, bool overlaps)
    {
        var actual = UnicodeRangeMatcher.Overlaps(Encoding.UTF8.GetBytes(range), UnicodeRangeMatcher.NewSeenBlocks());
        await Assert.That(actual).IsEqualTo(overlaps);
    }
}
