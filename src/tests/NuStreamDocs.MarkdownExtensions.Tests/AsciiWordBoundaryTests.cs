// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Markdown.Common;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Checks the shared ASCII word-boundary rules.</summary>
public class AsciiWordBoundaryTests
{
    /// <summary>Only ASCII letters, digits, and underscores keep a marker inside a word.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task EveryByteHasTheExpectedWordBoundaries()
    {
        byte[] input = [0, (byte)'x'];
        for (var value = 0; value <= byte.MaxValue; value++)
        {
            input[0] = (byte)value;
            var isBoundary = !char.IsAsciiLetterOrDigit((char)value) && value is not '_';
            await Assert.That(AsciiWordBoundary.IsBefore(input, 1)).IsEqualTo(isBoundary).Because($"Left edge after 0x{value:x2}.");
            await Assert.That(AsciiWordBoundary.IsAfter(input, 0)).IsEqualTo(isBoundary).Because($"Right edge at 0x{value:x2}.");
        }
    }
}
