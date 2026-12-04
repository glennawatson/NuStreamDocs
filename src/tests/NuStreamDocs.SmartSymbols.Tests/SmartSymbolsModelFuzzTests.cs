// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.SmartSymbols.Tests;

/// <summary>Models the token mappings, word boundaries, and code exemptions of SmartSymbols.</summary>
public class SmartSymbolsModelFuzzTests
{
    /// <summary>Reproducible seed.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Examples per model.</summary>
    private const int Samples = 128;

    /// <summary>Maximum tokens in one generated sequence.</summary>
    private const int MaximumTokens = 20;

    /// <summary>Minimum Markdown fence width.</summary>
    private const int MinimumFenceWidth = 3;

    /// <summary>Maximum delimiter run in the generated code spans and fences.</summary>
    private const int MaximumDelimiterWidth = 6;

    /// <summary>Independent table of every supported token and its glyph.</summary>
    private static readonly (string Token, string Glyph)[] Symbols =
    [
        ("(c)", "©"), ("(R)", "®"), ("(tM)", "™"),
        ("C/o", "℅"), ("+/-", "±"), ("=/=", "≠"),
        ("-->", "→"), ("<--", "←"), ("<-->", "↔"),
        ("==>", "⇒"), ("<==", "⇐"), ("<==>", "⇔"),
        ("1/4", "¼"), ("1/2", "½"), ("3/4", "¾")
    ];

    /// <summary>Tokens that require a word boundary on either side.</summary>
    private static readonly (string Token, string Glyph)[] BoundedSymbols =
        [("1/4", "¼"), ("1/2", "½"), ("3/4", "¾"), ("c/O", "℅")];

    /// <summary>Mixed tokens preserve their order and prefer whole arrows over shorter prefixes.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void GeneratedTokenSequencesMatchTheMappingTable() =>
        Gen.Int[0, Symbols.Length - 1].Array[0, MaximumTokens].Sample(
            VerifySequence,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Fractions and care-of need boundaries on both sides, not just one side.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void BoundedTokensRespectBothNeighbors() =>
        Gen.Select(Gen.Int[0, BoundedSymbols.Length - 1], Gen.Bool, Gen.Bool).Sample(
            VerifyBoundaries,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Generated code containing a recognized symbol remains untouched.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CodeDelimitersProtectOnlyTheirContent() =>
        Gen.Select(Gen.Int[0, Symbols.Length - 1], Gen.Int[1, MaximumDelimiterWidth], Gen.Bool).Sample(
            VerifyCode,
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Checks a generated ordered sequence against its glyphs.</summary>
    /// <param name="positions">Indices in the model table.</param>
    /// <returns>True when all tokens are replaced without affecting separators.</returns>
    private static bool VerifySequence(int[] positions)
    {
        var source = new StringBuilder("Café [");
        var expected = new StringBuilder("Café [");
        foreach (var position in positions)
        {
            var (token, glyph) = Symbols[position];
            _ = source.Append(token).Append(" | ");
            _ = expected.Append(glyph).Append(" | ");
        }

        _ = source.Append(']');
        _ = expected.Append(']');
        return Rewrite(source.ToString()) == expected.ToString();
    }

    /// <summary>Checks one of the word-bounded tokens with independently selected neighbors.</summary>
    /// <param name="index">Selects a fraction or care-of.</param>
    /// <param name="leftWord">Whether the left neighbor is an ASCII word byte.</param>
    /// <param name="rightWord">Whether the right neighbor is an ASCII word byte.</param>
    /// <returns>True when the observed boundary rule matches the model.</returns>
    private static bool VerifyBoundaries(int index, bool leftWord, bool rightWord)
    {
        var (token, glyph) = BoundedSymbols[index];
        var left = leftWord ? "x" : "(";
        var right = rightWord ? "_" : ")";
        return Rewrite($"{left}{token}{right}") == $"{left}{(leftWord || rightWord ? token : glyph)}{right}";
    }

    /// <summary>Checks a protected token and the same unprotected token together.</summary>
    /// <param name="index">Selects the token.</param>
    /// <param name="width">Generated delimiter run length.</param>
    /// <param name="fence">Whether to use a multiline fence.</param>
    /// <returns>True when only ordinary text is changed.</returns>
    private static bool VerifyCode(int index, int width, bool fence)
    {
        var (token, glyph) = Symbols[index];
        var marker = fence ? new string('~', Math.Max(MinimumFenceWidth, width)) : new string('\u0060', width);
        var code = fence ? $"{marker}txt\n{token}\n{marker}\n" : $"inline {marker}{token}{marker} ";
        return Rewrite($"{code}outside {token}") == $"{code}outside {glyph}";
    }

    /// <summary>Invokes the SmartSymbols plugin over UTF-8 Markdown.</summary>
    /// <param name="source">Markdown text.</param>
    /// <returns>Rewritten Markdown.</returns>
    private static string Rewrite(string source)
    {
        ArrayBufferWriter<byte> output = new();
        PagePreRenderContext context = new("symbols.md", Encoding.UTF8.GetBytes(source), output);
        new SmartSymbolsPlugin().PreRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }
}
