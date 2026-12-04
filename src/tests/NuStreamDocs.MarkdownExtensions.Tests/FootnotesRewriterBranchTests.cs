// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Text;
using NuStreamDocs.MarkdownExtensions.Footnotes;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Branch-coverage edge cases for FootnotesRewriter.</summary>
public class FootnotesRewriterBranchTests
{
    /// <summary>Multiple references to the same definition share the footnote id.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RepeatedReferences()
    {
        const int ReferenceCount = 2;
        var output = Rewrite("First[^a] then[^a].\n\n[^a]: note\n");
        var occurrences = output.Split("href=\"#fn-a\"").Length - 1;
        await Assert.That(occurrences).IsGreaterThanOrEqualTo(ReferenceCount);
    }

    /// <summary>Bracket without caret is not a footnote reference.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BracketWithoutCaret() =>
        await Assert.That(Rewrite("not [a] note\n")).IsEqualTo("not [a] note\n");

    /// <summary>Empty input passes through.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyInput() => await Assert.That(Rewrite(string.Empty)).IsEqualTo(string.Empty);

    /// <summary>Reference at the end of input is rewritten.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReferenceAtEnd()
    {
        var output = Rewrite("trailing[^z]\n\n[^z]: note\n");
        await Assert.That(output).Contains("href=\"#fn-z\"");
    }

    /// <summary>Numeric ids are accepted and rendered.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NumericIds()
    {
        var output = Rewrite("a[^1] b[^2].\n\n[^1]: one\n[^2]: two\n");
        await Assert.That(output).Contains("fn-1");
        await Assert.That(output).Contains("fn-2");
    }

    /// <summary>Retains the first body whether the definition precedes or follows the first reference.</summary>
    /// <param name="earlyDefinition">Whether the body precedes its first reference.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Rewrite_RepeatedDefinition_RendersFirstBodyOnce(bool earlyDefinition)
    {
        var html = Rewrite(earlyDefinition
            ? "[^a]:first\n\ntext[^a]\n\n[^a]: ignored\n"
            : "text[^a]\n\n[^a]:first\n[^a]: ignored\n");

        await Assert.That(html).Contains("<li id=\"fn-a\">first ");
        await Assert.That(html).DoesNotContain("ignored");
        await Assert.That(html.Split("<li id=\"fn-a\">").Length - 1).IsEqualTo(1);
    }

    /// <summary>Preserves definition order and content beyond the inline definition capacity.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_ManyDistinctNotes_PreservesEveryDefinition()
    {
        const int Count = 35;
        StringBuilder markdown = new();
        for (var i = 1; i <= Count; i++)
        {
            _ = markdown.Append(CultureInfo.InvariantCulture, $"note [^id{i}]\n");
        }

        _ = markdown.Append('\n');
        for (var i = 1; i <= Count; i++)
        {
            _ = markdown.Append(CultureInfo.InvariantCulture, $"[^id{i}]: definition {i}\n");
        }

        var html = Rewrite(markdown.ToString());
        await Assert.That(html.Split("<li id=").Length - 1).IsEqualTo(Count);
        await Assert.That(html).Contains("<a href=\"#fn-id35\">35</a>");
        await Assert.That(html).Contains("<li id=\"fn-id35\">definition 35 ");
    }

    /// <summary>An empty definition at end of input does not create a broken backlink.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Rewrite_UnreferencedEmptyDefinition_UsesEmptyListItem()
    {
        var html = Rewrite("[^unused]:");

        await Assert.That(html).Contains("<li id=\"fn-unused\"></li>");
        await Assert.That(html).DoesNotContain("#fnref-unused");
    }

    /// <summary>Truncated and empty reference labels remain literal Markdown.</summary>
    /// <param name="source">Incomplete reference syntax.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("[^a]")]
    [Arguments("[^x")]
    [Arguments("text[^x\n")]
    [Arguments("text[^]")]
    public async Task Rewrite_InvalidOrIncompleteLabel_PreservesSourceWhenNoReference(string source)
    {
        // A closed, standalone reference is valid even when its definition is absent.
        if (source is "[^a]")
        {
            await Assert.That(Rewrite(source)).Contains("<a href=\"#fn-a\">1</a>");
            return;
        }

        await Assert.That(Rewrite(source)).IsEqualTo(source);
    }

    /// <summary>Helper that runs the rewriter and decodes UTF-8 output.</summary>
    /// <param name="source">Source markdown.</param>
    /// <returns>Rewritten output.</returns>
    private static string Rewrite(string source)
    {
        ArrayBufferWriter<byte> sink = new();
        FootnotesRewriter.Rewrite(Encoding.UTF8.GetBytes(source), sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
