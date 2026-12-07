// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace NuStreamDocs.Tags.Tests;

/// <summary>Behavior tests for <c>TagsFrontmatterReader</c>.</summary>
public class TagsFrontmatterReaderTests
{
    /// <summary>Predeclared tokens and their values after trimming and optional unquoting.</summary>
    private static readonly (string Token, string Value)[] TokenModel =
    [
        ("alpha", "alpha"),
        (" \"café, guide\" ", "café, guide"),
        ("'a'', b'", "a'', b"),
        ("\"x\\\", y\"", "x\\\", y"),
        ("\"\"", string.Empty),
        ("''", string.Empty),
        (" \t ", string.Empty),
        ("' padded '", " padded "),
    ];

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
    [Arguments("['a, b']", "a, b")]
    [Arguments("[first, ]", "first")]
    [Arguments("['unclosed, last]", "'unclosed|last")]
    public async Task Read_QuotedInlineSeparators_PreservesTagBoundaries(string list, string expected) =>
        await Assert.That(Join(Read($"---\ntags: {list}\n---\n"))).IsEqualTo(expected);

    /// <summary>Generated documents preserve nonempty token values, ownership and the body offset.</summary>
    [Test]
    public void GeneratedTagListsMatchTheirDeclarations()
    {
        const string Seed = "0000007mYRGG";
        const int Samples = 128;
        const int MaximumTags = 64;
        Gen.Select(Gen.Int[0, TokenModel.Length - 1].Array[0, MaximumTags], Gen.Bool, Gen.Bool).Sample(
            MatchTagList,
            seed: Seed,
            iter: Samples,
            threads: 1);
    }

    /// <summary>Large lists preserve values and order beyond the buffered prefix.</summary>
    /// <param name="block">Whether to emit a block list.</param>
    /// <param name="count">Number of tokens including empty entries.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false, 1800)]
    [Arguments(true, 1800)]
    [Arguments(false, 2600)]
    [Arguments(true, 2600)]
    public async Task OversizedTagListsMatchTheirDeclarations(bool block, int count)
    {
        var tokens = new int[count];
        for (var i = 0; i < tokens.Length; i++)
        {
            tokens[i] = i % TokenModel.Length;
        }

        await Assert.That(MatchTagList(tokens, block, false)).IsTrue();
    }

    /// <summary>Checks token value, order, ownership and body offset against independent fixture declarations.</summary>
    /// <param name="tokens">Token indexes from the model table.</param>
    /// <param name="block">Whether to emit a block list.</param>
    /// <param name="useCrlf">Whether to use Windows line endings.</param>
    /// <returns>Whether the decoded result matches the fixture.</returns>
    private static bool MatchTagList(int[] tokens, bool block, bool useCrlf)
    {
        var header = BuildGeneratedHeader(tokens, block, useCrlf, out var expected);
        var source = Encoding.UTF8.GetBytes($"{header}# Markdown body");
        var values = TagsFrontmatterReader.Read(source, out var bodyStart);
        if (values.Length != expected.Count || bodyStart != Encoding.UTF8.GetByteCount(header))
        {
            return false;
        }

        var secondRead = TagsFrontmatterReader.Read(source, out _);
        for (var i = 0; i < values.Length; i++)
        {
            if (Encoding.UTF8.GetString(values[i]) != expected[i] || ReferenceEquals(values[i], secondRead[i]))
            {
                return false;
            }
        }

        return source.AsSpan(bodyStart).SequenceEqual("# Markdown body"u8);
    }

    /// <summary>Builds the requested YAML form and records the expected tag values.</summary>
    /// <param name="tokens">Token indexes from the model table.</param>
    /// <param name="block">Whether to emit a block list.</param>
    /// <param name="useCrlf">Whether to use Windows line endings.</param>
    /// <param name="expected">Nonempty values declared by the model.</param>
    /// <returns>Frontmatter including both delimiters.</returns>
    private static string BuildGeneratedHeader(int[] tokens, bool block, bool useCrlf, out List<string> expected)
    {
        var newline = useCrlf ? "\r\n" : "\n";
        var frontmatter = new StringBuilder().Append("---").Append(newline).Append("tags:");
        _ = frontmatter.Append(block ? newline : " [");
        expected = [];
        foreach (var i in tokens)
        {
            var (token, value) = TokenModel[i];
            _ = frontmatter.Append(block ? "  - " : string.Empty).Append(token).Append(block ? newline : ",");
            if (value.Length > 0)
            {
                expected.Add(value);
            }
        }

        if (!block)
        {
            _ = frontmatter.Append(']').Append(newline);
        }

        return frontmatter.Append("---").Append(newline).ToString();
    }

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
