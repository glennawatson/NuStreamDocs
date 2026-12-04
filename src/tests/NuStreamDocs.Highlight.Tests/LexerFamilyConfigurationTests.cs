// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Highlight.Languages.CFamily;
using NuStreamDocs.Highlight.Languages.Common.Builders;
using NuStreamDocs.Highlight.Languages.Common.Families;

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Checks variant grammar contracts using their ordinary rule builders.</summary>
public class LexerFamilyConfigurationTests
{
    /// <summary>Empty input emits no HTML, and unrecognized classifications have no CSS class.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task EmptyInputAndUnknownClassDoNotEmitMarkup()
    {
        var actual = CSharpLexer.Instance.Render([]);
        await Assert.That(actual).IsEqualTo(string.Empty);
        await Assert.That(TokenClassNames.Css((TokenClass)(-1)).IsEmpty).IsTrue();
    }

    /// <summary>Single-state grammars with no configured punctuation leave those bytes as text.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task MissingStructuralPunctuationLeavesLiteralText()
    {
        var lexer = SingleStateLexerRules.CreateLexer(new());
        await Assert.That(lexer.FirstToken("a;b")).IsEqualTo(("a", TokenClass.Name));
        await Assert.That(lexer.FirstToken(";b")).IsEqualTo((";", TokenClass.Text));
    }

    /// <summary>C-family whitespace can be restricted to a physical line.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task InlineWhitespaceModeDoesNotConsumeLineBreaks()
    {
        var empty = ByteKeywordSet.Create();
        var byteSet = SearchValues.Create(ReadOnlySpan<byte>.Empty);
        CFamilyConfig config = new()
        {
            Tables = new() { Keywords = empty, KeywordTypes = empty, KeywordDeclarations = empty, KeywordConstants = empty, Operators = [] },
            Punctuation = byteSet,
            IntegerSuffix = byteSet,
            FloatSuffix = byteSet,
            WhitespaceIncludesNewlines = false,
        };

        var lexer = CFamilyRules.CreateLexer(config);
        await Assert.That(lexer.FirstToken(" \t\nx")).IsEqualTo((" \t", TokenClass.Whitespace));
        await Assert.That(lexer.FirstToken("\nx")).IsEqualTo(("\n", TokenClass.Text));
    }

    /// <summary>A schema grammar can derive operator dispatch from its actual tokens.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task SchemaOperatorsUseTheDerivedFirstByteSet()
    {
        var empty = ByteKeywordSet.Create();
        var lexer = SchemaFamilyRules.CreateLexer(new()
        {
            Keywords = empty,
            KeywordTypes = empty,
            KeywordDeclarations = empty,
            KeywordConstants = empty,
            Operators = [[.. "=>"u8], [.. "="u8]],
            Punctuation = SearchValues.Create(";"u8),
        });
        await Assert.That(lexer.FirstToken("=> expression")).IsEqualTo(("=>", TokenClass.Operator));
        await Assert.That(lexer.FirstToken("= value")).IsEqualTo(("=", TokenClass.Operator));
    }

    /// <summary>Assembly grammars can disable hex notation while keeping decimal literals.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task AssemblyHexNotationCanBeDisabled()
    {
        var empty = ByteKeywordSet.Create();
        var rules = AsmFamilyRules.Build(new() { CommentFirst = SearchValues.Create(";"u8), Mnemonics = empty, Registers = empty, HexPrefix = false });
        Lexer lexer = new([rules]);
        await Assert.That(lexer.FirstToken("0x12")).IsEqualTo(("0", TokenClass.NumberInteger));
        await Assert.That(lexer.FirstToken("; note")).IsEqualTo(("; note", TokenClass.CommentSingle));
    }

    /// <summary>Reused accessor transitions only fire at an actual accessor-body delimiter.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task AccessorTransitionMatchesOnlyItsOwnDelimiter()
    {
        const int BlockState = 1;
        var block = CSharpRules.BuildBlockAccessorRules(BlockState);
        var arrow = CSharpRules.BuildArrowAccessorRules();
        await Assert.That(block[0].Match("{"u8)).IsEqualTo(1);
        await Assert.That(block[0].Match("}"u8)).IsEqualTo(0);
        await Assert.That(block[0].Match([])).IsEqualTo(0);
        await Assert.That(block[1].Match("{"u8)).IsEqualTo(0);
        await Assert.That(block[1].Match([])).IsEqualTo(0);
        await Assert.That(arrow[0].Match("}"u8)).IsEqualTo(0);
        await Assert.That(arrow[0].Match([])).IsEqualTo(0);
    }
}
