// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Highlight.Languages.Markup;

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Tests reusable matchers exposed through the lexers' public rule tables.</summary>
public class PublishedLexerRuleTests
{
    /// <summary>Registry alias for the F# lexer.</summary>
    private const string FSharpAlias = "fsharp";

    /// <summary>Registry alias for the Perl lexer.</summary>
    private const string PerlAlias = "perl";

    /// <summary>The registry alias for elixir.</summary>
    private const string ElixirAlias = "elixir";

    /// <summary>The registry alias for razor.</summary>
    private const string RazorAlias = "razor";

    /// <summary>The registry alias for powershell.</summary>
    private const string PowerShellAlias = "powershell";

    /// <summary>Gets partial markup, protocol field, and raw-string samples.</summary>
    /// <returns>Lexer alias, rule classification, dispatch byte, and source fragment for each case.</returns>
    public static IEnumerable<(string Alias, TokenClass Classification, char Opener, string Input)> PartialMarkupAndRawStringCases() =>
    [
        ("http", TokenClass.Keyword, 'G', "GET"),
        ("http", TokenClass.Keyword, 'G', "GET\t/path HTTP/1.1"),
        ("http", TokenClass.Keyword, 'G', "GET /path\nHTTP/1.1"),
        ("rst", TokenClass.NameAttribute, ':', "field:"),
        ("rst", TokenClass.NameClass, '`', "``partial"),
        ("rst", TokenClass.NameClass, '`', "`"),
        ("rst", TokenClass.StringSingle, '`', "plain text"),
        ("rst", TokenClass.StringSingle, '`', "`not a double delimiter`"),
        ("rst", TokenClass.Keyword, '*', "**partial*"),
        ("yaml", TokenClass.NameAttribute, 'a', "123: value"),
        ("objc", TokenClass.KeywordDeclaration, '@', "@1"),
        (ElixirAlias, TokenClass.StringDouble, '~', "~S;unsupported;"),
        (ElixirAlias, TokenClass.StringDouble, '~', "~S!unsupported!"),
        (ElixirAlias, TokenClass.StringDouble, '~', "~S)unsupported)"),
        (ElixirAlias, TokenClass.StringDouble, '~', "~S}unsupported}"),
        (ElixirAlias, TokenClass.StringDouble, '~', "~r/unclosed"),
        ("lua", TokenClass.CommentMulti, '-', "- [=[not a comment]=]"),
        ("markdown", TokenClass.CommentPreproc, '`', "not a fence"),
        ("markdown", TokenClass.CommentPreproc, '`', "``"),
        ("css", TokenClass.KeywordConstant, '!', "!not-important"),
        ("css", TokenClass.NameClass, '.', "."),
        ("rst", TokenClass.Keyword, '*', "*never closed"),
        ("cpp", TokenClass.StringDouble, 'R', "u8"),
        ("cpp", TokenClass.StringDouble, 'R', "Uret"),
        ("cpp", TokenClass.StringDouble, 'R', "R"),
        ("cpp", TokenClass.StringDouble, 'R', "R no quote"),
        ("cpp", TokenClass.StringDouble, 'R', "R\"tag"),
        ("cpp", TokenClass.StringDouble, 'R', "R\"bad delimiter(x)bad delimiter\""),
        ("cpp", TokenClass.StringDouble, 'R', "R\"test(x)"),
        ("cpp", TokenClass.StringDouble, 'R', "R\"test(x)bad\""),
        ("cpp", TokenClass.StringDouble, 'R', "R\"test(x)test!"),
        ("rust", TokenClass.StringDouble, 'r', string.Empty),
        ("rust", TokenClass.StringDouble, 'r', "z"),
        ("rust", TokenClass.StringDouble, 'r', "r#"),
        ("rust", TokenClass.StringDouble, 'r', "r#bad"),
        ("rust", TokenClass.StringDouble, 'r', "br##\"tail\"#"),
        ("rust", TokenClass.StringDouble, 'r', "r##\"tail\"xy"),
        ("rust", TokenClass.StringDouble, 'r', "b\"unfinished"),
    ];

