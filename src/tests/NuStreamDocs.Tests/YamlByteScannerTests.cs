// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Tests;

/// <summary>Unit tests for the YamlByteScanner helpers.</summary>
public class YamlByteScannerTests
{
    /// <summary>First Line End used by the test cases.</summary>
    private const int FirstLineEnd = 3;

    /// <summary>Input Length used by the test cases.</summary>
    private const int InputLength = 5;

    /// <summary>FrontmatterDelimiter returns the literal three-dash bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterDelimiterIsThreeDashes() =>
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.FrontmatterDelimiter)).IsEqualTo("---");

    /// <summary>An incomplete or malformed opening delimiter does not begin frontmatter.</summary>
    /// <param name="input">Markdown beginning with an apparent delimiter.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("---")]
    [Arguments("--- nope\ntitle: not YAML\n---\n")]
    [Arguments("\uFEFF---")]
    [Arguments("\uFEFF--- nope\ntitle: not YAML\n---\n")]
    public async Task MalformedOpeningDelimitersDoNotMatch(string input) =>
        await Assert.That(YamlByteScanner.TryFindFrontmatter(Encoding.UTF8.GetBytes(input), out _, out _)).IsFalse();

    /// <summary>LineEnd returns past-the-newline offset and source length when no newline.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LineEndCases()
    {
        byte[] bytes = [.. "ab\ncd"u8];
        await Assert.That(Utf8LineSpan.LfLineEnd(bytes, 0)).IsEqualTo(FirstLineEnd);
        await Assert.That(Utf8LineSpan.LfLineEnd(bytes, FirstLineEnd)).IsEqualTo(InputLength);
    }

    /// <summary>TrimLeading drops space, tab, and CR.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TrimLeadingDropsAsciiWhitespace()
    {
        byte[] bytes = [.. " \t\rfoo"u8];
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.TrimLeading(bytes))).IsEqualTo("foo");
    }

    /// <summary>TrimWhitespace also drops trailing newlines.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TrimWhitespaceDropsBothEnds()
    {
        byte[] bytes = [.. "  foo\n"u8];
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.TrimWhitespace(bytes))).IsEqualTo("foo");
    }

    /// <summary>Unquote strips matching paired quotes only.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnquoteVariants()
    {
        byte[] dq = [.. "\"hi\""u8];
        byte[] sq = [.. "'hi'"u8];
        byte[] none = [.. "hi"u8];
        byte[] mixed = [.. "\"hi'"u8];
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.Unquote(dq))).IsEqualTo("hi");
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.Unquote(sq))).IsEqualTo("hi");
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.Unquote(none))).IsEqualTo("hi");
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.Unquote(mixed))).IsEqualTo("\"hi'");
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.Unquote("'"u8))).IsEqualTo("'");
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.Unquote("'hi\""u8))).IsEqualTo("'hi\"");
    }

    /// <summary>IsTopLevelKey: every rejection branch.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IsTopLevelKeyRejections()
    {
        await Assert.That(YamlByteScanner.IsTopLevelKey([])).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey(" key: x"u8)).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey("\tkey: x"u8)).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey("# comment"u8)).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey("- item"u8)).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey("\n"u8)).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey("\r"u8)).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey("---"u8)).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey("..."u8)).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey("noColon"u8)).IsFalse();
        await Assert.That(YamlByteScanner.IsTopLevelKey(": no key"u8)).IsFalse();
    }

    /// <summary>IsTopLevelKey accepts well-formed keys.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IsTopLevelKeyAccepts()
    {
        await Assert.That(YamlByteScanner.IsTopLevelKey("title: Hello"u8)).IsTrue();
        await Assert.That(YamlByteScanner.IsTopLevelKey("a:"u8)).IsTrue();
    }

    /// <summary>KeyOf returns the trimmed key span; empty when no colon.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task KeyOfCases()
    {
        await Assert.That(Encoding.UTF8.GetString(YamlByteScanner.KeyOf("title : Hi"u8))).IsEqualTo("title");
        await Assert.That(YamlByteScanner.KeyOf("noColon"u8).Length).IsEqualTo(0);
        await Assert.That(YamlByteScanner.KeyOf(" \t: blank key"u8).IsEmpty).IsTrue();
    }

    /// <summary>AdvancePastValue skips indented continuations, list rows, comments, blank lines; stops at next top-level key.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AdvancePastValueIndents()
    {
        byte[] src = [.. "  child: 1\n\tchild: 2\n- item\n# comment\r\n\r\n\nnext: x\n"u8];
        var cursor = YamlByteScanner.AdvancePastValue(src, 0);
        await Assert.That(cursor).IsGreaterThan(0);

        // The cursor lands on `next: x`
        var line = Encoding.UTF8.GetString(src[cursor..]);
        await Assert.That(line.StartsWith("next:", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>AdvancePastValue stops at end of source when no following top-level key exists.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AdvancePastValueAtEnd()
    {
        byte[] src = [.. "  child: 1\n"u8];
        await Assert.That(YamlByteScanner.AdvancePastValue(src, 0)).IsEqualTo(src.Length);
    }

    /// <summary>All possible leading bytes follow the single-line and continuation rules.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LineClassificationForEveryLeadingByte()
    {
        byte[] line = [0, (byte)':', (byte)'\n'];
        for (var first = 0; first <= byte.MaxValue; first++)
        {
            line[0] = (byte)first;
            var continuation = " \t#-\r\n"u8.Contains(line[0]);
            var next = continuation ? line.Length : 0;
            if (line[0] is (byte)'\n')
            {
                next = 1;
            }

            await Assert.That(YamlByteScanner.IsTopLevelKey(line)).IsEqualTo(!continuation && line[0] is not (byte)':');
            await Assert.That(YamlByteScanner.AdvancePastValue(line, 0)).IsEqualTo(next);
        }
    }
}
