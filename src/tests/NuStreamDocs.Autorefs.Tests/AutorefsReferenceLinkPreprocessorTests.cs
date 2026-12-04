// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Autorefs.Tests;

/// <summary>Behaviour tests for the docfx cross-reference preprocessor.</summary>
public class AutorefsReferenceLinkPreprocessorTests
{
    /// <summary>A simple <c>[Foo][T:Bar]</c> rewrites to the autoref-marker URL shape.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewritesTypeReference()
    {
        var output = Rewrite("Implements: [IFilesystemProvider][T:Akavache.IFilesystemProvider]\n");
        await Assert.That(output).IsEqualTo(
            "Implements: [IFilesystemProvider](@autoref:T:Akavache.IFilesystemProvider)\n");
    }

    /// <summary>Method commentIds (with parens + arg list) round-trip.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewritesMethodReferenceWithArgs()
    {
        var output = Rewrite("Calls [Bar][M:Foo.Bar(System.Int32)] often.\n");
        await Assert.That(output).IsEqualTo(
            "Calls [Bar](@autoref:M:Foo.Bar(System.Int32)) often.\n");
    }

    /// <summary>Field/property/event/namespace commentIds also rewrite.</summary>
    /// <param name="prefix">Prefix letter.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("F")]
    [Arguments("P")]
    [Arguments("E")]
    [Arguments("N")]
    public async Task RewritesAllCommentIdPrefixes(string prefix)
    {
        var src = $"see [Doohickey][{prefix}:Foo.Bar]\n";
        var output = Rewrite(src);
        await Assert.That(output).IsEqualTo(
            $"see [Doohickey](@autoref:{prefix}:Foo.Bar)\n");
    }

    /// <summary>Reference shapes that don't carry a commentId prefix are left untouched.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeavesNonCrefReferenceLinksAlone()
    {
        const string Src = "see [Foo][bar] for more\n[bar]: https://example.test\n";
        var output = Rewrite(Src);
        await Assert.That(output).IsEqualTo(Src);
    }

    /// <summary>Inline links <c>[text](url)</c> already-resolved are not double-rewritten.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LeavesInlineLinksAlone()
    {
        const string Src = "see [Foo](https://example.test/T:Bar)\n";
        var output = Rewrite(Src);
        await Assert.That(output).IsEqualTo(Src);
    }

    /// <summary>Cref-shaped tokens inside an inline code span pass through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SkipsInlineCodeSpan()
    {
        const string Src = "the literal `[IFilesystemProvider][T:Akavache.IFilesystemProvider]` shape\n";
        var output = Rewrite(Src);
        await Assert.That(output).IsEqualTo(Src);
    }

    /// <summary>Cref-shaped tokens inside a fenced code block pass through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SkipsFencedCodeBlock()
    {
        var src = string.Join(
            "\n",
            "```",
            "var x = [IFoo][T:N.IFoo];",
            "```",
            "but [Foo][T:N.Foo] elsewhere\n");
        var output = Rewrite(src);
        await Assert.That(output).Contains("var x = [IFoo][T:N.IFoo];");
        await Assert.That(output).Contains("[Foo](@autoref:T:N.Foo)");
    }

    /// <summary>Multiple crefs on the same line each rewrite.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewritesMultipleCrefsPerLine()
    {
        var output = Rewrite("[A][T:N.A] and [B][T:N.B]\n");
        await Assert.That(output).IsEqualTo(
            "[A](@autoref:T:N.A) and [B](@autoref:T:N.B)\n");
    }

    /// <summary>An empty label (<c>[][T:Foo]</c>) stays untouched — the rewriter requires a non-empty bracketed text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyLabelDoesNotMatch()
    {
        const string Src = "[][T:Foo]\n";
        var output = Rewrite(Src);
        await Assert.That(output).IsEqualTo(Src);
    }

