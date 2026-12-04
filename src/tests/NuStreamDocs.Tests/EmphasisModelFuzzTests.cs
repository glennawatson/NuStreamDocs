// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Tests;

/// <summary>Checks the flanking, pairing, and rendering models for generated emphasis inputs.</summary>
public class EmphasisModelFuzzTests
{
    /// <summary>Generated case count per property.</summary>
    private const int Samples = 256;

    /// <summary>Maximum generated word length.</summary>
    private const int WordLimit = 20;

    /// <summary>Maximum generated delimiter run length, including values that require a pooled table.</summary>
    private const int RunLimit = 48;

    /// <summary>Delimiter markers one side of a strong span uses.</summary>
    private const int StrongWidth = 2;

    /// <summary>Largest supported count of generated markers.</summary>
    private const int MarkerLimit = RunLimit * 2;

    /// <summary>Neighbors grouped by their known CommonMark character class.</summary>
    private static readonly (string Text, Neighbor Kind)[] Neighbors =
    [
        (string.Empty, Neighbor.White),
        ("\t", Neighbor.White),
        ("\f", Neighbor.White),
        ("\u00A0", Neighbor.White),
        ("\u2003", Neighbor.White),
        ("(", Neighbor.Punctuation),
        ("!", Neighbor.Punctuation),
        ("«", Neighbor.Punctuation),
        ("»", Neighbor.Punctuation),
        ("€", Neighbor.Punctuation),
        ("😀", Neighbor.Punctuation),
        ("v", Neighbor.Word),
        ("2", Neighbor.Word),
        ("é", Neighbor.Word),
        ("β", Neighbor.Word),
        ("漢", Neighbor.Word)
    ];

    /// <summary>Inline constructs with a marker that cannot close an outer pair.</summary>
    private static readonly string[] ProtectedConstructs =
    [
        "`literal*`",
        "<span title=\"*\">text</span>",
        "<https://example.test/a*>",
        "[label*](target)",
        "![label*](target)"
    ];

    /// <summary>Expected character categories for the generated neighbors.</summary>
    private enum Neighbor
    {
        /// <summary>Whitespace or absent.</summary>
        White = 0,

        /// <summary>Punctuation or symbol.</summary>
        Punctuation = 1,

        /// <summary>Ordinary content.</summary>
        Word = 2,
    }

    /// <summary>UTF-8 neighbor categories produce the same flanking flags as the reference table.</summary>
    [Test]
    public void FlankingFollowsNeighborTable()
    {
        var neighbor = Gen.Int[0, Neighbors.Length - 1];
        Gen.Select(neighbor, neighbor, Gen.Bool).Sample(MatchesFlankingRules, iter: Samples);
    }

    /// <summary>Plain runs use the nearest closer and preserve every surplus delimiter.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Test]
    public void PairingAndRenderingPreserveSurplusMarkers() =>
        Gen.Select(Gen.String[Gen.Char['α', 'ω'], 1, WordLimit], Gen.Int[1, RunLimit], Gen.Int[1, RunLimit], Gen.Bool)
            .Sample(MatchesRunModel, iter: Samples);