    /// <summary>Gets partial directive, comment, and variable samples.</summary>
    /// <returns>Lexer alias, rule classification, dispatch byte, and source fragment for each case.</returns>
    public static IEnumerable<(string Alias, TokenClass Classification, char Opener, string Input)> PartialDirectiveAndVariableCases() =>
    [
        ("perl", TokenClass.StringDouble, '<', "<<~"),
        ("perl", TokenClass.StringDouble, '<', "<<0"),
        ("perl", TokenClass.StringDouble, 'q', "t_non_operator"),
        ("ocaml", TokenClass.CommentMulti, '(', "(* nesting (* left open *) end"),
        ("ocaml", TokenClass.CommentMulti, '(', "(* last byte ("),
        ("toml", TokenClass.NameClass, '[', "[[unfinished"),
        (RazorAlias, TokenClass.Name, '@', "@1"),
        (RazorAlias, TokenClass.KeywordDeclaration, '@', "@1"),
        (RazorAlias, TokenClass.KeywordDeclaration, '@', "@unknown"),
        (ElixirAlias, TokenClass.StringDouble, '~', "~S'x\\'"),
        ("nix", TokenClass.StringDouble, '\'', "''unterminated"),
        ("makefile", TokenClass.KeywordDeclaration, '-', "-includeExtra"),
        (PowerShellAlias, TokenClass.Name, '$', "$"),
        (PowerShellAlias, TokenClass.Name, '$', "@"),
        (PowerShellAlias, TokenClass.Name, '$', "!"),
        (PowerShellAlias, TokenClass.Name, '$', "${never closed"),
        (PowerShellAlias, TokenClass.StringDouble, '"', "\"unfinished`"),
        (PowerShellAlias, TokenClass.NameBuiltin, 'G', "Get-"),
        ("ruby", TokenClass.CommentMulti, '=', "=begin\nunfinished"),
        ("ruby", TokenClass.Name, '@', "@"),
        ("lua", TokenClass.CommentMulti, '-', "--"),
        ("lua", TokenClass.CommentMulti, '-', "-- a line comment"),
        ("scheme", TokenClass.Keyword, 'i', "42"),
        ("erl", TokenClass.KeywordDeclaration, '-', "-unknown"),
        ("php", TokenClass.CommentPreproc, '<', string.Empty),
        ("php", TokenClass.CommentPreproc, '<', "<"),
        ("php", TokenClass.CommentPreproc, '<', "?"),
        ("php", TokenClass.CommentPreproc, '<', "<other"),
        ("php", TokenClass.CommentPreproc, '<', "?other"),
        ("perl", TokenClass.CommentMulti, '=', "="),
        ("perl", TokenClass.CommentMulti, '=', "unrelated"),
        ("perl", TokenClass.CommentMulti, '=', "==not documentation"),
        ("perl", TokenClass.CommentMulti, '=', "=pod\nNo cut marker before end of input"),
        ("perl", TokenClass.StringDouble, 'q', string.Empty),
        ("perl", TokenClass.StringDouble, 'q', "q"),
        ("perl", TokenClass.StringDouble, 'q', "t"),
        ("perl", TokenClass.StringDouble, 'q', "m"),
        ("perl", TokenClass.StringDouble, 'q', "s"),
        ("perl", TokenClass.StringDouble, 'q', "y"),
        ("perl", TokenClass.StringDouble, 'q', "remainder"),
        ("perl", TokenClass.StringDouble, 'q', "x"),
        ("nix", TokenClass.StringDouble, '\'', "''not closed"),
        ("nix", TokenClass.Name, '.', string.Empty),
        ("nix", TokenClass.Name, '.', "."),
        ("nix", TokenClass.Name, '.', ".."),
        ("nix", TokenClass.Name, '.', "./"),
        ("nix", TokenClass.Name, '.', "~"),
        ("nix", TokenClass.Name, '.', "..x"),
        ("nix", TokenClass.Name, '.', "~x"),
        ("rst", TokenClass.StringSingle, '`', "``unclosed"),
        (FSharpAlias, TokenClass.CommentMulti, '(', "(* missing closer"),
        ("toml", TokenClass.NameClass, '[', "["),
        ("toml", TokenClass.NameClass, '[', "a["),
    ];

