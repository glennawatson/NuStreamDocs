// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Highlight.Languages.CFamily;

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Coverage for the non-generic Lexer.Tokenize(ReadOnlySpan&lt;byte&gt;, TokenSink) overload.</summary>
[System.Diagnostics.DebuggerDisplay("Tokens: {_tokenCount}")]
public class LexerNonGenericTokenizeTests
{
    /// <summary>Number of tokens received by this test instance.</summary>
    private int _tokenCount;

    /// <summary>Non-generic Tokenize emits at least one token for non-empty source.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TokenizesViaNonGenericOverload()
    {
        CSharpLexer.Instance.Tokenize(
            "var x = 1;"u8,
            RecordToken);
        await Assert.That(_tokenCount).IsGreaterThan(0);
    }

    /// <summary>Explicit state transitions handle nested delimiters and return to the root.</summary>
    /// <param name="nesting">Number of nested delimiters.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(1)]
    [Arguments(1_024)]
    public async Task HandlesNestedStatesAndRootPops(int nesting)
    {
        LexerRule open = new(static bytes => TokenMatchers.MatchLiteral(bytes, "("u8), TokenClass.Punctuation, 1);
        LexerRule close = new(static bytes => TokenMatchers.MatchLiteral(bytes, ")"u8), TokenClass.Punctuation, LexerRule.PopState);
        LexerRule leaf = new(static bytes => TokenMatchers.MatchLiteral(bytes, "x"u8), TokenClass.Name, LexerRule.NoStateChange);
        Lexer lexer = new([[open, close], [open, close, leaf]]);
        var input = Encoding.ASCII.GetBytes($"){new string('(', nesting)}x{new string(')', nesting)}x");
        List<TokenClass> actual = [];
        lexer.Tokenize(input, actual, static (tokens, _, _, cls) => tokens.Add(cls));

        await Assert.That(actual.Count).IsEqualTo(input.Length);
        await Assert.That(actual[0]).IsEqualTo(TokenClass.Punctuation);
        await Assert.That(actual[nesting + 1]).IsEqualTo(TokenClass.Name);
        await Assert.That(actual[^1]).IsEqualTo(TokenClass.Text);
    }

    /// <summary>After a custom rule enters an unknown state, the remaining input is emitted unclassified.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task UnknownNextStateEmitsRemainingText()
    {
        const int ExpectedTokens = 2;
        Lexer lexer = new([[new(static bytes => TokenMatchers.MatchLiteral(bytes, "#"u8), TokenClass.Operator, 1)]]);
        List<(int Offset, int Length, TokenClass Class)> tokens = [];
        lexer.Tokenize("#remaining"u8, tokens, static (output, offset, length, cls) => output.Add((offset, length, cls)));

        await Assert.That(tokens.Count).IsEqualTo(ExpectedTokens);
        await Assert.That(tokens[0]).IsEqualTo((0, 1, TokenClass.Operator));
        await Assert.That(tokens[1]).IsEqualTo((1, "remaining"u8.Length, TokenClass.Text));
    }

    /// <summary>Public lexer arguments reject missing states or callback delegates.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RejectsMissingStatesAndCallbacks()
    {
        await Assert.That(static () => new Lexer(null!)).Throws<ArgumentNullException>();
        await Assert.That(static () => new Lexer([])).Throws<ArgumentException>();
        await Assert.That(static () => CSharpLexer.Instance.Tokenize([], null!)).Throws<ArgumentNullException>();
        await Assert.That(static () => CSharpLexer.Instance.Tokenize("x"u8, 0, null!)).Throws<ArgumentNullException>();
    }

    /// <summary>Records a token received through the non-generic callback.</summary>
    /// <param name="offset">Token offset.</param>
    /// <param name="length">Token length.</param>
    /// <param name="tokenClass">Token classification.</param>
    private void RecordToken(int offset, int length, TokenClass tokenClass) => _tokenCount++;
}
