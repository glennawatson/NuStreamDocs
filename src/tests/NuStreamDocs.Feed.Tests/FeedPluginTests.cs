// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using System.Xml.Linq;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Feed.Tests;

/// <summary>Tests for FeedPlugin's lifecycle hooks and FinalizeAsync conditionals.</summary>
public class FeedPluginTests
{
    /// <summary>The RssFile fixture value.</summary>
    private const string RssFile = "feed.xml";

    /// <summary>Filename of the Atom document.</summary>
    private const string AtomFile = "atom.xml";

    /// <summary>Source and output directory for the generated posts.</summary>
    private const string PostsDirectory = "blog";

    /// <summary>Element name shared by feed and entry titles.</summary>
    private const string TitleElement = "title";

    /// <summary>ISO date format used in dated Markdown file names.</summary>
    private const string PostDateFormat = "yyyy-MM-dd";

    /// <summary>Gets the SiteUrl fixture value.</summary>
    private static ReadOnlySpan<byte> SiteUrlBytes => "https://x.test/"u8;

    /// <summary>RSS and Atom take the newest posts up to the cap and link to their actual route shape.</summary>
    /// <param name="cancellationToken">Cancellation for generated posts, builds, and document reads.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task Finalize_GeneratedPosts_WritesOrderedEntriesWithServedUrls(CancellationToken cancellationToken)
    {
        const int Samples = 64;
        const int MaxLabelLength = 12;
        const int AvailablePosts = 4;
        const int PublicationYear = 2026;
        const int PublicationMonth = 4;
        var labels = Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength];
        await Gen.Select(labels, Gen.Int[0, AvailablePosts], Gen.Bool).SampleAsync(
            async (label, cap, directoryUrls) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var temp = new TempDir();
                var posts = Directory.CreateDirectory(Path.Combine(temp.Root, PostsDirectory)).FullName;
                for (var day = 1; day <= AvailablePosts; day++)
                {
                    var date = new DateOnly(PublicationYear, PublicationMonth, day).ToString(PostDateFormat, CultureInfo.InvariantCulture);
                    var path = Path.Combine(posts, $"{date}-{label}-é&notes.md");
                    var text = $"---\ntitle: Release {label} & <Tools>\nauthor: Équipe & Docs\ntags: releases, {label}\n---\nNotes for {date}.\n";
                    await File.WriteAllTextAsync(path, text, cancellationToken);
                }

                var clock = new FakeTimeProvider(new(PublicationYear, 5, 1, 0, 0, 0, TimeSpan.Zero));
                var opts = new FeedOptions([.. SiteUrlBytes], [.. "News & releases"u8], [.. "Updates"u8], PostsDirectory) { MaxItems = cap };
                var plugin = new FeedPlugin(opts, clock);
                await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()) { UseDirectoryUrls = directoryUrls }, cancellationToken);
                await plugin.FinalizeAsync(new(temp.Root, []), cancellationToken);
                var rss = XDocument.Parse(await File.ReadAllTextAsync(Path.Combine(posts, RssFile), cancellationToken));
                var atom = XDocument.Parse(await File.ReadAllTextAsync(Path.Combine(posts, AtomFile), cancellationToken));
                XNamespace atomNamespace = "http://www.w3.org/2005/Atom";
                var channel = rss.Root!.Element("channel")!;
                var feed = atom.Root!;
                XElement[] rssItems = [.. channel.Elements("item")];
                XElement[] atomItems = [.. feed.Elements(atomNamespace + "entry")];
                var count = cap == 0 ? AvailablePosts : cap;
                await Assert.That(rssItems.Length).IsEqualTo(count);
                await Assert.That(atomItems.Length).IsEqualTo(count);
                var feedTitle = Encoding.UTF8.GetString(opts.Title);
                await Assert.That(channel.Element(TitleElement)?.Value).IsEqualTo(feedTitle);
                await Assert.That(feed.Element(atomNamespace + TitleElement)?.Value).IsEqualTo(feedTitle);

                for (var index = 0; index < count; index++)
                {
                    var published = new DateOnly(PublicationYear, PublicationMonth, AvailablePosts - index);
                    var date = published.ToString(PostDateFormat, CultureInfo.InvariantCulture);
                    var url = $"https://x.test/{PostsDirectory}/{date}-{label}-é&notes{(directoryUrls ? "/" : ".html")}";
                    await AssertEntryAsync(rssItems[index], atomItems[index], url, published, label);
                }
            },
            iter: Samples);
    }

    /// <summary>Two-arg constructor sets defaults.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TwoArgCtor()
    {
        FeedPlugin plugin = new(new([.. SiteUrlBytes], [.. "T"u8], [.. "D"u8], "blog"), TimeProvider.System);
        await Assert.That(plugin.Name.SequenceEqual("feed"u8)).IsTrue();
    }

    /// <summary>ConfigureAsync runs successfully.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConfigureAsyncSucceeds() =>
        await new FeedPlugin(new([.. SiteUrlBytes], [.. "T"u8], [.. "D"u8], "blog"))
            .ConfigureAsync(new("/in", "/out", [], new()), CancellationToken.None);

    /// <summary>The plugin uses normal scheduling for configuration and finalization.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task Priorities_AreNormal()
    {
        var plugin = new FeedPlugin(new([.. SiteUrlBytes], [.. "T"u8], [.. "D"u8], "blog"));

        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.FinalizePriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>FinalizeAsync runs against an empty output dir without error.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FinalizeAsyncEmptyDirSucceeds()
    {
        using TempDir dir = new();
        FeedPlugin plugin = new(new([.. SiteUrlBytes], [.. "T"u8], [.. "D"u8], "blog"));
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);
    }

    /// <summary>FeedFormats.None short-circuits FinalizeAsync without writing anything.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FormatsNoneShortCircuits()
    {
        using TempDir dir = new();
        FeedOptions opts = new([.. SiteUrlBytes], [.. "T"u8], [.. "D"u8], "blog") { Formats = FeedFormats.None };
        FeedPlugin plugin = new(opts);
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);
        await Assert.That(File.Exists(Path.Combine(dir.Root, "blog", RssFile))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(dir.Root, "blog", AtomFile))).IsFalse();
    }

    /// <summary>An empty input root short-circuits FinalizeAsync.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyInputRootShortCircuits()
    {
        using TempDir dir = new();
        FeedPlugin plugin = new(new([.. SiteUrlBytes], [.. "T"u8], [.. "D"u8], "blog"));
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);
        await Assert.That(Directory.GetFiles(dir.Root, "*", SearchOption.AllDirectories)).IsEmpty();
    }

    /// <summary>An empty post directory yields no feed files.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyPostsDirNoOutput()
    {
        using TempDir dir = new();
        _ = Directory.CreateDirectory(Path.Combine(dir.Root, "blog"));
        FeedPlugin plugin = new(new([.. SiteUrlBytes], [.. "T"u8], [.. "D"u8], "blog"));
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);
        await Assert.That(File.Exists(Path.Combine(dir.Root, "blog", RssFile))).IsFalse();
    }

    /// <summary>A populated posts directory yields the configured feed files at the deterministic clock.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PopulatedPostsEmitsRssAndAtom()
    {
        using TempDir dir = new();
        var posts = Path.Combine(dir.Root, "blog");
        _ = Directory.CreateDirectory(posts);
        await File.WriteAllTextAsync(
            Path.Combine(posts, "2026-04-01-hello.md"),
            "---\ntitle: Hi\n---\nbody\n");

        FakeTimeProvider clock = new(new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero));
        FeedPlugin plugin = new(new([.. SiteUrlBytes], [.. "T"u8], [.. "D"u8], "blog"), clock);
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);

        await Assert.That(File.Exists(Path.Combine(dir.Root, "blog", RssFile))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(dir.Root, "blog", AtomFile))).IsTrue();
    }

    /// <summary>Three-arg ctor accepts an explicit logger.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ThreeArgCtorAcceptsLogger()
    {
        FeedPlugin plugin = new(
            new([.. SiteUrlBytes], [.. "T"u8], [.. "D"u8], "blog"),
            TimeProvider.System,
            NullLogger.Instance);
        await Assert.That(plugin.Name.SequenceEqual("feed"u8)).IsTrue();
    }

    /// <summary>Checks the fields a subscriber needs to recognize, order, and open a post.</summary>
    /// <param name="rss">Decoded RSS item.</param>
    /// <param name="atom">Decoded Atom entry.</param>
    /// <param name="url">Expected served URL.</param>
    /// <param name="published">Expected publication day.</param>
    /// <param name="label">Generated component of the title.</param>
    /// <returns>The asynchronous assertions.</returns>
    private static async Task AssertEntryAsync(XElement rss, XElement atom, string url, DateOnly published, string label)
    {
        const string Author = "Équipe & Docs";
        const int ExpectedCategories = 2;
        var ns = atom.Name.Namespace;
        var postTitle = $"Release {label} & <Tools>";
        await Assert.That(rss.Element(TitleElement)!.Value).IsEqualTo(postTitle);
        await Assert.That(atom.Element(ns + TitleElement)!.Value).IsEqualTo(postTitle);
        await Assert.That(rss.Element("link")!.Value).IsEqualTo(url);
        await Assert.That(rss.Element("guid")!.Value).IsEqualTo(url);
        await Assert.That(atom.Element(ns + "id")!.Value).IsEqualTo(url);
        await Assert.That(atom.Element(ns + "link")!.Attribute("href")!.Value).IsEqualTo(url);
        await Assert.That(rss.Element("author")!.Value).IsEqualTo(Author);
        await Assert.That(atom.Element(ns + "author")!.Element(ns + "name")!.Value).IsEqualTo(Author);
        var excerpt = $"Notes for {published.ToString(PostDateFormat, CultureInfo.InvariantCulture)}.";
        await Assert.That(rss.Element("description")!.Value).IsEqualTo(excerpt);
        await Assert.That(atom.Element(ns + "summary")!.Value).IsEqualTo(excerpt);
        XElement[] categories = [.. rss.Elements("category")];
        await Assert.That(categories.Length).IsEqualTo(ExpectedCategories);
        await Assert.That(categories[0].Value).IsEqualTo("releases");
        await Assert.That(categories[1].Value).IsEqualTo(label);
        var rssDate = DateTimeOffset.Parse(rss.Element("pubDate")!.Value, CultureInfo.InvariantCulture);
        var atomDate = DateTimeOffset.Parse(atom.Element(ns + "updated")!.Value, CultureInfo.InvariantCulture);
        await Assert.That(rssDate).IsEqualTo(new(published.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
        await Assert.That(atomDate).IsEqualTo(rssDate);
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class TempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TempDir"/> class.</summary>
        public TempDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-feed-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path to the scratch root.</summary>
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

    /// <summary>Deterministic clock for the feed timestamp.</summary>
    /// <param name="utcNow">Initial wall-clock value.</param>
    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        /// <inheritdoc/>
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