    /// <summary>A PowerShell type reference ends at its closing bracket; an unfinished reference is not a type token.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PowerShellTypeReferenceRequiresClosingBracket()
    {
        var matcher = FindRule(PowerShellAlias, TokenClass.NameClass, (byte)'[').Match;
        await Assert.That(matcher("[System.Int32"u8)).IsEqualTo(0);
        await Assert.That(matcher("[System.Int32]::MaxValue"u8)).IsEqualTo("[System.Int32]"u8.Length);
    }

    /// <summary>Prefix-sensitive rules still reject absent openers when called without first-byte dispatch.</summary>
    /// <param name="alias">Registered lexer.</param>
    /// <param name="tokenClass">Rule classification.</param>
    /// <param name="opener">Representative dispatch byte.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("markdown", TokenClass.KeywordDeclaration, '#')]
    [Arguments("markdown", TokenClass.CommentPreproc, '`')]
    [Arguments("markdown", TokenClass.Keyword, '>')]
    [Arguments("markdown", TokenClass.Operator, '-')]
    [Arguments("markdown", TokenClass.Operator, '1')]
    [Arguments("markdown", TokenClass.NameAttribute, '[')]
    [Arguments("markdown", TokenClass.Keyword, '*')]
    [Arguments("rst", TokenClass.KeywordDeclaration, '=')]
    [Arguments("rst", TokenClass.Operator, '-')]
    [Arguments("rst", TokenClass.NameAttribute, ':')]
    [Arguments("rst", TokenClass.NameClass, '`')]
    [Arguments("rst", TokenClass.Keyword, '*')]
    [Arguments("css", TokenClass.NumberHex, '#')]
    [Arguments("css", TokenClass.NameClass, '.')]
    [Arguments("css", TokenClass.KeywordConstant, '!')]
    [Arguments("css", TokenClass.NumberInteger, '1')]
    [Arguments("scss", TokenClass.NameClass, '&')]
    [Arguments("yaml", TokenClass.NameAttribute, '!')]
    [Arguments("yaml", TokenClass.NameAttribute, 'a')]
    [Arguments("yaml", TokenClass.Punctuation, '|')]
    [Arguments("http", TokenClass.NameAttribute, 'a')]
    [Arguments("scheme", TokenClass.Operator, ',')]
    [Arguments("clojure", TokenClass.NameAttribute, ':')]
    [Arguments(ElixirAlias, TokenClass.NameAttribute, '@')]
    [Arguments(ElixirAlias, TokenClass.StringDouble, '~')]
    [Arguments("lua", TokenClass.CommentMulti, '-')]
    [Arguments("lua", TokenClass.StringDouble, '[')]
    [Arguments("perl", TokenClass.Name, '$')]
    [Arguments("ruby", TokenClass.StringSingle, ':')]
    [Arguments("ruby", TokenClass.Name, '@')]
    [Arguments("objc", TokenClass.KeywordDeclaration, '@')]
    [Arguments("ocaml", TokenClass.NameAttribute, '\'')]
    [Arguments("ocaml", TokenClass.Name, 'a')]
    [Arguments("bash", TokenClass.Name, '$')]
    [Arguments("erlang", TokenClass.KeywordDeclaration, '-')]
    [Arguments("ini", TokenClass.CommentSingle, ';')]
    [Arguments("ini", TokenClass.NameAttribute, 'a')]
    [Arguments("asm", TokenClass.CommentSingle, ';')]
    [Arguments(RazorAlias, TokenClass.Name, '@')]
    [Arguments(RazorAlias, TokenClass.KeywordDeclaration, '@')]
    [Arguments(PowerShellAlias, TokenClass.StringDouble, '"')]
    [Arguments(PowerShellAlias, TokenClass.Name, '$')]
    [Arguments(PowerShellAlias, TokenClass.Operator, '-')]
    [Arguments("graphql", TokenClass.Name, '$')]
    [Arguments("scheme", TokenClass.Keyword, 'i')]
    public async Task PrefixSensitiveMatchersRejectMissingOpeners(string alias, TokenClass tokenClass, char opener)
    {
        var matcher = FindRule(alias, tokenClass, (byte)opener).Match;
        await Assert.That(matcher([])).IsEqualTo(0);
        await Assert.That(matcher("? unrelated token"u8)).IsEqualTo(0);
    }

