// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Templating.Tests;

/// <summary>Coverage for the <c>{{&amp;name}}</c> raw-variable instruction.</summary>
public class RawVariableTests
{
    /// <summary>Raw-variable syntax skips HTML-escaping the value.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RawVariableEmitsUnescaped()
    {
        var template = Template.Compile("hi {{&name}} bye"u8);
        Dictionary<byte[], ReadOnlyMemory<byte>> values = [with(ByteArrayComparer.Instance)];
        values[[.. "name"u8]] = new([.. "<b>X</b>"u8]);
        TemplateData data = new(values, null);
        ArrayBufferWriter<byte> sink = new();
        template.Render(data, sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo("hi <b>X</b> bye");
    }

    /// <summary>A present but empty raw value contributes no bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyRawVariableLeavesAdjacentText()
    {
        var template = Template.Compile("left{{{empty}}}right"u8);
        Dictionary<byte[], ReadOnlyMemory<byte>> values = [with(ByteArrayComparer.Instance)];
        values[[.. "empty"u8]] = ReadOnlyMemory<byte>.Empty;
        ArrayBufferWriter<byte> sink = new();
        template.Render(new(values, null), sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo("leftright");
    }
}
