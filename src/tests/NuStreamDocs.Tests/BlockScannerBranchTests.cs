// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Markdown;

namespace NuStreamDocs.Tests;

/// <summary>Branch-coverage tests for BlockScanner edge cases.</summary>
public class BlockScannerBranchTests
{
    /// <summary>Heading Count used by the test cases.</summary>
    private const int HeadingCount = 3;

    /// <summary>Fence Boundary Count used by the test cases.</summary>
    private const int FenceBoundaryCount = 2;

    /// <summary>Paragraph Count used by the test cases.</summary>
    private const int ParagraphCount = 2;

    /// <summary>Empty input emits no blocks.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyInput()
    {
        var blocks = Scan(string.Empty);
        await Assert.That(blocks.Length).IsEqualTo(0);
    }

    /// <summary>ATX heading levels 1..6 and "too deep" 7 hashes are recognized differently.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AtxHeadingLevels()
    {
        var blocks = Scan("# h1\n## h2\n###### h6\n####### too deep\n");
        var headings = 0;
        for (var i = 0; i < blocks.Length; i++)
        {
            if (blocks[i].Kind == BlockKind.AtxHeading)
            {
                headings++;
            }
        }

        // h1, h2, h6 should be ATX; the 7-hash form is a paragraph.
        await Assert.That(headings).IsEqualTo(HeadingCount);
    }

    /// <summary>Bullet list items at multiple indentation levels.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BulletListVariants()
    {
        var blocks = Scan("- a\n* b\n+ c\n");
        await Assert.That(blocks.Length).IsGreaterThan(0);
    }

    /// <summary>Ordered list items.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OrderedList()
    {
        var blocks = Scan("1. a\n2. b\n3. c\n");
        await Assert.That(blocks.Length).IsGreaterThan(0);
    }

    /// <summary>Tilde fenced code with mismatched length opener and closer.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TildeFenceShortCloser()
    {
        var blocks = Scan("~~~\nbody\n~~\nstill body\n~~~\n");
        var fences = 0;
        var content = 0;
        for (var i = 0; i < blocks.Length; i++)
        {
            if (blocks[i].Kind == BlockKind.FencedCode)
            {
                fences++;
            }

            if (blocks[i].Kind == BlockKind.FencedCodeContent)
            {
                content++;
            }
        }

        await Assert.That(fences).IsEqualTo(FenceBoundaryCount);
        await Assert.That(content).IsGreaterThan(0);
    }

    /// <summary>Backtick fence with matching length closer.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BacktickFence()
    {
        var blocks = Scan("````\ninner\n````\n");
        var fences = 0;
        for (var i = 0; i < blocks.Length; i++)
        {
            if (blocks[i].Kind == BlockKind.FencedCode)
            {
                fences++;
            }
        }

        await Assert.That(fences).IsEqualTo(FenceBoundaryCount);
    }

    /// <summary>Blank lines emit Blank blocks between paragraphs.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BlankBetweenParagraphs()
    {
        var blocks = Scan("p1\n\np2\n");
        var blanks = 0;
        var paras = 0;
        for (var i = 0; i < blocks.Length; i++)
        {
            if (blocks[i].Kind == BlockKind.Blank)
            {
                blanks++;
            }

            if (blocks[i].Kind == BlockKind.Paragraph)
            {
                paras++;
            }
        }

        await Assert.That(blanks).IsGreaterThan(0);
        await Assert.That(paras).IsEqualTo(ParagraphCount);
    }