    /// <summary>Dollar expansion rules reject incomplete or unrelated input, including when a lexer exposes more than one rule for the same opener.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DollarExpansionRulesRequireBothSigilAndBody()
    {
        string[] aliases = ["bash", "cmake", "makefile"];
        foreach (var alias in aliases)
        {
            await Assert.That(LexerRegistry.Default.TryGet(Encoding.ASCII.GetBytes(alias), out var lexer)).IsTrue();
            var longest = 0;
            foreach (var rule in lexer!.States[0])
            {
                if (rule.TokenClass != TokenClass.Name || rule.FirstBytes?.Contains((byte)'$') is not true)
                {
                    continue;
                }

                await Assert.That(rule.Match("$"u8)).IsEqualTo(0);
                await Assert.That(rule.Match("@HOME"u8)).IsEqualTo(0);
                longest = Math.Max(longest, rule.Match("${HOME} tail"u8));
            }

            await Assert.That(longest).IsEqualTo("${HOME}"u8.Length);
        }
    }

    /// <summary>Recognized keys and header names are not consumed without their separator.</summary>
    /// <param name="alias">Registered lexer.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("http")]
    [Arguments("ini")]
    public async Task NameAttributeMatcherRejectsAnUndelimitedName(string alias)
    {
        var matcher = FindRule(alias, TokenClass.NameAttribute, (byte)'a').Match;
        await Assert.That(matcher("name"u8)).IsEqualTo(0);
    }

    /// <summary>A reused rule rejects fragments without a complete token.</summary>
    /// <param name="alias">Registered lexer.</param>
    /// <param name="tokenClass">Rule classification.</param>
    /// <param name="opener">Representative dispatch byte.</param>
    /// <param name="input">Source fragment with a mismatched or truncated prefix.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodDataSource(nameof(PartialMarkupAndRawStringCases))]
    [MethodDataSource(nameof(PartialDirectiveAndVariableCases))]
    public async Task ReusedMatchersRejectPartialSyntax(string alias, TokenClass tokenClass, char opener, string input)
    {
        var matcher = FindRule(alias, tokenClass, (byte)opener).Match;
        await Assert.That(matcher(Encoding.UTF8.GetBytes(input))).IsEqualTo(0);
    }

    /// <summary>Generated encoding prefixes and delimiters retain one raw C++ string token.</summary>
    /// <param name="prefix">Encoding prefix.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("L")]
    [Arguments("u")]
    [Arguments("U")]
    [Arguments("u8")]
    public async Task RawCppStringsRequireTheWholeClosingDelimiter(string prefix)
    {
        var matcher = FindRule("cpp", TokenClass.StringDouble, (byte)'R').Match;
        var expected = $"{prefix}R\"end(x)ind\" sample )end! more )end\"";
        var source = Encoding.UTF8.GetBytes($"{expected} tail");
        var matched = matcher(source);
        await Assert.That(Encoding.UTF8.GetString(source.AsSpan(0, matched))).IsEqualTo(expected);
    }

