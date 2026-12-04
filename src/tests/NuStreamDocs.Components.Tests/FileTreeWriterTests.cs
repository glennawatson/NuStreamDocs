// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;

namespace NuStreamDocs.Components.Tests;

/// <summary>Tests file-tree rendering for standalone line slices.</summary>
public class FileTreeWriterTests
{
    /// <summary>Whitespace on an unterminated final line does not create a phantom file.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Write_FinalLineOnlyHasIndentation_SkipsIt()
    {
        var output = new ArrayBufferWriter<byte>();
        FileTreeWriter.Write(output, default, "* leaf.txt\n\t "u8);

        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo(
            "<div class=\"nd-file-tree\"><ul><li class=\"nd-file-tree__file\"><span class=\"nd-file-tree__name\">leaf.txt</span></li></ul></div>\n\n");
    }
}
