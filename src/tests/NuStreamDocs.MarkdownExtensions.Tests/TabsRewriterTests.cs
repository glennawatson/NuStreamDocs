// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.MarkdownExtensions.Tabs;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Behavior tests for <c>TabsRewriter</c>.</summary>
public class TabsRewriterTests
{
    /// <summary>Attribute marking the selected tab.</summary>
    private const string CheckedAttribute = " checked";

    /// <summary>Opening tag for a tab set.</summary>
    private const string TabSetOpenTag = "<div class=\"tabbed-set\">";

    /// <summary>Two consecutive openers form a single tabbed-set with one input/label pair per tab.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GroupsConsecutiveOpenersIntoOneSet()
    {
        var output = Rewrite("=== \"First\"\n    one\n=== \"Second\"\n    two\n");
        await Assert.That(output).Contains(TabSetOpenTag);
        await Assert.That(output).Contains("<label for=\"__tabbed_");
        await Assert.That(output).Contains(">First</label>");
        await Assert.That(output).Contains(">Second</label>");
    }

    /// <summary>The first tab in a set has the <c>checked</c> attribute on its radio input.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FirstTabIsCheckedByDefault()
    {
        var output = Rewrite("=== \"Solo\"\n    only\n");
        await Assert.That(output).Contains(CheckedAttribute);
    }

    /// <summary>Each page's groups have stable distinct names, regardless of other pages rewritten between calls.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UsesIndependentIdentifiersForEachPage()
    {
        const string input = "=== \"First\"\n    one\n\nA paragraph.\n\n=== \"Later\"\n    two\n";
        var first = Rewrite(input);
        _ = Rewrite("=== \"Independent\"\n    other page\n");
        var repeated = Rewrite(input);

        await Assert.That(repeated).IsEqualTo(first);
        await Assert.That(first).Contains("name=\"__tabbed_1\" id=\"__tabbed_1_0\"");
        await Assert.That(first).Contains("name=\"__tabbed_2\" id=\"__tabbed_2_0\"");
    }

    /// <summary>Subsequent tabs in a set do not get the <c>checked</c> attribute.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SecondTabIsNotChecked()
    {
        var output = Rewrite("=== \"First\"\n    one\n=== \"Second\"\n    two\n");

        // Single ' checked' occurrence — only the first input gets the attribute.
        var checkedOccurrences = 0;
        for (var idx = 0; (idx = output.IndexOf(CheckedAttribute, idx, StringComparison.Ordinal)) >= 0; idx += CheckedAttribute.Length)
        {
            checkedOccurrences++;
        }

        await Assert.That(checkedOccurrences).IsEqualTo(1);
    }

    /// <summary>An opener with no leading <c>"</c> is rejected and passes through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OpenerWithoutQuoteRejected()
    {
        const string Input = "=== bare\n    body\n";
        await Assert.That(Rewrite(Input)).IsEqualTo(Input);
    }

    /// <summary>An unclosed title aborts opener parsing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnclosedTitleRejected()
    {
        const string Input = "=== \"unclosed\n    body\n";
        await Assert.That(Rewrite(Input)).IsEqualTo(Input);
    }

    /// <summary>Trailing characters after the closing quote reject the opener.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TrailingCharsAfterTitleRejected()
    {
        const string Input = "=== \"Title\" tail\n    body\n";
        await Assert.That(Rewrite(Input)).IsEqualTo(Input);
    }

    /// <summary>HTML-special bytes in the tab title are entity-escaped in the rendered label.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TitleEscapesHtmlSpecialBytes()
    {
        var output = Rewrite("=== \"a&b<c\"\n    body\n");
        await Assert.That(output).Contains("a&amp;b&lt;c");
    }

    /// <summary>Surrounding non-tabs text passes through unchanged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PassesThroughNonTabsText()
    {
        const string Input = "# Heading\n\nA paragraph.\n";
        await Assert.That(Rewrite(Input)).IsEqualTo(Input);
    }

    /// <summary>Two openers separated by an indented fenced-code body (the mkdocs-material code-tabs pattern) merge into one tabbed-set.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GroupsOpenersWithIndentedFencedCodeBetween()
    {
        const string Input = """
                             === "C#"

                                 ```csharp
                                 var x = 1;
                                 ```

                             === "F#"

                                 ```fsharp
                                 let x = 1
                                 ```
                             """;
        var output = Rewrite(Input);

        // Single tabbed-set wraps both labels.
        var setOpenIdx = output.IndexOf(TabSetOpenTag, StringComparison.Ordinal);
        var nextSetIdx = setOpenIdx >= 0
            ? output.IndexOf(TabSetOpenTag, setOpenIdx + 1, StringComparison.Ordinal)
            : -1;
        await Assert.That(setOpenIdx).IsGreaterThanOrEqualTo(0);
        await Assert.That(nextSetIdx).IsEqualTo(-1);
        await Assert.That(output).Contains(">C#</label>");
        await Assert.That(output).Contains(">F#</label>");
    }

    /// <summary>Complete headers can end at EOF or precede a trailing blank line without a terminator.</summary>
    /// <param name="source">Source with one tab header and optional body.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("=== \"One\"")]
    [Arguments("=== \"One\"\n    body\n ")]
    public async Task Rewrite_HeaderAtEndOrTrailingBlank_EmitsTheTab(string source)
    {
        var output = Rewrite(source);

        await Assert.That(output).Contains(">One</label>");
        await Assert.That(output).Contains("id=\"__tabbed_1_0\" checked");
    }

    /// <summary>Malformed headers do not claim the following Markdown as tab content.</summary>
    /// <param name="source">Truncated or invalid header.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("=== ")]
    [Arguments("=== \"One\" junk\n    body")]
    public async Task Rewrite_InvalidHeader_PreservesSource(string source) =>
        await Assert.That(Rewrite(source)).IsEqualTo(source);

    /// <summary>Helper that runs the rewriter and returns the string result.</summary>
    /// <param name="source">UTF-8 source markdown.</param>
    /// <returns>Rewritten output.</returns>
    private static string Rewrite(string source)
    {
        ArrayBufferWriter<byte> sink = new();
        TabsRewriter.Rewrite(Encoding.UTF8.GetBytes(source), sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