    /// <summary>The matched token consumes precisely its recognized delimiter or opener sequence.</summary>
    /// <param name="alias">Registered lexer.</param>
    /// <param name="input">Source fragment including a recognized complete token.</param>
    /// <param name="token">Expected token text.</param>
    /// <param name="tokenClass">Expected classification.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("markdown", "```", "```", TokenClass.CommentPreproc)]
    [Arguments("php", "<?php ", "<?php", TokenClass.CommentPreproc)]
    [Arguments("php", "<?= value", "<?=", TokenClass.CommentPreproc)]
    [Arguments("php", "<? value", "<?", TokenClass.CommentPreproc)]
    [Arguments("php", "<?ph", "<?", TokenClass.CommentPreproc)]
    [Arguments("php", "<?phx", "<?", TokenClass.CommentPreproc)]
    [Arguments("php", "<?pxyz", "<?", TokenClass.CommentPreproc)]
    [Arguments("php", "?> suffix", "?>", TokenClass.CommentPreproc)]
    [Arguments("ocaml", "'a", "'a", TokenClass.NameAttribute)]
    [Arguments("ocaml", "'\\n'", "'\\n'", TokenClass.NameAttribute)]
    [Arguments("makefile", "${TARGET}", "${TARGET}", TokenClass.Name)]
    [Arguments("makefile", "$$tail", "$$", TokenClass.Name)]
    [Arguments("makefile", "-include", "-include", TokenClass.KeywordDeclaration)]
    [Arguments("makefile", "-include user.mk", "-include", TokenClass.KeywordDeclaration)]
    [Arguments("nix", "../tools", "../tools", TokenClass.Name)]
    [Arguments("nix", "~/src", "~/src", TokenClass.Name)]
    [Arguments("nix", "./src", "./src", TokenClass.Name)]
    [Arguments("nix", "/absolute", "/absolute", TokenClass.Name)]
    [Arguments(RazorAlias, "@Model.Name", "@Model.Name", TokenClass.Name)]
    [Arguments(RazorAlias, "@model", "@model", TokenClass.KeywordDeclaration)]
    [Arguments("rust", "r\"raw\"", "r\"raw\"", TokenClass.StringDouble)]
    [Arguments("rust", "b\"a\"", "b\"a\"", TokenClass.StringDouble)]
    [Arguments("bash", "${PATH}", "${PATH}", TokenClass.Name)]
    [Arguments("csharp", "get", "get", TokenClass.Name)]
    [Arguments(PowerShellAlias, "@@name", "@@name", TokenClass.Name)]
    [Arguments(PowerShellAlias, "$env:", "$env", TokenClass.Name)]
    [Arguments(PowerShellAlias, "@args", "@args", TokenClass.Name)]
    [Arguments(PowerShellAlias, "\"a`\"b\"", "\"a`\"b\"", TokenClass.StringDouble)]
    [Arguments("ruby", "=begin\ncomment\n=end", "=begin\ncomment\n=end", TokenClass.CommentMulti)]
    [Arguments("css", "100%", "100%", TokenClass.NumberInteger)]
    [Arguments("css", "! important", "! important", TokenClass.KeywordConstant)]
    [Arguments("fsharp", "'\\n'", "'\\n'", TokenClass.StringSingle)]
    [Arguments("fsharp", "\"a\"B", "\"a\"B", TokenClass.StringDouble)]
    [Arguments("fsharp", "\"\"\"a\"\"\"B", "\"\"\"a\"\"\"B", TokenClass.StringDouble)]
    [Arguments(PowerShellAlias, "$env:PATH", "$env:PATH", TokenClass.Name)]
    [Arguments(PowerShellAlias, "${env:PATH}", "${env:PATH}", TokenClass.Name)]
    [Arguments(RazorAlias, "@@", "@@", TokenClass.Text)]
    [Arguments("nix", "''body''", "''body''", TokenClass.StringDouble)]
    [Arguments("yaml", "!", "!", TokenClass.NameAttribute)]
    [Arguments("rst", "`label`x", "`label`", TokenClass.NameClass)]
    [Arguments("rst", "`link`_", "`link`_", TokenClass.NameClass)]
    [Arguments("rst", "`role text`", "`role text`", TokenClass.NameClass)]
    [Arguments("perl", "q{literal}!", "q{literal}", TokenClass.StringDouble)]
    public async Task CompleteDelimitersPreserveTheirTokenBoundary(string alias, string input, string token, TokenClass tokenClass)
    {
        await Assert.That(LexerRegistry.Default.TryGet(Encoding.ASCII.GetBytes(alias), out var lexer)).IsTrue();
        await Assert.That(lexer!.FirstToken(input)).IsEqualTo((token, tokenClass));
    }

