// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tags.Tests;

/// <summary>End-to-end + lifecycle tests for <c>TagsPlugin</c> and the index writer.</summary>
public class TagsPluginTests
{
    /// <summary>Default output directory for generated tag pages.</summary>
    private const string TagDirectory = "tags";

    /// <summary>Quoted tags containing commas stay intact across YAML forms and generated route modes.</summary>
    /// <param name="cancellationToken">Cancellation for generated pages and discovery.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DiscoverAsync_GeneratedQuotedTags_ListsTheSamePagesInOrder(CancellationToken cancellationToken)
    {
        const int Samples = 64;
        const int MaxWordLength = 16;
        const int ExpectedPages = 3;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        await Gen.Select(labels, Gen.OneOf("'", "\""), Gen.Bool, Gen.Bool).SampleAsync(
            async (label, quote, inline, useDirectoryUrls) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var temp = new TagsTempDir();
                DirectoryPath input = new(temp.Root);
                var tag = $"{label}, ref";
                var firstTag = $"{quote}{tag}{quote}";
                var tags = inline ? $"[{firstTag}, featured]" : $"\n  - {firstTag}\n  - featured";
                await File.WriteAllTextAsync(input.File($"z-{label}.md"), $"---\ntags: {tags}\n---\n# Second β\n", cancellationToken);
                await File.WriteAllTextAsync(input.File($"a-{label}.md"), $"---\ntags:\n  - {firstTag}\n---\n# First É\n", cancellationToken);
                var sink = new SyntheticPageSink();
                await new TagsPlugin().DiscoverAsync(new(input, input, [], sink) { UseDirectoryUrls = useDirectoryUrls }, cancellationToken);

                var pages = sink.Snapshot();
                await Assert.That(pages.Length).IsEqualTo(ExpectedPages);
                var indexPage = Array.Find(pages, static page => page.RelativePath.Value == "tags/index.md");
                var listing = Array.Find(pages, page => page.RelativePath.Value == $"{TagDirectory}/{label}-ref.md");
                var current = useDirectoryUrls ? "/" : ".html";
                const string ListHeader = "[All tags](index.md)";
                var expected = $"# Tag: {tag}\n\n{ListHeader}\n\n- [First É](/a-{label}{current})\n- [Second β](/z-{label}{current})\n";
                await Assert.That(Encoding.UTF8.GetString(listing.MarkdownBytes)).IsEqualTo(expected);
                await Assert.That(Encoding.UTF8.GetString(indexPage.MarkdownBytes)).Contains($"- [{tag}]({label}-ref.md) (2)\n");
            },
            iter: Samples);
    }

    /// <summary>Plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() => await Assert.That(new TagsPlugin().Name.SequenceEqual("tags"u8)).IsTrue();

    /// <summary>Default options write to <c>tags/index.html</c>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultOptionsRoundtrip()
    {
        await Assert.That(TagsOptions.Default.OutputSubdirectory).IsEqualTo(TagDirectory);
        await Assert.That(TagsOptions.Default.IndexFileName).IsEqualTo("index.html");
    }

    /// <summary>Pages with no tags are silently skipped.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PageWithoutTagsSkipped()
    {
        using TagsTempDir temp = new();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "notag.md"), "no frontmatter");

        TagsPlugin plugin = new();
        await plugin.DiscoverAsync(new(temp.Root, "/out", [], new()), CancellationToken.None);

        await Assert.That(Directory.Exists(Path.Combine(temp.Root, TagDirectory))).IsFalse();
    }

    /// <summary>Tagged pages produce an index plus per-tag listings.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EndToEndEmitsIndexAndPerTagPages()
    {
        using TagsTempDir temp = new();
        await File.WriteAllTextAsync(
            Path.Combine(temp.Root, "first.md"),
            "---\ntags:\n  - alpha\n  - beta\n---\n# First\n\nbody");
        await File.WriteAllTextAsync(
            Path.Combine(temp.Root, "second.md"),
            "---\ntags:\n  - alpha\n---\n# Second\n\nbody");

        TagsPlugin plugin = new();
        SyntheticPageSink sink = new();
        await plugin.DiscoverAsync(new(temp.Root, "/out", [], sink), CancellationToken.None);

        // Source folder must remain untouched — no tags directory should ever be created on disk.
        await Assert.That(Directory.Exists(Path.Combine(temp.Root, TagDirectory))).IsFalse();

        var pages = sink.Snapshot();
        var indexPages = Array.FindAll(pages, static p => p.RelativePath.Value == "tags/index.md");
        await Assert.That(indexPages).HasSingleItem();
        var indexMd = Encoding.UTF8.GetString(indexPages[0].MarkdownBytes);
        await Assert.That(indexMd).Contains("alpha");
        await Assert.That(indexMd).Contains("beta");

        var alphaPages = Array.FindAll(pages, static p => p.RelativePath.Value == "tags/alpha.md");
        await Assert.That(alphaPages).HasSingleItem();
        var alphaMd = Encoding.UTF8.GetString(alphaPages[0].MarkdownBytes);
        await Assert.That(alphaMd).Contains("First");
        await Assert.That(alphaMd).Contains("Second");
    }

    /// <summary>Custom options write to a different subdirectory and index filename.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CustomOptionsHonored()
    {
        using TagsTempDir temp = new();
        await File.WriteAllTextAsync(Path.Combine(temp.Root, "p.md"), "---\ntags:\n  - foo\n---\n# Page\n\nbody");

        TagsOptions options = new("topics", "all.html");
        TagsPlugin plugin = new(options);
        SyntheticPageSink sink = new();
        await plugin.DiscoverAsync(new(temp.Root, "/out", [], sink), CancellationToken.None);

        // Pages register under the configured subdirectory; nothing lands on disk.
        await Assert.That(Directory.Exists(Path.Combine(temp.Root, "topics"))).IsFalse();
        var pages = sink.Snapshot();
        await Assert.That(Array.Exists(pages, static p => p.RelativePath.Value == "topics/all.html")).IsTrue();
        await Assert.That(Array.Exists(pages, static p => p.RelativePath.Value == "topics/foo.md")).IsTrue();
    }

    /// <summary>Ignores stale listings without losing sibling paths or their title fallbacks.</summary>
    /// <param name="cancellationToken">Token that cancels fixture I/O and discovery.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoverAsync_StaleOutputAndSiblingPrefix_OnlyIncludesSourcePages(CancellationToken cancellationToken)
    {
        using TagsTempDir temp = new();
        DirectoryPath root = new(temp.Root);
        var stale = (root / TagDirectory).Create();
        var sibling = (root / "tags-other").Create();
        const string Tagged = "---\ntags: [live]\n---\n";
        await File.WriteAllTextAsync(stale.File("stale.md"), $"{Tagged}# Ignore me", cancellationToken);
        await File.WriteAllTextAsync(sibling.File("intro.md"), $"{Tagged}\n#\nbody\n#  Heading ", cancellationToken);
        await File.WriteAllTextAsync(sibling.File("no-heading.md"), $"{Tagged}## Not a title\n", cancellationToken);

        TagsPlugin plugin = new();
        SyntheticPageSink sink = new();
        BuildDiscoverContext context = new(root, root, [], sink) { UseDirectoryUrls = true };
        await plugin.DiscoverAsync(context, cancellationToken);

        var pages = Array.FindAll(sink.Snapshot(), static page => page.RelativePath.Value == "tags/live.md");
        await Assert.That(plugin.DiscoverPriority.Band).IsEqualTo(PluginBand.Early);
        await Assert.That(pages).HasSingleItem();
        var listing = Encoding.UTF8.GetString(pages[0].MarkdownBytes);
        await Assert.That(listing).Contains("[Heading](/tags-other/intro/)");
        await Assert.That(listing).Contains("[tags-other/no-heading/](/tags-other/no-heading/)");
        await Assert.That(listing).DoesNotContain("Ignore me");
    }

    /// <summary>An empty or missing docs root does not write synthetic listings.</summary>
    /// <param name="hasPath">Whether the root is a missing path instead of an empty value.</param>
    /// <param name="cancellationToken">Token that cancels discovery.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiscoverAsync_InvalidRoot_DoesNotPublishPages(bool hasPath, CancellationToken cancellationToken)
    {
        using TagsTempDir temp = new();
        DirectoryPath root = hasPath ? Path.Combine(temp.Root, "missing") : default;
        TagsPlugin plugin = new();
        SyntheticPageSink sink = new();

        await plugin.DiscoverAsync(new(root, temp.Root, [], sink), cancellationToken);

        await Assert.That(sink.Snapshot()).IsEmpty();
    }

    /// <summary>RelativePathToUrlPath swaps <c>.md</c> for <c>.html</c> and normalizes separators.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RelativePathToUrlPathSwapsExtension() =>
        await Assert.That(Encoding.UTF8.GetString(Utf8MarkdownUrl.FromRelativePath("guide\\intro.md", false)))
            .IsEqualTo("guide/intro.html");

    /// <summary>RelativePathToUrlPath returns empty for empty input.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RelativePathToUrlPathEmpty() =>
        await Assert.That(Utf8MarkdownUrl.FromRelativePath(string.Empty, false).Length).IsEqualTo(0);

    /// <summary>RelativePathToUrlPath leaves non-md inputs alone.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RelativePathToUrlPathNonMd() =>
        await Assert.That(Encoding.UTF8.GetString(Utf8MarkdownUrl.FromRelativePath("assets/logo.png", false)))
            .IsEqualTo("assets/logo.png");

    /// <summary>UseTags() registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseTagsRegisters() => await Assert.That(new DocBuilder().UseTags()).IsTypeOf<DocBuilder>();

    /// <summary>UseTags(options) registers the plugin.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseTagsWithOptionsRegisters() =>
        await Assert.That(new DocBuilder().UseTags(TagsOptions.Default)).IsTypeOf<DocBuilder>();

    /// <summary>Disposable scratch directory.</summary>
    private sealed class TagsTempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TagsTempDir"/> class.</summary>
        public TagsTempDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-tags-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path to the scratch directory.</summary>
        public string Root { get; }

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
