// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;

namespace NuStreamDocs.Tags.Tests;

/// <summary>Behavior tests for <c>TagsFrontmatterReader</c>.</summary>
public class TagsFrontmatterReaderTests
{
    /// <summary>Inline list shape (<c>tags: [a, b]</c>) is parsed.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InlineListIsParsed() =>
        await Assert.That(Join(Read("---\ntags: [foo, bar]\n---\nbody"))).IsEqualTo("foo|bar");

    /// <summary>Block list shape (<c>tags:\n  - a\n  - b</c>) is parsed.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BlockListIsParsed() => await Assert
        .That(Join(Read("---\ntags:\n  - foo\n  - bar\n  - baz\n---\nbody"))).IsEqualTo("foo|bar|baz");

    /// <summary>Quoted tokens have their quotes stripped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task QuotedTokensAreUnquoted() => await Assert
        .That(Join(Read("---\ntags: [\"hello world\", 'goodbye']\n---"))).IsEqualTo("hello world|goodbye");

    /// <summary>Single scalar value parses as a one-element list.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SingleScalarParses() => await Assert.That(Join(Read("---\ntags: solo\n---"))).IsEqualTo("solo");

    /// <summary>Other frontmatter keys (e.g. <c>title:</c>) are ignored.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OtherKeysAreIgnored() =>
        await Assert.That(Join(Read("---\ntitle: Hello\nauthor: Alice\ntags: [a]\n---"))).IsEqualTo("a");

    /// <summary>No frontmatter → empty array.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoFrontmatterReturnsEmpty() => await Assert.That(Read("# heading\nbody").Length).IsEqualTo(0);

    /// <summary>No <c>tags:</c> key → empty array.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoTagsKeyReturnsEmpty() => await Assert.That(Read("---\ntitle: Hello\n---").Length).IsEqualTo(0);

    /// <summary>Empty input → empty array.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyInputReturnsEmpty() => await Assert.That(Read(string.Empty).Length).IsEqualTo(0);

    /// <summary>Skips empty entries and nested keys without consuming the next top-level field.</summary>
    /// <param name="markdown">Source Markdown with YAML frontmatter.</param>
    /// <param name="expected">Tags separated by pipes.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments("---\nsection:\n  tags: [nested]\ntags: []\n---\n", "")]
    [Arguments("---\ntags: [first, , '', last]\n---\n", "first|last")]
    [Arguments("---\ntags:\n  - first\n  - ''\n  - last\nother: true\n---\n", "first|last")]
    [Arguments("---\ntags:\n  - first\n\n  - ignored\n---\n", "first")]
    public async Task Read_EmptyAndNestedTags_UsesOnlyNonemptyTopLevelTags(string markdown, string expected) =>
        await Assert.That(Join(Read(markdown))).IsEqualTo(expected);

    /// <summary>Escaped quotes inside tags do not turn commas into separators, and trailing whitespace is allowed.</summary>
    /// <param name="list">Inline YAML value.</param>
    /// <param name="expected">Pipe-delimited tag text.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("['a'', b', last]", "a'', b|last")]
    [Arguments("[\"a\\\", b\", last]", "a\\\", b|last")]
    [Arguments("[first, ]", "first")]
    [Arguments("['unclosed, last]", "'unclosed|last")]
    public async Task Read_QuotedInlineSeparators_PreservesTagBoundaries(string list, string expected) =>
        await Assert.That(Join(Read($"---\ntags: {list}\n---\n"))).IsEqualTo(expected);

    /// <summary>Drives bytes through <c>TagsFrontmatterReader.Read</c>.</summary>
    /// <param name="markdown">Source text.</param>
    /// <returns>Parsed UTF-8 tag arrays.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[][] Read(string markdown) =>
        TagsFrontmatterReader.Read(Encoding.UTF8.GetBytes(markdown), out _);

    /// <summary>Joins <paramref name="tags"/> with <c>|</c> for a flat assertion target — decodes each UTF-8 tag for human-readable failure messages.</summary>
    /// <param name="tags">Source UTF-8 tag arrays.</param>
    /// <returns>Pipe-delimited string representation.</returns>
    private static string Join(byte[][] tags)
    {
        var decoded = new string[tags.Length];
        for (var i = 0; i < tags.Length; i++)
        {
            decoded[i] = Encoding.UTF8.GetString(tags[i]);
        }

        return string.Join('|', decoded);
    }
}