    /// <summary>The PHP tag rule rejects unrelated prefixes and falls back to the bare opener for partial tags.</summary>
    /// <param name="input">Bytes at the start of a possible tag.</param>
    /// <param name="length">Number of bytes that belong to the tag.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("", 0)]
    [Arguments("<", 0)]
    [Arguments("?", 0)]
    [Arguments("<x", 0)]
    [Arguments("?p", 0)]
    [Arguments(">?php", 0)]
    [Arguments("<xphp", 0)]
    [Arguments("?>", 2)]
    [Arguments("<?", 2)]
    [Arguments("<?p", 2)]
    [Arguments("<?px", 2)]
    [Arguments("<?ph", 2)]
    [Arguments("<?pxy", 2)]
    [Arguments("<?phx", 2)]
    [Arguments("<?=", 3)]
    [Arguments("<?php", 5)]
    public async Task PhpTagRuleHandlesPartialAndUnrelatedPrefixes(string input, int length)
    {
        var matcher = FindRule("php", TokenClass.CommentPreproc, (byte)'<').Match;
        await Assert.That(matcher(Encoding.ASCII.GetBytes(input))).IsEqualTo(length);
    }

    /// <summary>The text-only matcher consumes one byte at a time and stops at the end of input.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PassThroughMatcherConsumesOneByte()
    {
        await Assert.That(LexerRegistry.Default.TryGet("text"u8, out var lexer)).IsTrue();
        var matcher = lexer!.States[0][0].Match;
        await Assert.That(matcher([])).IsEqualTo(0);
        await Assert.That(matcher("literal text"u8)).IsEqualTo(1);
    }

    /// <summary>A Razor block exits only on its closing brace.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RazorBlockTransitionConsumesOnlyItsClosingBrace()
    {
        var open = FindRule(RazorAlias, TokenClass.Punctuation, (byte)'@');
        var close = RazorLexer.Instance.States[open.NextState][0];
        await Assert.That(close.NextState).IsEqualTo(LexerRule.PopState);
        await Assert.That(close.Match("}"u8)).IsEqualTo(1);
        await Assert.That(close.Match("{"u8)).IsEqualTo(0);
        await Assert.That(close.Match([])).IsEqualTo(0);
    }

    /// <summary>A PowerShell block comment must include its full closing delimiter.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PowerShellBlockCommentRequiresItsCloser()
    {
        var matcher = FindRule(PowerShellAlias, TokenClass.CommentMulti, (byte)'<').Match;
        var unterminated = matcher("<# unclosed #"u8);
        var completeLength = "<# complete #>"u8.Length;
        var matched = matcher("<# complete #> next"u8);
        await Assert.That(unterminated).IsEqualTo(0);
        await Assert.That(matched).IsEqualTo(completeLength);
    }

    /// <summary>A Python string falls back to its first complete quote pair when the triple quote is incomplete.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PythonTripleQuoteRequiresThreeClosingQuotes()
    {
        var matcher = FindRule("python", TokenClass.StringDouble, (byte)'"').Match;
        var partial = matcher("\"\"\"line\""u8);
        var openingPairLength = "\"\""u8.Length;
        var completeLength = "\"\"\"line\"\"\""u8.Length;
        var matched = matcher("\"\"\"line\"\"\" next"u8);
        await Assert.That(partial).IsEqualTo(openingPairLength);
        await Assert.That(matched).IsEqualTo(completeLength);
        await Assert.That(matcher("rb"u8)).IsEqualTo(0);
    }