    /// <summary>Source without a <c>][</c> sequence short-circuits via <see cref="AutorefsReferenceLinkPreprocessor.NeedsRewrite"/>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NeedsRewriteShortCircuits()
    {
        await Assert.That(AutorefsReferenceLinkPreprocessor.NeedsRewrite("just text\n"u8)).IsFalse();
        await Assert.That(AutorefsReferenceLinkPreprocessor.NeedsRewrite("[Foo][T:Bar]\n"u8)).IsTrue();

        // Format-agnostic: any reference-link shape is a candidate; the full Rewrite
        // pass still leaves entries with a matching `[label]: url` definition untouched.
        await Assert.That(AutorefsReferenceLinkPreprocessor.NeedsRewrite("[Foo][bar]\n"u8)).IsTrue();
    }

    /// <summary>Reproduces the rxui table-cell shape — multiple crefs across a Markdown table row + a Returns line — to lock the regression where the preprocessor missed real-world inputs.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewritesAcrossMarkdownTableRows()
    {
        var src = string.Join(
            "\n",
            "| Name | Type | Description |",
            "| ---- | ---- | ----------- |",
            "| builder | [IAkavacheBuilder][T:Akavache.IAkavacheBuilder] | The Akavache builder to configure. |",
            string.Empty,
            "Returns: [IAkavacheBuilder][T:Akavache.IAkavacheBuilder] -- The builder instance for fluent configuration.",
            string.Empty);
        var output = Rewrite(src);

        await Assert.That(output).Contains("[IAkavacheBuilder](@autoref:T:Akavache.IAkavacheBuilder)");
        await Assert.That(output).DoesNotContain("[IAkavacheBuilder][T:Akavache.IAkavacheBuilder]");
    }

    /// <summary>Reference links pointing at a plain identifier (no commentId prefix) rewrite when no link definition resolves the label.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RewritesAgnosticAnchorIds()
    {
        var output = Rewrite("see [the guide][installation.guide] for details\n");
        await Assert.That(output).IsEqualTo(
            "see [the guide](@autoref:installation.guide) for details\n");
    }

    /// <summary>Incomplete brackets, empty targets and malformed code never produce partial reference links.</summary>
    /// <param name="source">Markdown that must be preserved verbatim.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(" \t")]
    [Arguments("[alone]")]
    [Arguments("[incomplete")]
    [Arguments("[[nested]\n")]
    [Arguments("[broken\ntext]")]
    [Arguments("[text][]")]
    [Arguments("`")]
    [Arguments("`sample`")]
    public async Task IncompleteLinkOrCode_PreservesInput(string source) =>
        await Assert.That(Rewrite(source)).IsEqualTo(source);

    /// <summary>A shorter tick run does not close inline code, while a newline ends an incomplete span.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InlineCode_SkipsOnlyThroughMatchingTicksOrLineEnd()
    {
        const string Input = "`` a ` [inside][ignored] ``\nUnclosed `[literal][inside]\n[after][target]";
        const string Expected = "`` a ` [inside][ignored] ``\nUnclosed `[literal][inside]\n[after](@autoref:target)";

        await Assert.That(Rewrite(Input)).IsEqualTo(Expected);
    }

    /// <summary>Indented tilde fences protect inner text, unlike a line that only starts with a tilde.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TildeFence_ProtectsReferencesInsideCodeOnly()
    {
        const string Input = "~short [outside][before]\n  ~~~text\n[inside][ignored]\n  ~~~\n[outside][after]";
        const string Expected = "~short [outside](@autoref:before)\n  ~~~text\n[inside][ignored]\n  ~~~\n[outside](@autoref:after)";

        await Assert.That(Rewrite(Input)).IsEqualTo(Expected);
    }

    /// <summary>A reference checks its own ID against the document's definitions rather than skipping all links.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LocalDefinition_PreservesItsLinkButNotUnrelatedReferences()
    {
        const string Input = "[local][known] and [external][unknown]\n  [known]: /page.html";
        const string Expected = "[local][known] and [external](@autoref:unknown)\n  [known]: /page.html";

        await Assert.That(Rewrite(Input)).IsEqualTo(Expected);
    }

    /// <summary>Helper that runs the preprocessor and returns the UTF-8-decoded result.</summary>
    /// <param name="source">Input markdown.</param>
    /// <returns>Rewritten markdown.</returns>
    private static string Rewrite(string source)
    {
        ArrayBufferWriter<byte> sink = new();
        AutorefsReferenceLinkPreprocessor.Rewrite(Encoding.UTF8.GetBytes(source), sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
