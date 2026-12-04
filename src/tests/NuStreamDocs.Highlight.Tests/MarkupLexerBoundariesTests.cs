// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Highlight.Languages.Markup;

namespace NuStreamDocs.Highlight.Tests;

/// <summary>Checks complete and truncated markup tokens at line and input boundaries.</summary>
public class MarkupLexerBoundariesTests
{
    /// <summary>Markdown only classifies complete headings, list markers and link labels.</summary>
    /// <param name="source">Source text beginning with the markup under test.</param>
    /// <param name="text">Expected first token text.</param>
    /// <param name="tokenClass">Expected first token class.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("#", "#", TokenClass.Text)]
    [Arguments("####### Seven", "#", TokenClass.Text)]
    [Arguments("#####\tHeading", "#####\tHeading", TokenClass.KeywordDeclaration)]
    [Arguments(">", ">", TokenClass.Keyword)]
    [Arguments("> quote", "> ", TokenClass.Keyword)]
    [Arguments("-", "-", TokenClass.Text)]
    [Arguments("+\titem", "+\t", TokenClass.Operator)]
    [Arguments("1", "1", TokenClass.Text)]
    [Arguments("2.", "2", TokenClass.Text)]
    [Arguments("2.a", "2", TokenClass.Text)]
    [Arguments("2)\titem", "2)\t", TokenClass.Operator)]
    [Arguments("[label](#ref)", "[label]", TokenClass.NameAttribute)]
    [Arguments("[label\n]", "[", TokenClass.Text)]
    public async Task MarkdownClassifiesOnlyCompleteMarkers(string source, string text, TokenClass tokenClass) =>
        await Assert.That(MarkdownLexer.Instance.FirstToken(source)).IsEqualTo((text, tokenClass));

    /// <summary>RST distinguishes headings, lists, roles and inline literals from incomplete markup.</summary>
    /// <param name="source">Source text beginning with the markup under test.</param>
    /// <param name="text">Expected first token text.</param>
    /// <param name="tokenClass">Expected first token class.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(".", ".", TokenClass.Text)]
    [Arguments(".. note:: important", ".. note:: important", TokenClass.CommentPreproc)]
    [Arguments("-", "-", TokenClass.Text)]
    [Arguments("+\titem", "+\t", TokenClass.Operator)]
    [Arguments("===  ", "===  ", TokenClass.KeywordDeclaration)]
    [Arguments("=== followed by text", "=", TokenClass.Text)]
    [Arguments(":field", ":", TokenClass.Text)]
    [Arguments(":field-name: value", ":field-name:", TokenClass.NameAttribute)]
    [Arguments("`interpreted`_", "`interpreted`_", TokenClass.NameClass)]
    [Arguments("`unfinished", "`", TokenClass.Text)]
    [Arguments("``literal``", "``literal``", TokenClass.StringSingle)]
    [Arguments("**strong**", "**strong**", TokenClass.Keyword)]
    [Arguments("*unfinished", "*", TokenClass.Text)]
    public async Task ReStructuredTextClassifiesOnlyCompleteMarkers(string source, string text, TokenClass tokenClass) =>
        await Assert.That(RstLexer.Instance.FirstToken(source)).IsEqualTo((text, tokenClass));
}
