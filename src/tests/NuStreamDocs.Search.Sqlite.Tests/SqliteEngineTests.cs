// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using SQLitePCL;

namespace NuStreamDocs.Search.Sqlite.Tests;

/// <summary>Coverage for <see cref="SqliteEngine"/> — exclude-prefix filtering and manifest metadata.</summary>
public class SqliteEngineTests
{
    /// <summary>FormatName and ManifestFileName are the expected literals.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MetadataLiterals()
    {
        var e = new SqliteEngine([], true);
        await Assert.That(Encoding.UTF8.GetString(e.FormatName)).IsEqualTo("sqlite");
        await Assert.That(Encoding.UTF8.GetString(e.ManifestFileName)).IsEqualTo("/search.db");
    }

    /// <summary>Excluded prefixes match with or without a URL slash and do not reorder the remaining rows.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExcludePrefixDropsPages()
    {
        using TempDir dir = new();
        var e = new SqliteEngine([[.. "api/"u8], [.. "drafts/"u8]], true);
        var manifest = e.Write(
            dir.Root,
            [Doc("/guide/z.html"), Doc("/api/Foo.html"), Doc("api/Bar.html"), Doc("/drafts/work.html"), Doc(string.Empty), Doc("/guide/a.html")]);
        await Assert.That(File.Exists(manifest.Value)).IsTrue();

        Batteries_V2.Init();
        _ = raw.sqlite3_open_v2(manifest.Value, out var db, raw.SQLITE_OPEN_READONLY, null);
        try
        {
            _ = raw.sqlite3_prepare_v2(db, "SELECT url FROM pages ORDER BY rowid", out var stmt);
            try
            {
                var urls = new List<string>();
                while (raw.sqlite3_step(stmt) == raw.SQLITE_ROW)
                {
                    urls.Add(raw.sqlite3_column_text(stmt, 0).utf8_to_string());
                }

                await Assert.That(urls.SequenceEqual(["/guide/z.html", string.Empty, "/guide/a.html"])).IsTrue();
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

    /// <summary>Builds a <see cref="SearchDocument"/> with a fixed title/body and the given URL.</summary>
    /// <param name="url">Root-relative URL.</param>
    /// <returns>The document.</returns>
    private static SearchDocument Doc(string url) =>
        new(Encoding.UTF8.GetBytes(url), "T"u8.ToArray(), "indexed body text"u8.ToArray());
}
