// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Nav;

namespace NuStreamDocs.Config.DocFx.Tests;

/// <summary>Checks local DocFX navigation against models for leaf entries, quoted labels and includes.</summary>
public class DocFxTocModelFuzzTests
{
    /// <summary>Reproducible seed.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Examples per offline model.</summary>
    private const int Samples = 64;

    /// <summary>Maximum length of generated URL and title identifiers.</summary>
    private const int MaximumWordLength = 16;

    /// <summary>Largest generated sequence.</summary>
    private const int MaximumEntries = 24;

    /// <summary>Gets text that cannot change the shape of the generated YAML.</summary>
    private static Gen<string> Words => Gen.String[Gen.Char.AlphaNumeric, 1, MaximumWordLength];

    /// <summary>Leaf pages and external URLs preserve input order and UTF-8 titles.</summary>
    /// <param name="cancellationToken">Cancellation for fixture writes.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task FlatEntriesMatchTheGeneratedSequence(CancellationToken cancellationToken) =>
        Gen.Select(Words.Array[0, MaximumEntries], Gen.Bool).SampleAsync(
            (words, useCrLf) => VerifyFlatEntriesAsync(words, useCrLf, cancellationToken),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>File and directory includes resolve relative leaves, and inline sections keep their children.</summary>
    /// <param name="cancellationToken">Cancellation for fixture writes.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task NestedEntriesResolveAgainstTheirOwnFiles(CancellationToken cancellationToken) =>
        Gen.Select(Words, Gen.Bool).SampleAsync(
            (word, directoryHref) => VerifyNestedEntriesAsync(word, directoryHref, cancellationToken),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Quoted hashes and URL fragments are content, not YAML line comments.</summary>
    /// <param name="cancellationToken">Cancellation for fixture writes.</param>
    /// <returns>The property test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task QuotedLabelsAndHrefFragmentsAreKept(CancellationToken cancellationToken) =>
        Gen.Select(Words, Gen.Bool, Gen.Bool).SampleAsync(
            async (word, singleQuoted, absolute) =>
            {
                using var tree = TempTocTree.Create();
                var label = $"Café # {word}";
                var href = absolute ? $"https://example.test/docs#{word}" : $"guide.md#{word}";
                var quote = singleQuoted ? '\'' : '"';
                var root = Path.Combine(tree.Root, DocFxTocReader.TocFileName);
                await File.WriteAllTextAsync(root, $"- name: {quote}{label}{quote} # comment\n  href: {href} # entry", cancellationToken);
                var entries = DocFxTocReader.ReadTree(tree.Root);
                await Assert.That(entries.Length).IsEqualTo(1);
                await Assert.That(Encoding.UTF8.GetString(entries[0].Title)).IsEqualTo(label);
                await Assert.That(Encoding.UTF8.GetString(entries[0].Path)).IsEqualTo(href);
            },
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Hash recognition accounts for quoted delimiters and the separator before a comment.</summary>
    /// <param name="source">The title scalar after the key separator.</param>
    /// <param name="expected">The title copied to the nav model.</param>
    /// <param name="cancellationToken">Cancellation for the temporary file write.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("'Café''s # guide' # outside", "Café''s # guide")]
    [Arguments("\"Café\\\"s # guide\" # outside", """Café\"s # guide""")]
    [Arguments("\"Café # guide\"  ", "Café # guide")]
    [Arguments("'Unclosed # label", "'Unclosed # label")]
    [Arguments("'Café # guide'#retained", "'Café # guide'#retained")]
    [Arguments("'Café # guide' divider # retained", "'Café # guide' divider # retained")]
    [Arguments("# no title", "")]
    [Arguments("Café#guide", "Café#guide")]
    public async Task RespectsScalarCommentBoundaries(string source, string expected, CancellationToken cancellationToken)
    {
        using var tree = TempTocTree.Create();
        await File.WriteAllTextAsync(Path.Combine(tree.Root, DocFxTocReader.TocFileName), $"- name:{source}\n  href: index.md", cancellationToken);

        var entries = DocFxTocReader.ReadTree(tree.Root);
        await Assert.That(Encoding.UTF8.GetString(entries[0].Title)).IsEqualTo(expected);
    }

    /// <summary>A deep relative back-edge is skipped without blocking a second, independent include of the same file.</summary>
    /// <param name="backToRoot">Whether the final reference returns to the root instead of another ancestor.</param>
    /// <param name="cancellationToken">Cancellation for the temporary writes.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task DeepBackEdgeRetainsIndependentIncludes(bool backToRoot, CancellationToken cancellationToken)
    {
        const int depth = 20;
        const int independentIncludes = 2;
        const string child = "next";
        using var tree = TempTocTree.Create();
        var directory = tree.Root;
        for (var i = 0; i < depth; i++)
        {
            var contents = i is 0 ? "- name: First\n  href: next/toc.yml\n- name: Second\n  href: next/toc.yml" : "- name: Child\n  href: next/toc.yml";
            await File.WriteAllTextAsync(
                Path.Combine(directory, DocFxTocReader.TocFileName),
                contents,
                cancellationToken);
            directory = Path.Combine(directory, child);
            _ = Directory.CreateDirectory(directory);
        }

        var ancestor = backToRoot ? tree.Root : Path.Combine(tree.Root, child);
        var returnPath = Path.GetRelativePath(directory, ancestor).Replace('\\', '/');
        await File.WriteAllTextAsync(
            Path.Combine(directory, DocFxTocReader.TocFileName),
            $"- name: Back-edge\n  href: {returnPath}/",
            cancellationToken);

        var entries = DocFxTocReader.ReadTree(tree.Root);
        await Assert.That(entries.Length).IsEqualTo(independentIncludes);
        await Assert.That(DepthOfChain(entries[0])).IsEqualTo(depth);
        await Assert.That(DepthOfChain(entries[1])).IsEqualTo(depth);
    }

    /// <summary>Canonical include names follow the selected filesystem case convention.</summary>
    /// <param name="ignoreCase">Whether the path comparison ignores case.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ActivePathSpellingRespectsTheFilesystemConvention(bool ignoreCase) =>
        await Assert.That(TocIncludeStack.PathsMatch("docs/toc.yml", "docs/TOC.yml", ignoreCase)).IsEqualTo(ignoreCase);

    /// <summary>Counts single-child levels down to the skipped back-edge.</summary>
    /// <param name="entry">First section.</param>
    /// <returns>Number of levels, or -1 for a branch with more than one child.</returns>
    private static int DepthOfChain(NavEntry entry)
    {
        var levels = 0;
        while (entry.Children is [var child])
        {
            levels++;
            entry = child;
        }

        return entry.Children is [] ? levels : -1;
    }

    /// <summary>Checks flat local and external links against the generated sequence.</summary>
    /// <param name="words">Entry title suffixes.</param>
    /// <param name="useCrLf">Whether to write CRLF line endings.</param>
    /// <param name="cancellationToken">Cancellation for file writes.</param>
    /// <returns>The asynchronous test.</returns>
    private static async Task VerifyFlatEntriesAsync(string[] words, bool useCrLf, CancellationToken cancellationToken)
    {
        using var tree = TempTocTree.Create();
        var contents = new StringBuilder("# Generated TOC\n");
        for (var i = 0; i < words.Length; i++)
        {
            _ = contents.Append($"- name: \"Café {words[i]}\"\n  href: {ReadPath(i, words[i])}\n");
        }

        var yaml = contents.ToString();
        await File.WriteAllTextAsync(
            Path.Combine(tree.Root, DocFxTocReader.TocFileName),
            useCrLf ? yaml.Replace("\n", "\r\n", StringComparison.Ordinal) : yaml,
            cancellationToken);
        var actual = NavOptions.Default.FromDocFxTocs(tree.Root).CuratedEntries;
        await Assert.That(actual.Length).IsEqualTo(words.Length);
        for (var i = 0; i < words.Length; i++)
        {
            await Assert.That(Encoding.UTF8.GetString(actual[i].Title)).IsEqualTo($"Café {words[i]}");
            await Assert.That(Encoding.UTF8.GetString(actual[i].Path)).IsEqualTo(ReadPath(i, words[i]));
            await Assert.That(actual[i].Children).IsEmpty();
        }
    }

    /// <summary>Checks a generated section, child file and independent inline list.</summary>
    /// <param name="word">Filename and title suffix.</param>
    /// <param name="directoryHref">Whether the nested toc is reached through a directory reference.</param>
    /// <param name="cancellationToken">Cancellation for file writes.</param>
    /// <returns>The asynchronous test.</returns>
    private static async Task VerifyNestedEntriesAsync(string word, bool directoryHref, CancellationToken cancellationToken)
    {
        const string sectionDirectory = "guide";
        const int rootEntryCount = 2;
        using var tree = TempTocTree.Create();
        var childDirectory = Path.Combine(tree.Root, sectionDirectory);
        _ = Directory.CreateDirectory(childDirectory);
        var childFile = directoryHref ? DocFxTocReader.TocFileName : "parts.yaml";
        await File.WriteAllTextAsync(Path.Combine(childDirectory, childFile), $"- name: Child\n  href: {word}.md", cancellationToken);
        var href = directoryHref ? "guide/\n  homepage: guide/index.md" : $"guide/{childFile}";
        var root = $"- name: Guide\n  href: {href}\n- name: Outline\n  items:\n    - name: Inline\n      href: inline/{word}.md";
        await File.WriteAllTextAsync(Path.Combine(tree.Root, DocFxTocReader.TocFileName), root, cancellationToken);

        var actual = DocFxTocReader.ReadTree(tree.Root);
        await Assert.That(actual.Length).IsEqualTo(rootEntryCount);
        await Assert.That(Encoding.UTF8.GetString(actual[0].Path)).IsEqualTo(directoryHref ? "guide/index.md" : string.Empty);
        await Assert.That(actual[0].Children.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(actual[0].Children[0].Path)).IsEqualTo($"guide/{word}.md");
        await Assert.That(actual[1].Children.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(actual[1].Children[0].Path)).IsEqualTo($"inline/{word}.md");
    }

    /// <summary>Chooses a relative file or an external URL using the item index.</summary>
    /// <param name="index">Index in the generated sequence.</param>
    /// <param name="word">Filename suffix.</param>
    /// <returns>Expected path or URL.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string ReadPath(int index, string word) =>
        (index & 1) is 0 ? $"pages/{word}.md" : $"https://example.test/{word}";
}