    /// <summary>Markers inside complete inline constructs cannot close an outer emphasis span.</summary>
    [Test]
    public void ProtectedMarkersDoNotPair()
    {
        var construct = Gen.Int[0, ProtectedConstructs.Length - 1];
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, WordLimit], construct)
            .Sample(OnlyPairsOuterMarkers, iter: Samples);
    }

    /// <summary>Builds the expected delimiter flags for the selected neighboring classes.</summary>
    /// <param name="beforeIndex">Selected left neighbor.</param>
    /// <param name="afterIndex">Selected right neighbor.</param>
    /// <param name="underscore">True for underscore rather than asterisk.</param>
    /// <returns>True when the byte classifier matches the category table.</returns>
    private static bool MatchesFlankingRules(int beforeIndex, int afterIndex, bool underscore)
    {
        var (before, left) = Neighbors[beforeIndex];
        var (after, right) = Neighbors[afterIndex];
        var expected = (left, right) switch
        {
            (Neighbor.White, Neighbor.White) => (false, false),
            (Neighbor.White, _) or (Neighbor.Punctuation, Neighbor.Word) => (true, false),
            (_, Neighbor.White) or (Neighbor.Word, Neighbor.Punctuation) => (false, true),
            (Neighbor.Word, Neighbor.Word) when underscore => (false, false),
            _ => (true, true)
        };
        var marker = underscore ? '_' : '*';
        return EmphasisFlanking.Classify(Encoding.UTF8.GetBytes($"{before}{marker}{after}"), Encoding.UTF8.GetByteCount(before), 1, (byte)marker) == expected;
    }

    /// <summary>Compares the actual delimiter table and rendered output with the expected matched length.</summary>
    /// <param name="word">Generated inline word.</param>
    /// <param name="open">Length of the opening run.</param>
    /// <param name="close">Length of the closing run.</param>
    /// <param name="underscore">True for underscore rather than asterisk.</param>
    /// <returns>True when pairing and output match the model.</returns>
    private static bool MatchesRunModel(string word, int open, int close, bool underscore)
    {
        var marker = underscore ? '_' : '*';
        var source = Encoding.UTF8.GetBytes($"{new string(marker, open)}{word}{new string(marker, close)}");
        var matched = Math.Min(open, close);
        return MatchesPairPositions(source, open, close, matched)
            && MatchesMarkup(source, word, marker, open - matched, close - matched, matched);
    }

    /// <summary>Checks the ordered delimiter pairs and their byte boundaries.</summary>
    /// <param name="source">Inline source.</param>
    /// <param name="open">Length of the opening run.</param>
    /// <param name="close">Length of the closing run.</param>
    /// <param name="matched">Number of markers paired on each end.</param>
    /// <returns>True when all recorded pairs match.</returns>
    private static bool MatchesPairPositions(byte[] source, int open, int close, int matched)
    {
        Span<EmphasisRun> runs = stackalloc EmphasisRun[MarkerLimit];
        Span<EmphasisPair> pairs = stackalloc EmphasisPair[MarkerLimit / StrongWidth];
        Span<int> stack = stackalloc int[MarkerLimit];
        EmphasisTable table = new(runs, pairs, stack);
        EmphasisMatcher.Build(source, ref table);

        var expectedPairs = (matched + 1) / StrongWidth;
        if (table.PairCount != expectedPairs)
        {
            return false;
        }

        var used = 0;
        for (var index = 0; index < expectedPairs; index++)
        {
            var size = Math.Min(StrongWidth, matched - used);
            var pair = table.Pairs[index];
            if (pair.OpenStart != open - used - size || pair.CloseStart != source.Length - close + used || pair.Length != size)
            {
                return false;
            }

            used += size;
        }

        return true;
    }

    /// <summary>Checks that rendering balances emphasis tags and leaves surplus markers in source order.</summary>
    /// <param name="source">Inline source.</param>
    /// <param name="word">Expected text content.</param>
    /// <param name="marker">Original delimiter.</param>
    /// <param name="before">Surplus opening count.</param>
    /// <param name="after">Surplus closing count.</param>
    /// <param name="matched">Number of paired markers on each end.</param>
    /// <returns>True when the HTML matches the expected markup.</returns>
    private static bool MatchesMarkup(byte[] source, string word, char marker, int before, int after, int matched)
    {
        var content = word;
        for (var index = 0; index < matched / StrongWidth; index++)
        {
            content = $"<strong>{content}</strong>";
        }

        if (matched % StrongWidth is not 0)
        {
            content = $"<em>{content}</em>";
        }

        var expected = $"{new string(marker, before)}{content}{new string(marker, after)}";
        ArrayBufferWriter<byte> writer = new();
        InlineRenderer.Render(source, writer);
        return Encoding.UTF8.GetString(writer.WrittenSpan) == expected;
    }

    /// <summary>Checks that a generated protected marker does not change the outer pair's byte positions.</summary>
    /// <param name="word">Generated text in the outer span.</param>
    /// <param name="kind">Kind of protected inline construct.</param>
    /// <returns>True when only the outer markers pair.</returns>
    private static bool OnlyPairsOuterMarkers(string word, int kind)
    {
        var source = Encoding.UTF8.GetBytes($"*{word} {ProtectedConstructs[kind]} tail*");
        return MatchesPairPositions(source, 1, 1, 1);
    }
}
