// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Tests;

/// <summary>Parameterized key + value-shape tests for FrontmatterValueExtractor.AppendKeysTo.</summary>
public class FrontmatterValueExtractorParameterizedTests
{
    /// <summary>Extraction Buffer Capacity used by the test cases.</summary>
    private const int ExtractionBufferCapacity = 64;

    /// <summary>Frontmatter key for page titles.</summary>
    private const string TitleKey = "title";

    /// <summary>Inputs that have no frontmatter or no matching key produce empty output.</summary>
    /// <param name="source">Source markdown.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("body only")]
    [Arguments("---\nopen but no close\n")]
    [Arguments("---\ntitle: x\n---\nbody")]
    [Arguments("not\n---\nlate fence\n---\n")]
    public async Task NoMatchEmptyOutput(string source) =>
        await Assert.That(Extract(source, "missing")).IsEqualTo(string.Empty);

    /// <summary>Inline scalar values are appended.</summary>
    /// <param name="frontmatter">Frontmatter body (between fences).</param>
    /// <param name="key">Key to extract.</param>
    /// <param name="expected">Expected substring in output.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("title: Hello\n", TitleKey, "Hello")]
    [Arguments("title: 'Quoted'\n", TitleKey, "Quoted")]
    [Arguments("title: \"Double\"\n", TitleKey, "Double")]
    [Arguments("name: alice\nage: 42\n", "age", "42")]
    public async Task InlineScalars(string frontmatter, string key, string expected) =>
        await Assert.That(Extract($"---\n{frontmatter}---\nbody", key)).Contains(expected);

    /// <summary>Block-list values include each entry.</summary>
    /// <param name="frontmatter">Frontmatter body.</param>
    /// <param name="key">Key to extract.</param>
    /// <param name="expectedItems">Substrings that must appear in the appended bytes.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("tags:\n  - one\n  - two\n", "tags", new[] { "one", "two" })]
    [Arguments("tags:\n  -\n  - one\n", "tags", new[] { "one" })]
    [Arguments("authors:\n  - Alice\n  - Bob\n  - Carol\n", "authors", new[] { "Alice", "Bob", "Carol" })]
    public async Task BlockLists(string frontmatter, string key, string[] expectedItems)
    {
        ArgumentNullException.ThrowIfNull(expectedItems);
        var output = Extract($"---\n{frontmatter}---\nbody", key);
        for (var i = 0; i < expectedItems.Length; i++)
        {
            await Assert.That(output).Contains(expectedItems[i]);
        }
    }

    /// <summary>Empty key array short-circuits.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyKeysArrayNoOp()
    {
        var result = Extract("---\ntitle: x\n---\nbody");
        await Assert.That(result).IsEqualTo(string.Empty);
    }

    /// <summary>Empty / null key entries are skipped without crash.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyKeyEntriesSkipped() =>
        await Assert.That(Extract("---\ntitle: x\n---\nbody", string.Empty, TitleKey)).Contains("x");

    /// <summary>Null keys are skipped without suppressing scalar values for later keys.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NullKeyEntryIsSkipped()
    {
        byte[][] keys = [null!, [.. "title"u8]];
        ArrayBufferWriter<byte> sink = new();
        FrontmatterValueExtractor.AppendKeysTo("---\ntitle: Page\n---\n"u8, keys, sink);

        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(" Page");
    }

    /// <summary>Looks up a quoted or plain list entry without matching an unrelated value.</summary>
    /// <param name="yaml">Frontmatter between the opening and closing delimiters.</param>
    /// <param name="expected">Whether the requested list entry is present.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("hide: [toc, 'navigation']\n", true)]
    [Arguments("hide: [toc]\n", false)]
    [Arguments("hide: []\n", false)]
    [Arguments("hide:\n  - toc\n  - 'navigation'\n", true)]
    [Arguments("show: [navigation]\n", false)]
    public async Task ListLookupMatchesAnExactItem(string yaml, bool expected)
    {
        var source = Encoding.UTF8.GetBytes($"---\n{yaml}---\n");

        await Assert.That(FrontmatterValueExtractor.ListContains(source, "hide"u8, "navigation"u8)).IsEqualTo(expected);
    }

    /// <summary>An empty key or an empty item does not match the list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyListLookupRejectsIncompleteQueries()
    {
        var source = "---\nhide: [navigation]\n---\n"u8;
        var emptyKey = FrontmatterValueExtractor.ListContains(source, [], "navigation"u8);
        var emptyEntry = FrontmatterValueExtractor.ListContains(source, "hide"u8, []);

        await Assert.That(emptyKey).IsFalse();
        await Assert.That(emptyEntry).IsFalse();
    }

    /// <summary>An indented root key does not consume the following sibling.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IndentedListStopsAtSiblingKey()
    {
        const string Source = "---\n  tags:\n    - one\n  sibling: other\n---\n";

        await Assert.That(Extract(Source, "tags")).IsEqualTo(" one");
        await Assert.That(FrontmatterValueExtractor.ListContains(
            "---\n  tags:\n    - one\n  sibling: other\n---\n"u8,
            "tags"u8,
            "sibling: other"u8)).IsFalse();
    }

    /// <summary>Missing or unchanged indentation is accepted only for a sequence entry.</summary>
    /// <param name="source">Frontmatter with an unindented sequence or a malformed row.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("---\n  list:\n  - one\n  sibling: other\n---\n")]
    [Arguments("---\n  list:\n    - one\n - not an entry\n---\n")]
    public async Task ChildListUsesTheKeyIndent(string source) =>
        await Assert.That(Extract(source, "list")).IsEqualTo(" one");

    /// <summary>Frontmatter access keeps matching keys within the document root mapping.</summary>
    /// <param name="cancellationToken">Cancellation for generating cases.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RandomRootIndentDoesNotAbsorbSiblings(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, 6], Gen.Int[1, 6], Gen.Bool, Gen.Bool).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (indent, childIndent, bom, crlf) = sample;
                var root = new string(' ', indent);
                var child = new string(' ', indent + childIndent);
                var source = string.Join(
                    crlf ? "\r\n" : "\n",
                    bom ? "\uFEFF---" : "---",
                    string.Empty,
                    " # leading comment",
                    $"{root}settings:",
                    $"{child}title: Nested",
                    $"{root}title: Correct",
                    $"{root}tags:",
                    $"{child}- visible",
                    $"{root}sibling: not an entry",
                    "---",
                    string.Empty);
                var bytes = Encoding.UTF8.GetBytes(source);
                return FrontmatterValueExtractor.GetScalar(bytes, "title"u8).SequenceEqual("Correct"u8)
                    && FrontmatterValueExtractor.ListContains(bytes, "tags"u8, "visible"u8)
                    && Extract(source, "tags") == " visible";
            },
            iter: 256);

    /// <summary>Helper that extracts <paramref name="keys"/> from <paramref name="source"/> and decodes the bytes.</summary>
    /// <param name="source">Source markdown.</param>
    /// <param name="keys">Keys to extract.</param>
    /// <returns>Concatenated extracted values.</returns>
    private static string Extract(string source, params string[] keys)
    {
        var bytes = Encoding.UTF8.GetBytes(source);
        var keyBytes = new byte[keys.Length][];
        for (var i = 0; i < keys.Length; i++)
        {
            keyBytes[i] = Encoding.UTF8.GetBytes(keys[i]);
        }

        ArrayBufferWriter<byte> sink = new(ExtractionBufferCapacity);
        FrontmatterValueExtractor.AppendKeysTo(bytes, keyBytes, sink);
        return Encoding.UTF8.GetString(sink.WrittenSpan);
    }
}
