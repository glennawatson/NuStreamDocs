// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Search.Tests;

/// <summary>Tests the lifecycle shared by search engines.</summary>
public class SearchPluginBaseTests
{
    /// <summary>Names the fixture's search index directory.</summary>
    private const string SearchDirectory = "search";

    /// <summary>Maximum generated document count, allowing a single-byte ordinal route per input.</summary>
    private const int ModelDocumentLimit = 20;

    /// <summary>Maximum generated search text length in bytes.</summary>
    private const int ModelTextLimit = 16;

    /// <summary>Number of generated search batches to check.</summary>
    private const int ModelTrials = 256;

    /// <summary>Finalization sorts the kept documents, creates the index directory, and records diagnostics.</summary>
    /// <param name="borrowedBatch">Whether the engine accepts a borrowed document batch.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FinalizeAsync_ConfiguredRoot_SortsFiltersAndLogs(bool borrowedBatch, CancellationToken cancellationToken)
    {
        const int MinimumLength = 5;
        const int ExpectedLogCount = 5;
        const int ExpectedKeptDocumentCount = 2;
        const int BuildStartLogFromEnd = 2;
        var temporary = Directory.CreateTempSubdirectory("search-");
        try
        {
            var spanEngine = borrowedBatch ? new SpanRecordingEngine() : null;
            var engine = spanEngine ?? new RecordingEngine(true);
            RecordingLogger logger = new();
            TestSearchPlugin plugin = new(engine, logger, [], MinimumLength);
            DirectoryPath root = temporary.FullName;
            await plugin.ConfigureAsync(new(root, root, [], new()) { UseDirectoryUrls = true }, cancellationToken);
            ScanPage(plugin, "guide/z.md", "<h1>Zebra</h1>"u8);
            ScanPage(plugin, "a.md", "<p>Apple</p>"u8);
            ScanPage(plugin, "short.md", "<p>no</p>"u8);

            await plugin.FinalizeAsync(new(root / "unused", []), cancellationToken);

            await Assert.That(engine.IndexRoot).IsEqualTo(root / SearchDirectory);
            await Assert.That(Directory.Exists(engine.IndexRoot)).IsTrue();
            await Assert.That(Directory.Exists(root / "unused")).IsFalse();
            await Assert.That(engine.Documents.Length).IsEqualTo(ExpectedKeptDocumentCount);
            await Assert.That(spanEngine?.ReceivedBorrowedBatch ?? false).IsEqualTo(borrowedBatch);
            await Assert.That(Encoding.UTF8.GetString(engine.Documents[0].RelativeUrl)).IsEqualTo("/a/");
            await Assert.That(Encoding.UTF8.GetString(engine.Documents[0].Title)).IsEqualTo("a");
            await Assert.That(Encoding.UTF8.GetString(engine.Documents[1].RelativeUrl)).IsEqualTo("/guide/z/");
            await Assert.That(logger.Messages.Count).IsEqualTo(ExpectedLogCount);
            await Assert.That(logger.Messages[0]).IsEqualTo((LogLevel.Debug, "Indexed document /guide/z/ (5 byte(s))"));
            await Assert.That(logger.Messages[^BuildStartLogFromEnd]).IsEqualTo((LogLevel.Information, $"Building fixture search index from 2 document(s); output {engine.IndexRoot}"));
            await Assert.That(logger.Messages[^1]).IsEqualTo((LogLevel.Information, $"Search index complete: 2 record(s), 10 byte(s) of content written to {engine.IndexRoot}"));
            var buildFields = logger.Fields[^BuildStartLogFromEnd];
            await Assert.That(buildFields["DocumentCount"]).IsEqualTo(ExpectedKeptDocumentCount);
            await Assert.That(buildFields["FormatName"]).IsEqualTo("fixture");
            await Assert.That(buildFields["OutputDir"]).IsEqualTo(engine.IndexRoot.Value);
        }
        finally
        {
            temporary.Delete(true);
        }
    }

    /// <summary>Search appends configured frontmatter fields and leaves other metadata out.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Scan_ConfiguredFrontmatterKeys_IncludeSelectedValues()
    {
        TestSearchPlugin plugin = new(new(true), NullLogger.Instance, [], 0) { FrontmatterKeys = [[.. "tags"u8]] };
        PageScanContext context = new("guide.md", "---\ntags: [indexable]\nprivate: secret\n---\n"u8, "<p>Visible</p>"u8);
        plugin.Scan(in context);
        var indexed = Encoding.UTF8.GetString(plugin.DocumentsSnapshot()[0].Text);

        await Assert.That(indexed).Contains("Visible");
        await Assert.That(indexed).Contains("indexable");
        await Assert.That(indexed).DoesNotContain("secret");
    }

