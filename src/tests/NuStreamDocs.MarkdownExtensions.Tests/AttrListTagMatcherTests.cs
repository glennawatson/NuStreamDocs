// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.MarkdownExtensions.AttrList.Bytes;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Checks case-insensitive attr-list tag dispatch and malformed tag boundaries.</summary>
public class AttrListTagMatcherTests
{
    /// <summary>Supported block, paired and void names match only complete tag names.</summary>
    /// <param name="name">Candidate opening tag name.</param>
    /// <param name="block">Whether it is a block target.</param>
    /// <param name="paired">Whether it is a paired inline target.</param>
    /// <param name="isVoid">Whether it is a void inline target.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("LI", true, false, false)]
    [Arguments("h6", true, false, false)]
    [Arguments("h0", false, false, false)]
    [Arguments("h7", false, false, false)]
    [Arguments("h2long", false, false, false)]
    [Arguments("h", false, false, false)]
    [Arguments("a", false, true, false)]
    [Arguments("abbr", false, true, false)]
    [Arguments("cite", false, true, false)]
    [Arguments("Q", false, true, false)]
    [Arguments("strong", false, true, false)]
    [Arguments("small", false, true, false)]
    [Arguments("span", false, true, false)]
    [Arguments("sub", false, true, false)]
    [Arguments("sup", false, true, false)]
    [Arguments("svg", false, true, false)]
    [Arguments("section", false, false, false)]
    [Arguments("img", false, false, true)]
    [Arguments("input", false, false, true)]
    public async Task Match_CompleteTagName_UsesExpectedCategory(string name, bool block, bool paired, bool isVoid)
    {
        var source = Encoding.UTF8.GetBytes(name);

        await Assert.That(AttrListTagMatcher.TryMatchBlockTag(source, 0, out var blockLength)).IsEqualTo(block);
        await Assert.That(AttrListTagMatcher.TryMatchInlinePairedTag(source, 0, out var pairedLength)).IsEqualTo(paired);
        await Assert.That(AttrListTagMatcher.TryMatchInlineVoidTag(source, 0, out var voidLength)).IsEqualTo(isVoid);
        await Assert.That(blockLength + pairedLength + voidLength).IsEqualTo(block || paired || isVoid ? source.Length : 0);
    }

    /// <summary>All dispatchers reject the end of the source without reading beyond it.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Match_AtEndOfSource_ReturnsNoTag()
    {
        await Assert.That(AttrListTagMatcher.TryMatchBlockTag([], 0, out _)).IsFalse();
        await Assert.That(AttrListTagMatcher.TryMatchInlinePairedTag([], 0, out _)).IsFalse();
        await Assert.That(AttrListTagMatcher.TryMatchInlineVoidTag([], 0, out _)).IsFalse();
    }

    /// <summary>A close-tag probe declines incomplete tags and cleanly stops at the end of a fragment.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindMatchingClose_IncompleteOrEmptyFragment_ReturnsNoOffset()
    {
        await Assert.That(AttrListTagScanner.FindMatchingClose([], 0, "q"u8)).IsEqualTo(-1);
        await Assert.That(AttrListTagScanner.FindMatchingClose("text</q"u8, 0, "q"u8)).IsEqualTo(-1);
    }
}