    /// <summary>An interpolated C# string needs a closing quote.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task CSharpInterpolatedStringRequiresItsClosingQuote()
    {
        var matcher = FindRule("csharp", TokenClass.StringDouble, (byte)'$').Match;
        await Assert.That(matcher("$\"{value}"u8)).IsEqualTo(0);
        await Assert.That(matcher("$\"{value}\" next"u8)).IsEqualTo("$\"{value}\""u8.Length);
    }

    /// <summary>Perl modifiers end at a non-letter or at the end of the input.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PerlQuoteModifiersPreserveBothTokenBoundaries()
    {
        var matcher = FindRule(PerlAlias, TokenClass.StringDouble, (byte)'q').Match;
        var quoteWithModifiers = "qr{word}im"u8;
        var completeLength = quoteWithModifiers.Length;
        var atEnd = matcher(quoteWithModifiers);
        var beforePunctuation = matcher("qr{word}im;"u8);
        await Assert.That(atEnd).IsEqualTo(completeLength);
        await Assert.That(beforePunctuation).IsEqualTo(completeLength);
    }

    /// <summary>A bracketed Perl variable must have a closing brace.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PerlVariableRequiresACompleteBracePair()
    {
        var matcher = FindRule(PerlAlias, TokenClass.Name, (byte)'$').Match;
        await Assert.That(matcher("${name"u8)).IsEqualTo(0);
        await Assert.That(matcher("${name}"u8)).IsEqualTo("${name}"u8.Length);
    }

    /// <summary>F# accepts both character literal shapes and leaves an open type parameter unclassified by the character rule.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task FSharpCharacterMatcherDistinguishesCharactersFromTypeParameters()
    {
        var matcher = FindRule(FSharpAlias, TokenClass.StringSingle, (byte)'\'').Match;
        var basic = "'a'"u8;
        var escaped = "'\\r'"u8;
        var expected = (basic.Length, basic.Length, escaped.Length, 0);
        var matches = (matcher(basic), matcher("'b' :: tail"u8), matcher(escaped), matcher("'a"u8));
        await Assert.That(matches).IsEqualTo(expected);
        await Assert.That(matcher("'\\r?"u8)).IsEqualTo(0);
        await Assert.That(matcher("'\\r"u8)).IsEqualTo(0);
        await Assert.That(matcher("name"u8)).IsEqualTo(0);
    }

    /// <summary>The F# comment matcher requires the full opener and closer.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task FSharpBlockCommentRequiresBothDelimiters()
    {
        var matcher = FindRule(FSharpAlias, TokenClass.CommentMulti, (byte)'(').Match;
        await Assert.That(matcher("(*"u8)).IsEqualTo(0);
        await Assert.That(matcher("note *)"u8)).IsEqualTo(0);
        await Assert.That(matcher("(text *)"u8)).IsEqualTo(0);
        await Assert.That(matcher("(* text *"u8)).IsEqualTo(0);
        await Assert.That(matcher("(* text *) next"u8)).IsEqualTo("(* text *)"u8.Length);
    }

    /// <summary>Finds the first root rule with the requested token class and dispatch byte.</summary>
    /// <param name="alias">Registered lexer alias.</param>
    /// <param name="tokenClass">Expected token classification.</param>
    /// <param name="opener">Byte accepted by the rule's dispatch set.</param>
    /// <returns>The configured lexer rule.</returns>
    /// <exception cref="InvalidOperationException">The named lexer or rule is absent.</exception>
    private static LexerRule FindRule(string alias, TokenClass tokenClass, byte opener)
    {
        if (!LexerRegistry.Default.TryGet(Encoding.ASCII.GetBytes(alias), out var lexer))
        {
            throw new InvalidOperationException($"Lexer '{alias}' is not registered.");
        }

        foreach (var rule in lexer!.States[0])
        {
            if (rule.TokenClass == tokenClass && rule.FirstBytes?.Contains(opener) is true)
            {
                return rule;
            }
        }

        throw new InvalidOperationException($"Lexer '{alias}' has no {tokenClass} rule for '{(char)opener}'.");
    }
}
