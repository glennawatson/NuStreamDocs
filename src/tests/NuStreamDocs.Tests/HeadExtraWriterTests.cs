// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Tests the UTF-8 head attribute writer.</summary>
public class HeadExtraWriterTests
{
    /// <summary>Only a nonempty value appends an attribute to existing markup.</summary>
    /// <param name="value">Attribute value to append.</param>
    /// <param name="expected">Entire expected fragment after writing.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("", "<link rel=\"stylesheet\"")]
    [Arguments("日本語", "<link rel=\"stylesheet\" title=\"日本語\"")]
    public async Task AppendAttributeSkipsEmptyValues(string value, string expected)
    {
        ArrayBufferWriter<byte> writer = new();
        HeadExtraWriter.WriteUtf8(writer, "<link rel=\"stylesheet\""u8);
        HeadExtraWriter.AppendAttribute(writer, " title=\""u8, Encoding.UTF8.GetBytes(value));

        await Assert.That(Encoding.UTF8.GetString(writer.WrittenSpan)).IsEqualTo(expected);
    }
}
