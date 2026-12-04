// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections;
using System.Globalization;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Tests;

/// <summary>Checks byte operations at ASCII, UTF-8, and empty-value boundaries.</summary>
public class CommonByteBoundaryTests
{
    /// <summary>The default file path reads as empty and suffix checks are ordinal.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultFilePathIsEmptyAndSuffixIsOrdinal()
    {
        ReadOnlySpan<char> unset = default(FilePath);
        FilePath path = "guide.md";

        await Assert.That(unset.IsEmpty).IsTrue();
        await Assert.That(path.EndsWith(".md")).IsTrue();
        await Assert.That(path.EndsWith(".MD")).IsFalse();
    }

    /// <summary>A BOM-prefixed array is trimmed without modifying the caller's bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ByteOrderMarkIsStrippedFromAnOwnedCopy()
    {
        byte[] input = [.. "\uFEFFpage"u8];
        var result = Utf8Bom.StripIfPresent(input);

        await Assert.That(result.AsSpan().SequenceEqual("page"u8)).IsTrue();
        await Assert.That(input.AsSpan().SequenceEqual("\uFEFFpage"u8)).IsTrue();
        await Assert.That(ReferenceEquals(Utf8Bom.StripIfPresent(result), result)).IsTrue();
    }

    /// <summary>ASCII classification agrees with framework character checks for every byte.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AsciiClassifiersMatchCharacterReferences()
    {
        for (var i = 0; i <= byte.MaxValue; i++)
        {
            var value = (byte)i;
            var character = (char)value;
            await Assert.That(AsciiByteHelpers.IsAsciiIdentifierByte(value)).IsEqualTo(char.IsAsciiLetterOrDigit(character) || character is '_');
            await Assert.That(AsciiByteHelpers.IsAsciiHexDigit(value)).IsEqualTo(char.IsAsciiHexDigit(character));
            await Assert.That(AsciiByteHelpers.ToAsciiLowerChar(value)).IsEqualTo(char.IsAscii(character) ? char.ToLowerInvariant(character) : character);
        }
    }

    /// <summary>Horizontal trimming preserves line endings, and newline trimming removes at most one return and feed.</summary>
    /// <param name="input">Text to trim.</param>
    /// <param name="horizontal">Expected horizontal trim.</param>
    /// <param name="line">Expected single newline trim.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("", "", "")]
    [Arguments(" \t", "", " \t")]
    [Arguments("doc\t ", "doc", "doc\t ")]
    [Arguments("\t\n", "\n", "\t")]
    [Arguments("\r", "\r", "")]
    [Arguments("\r\n", "\r\n", "")]
    [Arguments("\n\n", "\n\n", "\n")]
    public async Task TrimmingRespectsAsciiBoundary(string input, string horizontal, string line)
    {
        var bytes = Encoding.UTF8.GetBytes(input);
        await Assert.That(Encoding.UTF8.GetString(AsciiByteHelpers.TrimHorizontalWhitespace(bytes))).IsEqualTo(horizontal);
        await Assert.That(Encoding.UTF8.GetString(AsciiByteHelpers.TrimTrailingNewline(bytes))).IsEqualTo(line);
    }

    /// <summary>Compares only byte arrays by content, including alternate span lookup.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ByteComparerRejectsNonArrayOperands()
    {
        const string TextOperand = "not an array";
        var comparer = ByteArrayComparer.Instance;
        byte[] value = [1];
        byte[] equal = [1];
        IComparer ordering = comparer;
        IEqualityComparer equality = comparer;
        var exception = Assert.Throws<ArgumentException>(() => ordering.Compare(value, TextOperand));
        await Assert.That(exception).IsNotNull();
        await Assert.That(equality.Equals(value, TextOperand)).IsFalse();
        await Assert.That(equality.Equals(TextOperand, value)).IsFalse();
        await Assert.That(equality.Equals(null, value)).IsFalse();
        await Assert.That(equality.Equals(value, null)).IsFalse();
        await Assert.That(equality.Equals(null, null)).IsTrue();
        await Assert.That(equality.Equals(value, equal)).IsTrue();
        await Assert.That(ordering.Compare(value, equal)).IsEqualTo(0);
        await Assert.That(comparer.Equals(value.AsSpan(), null!)).IsFalse();
    }

    /// <summary>Counts every decimal digit and the sign at integer length boundaries.</summary>
    /// <param name="input">Integer to format.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(int.MinValue)]
    [Arguments(-1)]
    [Arguments(0)]
    [Arguments(int.MaxValue)]
    public async Task DigitCountMatchesInvariantText(int input) =>
        await Assert.That(StringCompose.DecimalDigitCount(input)).IsEqualTo(input.ToString(CultureInfo.InvariantCulture).Length);

    /// <summary>Path display names preserve non-ASCII runs before and after ASCII text.</summary>
    /// <param name="input">Path token to humanize.</param>
    /// <param name="expected">Expected title.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("", "")]
    [Arguments("café-guide_日本語", "Café Guide 日本語")]
    [Arguments("日本語guide-intro", "日本語guide Intro")]
    [Arguments("guide_🚀-index", "Guide 🚀 Index")]
    public async Task PathTitlesPreserveUnicodeRuns(string input, string expected) =>
        await Assert.That(Encoding.UTF8.GetString(Utf8PathHumanizer.HumanizePathName(input.AsSpan()))).IsEqualTo(expected);

    /// <summary>Writes a self-reference when a relative URL targets its own directory.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RelativeDirectoryUrlKeepsSelfReference()
    {
        ArrayBufferWriter<byte> output = new();
        Utf8RelativePath.WriteRelative(output, "docs/guide"u8, "docs/guide"u8);
        await Assert.That(output.WrittenSpan.SequenceEqual("."u8)).IsTrue();
    }
}
