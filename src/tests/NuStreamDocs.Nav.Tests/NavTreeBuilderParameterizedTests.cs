// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using NuStreamDocs.Common;
using NuStreamDocs.Yaml;

namespace NuStreamDocs.Nav.Tests;

/// <summary>Parameterized inputs for NavTreeBuilder covering every combination of sort, prune, indexes, and hide-empty toggles.</summary>
public class NavTreeBuilderParameterizedTests
{
    /// <summary>The GuideIndexPath fixture value.</summary>
    private const string GuideIndexPath = "guide/index.md";

    /// <summary>The PageMarkdown fixture value.</summary>
    private const string PageMarkdown = "# Page\n";

    /// <summary>Page whose navigation title is under test.</summary>
    private const string LeafPage = "page.md";

    /// <summary>Text length that spans more than the heading probe reads.</summary>
    private const int LongTextLength = 8192;

    /// <summary>Each <see cref="NavSortBy"/> mode produces a tree with the expected page count.</summary>
    /// <param name="sort">Sort mode.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(NavSortBy.FileName)]
    [Arguments(NavSortBy.Title)]
    [Arguments(NavSortBy.None)]
    [Arguments((NavSortBy)int.MaxValue)]
    public async Task SortModes(NavSortBy sort)
    {
        const int ExpectedCount = 2;
        using ScratchTree temp = new();
        await temp.WriteAsync("a.md", "# A\n");
        await temp.WriteAsync("b.md", "# B\n");
        var options = NavOptions.Default with { SortBy = sort };
        var root = NavTreeBuilder.Build(temp.Root, options);
        await Assert.That(root.Children.Length).IsEqualTo(ExpectedCount);
    }

    /// <summary>Indexes toggle controls whether index.md becomes a section index.</summary>
    /// <param name="indexes">Whether to detect index pages.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task IndexesToggle(bool indexes)
    {
        using ScratchTree temp = new();
        await temp.WriteAsync(GuideIndexPath, "# Guide\n");
        await temp.WriteAsync("guide/intro.md", "# Intro\n");
        var options = NavOptions.Default with { Indexes = indexes };
        var root = NavTreeBuilder.Build(temp.Root, options);
        await Assert.That(root.Children.Length).IsGreaterThan(0);
    }

