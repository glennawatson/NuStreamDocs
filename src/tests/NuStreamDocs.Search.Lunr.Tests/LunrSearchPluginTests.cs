// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Search.Lunr.Tests;

/// <summary>End-to-end + coverage tests for <see cref="LunrSearchPlugin"/>.</summary>
public class LunrSearchPluginTests
{
    /// <summary>Names the input document used by page tests.</summary>
    private const string PageFileName = "page.md";

    /// <summary>Names the search output directory.</summary>
    private const string SearchDirectory = "search";

    /// <summary>Names the emitted search index.</summary>
    private const string IndexFileName = "search_index.json";

    /// <summary>Maximum generated word length for successive editions of a page.</summary>
    private const int SearchTermLength = 15;

    /// <summary>Number of generated search index rebuilds.</summary>
    private const int RebuildSamples = 20;

    /// <summary>Gets the JSON property for a search row's display title.</summary>
    private static ReadOnlySpan<byte> TitleKey => "title"u8;

    /// <summary>A rebuild indexes unchanged pages once, replaces edited terms and drops deleted pages.</summary>
    /// <param name="cancellationToken">Cancels page and index I/O.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task GeneratedRebuildPublishesOnlyCurrentSearchDocuments(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, SearchTermLength], Gen.Bool).SampleAsync(
            async (word, pretty) =>
            {
                using var fixture = TempBuildFixture.Create();
                var edited = Path.Combine(fixture.Docs, "edited.md");
                var removed = Path.Combine(fixture.Docs, "removed.md");
                var index = Path.Combine(fixture.Site, "search", "search_index.json");
                await File.WriteAllTextAsync(edited, $"# Old {word}\n\nObsolete text", cancellationToken);
                await File.WriteAllTextAsync(removed, $"# Deleted {word}", cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "stable.md"), $"# Stable {word}\n\nUnchanged text", cancellationToken);
                var builder = new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site).UseDirectoryUrls(pretty).UseLunrSearch();
                await builder.BuildAsync(cancellationToken);
                await using (var first = File.OpenRead(index))
                {
                    using var previous = await JsonDocument.ParseAsync(first, cancellationToken: cancellationToken);
                    HashSet<string?> titles = [with(StringComparer.Ordinal)];
                    foreach (var row in previous.RootElement.GetProperty("docs"u8).EnumerateArray())
                    {
                        _ = titles.Add(row.GetProperty(TitleKey).GetString());
                    }

                    if (!titles.SetEquals([$"Old {word}", $"Deleted {word}", $"Stable {word}"]))
                    {
                        return false;
                    }
                }

                File.Delete(removed);
                await File.WriteAllTextAsync(edited, $"# New {word}\n\nFresh text", cancellationToken);
                await builder.BuildAsync(cancellationToken);
                await using var latest = File.OpenRead(index);
                using var current = await JsonDocument.ParseAsync(latest, cancellationToken: cancellationToken);
                var docs = current.RootElement.GetProperty("docs"u8);
                var suffix = pretty ? "/" : ".html";
                var foundEdit = false;
                var foundStable = false;
                foreach (var row in docs.EnumerateArray())
                {
                    foundEdit |= Matches(row, $"/edited{suffix}", $"New {word}", "Fresh text");
                    foundStable |= Matches(row, $"/stable{suffix}", $"Stable {word}", "Unchanged text");
                }

                const int RemainingPages = 2;
                return docs.GetArrayLength() == RemainingPages && foundEdit && foundStable;
            },
            seed: "0000007mYRGG",
            iter: RebuildSamples,
            threads: 1);

    /// <summary>The built index maps each generated page's served route to its original title and visible prose.</summary>
    /// <param name="cancellationToken">Cancels filesystem work and indexing.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task GeneratedSiteIndexMatchesPublishedRoutesAndPageContent(CancellationToken cancellationToken)
    {
        const int Samples = 24;
        const int MaxWordLength = 16;
        var word = Gen.String[Gen.Char['a', 'z'], 1, MaxWordLength];
        return Gen.Select(word, word, Gen.Bool, Gen.OneOf("en", "fr", "de")).SampleAsync(
            async (first, second, pretty, language) =>
            {
                using var fixture = TempBuildFixture.Create();
                string[] parts = [first, second];
                for (var i = 0; i < parts.Length; i++)
                {
                    var markdown = $"# Title {parts[i]}\n\nBody {i} {parts[i]}";
                    await File.WriteAllTextAsync(Path.Combine(fixture.Docs, $"article-{i}.md"), markdown, cancellationToken);
                }

                await new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site).UseDirectoryUrls(pretty)
                    .UseLunrSearch(options => options.WithLanguage(language)).BuildAsync(cancellationToken);
                var index = Path.Combine(fixture.Site, SearchDirectory, IndexFileName);
                await using var file = File.OpenRead(index);
                using var json = await JsonDocument.ParseAsync(file, cancellationToken: cancellationToken);
                var docs = json.RootElement.GetProperty("docs"u8);
                if (docs.GetArrayLength() != parts.Length || json.RootElement.GetProperty("config"u8).GetProperty("lang"u8).GetString() != language)
                {
                    return false;
                }

                for (var i = 0; i < parts.Length; i++)
                {
                    var route = pretty ? $"/article-{i}/" : $"/article-{i}.html";
                    var page = Path.Combine(fixture.Site, pretty ? $"article-{i}/index.html" : $"article-{i}.html");
                    var matches = 0;
                    foreach (var row in docs.EnumerateArray())
                    {
                        if (row.GetProperty("location"u8).GetString() == route && row.GetProperty(TitleKey).GetString() == $"Title {parts[i]}"
                            && row.GetProperty("text"u8).GetString()!.Contains($"Body {i} {parts[i]}", StringComparison.Ordinal))
                        {
                            matches++;
                        }
                    }

                    if (matches != 1 || !File.Exists(page))
                    {
                        return false;
                    }
                }

                return true;
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>Default mode writes a single search_index.json with config + docs.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultModeWritesSingleIndex()
    {
        using var fixture = TempBuildFixture.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, PageFileName), "# Page\n\nbody words");

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseLunrSearch()
            .BuildAsync();

        var indexPath = Path.Combine(fixture.Site, SearchDirectory, IndexFileName);
        await Assert.That(File.Exists(indexPath)).IsTrue();

        var indexBytes = await File.ReadAllBytesAsync(indexPath);
        using var doc = JsonDocument.Parse(indexBytes);
        await Assert.That(doc.RootElement.GetProperty("config"u8).GetProperty("lang"u8).GetString()).IsEqualTo("en");

        var docs = doc.RootElement.GetProperty("docs"u8);
        await Assert.That(docs.GetArrayLength()).IsEqualTo(1);
        await Assert.That(docs[0].GetProperty(TitleKey).GetString()).IsEqualTo("Page");
    }

    /// <summary>Empty Scan input is skipped without adding a document.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyHtmlSkipsDocument()
    {
        LunrSearchPlugin plugin = new();
        ScanPage(plugin, PageFileName, default, default);
        await Assert.That(plugin.DocumentsSnapshot().Length).IsEqualTo(0);
    }

    /// <summary>HTML without a heading falls back to the filename stem as the title.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoHeadingFallsBackToFilenameStem()
    {
        LunrSearchPlugin plugin = new();
        ScanPage(plugin, "guide/intro.md", default, "<p>just text</p>"u8);
        var docs = plugin.DocumentsSnapshot();
        await Assert.That(docs.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(docs[0].Title)).IsEqualTo("intro");
    }

    /// <summary>SearchableFrontmatterKeys appends extracted bytes into the document text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SearchableFrontmatterKeysAppendBytes()
    {
        LunrSearchPlugin plugin = new(LunrOptions.Default with { SearchableFrontmatterKeys = [[.. "tags"u8]] });
        ScanPage(plugin, PageFileName, "---\ntags: [foo, bar]\n---\nbody"u8, "<h1>Hi</h1><p>body</p>"u8);
        var docs = plugin.DocumentsSnapshot();
        await Assert.That(docs.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(docs[0].Text)).Contains("foo");
    }

    /// <summary>FinalizeAsync with an empty output root is a silent no-op.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FinalizeAsyncEmptyRootNoOp()
    {
        LunrSearchPlugin plugin = new();
        await plugin.FinalizeAsync(new(string.Empty, []), CancellationToken.None);
        await Assert.That(plugin.DocumentsSnapshot().Length).IsEqualTo(0);
    }

    /// <summary>Compression.Smallest produces both .gz and .br siblings.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SmallestCompressionWritesGzipAndBrotli()
    {
        using var fixture = TempBuildFixture.Create();
        LunrSearchPlugin plugin = new(LunrOptions.Default with { Compression = SearchCompression.Smallest });

        await plugin.ConfigureAsync(new(fixture.Root, fixture.Root, [], new()), CancellationToken.None);
        ScanPage(plugin, "a.md", default, "<h1>Hi</h1><p>body content</p>"u8);
        await plugin.FinalizeAsync(new(fixture.Root, []), CancellationToken.None);

        var json = Path.Combine(fixture.Root, SearchDirectory, IndexFileName);
        await Assert.That(File.Exists($"{json}.gz")).IsTrue();
        await Assert.That(File.Exists($"{json}.br")).IsTrue();
    }

    /// <summary>Compression.Default writes only the .gz sibling.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DefaultCompressionWritesOnlyGzip()
    {
        using var fixture = TempBuildFixture.Create();
        LunrSearchPlugin plugin = new(LunrOptions.Default with { Compression = SearchCompression.Default });

        await plugin.ConfigureAsync(new(fixture.Root, fixture.Root, [], new()), CancellationToken.None);
        ScanPage(plugin, "a.md", default, "<h1>Hi</h1><p>body</p>"u8);
        await plugin.FinalizeAsync(new(fixture.Root, []), CancellationToken.None);

        var json = Path.Combine(fixture.Root, SearchDirectory, IndexFileName);
        await Assert.That(File.Exists($"{json}.gz")).IsTrue();
        await Assert.That(File.Exists($"{json}.br")).IsFalse();
    }

    /// <summary>Disabling compression retains the plain index and creates no sidecars.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FinalizeAsync_CompressionDisabled_WritesOnlyPlainIndex(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        LunrSearchPlugin plugin = new(LunrOptions.Default.WithCompression(SearchCompression.None));
        await plugin.FinalizeAsync(new(fixture.Root, []), cancellationToken);

        var files = Directory.GetFiles(Path.Combine(fixture.Root, SearchDirectory));
        await Assert.That(files.Length).IsEqualTo(1);
        await Assert.That(Path.GetFileName(files[0])).IsEqualTo(IndexFileName);
    }

    /// <summary>Sidecar generation skips both an absent path and a file that disappeared.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteCompressionSidecarsAsync_MissingIndex_WritesNothing(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        DirectoryPath docs = fixture.Docs;
        await LunrSearchPlugin.WriteCompressionSidecarsAsync(default, SearchCompression.Default, cancellationToken);
        await LunrSearchPlugin.WriteCompressionSidecarsAsync(docs.File(IndexFileName), SearchCompression.Smallest, cancellationToken);

        await Assert.That(Directory.GetFiles(docs.Value).Length).IsEqualTo(0);
    }

    /// <summary>Both compression formats preserve the whole index, including a short final read.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteCompressionSidecarsAsync_RoundTripsGeneratedIndexes(CancellationToken cancellationToken)
    {
        const int MinIndexBytes = 256 * 1024;
        const int MaxIndexBytes = MinIndexBytes + 1024;
        using var fixture = TempBuildFixture.Create();
        DirectoryPath docs = fixture.Docs;
        var path = docs.File(IndexFileName);

        await Assert.That(await RoundTripsCompressionAsync(path, [], cancellationToken)).IsTrue();
        await Gen.Select(Gen.Int[MinIndexBytes, MaxIndexBytes], Gen.Byte).SampleAsync(
            async sample =>
            {
                var (length, marker) = sample;
                var data = new byte[length];
                for (var i = 0; i < data.Length; i++)
                {
                    data[i] = (byte)((i ^ (i >> 9)) + marker);
                }

                return await RoundTripsCompressionAsync(path, data, cancellationToken);
            },
            iter: 8,
            threads: 1);
    }

    /// <summary>A canceled request does not open or replace either sidecar.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteCompressionSidecarsAsync_CanceledBeforeStarting_WritesNothing(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        DirectoryPath docs = fixture.Docs;
        var path = docs.File(IndexFileName);
        await File.WriteAllTextAsync(path.Value, "{}", cancellationToken);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();

        await Assert.That(() => LunrSearchPlugin.WriteCompressionSidecarsAsync(path, SearchCompression.Smallest, canceled.Token).AsTask())
            .Throws<OperationCanceledException>();

        await Assert.That(Directory.GetFiles(docs.Value).Length).IsEqualTo(1);
    }

    /// <summary>WriteHeadExtra emits the Lunr index path as the search-index discovery target.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WriteHeadExtraEmitsLunrIndexPath()
    {
        LunrSearchPlugin plugin = new();
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).Contains(IndexFileName);
    }

    /// <summary>Name returns "search".</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameAccessor()
    {
        LunrSearchPlugin plugin = new();
        await Assert.That(plugin.Name.SequenceEqual("search"u8)).IsTrue();
    }

    /// <summary>Checks decompressed bytes for both sidecars against the original input.</summary>
    /// <param name="path">Scratch input path.</param>
    /// <param name="data">Input bytes.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>True when both sidecars match the input.</returns>
    private static async Task<bool> RoundTripsCompressionAsync(FilePath path, byte[] data, CancellationToken cancellationToken)
    {
        await File.WriteAllBytesAsync(path.Value, data, cancellationToken);
        await LunrSearchPlugin.WriteCompressionSidecarsAsync(path, SearchCompression.Smallest, cancellationToken);

        await using MemoryStream recovered = new();
        await using GZipStream gzip = new(File.OpenRead($"{path.Value}.gz"), CompressionMode.Decompress);
        await gzip.CopyToAsync(recovered, cancellationToken);
        if (!recovered.GetBuffer().AsSpan(0, (int)recovered.Length).SequenceEqual(data))
        {
            return false;
        }

        recovered.SetLength(0);
        await using BrotliStream brotli = new(File.OpenRead($"{path.Value}.br"), CompressionMode.Decompress);
        await brotli.CopyToAsync(recovered, cancellationToken);
        return recovered.GetBuffer().AsSpan(0, (int)recovered.Length).SequenceEqual(data);
    }

    /// <summary>Matches a published route and its visible searchable content.</summary>
    /// <param name="row">Decoded search record.</param>
    /// <param name="route">Expected public route.</param>
    /// <param name="title">Expected title.</param>
    /// <param name="text">Expected body text.</param>
    /// <returns>Whether the search record matches the page.</returns>
    private static bool Matches(JsonElement row, string route, string title, string text) =>
        row.GetProperty("location"u8).GetString() == route
        && row.GetProperty(TitleKey).GetString() == title
        && row.GetProperty("text"u8).GetString()!.Contains(text, StringComparison.Ordinal);

    /// <summary>Drives one Scan call against the plugin.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="relativePath">Source-relative markdown path.</param>
    /// <param name="source">Markdown bytes (frontmatter + body).</param>
    /// <param name="html">Rendered HTML bytes.</param>
    private static void ScanPage(
        LunrSearchPlugin plugin,
        string relativePath,
        ReadOnlySpan<byte> source,
        ReadOnlySpan<byte> html)
    {
        PageScanContext ctx = new(relativePath, source, html);
        plugin.Scan(in ctx);
    }

    /// <summary>Disposable fixture: writable temp docs/site directories that auto-clean.</summary>
    private sealed class TempBuildFixture : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TempBuildFixture"/> class.</summary>
        /// <param name="root">Fixture root directory.</param>
        private TempBuildFixture(string root)
        {
            Root = root;
            Docs = Path.Combine(root, "docs");
            Site = Path.Combine(root, "site");
            _ = Directory.CreateDirectory(Docs);
        }

        /// <summary>Gets the fixture root directory.</summary>
        public string Root { get; }

        /// <summary>Gets the absolute path to the input docs directory.</summary>
        public string Docs { get; }

        /// <summary>Gets the absolute path to the output site directory.</summary>
        public string Site { get; }

        /// <summary>Creates a fresh fixture under <c>Path.GetTempPath</c>.</summary>
        /// <returns>A new fixture; caller must dispose.</returns>
        public static TempBuildFixture Create()
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                $"smkd-lunr-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
            _ = Directory.CreateDirectory(root);
            return new(root);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }
}
