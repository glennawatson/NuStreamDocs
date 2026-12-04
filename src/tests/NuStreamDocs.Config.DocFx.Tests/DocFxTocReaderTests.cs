// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Nav;

namespace NuStreamDocs.Config.DocFx.Tests;

/// <summary>End-to-end tests for the docfx-style toc.yml reader.</summary>
public class DocFxTocReaderTests
{
    /// <summary>Toc File Name used by the test cases.</summary>
    private const string TocFileName = "toc.yml";

    /// <summary>Index File Name used by the test cases.</summary>
    private const string IndexFileName = "index.md";

    /// <summary>Directory used for nested guide files.</summary>
    private const string GuideDirectoryName = "guide";

    /// <summary>Expected Entry Count used by the test cases.</summary>
    private const int ExpectedEntryCount = 2;

    /// <summary>Empty docs root with no toc.yml returns an empty entry array.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoRootTocReturnsEmpty()
    {
        using var fixture = TempTocTree.Create();
        var entries = DocFxTocReader.ReadTree(fixture.Root);
        await Assert.That(entries).IsEmpty();
    }

    /// <summary>Flat toc.yml with bare leaf hrefs decodes into leaf entries.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FlatLeafEntriesDecode()
    {
        using var fixture = TempTocTree.Create();
        await File.WriteAllTextAsync(
            Path.Combine(fixture.Root, TocFileName),
            "- name: Home\n  href: index.md\n- name: Guide\n  href: guide.md\n");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, IndexFileName), "# Home");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "guide.md"), "# Guide");

        var entries = DocFxTocReader.ReadTree(fixture.Root);
        await Assert.That(entries.Length).IsEqualTo(ExpectedEntryCount);
        await Assert.That(Encoding.UTF8.GetString(entries[0].Title)).IsEqualTo("Home");
        await Assert.That(Encoding.UTF8.GetString(entries[0].Path)).IsEqualTo(IndexFileName);
        await Assert.That(Encoding.UTF8.GetString(entries[1].Title)).IsEqualTo("Guide");
        await Assert.That(Encoding.UTF8.GetString(entries[1].Path)).IsEqualTo("guide.md");
    }

    /// <summary>A directory ref with a sub-toc.yml folds the sub-toc's entries into the parent section.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SubTocFolds()
    {
        using var fixture = TempTocTree.Create();
        await File.WriteAllTextAsync(
            Path.Combine(fixture.Root, TocFileName),
            "- name: Docs\n  href: docs/toc.yml\n");
        _ = Directory.CreateDirectory(Path.Combine(fixture.Root, "docs"));
        await File.WriteAllTextAsync(
            Path.Combine(fixture.Root, "docs", TocFileName),
            "- name: Intro\n  href: ./notes/../intro.md\n");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "docs", "intro.md"), "# Intro");

        var entries = DocFxTocReader.ReadTree(fixture.Root);
        await Assert.That(entries.Length).IsEqualTo(1);

        var docs = entries[0];
        await Assert.That(Encoding.UTF8.GetString(docs.Title)).IsEqualTo("Docs");
        await Assert.That(docs.IsSection).IsTrue();
        await Assert.That(docs.Children.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(docs.Children[0].Title)).IsEqualTo("Intro");
        await Assert.That(Encoding.UTF8.GetString(docs.Children[0].Path)).IsEqualTo("docs/intro.md");
    }

    /// <summary>A directory href with a homepage attaches the landing page as the section's <see cref="NavEntry.Path"/>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DirectoryHrefWithHomepageAttachesLandingPage()
    {
        using var fixture = TempTocTree.Create();
        await File.WriteAllTextAsync(
            Path.Combine(fixture.Root, TocFileName),
            "- name: Guide\n  href: guide/\n  homepage: guide/index.md\n");
        _ = Directory.CreateDirectory(Path.Combine(fixture.Root, GuideDirectoryName));
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, GuideDirectoryName, IndexFileName), "# Guide");

        var entries = DocFxTocReader.ReadTree(fixture.Root);
        await Assert.That(entries.Length).IsEqualTo(1);

        var guide = entries[0];
        await Assert.That(Encoding.UTF8.GetString(guide.Title)).IsEqualTo("Guide");
        await Assert.That(Encoding.UTF8.GetString(guide.Path)).IsEqualTo("guide/index.md");
    }

    /// <summary>An external http href passes through verbatim.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExternalLinkPassesThrough()
    {
        using var fixture = TempTocTree.Create();
        await File.WriteAllTextAsync(
            Path.Combine(fixture.Root, TocFileName),
            "- name: GitHub\n  href: https://github.com/\n");

        var entries = DocFxTocReader.ReadTree(fixture.Root);
        await Assert.That(entries.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(entries[0].Title)).IsEqualTo("GitHub");
        await Assert.That(Encoding.UTF8.GetString(entries[0].Path)).IsEqualTo("https://github.com/");
    }

    /// <summary>Inline <c>items:</c> sub-list materializes a section without a sub-toc file.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InlineItemsListBuildsSection()
    {
        using var fixture = TempTocTree.Create();
        const string Yaml =
            "- name: Group\n  items:\n  - name: One\n    href: one.md\n  - name: Two\n    href: two.md\n";
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, TocFileName), Yaml);
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "one.md"), "# One");
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "two.md"), "# Two");

        var entries = DocFxTocReader.ReadTree(fixture.Root);
        await Assert.That(entries.Length).IsEqualTo(1);

        var group = entries[0];
        await Assert.That(group.IsSection).IsTrue();
        await Assert.That(group.Children.Length).IsEqualTo(ExpectedEntryCount);
        await Assert.That(Encoding.UTF8.GetString(group.Children[0].Path)).IsEqualTo("one.md");
        await Assert.That(Encoding.UTF8.GetString(group.Children[1].Path)).IsEqualTo("two.md");
    }

    /// <summary>Skips comments and recognizes the last values without retaining ignored links or sequence markers.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReadTree_RepeatedKeysAndQuotedValues_UsesLastValue(CancellationToken cancellationToken)
    {
        using var fixture = TempTocTree.Create();
        const string Toc = "\t# comment\r\n\t\r\n- name: First\n  name: 'Current' # chosen\n  ignored: value\n"
            + "  href: wrong.md\n  href: \"a\"\n-\n- href: http://example.test/\n- name: 'Unmatched\"\n  href:";
        const int Count = 4;
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, TocFileName), Toc, cancellationToken);

        var entries = DocFxTocReader.ReadTree(fixture.Root);

        await Assert.That(entries).Count().IsEqualTo(Count);
        await Assert.That(Encoding.UTF8.GetString(entries[0].Title)).IsEqualTo("Current");
        await Assert.That(Encoding.UTF8.GetString(entries[0].Path)).IsEqualTo("a");
        await Assert.That(entries[1].Title).IsEmpty();
        await Assert.That(entries[1].Path).IsEmpty();
        await Assert.That(entries[2].Title).IsEmpty();
        await Assert.That(Encoding.UTF8.GetString(entries[2].Path)).IsEqualTo("http://example.test/");
        await Assert.That(Encoding.UTF8.GetString(entries[3].Title)).IsEqualTo("'Unmatched\"");
        await Assert.That(entries[3].Path).IsEmpty();
    }

    /// <summary>Returns empty navigation when the root starts with a non-sequence key.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReadTree_NonSequenceRoot_ReturnsEmpty(CancellationToken cancellationToken)
    {
        using var fixture = TempTocTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, TocFileName), "-not-a-sequence\n- name: Section", cancellationToken);

        await Assert.That(DocFxTocReader.ReadTree(fixture.Root)).IsEmpty();
    }

    /// <summary>Preserves item order when the section grows beyond its initial space.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReadTree_LargeSequence_PreservesFirstAndLastItems(CancellationToken cancellationToken)
    {
        using var fixture = TempTocTree.Create();
        const int ItemCount = 24;
        var toc = new StringBuilder();
        for (var i = 0; i < ItemCount; i++)
        {
            _ = toc.AppendLine($"- name: Item {i}");
        }

        await File.WriteAllTextAsync(Path.Combine(fixture.Root, TocFileName), toc.ToString(), cancellationToken);

        var entries = DocFxTocReader.ReadTree(fixture.Root);

        await Assert.That(entries).Count().IsEqualTo(ItemCount);
        await Assert.That(Encoding.UTF8.GetString(entries[0].Title)).IsEqualTo("Item 0");
        await Assert.That(Encoding.UTF8.GetString(entries[^1].Title)).IsEqualTo("Item 23");
    }

    /// <summary>Distinguishes successful and missing includes from directories with no landing page.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReadTree_AlternateTocAndMissingLinks_PreservesSectionsAndEmptyPaths(CancellationToken cancellationToken)
    {
        using var fixture = TempTocTree.Create();
        const string Toc = "- name: Alternate\n  href: guide/OTHER.YAML\n- name: Missing\n  href: missing.yml\n- name: Directory\n  href: guide/\n- name: Missing directory\n  href: missing\\\n";
        const int Count = 4;
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, TocFileName), Toc, cancellationToken);
        _ = Directory.CreateDirectory(Path.Combine(fixture.Root, GuideDirectoryName));
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, GuideDirectoryName, "OTHER.YAML"), "- name: Included\n  href: included.md", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, GuideDirectoryName, TocFileName), "- name: Index\n  href: index.md", cancellationToken);

        var entries = DocFxTocReader.ReadTree(fixture.Root);

        await Assert.That(entries).Count().IsEqualTo(Count);
        await Assert.That(entries[0].Path).IsEmpty();
        await Assert.That(Encoding.UTF8.GetString(entries[0].Children[0].Path)).IsEqualTo("guide/included.md");
        await Assert.That(entries[1].Path).IsEmpty();
        await Assert.That(entries[1].Children).IsEmpty();
        await Assert.That(entries[2].Path).IsEmpty();
        await Assert.That(Encoding.UTF8.GetString(entries[2].Children[0].Path)).IsEqualTo("guide/index.md");
        await Assert.That(entries[3].Children).IsEmpty();
    }
}