    /// <summary>Flat search routes preserve platform extension rules before normalizing URL separators.</summary>
    /// <param name="cancellationToken">Cancellation for the generated paths.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Scan_FlatRoutes_MatchPlatformExtensionRules(CancellationToken cancellationToken) =>
        Gen.Select(
                Gen.OneOf(string.Empty, "guide.v2/", "guide.v2\\", "案内/", "./", "C:\\guide\\"),
                Gen.OneOf(string.Empty, "index", "README", "文書", "📚", "a.b", "\ud800"),
                Gen.OneOf(string.Empty, ".", ".md", ".MD", ".data", "/"))
            .Sample(
                sample =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (directory, name, extension) = sample;
                    var source = directory + name + extension;
                    var expected = $"/{Path.ChangeExtension(source, ".html").Replace('\\', '/')}";
                    TestSearchPlugin plugin = new(new(false), NullLogger.Instance, [], 0);
                    ScanPage(plugin, source, "<h1>Page</h1>"u8);
                    var route = plugin.DocumentsSnapshot()[0].RelativeUrl;
                    return route.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected));
                },
                iter: ModelTrials,
                threads: 1);

    /// <summary>A missing source path maps to the site root in directory URL mode.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Scan_EmptySourceInDirectoryMode_UsesRootUrl(CancellationToken cancellationToken)
    {
        TestSearchPlugin plugin = new(new(false), NullLogger.Instance, [], 0);
        await plugin.ConfigureAsync(new(default, default, [], new()) { UseDirectoryUrls = true }, cancellationToken);
        ScanPage(plugin, default, "<h1>Home</h1>"u8);
        await Assert.That(Encoding.UTF8.GetString(plugin.DocumentsSnapshot()[0].RelativeUrl)).IsEqualTo("/");
    }

    /// <summary>The engine batch matches the length filter and ordinal route order without changing the source bag.</summary>
    /// <param name="cancellationToken">Cancellation for the generated cases.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PrepareBatch_MatchesLengthAndOrderingModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, ModelTextLimit].Array[0, ModelDocumentLimit], Gen.Int[-1, ModelTextLimit + 1])
            .Sample(
                sample =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (lengths, minimum) = sample;
                    var documents = new SearchDocument[lengths.Length];
                    List<SearchDocument> expected = [];
                    for (var i = 0; i < documents.Length; i++)
                    {
                        documents[i] = new([(byte)('a' + i)], [], new byte[lengths[i]]);
                        if (lengths[i] < minimum)
                        {
                            continue;
                        }

                        expected.Add(documents[i]);
                    }

                    ConcurrentBag<SearchDocument> bag = new(documents);
                    var original = bag.ToArray();
                    var snapshot = SearchPluginBase.FilterAndSort(bag, minimum, out var count);
                    return snapshot.AsSpan(0, count).SequenceEqual(expected.ToArray())
                        && snapshot.Length == (count is 0 ? 0 : original.Length)
                        && bag.ToArray().AsSpan().SequenceEqual(original);
                },
                iter: ModelTrials,
                threads: 1);

    /// <summary>Growth between the count and the copy produces a complete owned snapshot.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CaptureBorrowedSnapshot_StaleCount_PreservesNewDocuments()
    {
        SearchDocument first = new("/first"u8.ToArray(), [], []);
        SearchDocument second = new("/second"u8.ToArray(), [], []);
        ConcurrentBag<SearchDocument> bag = [first];
        var count = bag.Count;
        bag.Add(second);

        var fitsOldSize = SearchPluginBase.TryCopySnapshot(bag, new SearchDocument[count], count);
        var snapshot = SearchPluginBase.CaptureBorrowedSnapshot(bag, ref count, out var pooled);
        try
        {
            const int ExpectedCount = 2;
            await Assert.That(fitsOldSize).IsFalse();
            await Assert.That(pooled).IsFalse();
            await Assert.That(count).IsEqualTo(ExpectedCount);
            await Assert.That(snapshot).Contains(first);
            await Assert.That(snapshot).Contains(second);
        }
        finally
        {
            if (pooled)
            {
                ArrayPool<SearchDocument>.Shared.Return(snapshot, clearArray: true);
            }
        }
    }

    /// <summary>The snapshot has the modeled length, distinct pages, and ownership after an intervening append.</summary>
    /// <param name="cancellationToken">Cancels generated snapshot cases.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CaptureBorrowedSnapshot_MatchesAppendModel(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, ModelDocumentLimit], Gen.Int[0, ModelDocumentLimit]).Sample(
            (initial, added) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var end = initial + added;
                ConcurrentBag<SearchDocument> bag = [];
                for (var i = 0; i < end; i++)
                {
                    bag.Add(new([(byte)i], [], []));
                }

                var expected = initial is 0 ? 0 : end;
                var observed = initial;
                var batch = SearchPluginBase.CaptureBorrowedSnapshot(bag, ref observed, out var pooled);
                try
                {
                    var seen = new HashSet<byte>(expected);
                    for (var i = 0; i < observed; i++)
                    {
                        var key = batch[i].RelativeUrl[0];
                        if (key >= expected || !seen.Add(key))
                        {
                            return false;
                        }
                    }

                    return observed == expected && pooled == (initial > 0 && added is 0);
                }
                finally
                {
                    if (pooled)
                    {
                        ArrayPool<SearchDocument>.Shared.Return(batch, clearArray: true);
                    }
                }
            },
            iter: ModelTrials,
            threads: 1);

    /// <summary>An empty build still writes a borrowed index, and a failed write leaves all input available for a retry.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FinalizeAsync_BorrowedEngineCanRetryAfterWriteFailure(CancellationToken cancellationToken)
    {
        var temporary = Directory.CreateTempSubdirectory("search-retry-");
        try
        {
            SpanRecordingEngine engine = new();
            TestSearchPlugin plugin = new(engine, NullLogger.Instance, [], 0);
            BuildFinalizeContext context = new(temporary.FullName, []);

            await plugin.FinalizeAsync(context, cancellationToken);
            await Assert.That(engine.ReceivedBorrowedBatch).IsTrue();
            await Assert.That(engine.Documents).IsEmpty();

            ScanPage(plugin, "first.md", "<h1>Title</h1>"u8);
            engine.FailNextBorrowedWrite = true;
            await Assert.That(async () => await plugin.FinalizeAsync(context, cancellationToken)).Throws<IOException>();
            ScanPage(plugin, "second.md", "<h1>Second</h1>"u8);
            await plugin.FinalizeAsync(context, cancellationToken);

            const int ExpectedCount = 2;
            await Assert.That(engine.Documents.Length).IsEqualTo(ExpectedCount);
            await Assert.That(Encoding.UTF8.GetString(engine.Documents[0].RelativeUrl)).IsEqualTo("/first.html");
            await Assert.That(Encoding.UTF8.GetString(engine.Documents[1].RelativeUrl)).IsEqualTo("/second.html");
        }
        finally
        {
            temporary.Delete(true);
        }
    }

    /// <summary>Search can prepare its index without a separate configuration call.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FinalizeAsync_UsesFallbackRootWhenUnconfigured(CancellationToken cancellationToken)
    {
        const int ExpectedDocumentCount = 2;
        var temporary = Directory.CreateTempSubdirectory("search-");
        try
        {
            RecordingEngine engine = new(false);
            TestSearchPlugin plugin = new(engine, NullLogger.Instance, [], 0);
            ScanPage(plugin, default, default);
            ScanPage(plugin, default, "<h1>Home</h1>"u8);
            ScanPage(plugin, "guide/intro", "<p>Intro</p>"u8);

            await plugin.FinalizeAsync(new(default, []), cancellationToken);
            await Assert.That(engine.IndexRoot.IsEmpty).IsTrue();
            await Assert.That(plugin.DocumentsSnapshot().Length).IsEqualTo(ExpectedDocumentCount);

            await plugin.FinalizeAsync(new(temporary.FullName, []), cancellationToken);

            await Assert.That(engine.Documents.Length).IsEqualTo(ExpectedDocumentCount);
            await Assert.That(Encoding.UTF8.GetString(engine.Documents[0].RelativeUrl)).IsEqualTo("/");
            await Assert.That(Encoding.UTF8.GetString(engine.Documents[1].RelativeUrl)).IsEqualTo("/guide/intro.html");
            await Assert.That(Encoding.UTF8.GetString(engine.Documents[1].Title)).IsEqualTo("intro");
        }
        finally
        {
            temporary.Delete(true);
        }
    }

    /// <summary>Section priorities can be advertised by engines without a client manifest.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WriteHeadExtra_NoFetchableManifest_EmitsPrioritiesOnly()
    {
        TestSearchPlugin plugin = new(new(false), NullLogger.Instance, [.. "guide/:80"u8], 0);
        ArrayBufferWriter<byte> head = new();
        plugin.WriteHeadExtra(head);

        const string ExpectedHead = "<meta name=\"nustreamdocs:search-section-priorities\" content=\"guide/:80\">\n";
        await Assert.That(Encoding.UTF8.GetString(head.WrittenSpan)).IsEqualTo(ExpectedHead);
        head.Clear();
        plugin.WriteHeadExtra(head);
        await Assert.That(Encoding.UTF8.GetString(head.WrittenSpan)).IsEqualTo(ExpectedHead);
    }

    /// <summary>Null and empty priorities leave only the manifest tag.</summary>
    /// <param name="useNull">Whether the engine supplies null rather than an empty byte array.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task WriteHeadExtra_UnsetPriorities_EmitsManifestOnly(bool useNull)
    {
        TestSearchPlugin plugin = new(new(true), NullLogger.Instance, useNull ? null! : [], 0);
        ArrayBufferWriter<byte> head = new();
        plugin.WriteHeadExtra(head);

        await Assert.That(Encoding.UTF8.GetString(head.WrittenSpan)).IsEqualTo("<meta name=\"nustreamdocs:search-index\" content=\"/search/index.json\">\n");
    }

    /// <summary>Search joins the configure, scan, and finalize phases with the normal priority.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PluginProperties_DeclareSearchWithNormalPriority()
    {
        TestSearchPlugin plugin = new(new(true), NullLogger.Instance, [], 0);

        await Assert.That(Encoding.UTF8.GetString(plugin.Name)).IsEqualTo(SearchDirectory);
        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.ScanPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.FinalizePriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>Passes one rendered page to the search scanner.</summary>
    /// <param name="plugin">Search plugin under test.</param>
    /// <param name="path">Source-relative page path.</param>
    /// <param name="html">Rendered HTML bytes.</param>
    private static void ScanPage(SearchPluginBase plugin, FilePath path, ReadOnlySpan<byte> html)
    {
        PageScanContext context = new(path, default, html);
        plugin.Scan(in context);
    }

    /// <summary>A plugin that uses the base lifecycle hooks without engine-specific work.</summary>
    /// <param name="engine">Engine under test.</param>
    /// <param name="logger">Diagnostic target.</param>
    /// <param name="priorities">Search section priorities.</param>
    /// <param name="minimumLength">Minimum length of document text.</param>
    private sealed class TestSearchPlugin(RecordingEngine engine, ILogger logger, byte[] priorities, int minimumLength) : SearchPluginBase(engine, logger)
    {
        /// <summary>Gets configured frontmatter keys to include in search.</summary>
        public byte[][] FrontmatterKeys { get; init; } = [];

        /// <inheritdoc/>
        protected override PathSegment OutputSubdirectory => SearchDirectory;

        /// <inheritdoc/>
        protected override int MinTokenLength => minimumLength;

        /// <inheritdoc/>
        protected override byte[][] SearchableFrontmatterKeys => FrontmatterKeys;

        /// <inheritdoc/>
        protected override byte[] SectionPriorities => priorities;
    }

    /// <summary>An engine that captures the documents supplied by the base class.</summary>
    /// <param name="hasManifest">Whether the search UI can fetch this engine's manifest.</param>
    private class RecordingEngine(bool hasManifest) : ISearchEngine
    {
        /// <summary>Gets the index directory supplied to the engine.</summary>
        public DirectoryPath IndexRoot { get; private set; }

        /// <summary>Gets the documents supplied to the engine in their original order.</summary>
        public SearchDocument[] Documents { get; private set; } = [];

        /// <inheritdoc/>
        public ReadOnlySpan<byte> FormatName => "fixture"u8;

        /// <inheritdoc/>
        public ReadOnlySpan<byte> ManifestFileName => hasManifest ? "/index.json"u8 : [];

        /// <inheritdoc/>
        public FilePath Write(DirectoryPath searchRoot, SearchDocument[] documents)
        {
            IndexRoot = searchRoot;
            Documents = documents;
            return default;
        }
    }

    /// <summary>An engine that records whether it received the borrowed batch.</summary>
    private sealed class SpanRecordingEngine() : RecordingEngine(true), ISearchSpanEngine
    {
        /// <summary>Gets or sets whether the next borrowed write should fail.</summary>
        public bool FailNextBorrowedWrite { get; set; }

        /// <summary>Gets whether the search pipeline passed the borrowed batch.</summary>
        public bool ReceivedBorrowedBatch { get; private set; }

        /// <inheritdoc/>
        FilePath ISearchSpanEngine.Write(DirectoryPath searchRoot, ReadOnlySpan<SearchDocument> documents)
        {
            if (FailNextBorrowedWrite)
            {
                FailNextBorrowedWrite = false;
                throw new IOException("Fixture index write failed.");
            }

            ReceivedBorrowedBatch = true;
            return Write(searchRoot, documents.ToArray());
        }
    }

    /// <summary>A logger that records the messages produced by each search phase.</summary>
    private sealed class RecordingLogger : ILogger
    {
        /// <summary>Gets the captured log levels and formatted messages.</summary>
        public List<(LogLevel Level, string Message)> Messages { get; } = [];

        /// <summary>Gets the structured fields for each log event.</summary>
        public List<Dictionary<string, object?>> Fields { get; } = [];

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            Messages.Add((logLevel, formatter(state, exception)));
            var fields = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
            var captured = new Dictionary<string, object?>(fields.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> field in (System.Collections.IEnumerable)fields)
            {
                captured.Add(field.Key, field.Value);
            }

            Fields.Add(captured);
        }
    }
}
