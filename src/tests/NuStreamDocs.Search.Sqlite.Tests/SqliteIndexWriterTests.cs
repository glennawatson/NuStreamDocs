// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;
using SQLitePCL;

namespace NuStreamDocs.Search.Sqlite.Tests;

/// <summary>Coverage for <see cref="SqliteIndexWriter"/> — builds an FTS5 search.db and reads it back.</summary>
public class SqliteIndexWriterTests
{
    /// <summary>Names the database written by index tests.</summary>
    private const string DatabaseFileName = "search.db";

    /// <summary>Identifies the sample document searched by body and prefix tests.</summary>
    private const string DocumentUrl = "/a.html";

    /// <summary>Places the trailing search term beyond the stored excerpt.</summary>
    private const int ExcerptOverflowLength = 50;

    /// <summary>Largest generated page batch for the database rebuild checks.</summary>
    private const int ModelPageLimit = 24;

    /// <summary>Complete set of combinations for the excluded-prefix and leading-slash flags.</summary>
    private const int ModelPathFlags = 3;

    /// <summary>Full-text queries on a published database find each generated page and include its metadata only when configured.</summary>
    /// <param name="cancellationToken">Cancels the build and fixture writes.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedSiteDatabaseSelectsTheMatchingPublishedPage(CancellationToken cancellationToken)
    {
        const int Samples = 24;
        const int MaxLength = 12;
        return Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxLength], Gen.Bool, Gen.Bool).SampleAsync(
            async (word, pretty, includeTags) =>
            {
                using TempDir temp = new();
                var docs = Directory.CreateDirectory(Path.Combine(temp.Root, "docs"));
                var site = Path.Combine(temp.Root, "site");
                var tag = $"metadata{word}";
                var body = $"public{word}";
                var source = $"---\ntags: {tag}\n---\n# First\n\n{body}";
                await File.WriteAllTextAsync(Path.Combine(docs.FullName, "first.md"), source, cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(docs.FullName, "other.md"), "# Other\n\nOther searchable words", cancellationToken);
                var outputDirectory = $"index-{word}";
                var options = SqliteOptions.Default.WithOutputSubdirectory(outputDirectory);
                if (includeTags)
                {
                    options = options.WithSearchableFrontmatterKeys("tags");
                }

                await new DocBuilder().WithInput(docs.FullName).WithOutput(site).UseDirectoryUrls(pretty)
                    .UseSqliteSearch(options, NullLogger.Instance).BuildAsync(cancellationToken);
                var db = Path.Combine(site, outputDirectory, DatabaseFileName);
                var route = pretty ? "/first/" : "/first.html";
                var bodyHits = QueryUrlsRanked(db, body);
                var tagHits = QueryUrlsRanked(db, tag);
                return bodyHits is [var found] && found == route
                    && (includeTags ? tagHits is [var resultUrl] && resultUrl == route : tagHits.Count == 0)
                    && File.Exists(Path.Combine(site, pretty ? "first/index.html" : "first.html"));
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>MATCH returns the page whose body contains the term.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MatchFindsBodyTerm()
    {
        using TempDir dir = new();
        var db = Path.Combine(dir.Root, DatabaseFileName);
        SqliteIndexWriter.Write(
            db,
            [Doc(DocumentUrl, "Alpha", "the quick brown fox"), Doc("/b.html", "Beta", "lazy dog sleeps")],
            true);
        var hits = QueryUrlsRanked(db, "quick");
        await Assert.That(hits).Contains(DocumentUrl);
        await Assert.That(hits).DoesNotContain("/b.html");
    }

    /// <summary>A title hit ranks above a body-only hit for the same term.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task TitleHitOutranksBodyHit()
    {
        using TempDir dir = new();
        var db = Path.Combine(dir.Root, DatabaseFileName);
        SqliteIndexWriter.Write(
            db,
            [
                Doc("/title.html", "widget guide", "nothing relevant here"),
                Doc("/body.html", "Other", "a page about the widget internals")
            ],
            true);
        var ranked = QueryUrlsRanked(db, "widget");
        await Assert.That(ranked[0]).IsEqualTo("/title.html");
    }

    /// <summary>A short prefix query (3 chars) hits a longer token.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PrefixQueryHitsLongerToken()
    {
        using TempDir dir = new();
        var db = Path.Combine(dir.Root, DatabaseFileName);
        SqliteIndexWriter.Write(db, [Doc(DocumentUrl, "A", "configuration matters")], true);
        await Assert.That(QueryUrlsRanked(db, "con*")).Contains(DocumentUrl);
    }

    /// <summary>IndexFullBody=false stores only a short body excerpt.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExcerptModeTruncatesBody()
    {
        using TempDir dir = new();
        var db = Path.Combine(dir.Root, DatabaseFileName);
        var longBody = $"{new string('x', SqliteOptions.ExcerptByteLimit + ExcerptOverflowLength)} uniquetokenatend";
        SqliteIndexWriter.Write(db, [Doc(DocumentUrl, "A", longBody)], false);

        // The trailing token sits past ExcerptByteLimit, so it must not be searchable.
        await Assert.That(QueryUrlsRanked(db, "uniquetokenatend")).IsEmpty();
        var matches = StoredBody(db, DocumentUrl).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(longBody[..SqliteOptions.ExcerptByteLimit]));
        await Assert.That(matches).IsTrue();
    }

    /// <summary>Excerpt mode stores exactly the bytes preceding the last whitespace at the limit.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExcerptModeStoresBytesBeforeWhitespaceAtLimit()
    {
        using TempDir dir = new();
        var db = Path.Combine(dir.Root, DatabaseFileName);
        var expected = new string('x', SqliteOptions.ExcerptByteLimit);
        SqliteIndexWriter.Write(db, [Doc(DocumentUrl, "A", $"{expected} remainder")], false);

        var matches = StoredBody(db, DocumentUrl).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected));
        await Assert.That(matches).IsTrue();
    }

    /// <summary>Excerpts preserve the byte boundary and reference the input without copying.</summary>
    /// <param name="body">Text to excerpt.</param>
    /// <param name="limit">Maximum excerpt length in bytes.</param>
    /// <param name="expectedLength">Expected excerpt length in bytes.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("word", 5, 4)]
    [Arguments("word", 4, 4)]
    [Arguments("abc def", 5, 3)]
    [Arguments("abc\tdef", 5, 3)]
    [Arguments("abc\rdef", 5, 3)]
    [Arguments("abc\ndef", 5, 3)]
    [Arguments("éé", 3, 2)]
    public async Task ExcerptReferencesOriginalBytes(string body, int limit, int expectedLength)
    {
        var source = Encoding.UTF8.GetBytes(body);
        var excerpt = SqliteIndexWriter.Excerpt(source, limit);
        var startsAtSource = excerpt.Overlaps(source, out var offset) && offset is 0;
        var length = excerpt.Length;

        await Assert.That(startsAtSource).IsTrue();
        await Assert.That(length).IsEqualTo(expectedLength);
    }

    /// <summary>An excerpt is empty when its budget cannot fit the first Unicode character.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ExcerptCanEndBeforeTheFirstCharacter() =>
        await Assert.That(SqliteIndexWriter.Excerpt("界文"u8, 1).IsEmpty).IsTrue();

    /// <summary>The stored index never cuts a visible character in the middle of its UTF-8 bytes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StoresACompleteUtf8Excerpt()
    {
        using TempDir dir = new();
        var path = Path.Combine(dir.Root, DatabaseFileName);
        var prefix = new string('x', SqliteOptions.ExcerptByteLimit - 1);
        SqliteIndexWriter.Write(path, [Doc(DocumentUrl, "Title", $"{prefix}éword")], false);

        var body = StoredBody(path, DocumentUrl);
        await Assert.That(Utf8.IsValid(body)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(body)).IsEqualTo(prefix);
    }

    /// <summary>A byte limit on a single word preserves all complete Unicode scalars and no partial scalar.</summary>
    /// <param name="cancellationToken">Cancellation for generating the input words.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ExcerptUsesTheLastCompleteUnicodeScalar(CancellationToken cancellationToken) =>
        Gen.Select(Gen.OneOf(new Rune('a'), new Rune('é'), new Rune('界'), new Rune(0x1f603)), Gen.Int[1, 64], Gen.Int[1, 256]).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (rune, count, limit) = sample;
                var word = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(rune.ToString(), count)));
                var expected = Math.Min(count, limit / rune.Utf8SequenceLength) * rune.Utf8SequenceLength;
                var excerpt = SqliteIndexWriter.Excerpt(word, limit);
                return excerpt.SequenceEqual(word.AsSpan(0, expected));
            },
            iter: 256);

    /// <summary>Rebuilding over an existing file replaces it cleanly.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RebuildReplacesFile()
    {
        using TempDir dir = new();
        var db = Path.Combine(dir.Root, DatabaseFileName);
        SqliteIndexWriter.Write(db, [Doc("/old.html", "Old", "stale content")], true);
        SqliteIndexWriter.Write(db, [Doc("/new.html", "New", "fresh content")], true);
        var hits = QueryUrlsRanked(db, "content");
        await Assert.That(hits).Contains("/new.html");
        await Assert.That(hits).DoesNotContain("/old.html");
    }

    /// <summary>A borrowed batch replaces the old index and retains only eligible pages and body terms.</summary>
    /// <param name="indexFullBody">Whether terms beyond the excerpt should be indexed.</param>
    /// <param name="cancellationToken">Cancellation for the generated batches.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RebuildFromBorrowedPagesMatchesGeneratedSearchResults(bool indexFullBody, CancellationToken cancellationToken) =>
        Gen.Int[0, ModelPathFlags].Array[0, ModelPageLimit].SampleAsync(
            sample => AssertRebuiltIndexMatches(sample, indexFullBody, cancellationToken),
            iter: 48,
            threads: 1);

    /// <summary>A failed open is reported and does not prevent writing the same path after the parent is created.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OpenFailureAllowsRetry()
    {
        using TempDir dir = new();
        var parent = Path.Combine(dir.Root, "uncreated");
        var path = Path.Combine(parent, DatabaseFileName);
        SearchDocument[] documents = [Doc(DocumentUrl, "A", "configuration matters")];
        var error = await Assert.That(() => SqliteIndexWriter.Write(path, documents, true)).Throws<InvalidOperationException>();
        await Assert.That(error!.Message).Contains("'open'");

        _ = Directory.CreateDirectory(parent);
        SqliteIndexWriter.Write(path, documents, true);
        await Assert.That(QueryUrlsRanked(path, "configuration")).Contains(DocumentUrl);
    }

    /// <summary>Failed binds and rejected inserts release the statement and permit a second insert.</summary>
    /// <param name="testBinding">Whether to provoke a bind failure instead of a constraint failure.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InsertFailureReleasesStatement(bool testBinding)
    {
        const int limit = 1024;
        Batteries_V2.Init();
        var opened = raw.sqlite3_open(":memory:", out var db);
        try
        {
            await Assert.That(opened).IsEqualTo(raw.SQLITE_OK);
            var created = raw.sqlite3_exec(db, "CREATE TABLE pages(url TEXT, title TEXT CHECK (length(title) <= 5), body TEXT)");
            await Assert.That(created).IsEqualTo(raw.SQLITE_OK);
            if (testBinding)
            {
                _ = raw.sqlite3_limit(db, raw.SQLITE_LIMIT_LENGTH, limit);
            }

            SearchDocument[] rejected = [Doc(DocumentUrl, "Too long", testBinding ? new string('a', limit + 1) : "Body")];
            var error = await Assert.That(() => SqliteIndexWriter.InsertAll(db, rejected, true, [])).Throws<InvalidOperationException>();
            await Assert.That(error!.Message).Contains(testBinding ? "'bind text'" : "'insert step'");

            SearchDocument[] accepted = [Doc(DocumentUrl, "Short", "Body")];
            SqliteIndexWriter.InsertAll(db, accepted, true, []);
            var dropped = raw.sqlite3_exec(db, "DROP TABLE pages");
            await Assert.That(dropped).IsEqualTo(raw.SQLITE_OK);
        }
        finally
        {
            _ = raw.sqlite3_close_v2(db);
        }
    }

    /// <summary>Two builds of the same corpus produce byte-identical databases.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DeterministicOutput()
    {
        using TempDir dir = new();
        var a = Path.Combine(dir.Root, "a.db");
        var b = Path.Combine(dir.Root, "b.db");
        SearchDocument[] corpus =
            [Doc("/one.html", "One", "first page body"), Doc("/two.html", "Two", "second page body")];
        SqliteIndexWriter.Write(a, corpus, true);
        SqliteIndexWriter.Write(b, corpus, true);
        var bytesA = await File.ReadAllBytesAsync(a);
        var bytesB = await File.ReadAllBytesAsync(b);
        await Assert.That(bytesA.SequenceEqual(bytesB)).IsTrue();
    }

    /// <summary>Matches a rebuilt index against the source pages, not the indexer's filtering implementation.</summary>
    /// <param name="flags">Page-directory and slash choices.</param>
    /// <param name="indexFullBody">Whether the engine indexes long body tails.</param>
    /// <param name="cancellationToken">Cancellation for the current batch.</param>
    /// <returns>The asynchronous check.</returns>
    private static async Task AssertRebuiltIndexMatches(int[] flags, bool indexFullBody, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using TempDir dir = new();
        const string RetiredTerm = "retiredsample";
        const string HeadTerm = "modelhead";
        const string TailTerm = "modeltail";
        const int SentinelCount = 2;
        var engine = new SqliteEngine(["drafts/"u8.ToArray()], indexFullBody);
        var path = engine.Write(dir.Root, [Doc(DocumentUrl, "Retired", RetiredTerm)]);
        await Assert.That(QueryUrlsRanked(path.Value, RetiredTerm)).Contains(DocumentUrl);

        var expected = new HashSet<string>(flags.Length, StringComparer.Ordinal);
        var batch = new SearchDocument[flags.Length + SentinelCount];
        batch[0] = Doc("/not-borrowed-first.html", "Sentinel", RetiredTerm);
        batch[^1] = Doc("/not-borrowed-last.html", "Sentinel", RetiredTerm);
        var body = $"{HeadTerm} {new string('x', SqliteOptions.ExcerptByteLimit)} {TailTerm}";
        for (var i = 0; i < flags.Length; i++)
        {
            const int ExcludedFlag = 1;
            const int SlashFlag = 2;
            var excluded = (flags[i] & ExcludedFlag) != 0;
            var slash = (flags[i] & SlashFlag) != 0 ? "/" : string.Empty;
            var url = $"{slash}{(excluded ? "drafts" : "guide")}/entrée-{i.ToString(CultureInfo.InvariantCulture)}.html";
            batch[i + 1] = Doc(url, "Title", body);
            if (!excluded)
            {
                _ = expected.Add(url);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var rebuilt = ((ISearchSpanEngine)engine).Write(dir.Root, batch.AsSpan(1, flags.Length));
        await Assert.That(rebuilt).IsEqualTo(path);
        await Assert.That(QueryUrlsRanked(rebuilt.Value, RetiredTerm)).IsEmpty();
        var head = QueryUrlsRanked(rebuilt.Value, HeadTerm);
        await Assert.That(head.Count).IsEqualTo(expected.Count);
        await Assert.That(expected.SetEquals(head)).IsTrue();
        var tail = QueryUrlsRanked(rebuilt.Value, TailTerm);
        await Assert.That(tail.Count).IsEqualTo(indexFullBody ? expected.Count : 0);
        await Assert.That(!indexFullBody || expected.SetEquals(tail)).IsTrue();
    }

    /// <summary>Builds a <see cref="SearchDocument"/> from UTF-8-encoded fields.</summary>
    /// <param name="url">Root-relative URL.</param>
    /// <param name="title">Page title.</param>
    /// <param name="body">Body text.</param>
    /// <returns>The document.</returns>
    private static SearchDocument Doc(string url, string title, string body) =>
        new(Encoding.UTF8.GetBytes(url), Encoding.UTF8.GetBytes(title), Encoding.UTF8.GetBytes(body));

    /// <summary>Opens the database read-only and returns the URLs matching <paramref name="ftsQuery"/>, ranked by bm25.</summary>
    /// <param name="dbPath">Absolute path to the database.</param>
    /// <param name="ftsQuery">FTS5 MATCH expression.</param>
    /// <returns>Matching URLs in rank order.</returns>
    /// <exception cref="InvalidOperationException">The database could not be opened.</exception>
    private static List<string> QueryUrlsRanked(string dbPath, string ftsQuery)
    {
        Batteries_V2.Init();
        var rc = raw.sqlite3_open_v2(dbPath, out var db, raw.SQLITE_OPEN_READONLY, null);
        if (rc != raw.SQLITE_OK)
        {
            throw new InvalidOperationException($"open failed: {rc}");
        }

        try
        {
            _ = raw.sqlite3_prepare_v2(
                db,
                "SELECT url FROM pages WHERE pages MATCH ? ORDER BY bm25(pages, 10.0, 1.0)",
                out var stmt);
            try
            {
                _ = raw.sqlite3_bind_text(stmt, 1, ftsQuery);
                var urls = new List<string>();
                int step;
                while ((step = raw.sqlite3_step(stmt)) == raw.SQLITE_ROW)
                {
                    urls.Add(raw.sqlite3_column_text(stmt, 0).utf8_to_string());
                }

                if (step != raw.SQLITE_DONE)
                {
                    throw new InvalidOperationException($"MATCH failed: {step}");
                }

                return urls;
            }
            finally
            {
                _ = raw.sqlite3_finalize(stmt);
            }
        }
        finally
        {
            _ = raw.sqlite3_close_v2(db);
        }
    }

    /// <summary>Returns the stored UTF-8 bytes of the <c>body</c> column for <paramref name="url"/>.</summary>
    /// <param name="dbPath">Absolute path to the database.</param>
    /// <param name="url">Row URL to look up.</param>
    /// <returns>Stored body bytes.</returns>
    /// <exception cref="InvalidOperationException">The row is missing.</exception>
    private static byte[] StoredBody(string dbPath, string url)
    {
        Batteries_V2.Init();
        _ = raw.sqlite3_open_v2(dbPath, out var db, raw.SQLITE_OPEN_READONLY, null);
        try
        {
            _ = raw.sqlite3_prepare_v2(db, "SELECT CAST(body AS BLOB) FROM pages WHERE url = ?", out var stmt);
            try
            {
                _ = raw.sqlite3_bind_text(stmt, 1, url);
                if (raw.sqlite3_step(stmt) != raw.SQLITE_ROW)
                {
                    throw new InvalidOperationException($"No stored body for {url}.");
                }

                return raw.sqlite3_column_blob(stmt, 0).ToArray();
            }
            finally
            {
                _ = raw.sqlite3_finalize(stmt);
            }
        }
        finally
        {
            _ = raw.sqlite3_close_v2(db);
        }
    }
}
