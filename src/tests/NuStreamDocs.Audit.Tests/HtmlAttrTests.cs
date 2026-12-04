// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Audit.Tests;

/// <summary>Tests how the audit reads attributes from a tag.</summary>
public class HtmlAttrTests
{
    /// <summary>Reads the first matching attribute regardless of the case of its name or how its value is quoted.</summary>
    /// <param name="attributes">The attribute text to scan.</param>
    /// <param name="expected">The value the audit reads.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(" class=x / = ALT = unquoted width=10", "unquoted")]
    [Arguments(" alt=unquoted", "unquoted")]
    [Arguments(" alt='quoted value' alt=second", "quoted value")]
    [Arguments(" alt=\"unterminated value", "unterminated value")]
    [Arguments(" alt = ", "")]
    [Arguments(" alt", "")]
    [Arguments(" alt class=decorative", "")]
    [Arguments(" alt// width=10", "")]
    public async Task TryGet_MatchingAttribute_ReturnsItsValue(string attributes, string expected)
    {
        var found = HtmlAttr.TryGet(Encoding.UTF8.GetBytes(attributes), "alt"u8, out var value);
        var actual = Encoding.UTF8.GetString(value);

        await Assert.That(found).IsTrue();
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>Ignores loose separators and whitespace without mistaking them for attribute names.</summary>
    /// <param name="attributes">The attribute text to scan.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("")]
    [Arguments(" / = \t")]
    [Arguments(" class='illustration' ")]
    public async Task TryGet_MissingAttribute_ReturnsFalse(string attributes) =>
        await Assert.That(HtmlAttr.TryGet(Encoding.UTF8.GetBytes(attributes), "alt"u8, out _)).IsFalse();
}
