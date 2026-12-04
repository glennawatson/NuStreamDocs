// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace NuStreamDocs.Components.Tests;

/// <summary>Tests the handling of quoted UTF-8 option values.</summary>
public class ComponentOptionReaderTests
{
    /// <summary>Only a matching pair of quotes is removed; unmatched quotation marks remain literal.</summary>
    /// <param name="value">Raw option value.</param>
    /// <param name="expected">The value after option parsing.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("'mixed\"", "'mixed\"")]
    [Arguments("\"mixed'", "\"mixed'")]
    [Arguments("'", "'")]
    [Arguments("\"", "\"")]
    [Arguments("''", "")]
    [Arguments("\"\"", "")]
    public async Task GetValue_StripsOnlyMatchedQuotes(string value, string expected)
    {
        var options = Encoding.UTF8.GetBytes($"    title: {value}\n");

        await Assert.That(Encoding.UTF8.GetString(ComponentOptionReader.GetValue(options, "title"u8))).IsEqualTo(expected);
    }

    /// <summary>A blank entry ends the option's list rather than sweeping up later items.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GetList_BlankLineEndsConsecutiveEntries() =>
        await Assert.That(Encoding.UTF8.GetString(ComponentOptionReader.GetList("  items:\n    - first\n  \n    - later\n"u8, "items"u8)))
            .IsEqualTo("    - first\n");
}
