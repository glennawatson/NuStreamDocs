// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.MarkdownExtensions.Internal;

namespace NuStreamDocs.MarkdownExtensions.Tests;

/// <summary>Direct tests for the OpenerLineParser helpers.</summary>
public class OpenerLineParserTests
{
    /// <summary>Cursor not on a quote returns true and leaves cursor unchanged.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoTitleReturnsTrue()
    {
        byte[] src = [.. "rest"u8];
        var p = 0;
        await Assert.That(OpenerLineParser.TryParseTitle(src, ref p, out var ts, out var tl)).IsTrue();
        await Assert.That(p).IsEqualTo(0);
        await Assert.That(tl).IsEqualTo(0);
        _ = ts;
    }

    /// <summary>An absent title at the end of input is valid and writes no title bytes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TryParseTitle_EmptyInput_ProducesEmptyTitle()
    {
        var offset = 0;
        var parsed = OpenerLineParser.TryParseTitle([], ref offset, out _, out var length);

        await Assert.That(parsed).IsTrue();
        await Assert.That(length).IsEqualTo(0);
        await Assert.That(offset).IsEqualTo(0);
    }

    /// <summary>Accepts a complete header without a newline but rejects junk after the title.</summary>
    /// <param name="source">Bytes after the block prefix.</param>
    /// <param name="expected">Whether the header is valid.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("tip", true)]
    [Arguments("tip \"title\" junk", false)]
    public async Task TryParseTypeAndTitle_EndOfInput_RequiresCompleteHeader(string source, bool expected)
    {
        var bytes = Encoding.UTF8.GetBytes(source);
        var parsed = OpenerLineParser.TryParseTypeAndTitle(bytes, 0, out _, out _, out _, out _, out var end);

        await Assert.That(parsed).IsEqualTo(expected);
        await Assert.That(end).IsEqualTo(expected ? bytes.Length : 0);
    }

    /// <summary>An empty title token does not write any bytes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteTitleCase_EmptyToken_DoesNotWrite()
    {
        ArrayBufferWriter<byte> output = new();
        OpenerLineParser.WriteTitleCase([], output);

        await Assert.That(output.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Tab-indented lines belong to the body and lose only one leading tab.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ConsumeAndWriteBody_TabIndent_RemovesOuterIndentOnly()
    {
        var source = "\tfirst\n\n\t\tsecond\nend"u8;
        var end = IndentedBlockScanner.ConsumeBody(source, 0);
        var hasIndentAtEnd = IndentedBlockScanner.HasBodyIndent(source, source.Length);
        ArrayBufferWriter<byte> output = new();
        IndentedBlockScanner.WriteDeindented(source[..end], output);

        await Assert.That(hasIndentAtEnd).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).IsEqualTo("first\n\n\tsecond\n");
    }

    /// <summary>A complete "title" advances the cursor past the closing quote.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ParsesCompleteTitle()
    {
        byte[] src = [.. "\"hello\" tail"u8];
        var p = 0;
        await Assert.That(OpenerLineParser.TryParseTitle(src, ref p, out var ts, out var tl)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(src, ts, tl)).IsEqualTo("hello");
    }

    /// <summary>Unterminated title returns false.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnterminatedTitleReturnsFalse()
    {
        byte[] src = [.. "\"hello\n"u8];
        var p = 0;
        await Assert.That(OpenerLineParser.TryParseTitle(src, ref p, out _, out _)).IsFalse();
    }

    /// <summary>End-of-input mid-title returns false.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EndOfInputMidTitleReturnsFalse()
    {
        byte[] src = [.. "\"hello"u8];
        var p = 0;
        await Assert.That(OpenerLineParser.TryParseTitle(src, ref p, out _, out _)).IsFalse();
    }

    /// <summary>ScanWhile advances past matching bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ScanWhileBranches()
    {
        byte[] src = [.. "aaab"u8];
        var end = OpenerLineParser.ScanWhile(src, 0, static b => b is (byte)'a');
        await Assert.That(end).IsEqualTo("aaa"u8.Length);
        var endAtEnd = OpenerLineParser.ScanWhile(src, src.Length, static b => b is (byte)'a');
        await Assert.That(endAtEnd).IsEqualTo(src.Length);
    }

    /// <summary>Slug-byte predicate accepts identifier bytes plus dash.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SlugByteBranches()
    {
        await Assert.That(AsciiByteHelpers.IsAsciiSlugByte((byte)'a')).IsTrue();
        await Assert.That(AsciiByteHelpers.IsAsciiSlugByte((byte)'Z')).IsTrue();
        await Assert.That(AsciiByteHelpers.IsAsciiSlugByte((byte)'9')).IsTrue();
        await Assert.That(AsciiByteHelpers.IsAsciiSlugByte((byte)'-')).IsTrue();
        await Assert.That(AsciiByteHelpers.IsAsciiSlugByte((byte)'_')).IsTrue();
        await Assert.That(AsciiByteHelpers.IsAsciiSlugByte((byte)' ')).IsFalse();
        await Assert.That(AsciiByteHelpers.IsAsciiSlugByte((byte)'!')).IsFalse();
    }

    /// <summary>Whitespace + trailing-header predicate cases.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WhitespacePredicates()
    {
        await Assert.That(AsciiByteHelpers.IsAsciiHorizontalWhitespace((byte)' ')).IsTrue();
        await Assert.That(AsciiByteHelpers.IsAsciiHorizontalWhitespace((byte)'\t')).IsTrue();
        await Assert.That(AsciiByteHelpers.IsAsciiHorizontalWhitespace((byte)'\n')).IsFalse();
        await Assert.That(OpenerLineParser.IsTrailingHeaderByte((byte)'\r')).IsTrue();
        await Assert.That(OpenerLineParser.IsTrailingHeaderByte((byte)'\n')).IsFalse();
    }
}