    /// <summary>Recognizes headings, list markers, fences, and tag prefixes only at their supported boundaries.</summary>
    /// <param name="source">Single Markdown source line.</param>
    /// <param name="kind">Block kind for the source line.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("#", BlockKind.AtxHeading)]
    [Arguments("#not-a-heading", BlockKind.Paragraph)]
    [Arguments("12", BlockKind.Paragraph)]
    [Arguments("12/ text", BlockKind.Paragraph)]
    [Arguments("12x text", BlockKind.Paragraph)]
    [Arguments("12)", BlockKind.ListItem)]
    [Arguments("12.\ttext", BlockKind.ListItem)]
    [Arguments("12.x", BlockKind.Paragraph)]
    [Arguments("12)text", BlockKind.Paragraph)]
    [Arguments("12) ", BlockKind.ListItem)]
    [Arguments("~~~language`hint", BlockKind.FencedCode)]
    [Arguments("```language`hint", BlockKind.Paragraph)]
    [Arguments("</", BlockKind.Paragraph)]
    [Arguments("<name2-with-hyphen>", BlockKind.Paragraph)]
    [Arguments("<div", BlockKind.HtmlBlock)]
    [Arguments("<div class=x>", BlockKind.HtmlBlock)]
    [Arguments("<div\tclass=x>", BlockKind.HtmlBlock)]
    [Arguments("<div/>", BlockKind.HtmlBlock)]
    [Arguments("<div\rmore", BlockKind.HtmlBlock)]
    [Arguments("<div!>", BlockKind.Paragraph)]
    [Arguments("<unrecognizedlongtagname>", BlockKind.Paragraph)]
    public async Task ClassifiesTokenBoundaries(string source, BlockKind kind)
    {
        var blocks = Scan(source);
        await Assert.That(blocks.Length).IsEqualTo(1);
        await Assert.That(blocks[0].Kind).IsEqualTo(kind);
    }

    /// <summary>Only the supported ASCII separators terminate a block-level tag name.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ClassifiesAsciiTagTerminators()
    {
        const int asciiCount = 128;
        const string separators = " \t>/\r";
        for (var index = 0; index < asciiCount; index++)
        {
            var terminator = (char)index;
            if (terminator is '\n')
            {
                // A line feed separates two source lines instead of occurring within a tag.
                continue;
            }

            var expected = separators.Contains(terminator) ? BlockKind.HtmlBlock : BlockKind.Paragraph;
            var blocks = Scan($"<div{terminator}>");
            await Assert.That(blocks[0].Kind).IsEqualTo(expected);
        }
    }

    /// <summary>Indent-only fence content stays in the fence and indented prose continues a paragraph.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HandlesWhitespaceWithinFencesAndParagraphs()
    {
        var blocks = Scan("prose\n    continuation\n\n```\n \t\n```\n");
        const int continuation = 1;
        const int fenceContent = 4;
        await Assert.That(blocks[continuation].Kind).IsEqualTo(BlockKind.Paragraph);
        await Assert.That(blocks[fenceContent].Kind).IsEqualTo(BlockKind.FencedCodeContent);
    }

    /// <summary>Multiline HTML comments and raw-text blocks absorb content until their own closing marker.</summary>
    /// <param name="open">Opening line.</param>
    /// <param name="close">Closing line.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<!--", "-->")]
    [Arguments("<style>", "</STYLE>")]
    [Arguments("<textarea", "</TEXTAREA>")]
    public async Task HtmlBlocksConsumeUntilTheirMatchingClose(string open, string close)
    {
        var blocks = Scan($"{open}\n# absorbed\n{close}\n# outside");
        const int closingLine = 2;
        const int nextLine = 3;
        await Assert.That(blocks[0].Kind).IsEqualTo(BlockKind.HtmlBlock);
        await Assert.That(blocks[1].Kind).IsEqualTo(BlockKind.HtmlBlockContent);
        await Assert.That(blocks[closingLine].Kind).IsEqualTo(BlockKind.HtmlBlockContent);
        await Assert.That(blocks[nextLine].Kind).IsEqualTo(BlockKind.AtxHeading);
    }

    /// <summary>HTML comment and raw-text markers may close on the opening line.</summary>
    /// <param name="html">Complete HTML block opener and closer.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("<!-- comment -->")]
    [Arguments("<textarea></TEXTAREA>")]
    [Arguments("<style></STYLE>")]
    public async Task SameLineHtmlClosePreservesTheFollowingHeading(string html)
    {
        var blocks = Scan($"{html}\n# outside");
        await Assert.That(blocks[0].Kind).IsEqualTo(BlockKind.HtmlBlock);
        await Assert.That(blocks[1].Kind).IsEqualTo(BlockKind.AtxHeading);
    }

    /// <summary>Helper that runs BlockScanner.Scan and returns the blocks.</summary>
    /// <param name="markdown">UTF-8 markdown source.</param>
    /// <returns>Block descriptors.</returns>
    private static BlockSpan[] Scan(string markdown)
    {
        ArrayBufferWriter<BlockSpan> sink = new();
        _ = BlockScanner.Scan(Encoding.UTF8.GetBytes(markdown), sink);
        return [.. sink.WrittenSpan];
    }
}
