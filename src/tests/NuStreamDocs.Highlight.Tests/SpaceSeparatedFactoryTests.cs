// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Highlight.Languages.Common.Builders;

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Tests for the space-separated keyword and operator factories.</summary>
public class SpaceSeparatedFactoryTests
{
    /// <summary>Factories can produce empty sets, which never contain a word.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task EmptyKeywordSetsNeverContainAWord()
    {
        ByteKeywordSet[] empty =
        [
            ByteKeywordSet.Create(),
            ByteKeywordSet.CreateIgnoreCase(),
            ByteKeywordSet.CreateFromSpaceSeparated("   "u8, []),
            ByteKeywordSet.CreateFromSpaceSeparated([], "\t"u8, []),
            ByteKeywordSet.CreateFromSpaceSeparated([], [], [], "  "u8),
        ];
        foreach (var set in empty)
        {
            await Assert.That(set.Contains([])).IsFalse();
            await Assert.That(set.Contains("x"u8)).IsFalse();
            await Assert.That(set.FirstByteSet.Contains((byte)'x')).IsFalse();
        }
    }

    /// <summary>An empty chunk does not discard the keywords supplied in the other chunk.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task OneEmptyChunkPreservesEitherSide()
    {
        var first = ByteKeywordSet.CreateFromSpaceSeparated("one two"u8, []);
        var second = ByteKeywordSet.CreateFromSpaceSeparatedIgnoreCase([], "one two"u8);
        await Assert.That(first.Contains("one"u8)).IsTrue();
        await Assert.That(first.Contains("TWO"u8)).IsFalse();
        await Assert.That(second.Contains("ONE"u8)).IsTrue();
        await Assert.That(second.Contains("two"u8)).IsTrue();
    }

    /// <summary>Keyword entries cannot be null or empty.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RejectsInvalidKeywordEntries()
    {
        await Assert.That(static () => ByteKeywordSet.Create([[]])).Throws<ArgumentException>();
        await Assert.That(static () => ByteKeywordSet.CreateIgnoreCase([null!])).Throws<ArgumentException>();
    }

    /// <summary>Round-trip a known list through CreateFromSpaceSeparated and verify Contains.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ByteKeywordSet_CreateFromSpaceSeparated_round_trips_known_words()
    {
        var set = ByteKeywordSet.CreateFromSpaceSeparated("if else for while return"u8);

        await Assert.That(set.Contains("if"u8)).IsTrue();
        await Assert.That(set.Contains("else"u8)).IsTrue();
        await Assert.That(set.Contains("for"u8)).IsTrue();
        await Assert.That(set.Contains("while"u8)).IsTrue();
        await Assert.That(set.Contains("return"u8)).IsTrue();
        await Assert.That(set.Contains("missing"u8)).IsFalse();
        await Assert.That(set.Contains("IF"u8)).IsFalse();
    }

    /// <summary>Multiple consecutive whitespace characters are treated as a single separator.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ByteKeywordSet_CreateFromSpaceSeparated_skips_empty_runs()
    {
        var set = ByteKeywordSet.CreateFromSpaceSeparated("  if\t\telse  for "u8);

        await Assert.That(set.Contains("if"u8)).IsTrue();
        await Assert.That(set.Contains("else"u8)).IsTrue();
        await Assert.That(set.Contains("for"u8)).IsTrue();
    }

    /// <summary>The case-insensitive variant matches both casings.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ByteKeywordSet_CreateFromSpaceSeparatedIgnoreCase_matches_both_casings()
    {
        var set = ByteKeywordSet.CreateFromSpaceSeparatedIgnoreCase("select from where"u8);

        await Assert.That(set.Contains("select"u8)).IsTrue();
        await Assert.That(set.Contains("SELECT"u8)).IsTrue();
        await Assert.That(set.Contains("Where"u8)).IsTrue();
        await Assert.That(set.Contains("missing"u8)).IsFalse();
    }

    /// <summary>SplitLongestFirst orders alternation entries by descending length.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task OperatorAlternationFactory_SplitLongestFirst_orders_by_descending_length()
    {
        var ops = OperatorAlternationFactory.SplitLongestFirst("+ ..= == += -"u8);

        const int ExpectedOperatorCount = 5;
        await Assert.That(ops.Length).IsEqualTo(ExpectedOperatorCount);
        await Assert.That(ops[0].AsSpan().SequenceEqual("..="u8)).IsTrue();
        await Assert.That(ops[1].AsSpan().SequenceEqual("=="u8)).IsTrue();
        await Assert.That(ops[2].AsSpan().SequenceEqual("+="u8)).IsTrue();
        await Assert.That(ops[3].Length).IsEqualTo(1);
        await Assert.That(ops[4].Length).IsEqualTo(1);
    }

    /// <summary>FirstBytesOf produces a SearchValues containing every leading byte.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task OperatorAlternationFactory_FirstBytesOf_covers_every_leading_byte()
    {
        var ops = OperatorAlternationFactory.SplitLongestFirst("+ -= == ?"u8);
        var first = OperatorAlternationFactory.FirstBytesOf(ops);

        await Assert.That(first.Contains((byte)'+')).IsTrue();
        await Assert.That(first.Contains((byte)'-')).IsTrue();
        await Assert.That(first.Contains((byte)'=')).IsTrue();
        await Assert.That(first.Contains((byte)'?')).IsTrue();
        await Assert.That(first.Contains((byte)'/')).IsFalse();
    }

    /// <summary>Splitting two chunks preserves order within equal-length groups and tolerates empty chunks.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task OperatorChunksAreMergedLongestFirst()
    {
        var combined = OperatorAlternationFactory.SplitLongestFirst("+ +="u8, "== -"u8);
        await Assert.That(combined[0].AsSpan().SequenceEqual("+="u8)).IsTrue();
        await Assert.That(combined[1].AsSpan().SequenceEqual("=="u8)).IsTrue();
        await Assert.That(OperatorAlternationFactory.SplitLongestFirst([], "+"u8)).HasSingleItem();
        await Assert.That(OperatorAlternationFactory.SplitLongestFirst("-"u8, [])).HasSingleItem();
        await Assert.That(OperatorAlternationFactory.SplitLongestFirst([], [])).IsEmpty();
    }

    /// <summary>Operator first-byte tables reject invalid entries before inspecting their bytes.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task OperatorTablesRejectInvalidEntries()
    {
        await Assert.That(static () => OperatorAlternationFactory.FirstBytesOf([[]])).Throws<ArgumentException>();
        await Assert.That(static () => OperatorAlternationFactory.FirstBytesOf([null!])).Throws<ArgumentException>();
    }
}