    /// <summary>HideEmptySections toggle accepts both values without error.</summary>
    /// <param name="hide">Whether to hide empty sections.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task HideEmptySectionsToggle(bool hide)
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("a.md", "# A\n");
        _ = Directory.CreateDirectory(Path.Combine(temp.Root, "empty"));
        var options = NavOptions.Default with { HideEmptySections = hide };
        var root = NavTreeBuilder.Build(temp.Root, options);
        await Assert.That(root).IsNotNull();
    }

    /// <summary>Include/exclude patterns filter the input set.</summary>
    /// <param name="patterns">Glob patterns.</param>
    /// <param name="expectedChildren">Expected top-level child count.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(new[] { "*.md" }, 2)]
    [Arguments(new[] { "a.md" }, 1)]
    [Arguments(new string[0], 2)]
    public async Task IncludePatterns(string[] patterns, int expectedChildren)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        using ScratchTree temp = new();
        await temp.WriteAsync("a.md", "# A\n");
        await temp.WriteAsync("b.md", "# B\n");
        var includeGlobs = new GlobPattern[patterns.Length];
        for (var i = 0; i < patterns.Length; i++)
        {
            includeGlobs[i] = patterns[i];
        }

        var options = NavOptions.Default with { Includes = includeGlobs };
        var root = NavTreeBuilder.Build(temp.Root, options);
        await Assert.That(root.Children.Length).IsEqualTo(expectedChildren);
    }

    /// <summary>Auto-discovered pages use the front-matter title instead of the file stem.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FrontmatterTitleWinsForAutoDiscovery()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("license.md", "---\ntitle: Licenses & Credits\n---\n# License\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default);
        await Assert.That(Encoding.UTF8.GetString(root.Children[0].Title)).IsEqualTo("Licenses & Credits");
    }

    /// <summary>Auto-discovered pages fall back to the first H1 before the file stem.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task H1TitleWinsWhenFrontmatterTitleMissing()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("getting-started.md", "# Getting Started with ReactiveUI\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default);
        await Assert.That(Encoding.UTF8.GetString(root.Children[0].Title)).IsEqualTo("Getting Started with ReactiveUI");
    }

    /// <summary>The larger heading prefix does not extend the configured YAML peek.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LateYamlKeysDoNotHideOrRenamePage()
    {
        using ScratchTree temp = new();
        var padding = new string('x', YamlByteScanner.FilePrefixLength);
        await temp.WriteAsync(LeafPage, $"---\npad: {padding}\nnot_in_nav: true\ntitle: Wrong title\nOrder: 1\n---\n# Visible heading\n");
        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default);
        await Assert.That(root.Children.Length).IsEqualTo(1);
        var leaf = root.Children[0];
        await Assert.That(Encoding.UTF8.GetString(leaf.Title)).IsEqualTo("Visible heading");
        await Assert.That(leaf.Order).IsEqualTo(int.MaxValue);
    }

    /// <summary>Uses a complete ATX or Setext heading before a long page body.</summary>
    /// <param name="intro">Markdown before the long body.</param>
    /// <param name="expected">Expected title text.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("# Early title\r\n", "Early title")]
    [Arguments("---\nother: value\n---\nSetext title\n===\n", "Setext title")]
    public async Task CompleteEarlyHeadingWins(string intro, string expected)
    {
        using ScratchTree temp = new();
        await temp.WriteAsync(LeafPage, intro + new string('x', LongTextLength));

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default);
        await Assert.That(Encoding.UTF8.GetString(root.Children[0].Title)).IsEqualTo(expected);
    }

    /// <summary>Does not treat the cutoff in a long first heading as end of line.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HeadingAcrossReadBoundaryIsNotTruncated()
    {
        using ScratchTree temp = new();
        var heading = new string('z', LongTextLength);
        await temp.WriteAsync(LeafPage, $"# {heading} ###");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default);
        await Assert.That(Encoding.UTF8.GetString(root.Children[0].Title)).IsEqualTo(heading);
    }

    /// <summary>A leading probe can re-read the current file when its observed length is stale.</summary>
    /// <param name="wasOversized">Whether the preceding length was too large for an array.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task StaleLengthCanStillResolveCurrentHeading(bool wasOversized)
    {
        using ScratchTree temp = new();
        await temp.WriteAsync(LeafPage, "# Fresh title");
        FilePath file = Path.Combine(temp.Root, LeafPage);
        using var handle = File.OpenHandle(file);
        var observedLength = wasOversized ? (long)Array.MaxLength + 1 : 0;
        var title = NavTreeBuilder.ReadOpenLeafHeading(file, handle, observedLength, "# Fresh title"u8);
        await Assert.That(Encoding.UTF8.GetString(title)).IsEqualTo("Fresh title");
    }

    /// <summary>Waits for the front-matter close before considering heading syntax.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task HeadingInLongFrontmatterIsIgnored()
    {
        using ScratchTree temp = new();
        var value = new string('x', LongTextLength);
        await temp.WriteAsync(LeafPage, $"---\n# YAML comment\nother: {value}\n---\n# Body title\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default);
        await Assert.That(Encoding.UTF8.GetString(root.Children[0].Title)).IsEqualTo("Body title");
    }

    /// <summary>Cannot read beyond the available bytes when a file has been shortened.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ShortenedHeadingFileCannotReturnAPartialResult()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync(LeafPage, PageMarkdown);
        using var handle = File.OpenHandle(Path.Combine(temp.Root, LeafPage));

        await Assert.That(() => NavTreeBuilder.ReadFullHeading(handle, [], PageMarkdown.Length + 1))
            .Throws<EndOfStreamException>();
    }

    /// <summary>Section titles humanize the directory token when no override is present.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SectionTitlesHumanizeDirectoryNames()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("getting-started/index.md", "# Getting Started with ReactiveUI\n");
        await temp.WriteAsync("getting-started/install.md", "# Install\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default);
        await Assert.That(Encoding.UTF8.GetString(root.Children[0].Title)).IsEqualTo("Getting Started");
    }

    /// <summary>Directory-URL mode stores section and page hrefs in served form.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DirectoryUrlsFlowIntoBuiltNodes()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync(GuideIndexPath, "# Guide\n");
        await temp.WriteAsync("guide/intro.md", "# Intro\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default, true);
        await Assert.That(Encoding.UTF8.GetString(root.Children[0].IndexUrlBytes)).IsEqualTo("guide/");
        await Assert.That(Encoding.UTF8.GetString(root.Children[0].Children[0].RelativeUrlBytes))
            .IsEqualTo("guide/intro/");
    }

    /// <summary>
    /// Section titles prefer the section's own <c>index.md</c> frontmatter <c>title:</c> when
    /// present so authored names beat the humanized directory fallback. Without this, deep API
    /// trees show "Akavache.Settings" (directory name) instead of the readable title set by the
    /// page author.
    /// </summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SectionTitlePrefersIndexFrontmatter()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync(
            "Akavache.Settings/index.md",
            "---\ntitle: Akavache Settings\n---\n# overview\n");
        await temp.WriteAsync("Akavache.Settings/page.md", PageMarkdown);

        var options = NavOptions.Default with { Indexes = true };
        var root = NavTreeBuilder.Build(temp.Root, options);

        var sectionTitle = Encoding.UTF8.GetString(root.Children[0].Title);
        await Assert.That(sectionTitle).IsEqualTo("Akavache Settings");
    }

    /// <summary>Section title falls back to the humanized directory name when the index page has no frontmatter <c>title</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SectionTitleFallsBackToDirectoryName()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("getting-started/index.md", "# Welcome\n");
        await temp.WriteAsync("getting-started/page.md", PageMarkdown);

        var options = NavOptions.Default with { Indexes = true };
        var root = NavTreeBuilder.Build(temp.Root, options);

        var sectionTitle = Encoding.UTF8.GetString(root.Children[0].Title);
        await Assert.That(sectionTitle).IsEqualTo("Getting Started");
    }

    /// <summary>The <c>.pages</c> override <c>title:</c> wins over both the index frontmatter title and the directory name.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PagesOverrideTitleWinsOverIndexFrontmatter()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync(
            GuideIndexPath,
            "---\ntitle: Authored Title\n---\n# Welcome\n");
        await temp.WriteAsync("guide/page.md", PageMarkdown);
        await temp.WriteAsync("guide/.pages", "title: Override Title\n");

        var options = NavOptions.Default with { Indexes = true };
        var root = NavTreeBuilder.Build(temp.Root, options);

        var sectionTitle = Encoding.UTF8.GetString(root.Children[0].Title);
        await Assert.That(sectionTitle).IsEqualTo("Override Title");
    }

    /// <summary>Pages with explicit <c>Order:</c> sort by that integer first; alpha breaks ties + handles unordered pages.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExplicitOrderSortsBeforeAlpha()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("alpha-late.md", "---\nOrder: 5\n---\n# Late\n");
        await temp.WriteAsync("bravo-early.md", "---\nOrder: 1\n---\n# Early\n");
        await temp.WriteAsync("charlie-no-order.md", "# Charlie\n");
        await temp.WriteAsync("delta-no-order.md", "# Delta\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default);

        var pathOrder = string.Join(",", GetChildNames(root.Children, false));
        await Assert.That(pathOrder).IsEqualTo("bravo-early,alpha-late,charlie-no-order,delta-no-order");
    }

    /// <summary>Sections inherit <c>Order:</c> from their <c>index.md</c> frontmatter.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SectionOrderHonoursIndexFrontmatter()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("alpha/index.md", "---\nOrder: 5\n---\n# Alpha\n");
        await temp.WriteAsync("alpha/p.md", "# P\n");
        await temp.WriteAsync("bravo/index.md", "---\nOrder: 1\n---\n# Bravo\n");
        await temp.WriteAsync("bravo/p.md", "# P\n");
        await temp.WriteAsync("charlie/index.md", "# Charlie\n");
        await temp.WriteAsync("charlie/p.md", "# P\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default with { Indexes = true });

        var sectionOrder = string.Join(",", GetChildNames(root.Children, true));
        await Assert.That(sectionOrder).IsEqualTo("bravo,alpha,charlie");
    }

    /// <summary>Explicit <c>Order:</c> sorts pages and sections together when any child has one — an Order: 1 section comes before an Order: 6 leaf page.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExplicitOrderInterleavesPagesAndSections()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("Slack.md", "---\nOrder: 4\n---\n# Slack\n");
        await temp.WriteAsync("Book.md", "---\nOrder: 6\n---\n# Book\n");
        await temp.WriteAsync("license.md", "# License\n");
        await temp.WriteAsync("docs/index.md", "---\nOrder: 1\n---\n# Docs\n");
        await temp.WriteAsync("docs/page.md", "# P\n");
        await temp.WriteAsync("api/index.md", "---\nOrder: 2\n---\n# API\n");
        await temp.WriteAsync("api/page.md", "# P\n");
        await temp.WriteAsync("contribute/index.md", "---\nOrder: 3\n---\n# C\n");
        await temp.WriteAsync("contribute/page.md", "# P\n");
        await temp.WriteAsync("vs/index.md", "---\nOrder: 5\n---\n# V\n");
        await temp.WriteAsync("vs/page.md", "# P\n");
        await temp.WriteAsync("Announcements/post.md", "# Post\n");
        await temp.WriteAsync("articles/post.md", "# Post\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default with { Indexes = true });

        var ordered = string.Join(",", GetChildNames(root.Children, false));
        await Assert.That(ordered).IsEqualTo("docs,api,contribute,Slack,vs,Book,Announcements,articles,license");
    }

    /// <summary>Without any explicit <c>Order:</c>, the historical pages-first-sections-last layout is preserved (no behaviour change for unannotated trees).</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UnannotatedTreesKeepPagesFirstThenSections()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("alpha.md", "# A\n");
        await temp.WriteAsync("zulu.md", "# Z\n");
        await temp.WriteAsync(GuideIndexPath, "# G\n");
        await temp.WriteAsync("guide/p.md", "# P\n");
        await temp.WriteAsync("api/index.md", "# A\n");
        await temp.WriteAsync("api/p.md", "# P\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default with { Indexes = true });

        var ordered = string.Join(",", GetChildNames(root.Children, false));

        // Pages alpha-sorted first, then sections alpha-sorted — the existing default.
        await Assert.That(ordered).IsEqualTo("alpha,zulu,api,guide");
    }

    /// <summary>Same explicit <c>Order:</c> on multiple pages falls back to alpha.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DuplicateOrderTieBreaksAlphabetically()
    {
        using ScratchTree temp = new();
        await temp.WriteAsync("zulu.md", "---\nOrder: 1\n---\n# Z\n");
        await temp.WriteAsync("alpha.md", "---\nOrder: 1\n---\n# A\n");
        await temp.WriteAsync("mike.md", "---\nOrder: 1\n---\n# M\n");

        var root = NavTreeBuilder.Build(temp.Root, NavOptions.Default);

        var pathOrder = string.Join(",", GetChildNames(root.Children, false));
        await Assert.That(pathOrder).IsEqualTo("alpha,mike,zulu");
    }

    /// <summary>Gets page stems and section names in navigation order.</summary>
    /// <param name="children">Navigation children.</param>
    /// <param name="sectionsOnly">Whether to omit leaf pages.</param>
    /// <returns>The selected names in their original order.</returns>
    private static string[] GetChildNames(NavNode[] children, bool sectionsOnly)
    {
        var names = new string[children.Length];
        var count = 0;
        for (var i = 0; i < children.Length; i++)
        {
            var child = children[i];
            if (sectionsOnly && !child.IsSection)
            {
                continue;
            }

            names[count] = child.IsSection
                ? Path.GetFileName(child.RelativePath.Value)
                : Path.GetFileNameWithoutExtension(child.RelativePath.Value);
            count++;
        }

        return names[..count];
    }

    /// <summary>Disposable scratch tree.</summary>
    private sealed class ScratchTree : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="ScratchTree"/> class.</summary>
        public ScratchTree()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-nav-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path of the scratch root.</summary>
        public string Root { get; }

        /// <summary>Writes <paramref name="content"/> to <paramref name="relativePath"/> under <see cref="Root"/>.</summary>
        /// <param name="relativePath">Path relative to the scratch root.</param>
        /// <param name="content">UTF-8 file contents.</param>
        /// <returns>Async I/O task.</returns>
        public Task WriteAsync(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return File.WriteAllTextAsync(path, content);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // already gone
            }
        }
    }
}
