// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Common;
using SQLitePCL;

namespace NuStreamDocs.Search.Sqlite;

/// <summary>Builds the single <c>search.db</c> SQLite/FTS5 index consumed in the browser via sql.js-httpvfs.</summary>
public static class SqliteIndexWriter
{
    /// <summary>
    /// FTS5 schema: <c>url</c> is unindexed (returned verbatim); <c>title</c> is boosted via bm25; <c>body</c> carries the searchable
    /// text. The prefix index covers 2- and 3-character queries.
    /// </summary>
    private const string CreateTableSql =
        "CREATE VIRTUAL TABLE pages USING fts5(url UNINDEXED, title, body, tokenize = 'unicode61 remove_diacritics 2', prefix = '2 3');";

    /// <summary>INSERT statement bound once per document.</summary>
    private const string InsertSql = "INSERT INTO pages(url, title, body) VALUES(?, ?, ?);";

    /// <summary>One-based bind index of the <c>url</c> column.</summary>
    private const int UrlColumn = 1;

    /// <summary>One-based bind index of the <c>title</c> column.</summary>
    private const int TitleColumn = 2;

    /// <summary>One-based bind index of the <c>body</c> column.</summary>
    private const int BodyColumn = 3;

    /// <summary>Initializes static members of the <see cref="SqliteIndexWriter"/> class — wires up the bundled <c>e_sqlite3</c> provider.</summary>
    static SqliteIndexWriter() => Batteries_V2.Init();

    /// <summary>Writes <paramref name="documents"/> to a freshly built FTS5 database at <paramref name="path"/>.</summary>
    /// <param name="path">Absolute output path for <c>search.db</c>; an existing file is replaced.</param>
    /// <param name="documents">Documents in insertion order.</param>
    /// <param name="indexFullBody">When true the whole body text is stored; when false only a short leading excerpt (see <see cref="SqliteOptions.ExcerptByteLimit"/>).</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Write(in FilePath path, SearchDocument[] documents, bool indexFullBody) =>
        Write(path, documents, indexFullBody, []);

    /// <summary>Writes documents not matching an excluded URL prefix to a freshly built FTS5 database.</summary>
    /// <param name="path">Absolute output path for the database.</param>
    /// <param name="documents">Documents in insertion order.</param>
    /// <param name="indexFullBody">True to store the whole body, or false to store a short excerpt.</param>
    /// <param name="excludePrefixes">UTF-8 root-relative URL prefixes to exclude.</param>
    internal static void Write(in FilePath path, SearchDocument[] documents, bool indexFullBody, ReadOnlySpan<byte[]> excludePrefixes)
    {
        ArgumentException.ThrowIfNullOrEmpty(path.Value);
        ArgumentNullException.ThrowIfNull(documents);
        WriteIndex(path, documents, indexFullBody, excludePrefixes);
    }

    /// <summary>Writes a borrowed batch to a freshly built FTS5 database.</summary>
    /// <param name="path">Absolute output path for the database.</param>
    /// <param name="documents">Documents in insertion order.</param>
    /// <param name="indexFullBody">True to store the whole body, or false to store a short excerpt.</param>
    /// <param name="excludePrefixes">UTF-8 root-relative URL prefixes to exclude.</param>
    internal static void WriteIndex(in FilePath path, ReadOnlySpan<SearchDocument> documents, bool indexFullBody, ReadOnlySpan<byte[]> excludePrefixes)
    {
        ArgumentException.ThrowIfNullOrEmpty(path.Value);
        if (File.Exists(path.Value))
        {
            File.Delete(path.Value);
        }

        var opened = raw.sqlite3_open_v2(path.Value, out var db, raw.SQLITE_OPEN_READWRITE | raw.SQLITE_OPEN_CREATE, null);
        try
        {
            Check(opened, db, "open");
            Run(db, "PRAGMA journal_mode=MEMORY;");
            Run(db, "PRAGMA synchronous=OFF;");
            Run(db, CreateTableSql);
            Run(db, "BEGIN;");
            InsertAll(db, documents, indexFullBody, excludePrefixes);
            Run(db, "COMMIT;");
            Run(db, "INSERT INTO pages(pages) VALUES('optimize');");
            Run(db, "VACUUM;");
        }
        finally
        {
            _ = raw.sqlite3_close_v2(db);
        }
    }

    /// <summary>Returns the body prefix within the byte limit without splitting a UTF-8 character.</summary>
    /// <param name="text">Full body text bytes.</param>
    /// <param name="limit">Maximum length in bytes.</param>
    /// <returns>The excerpt of the body text.</returns>
    internal static ReadOnlySpan<byte> Excerpt(ReadOnlySpan<byte> text, int limit)
    {
        if (text.Length <= limit)
        {
            return text;
        }

        const byte ContinuationMask = 0b1100_0000;
        const byte ContinuationPrefix = 0b1000_0000;
        var completeLimit = limit;
        while (completeLimit > 0 && (text[completeLimit] & ContinuationMask) is ContinuationPrefix)
        {
            completeLimit--;
        }

        var end = completeLimit;
        while (end > 0 && !AsciiByteHelpers.IsAsciiWhitespace(text[end]))
        {
            end--;
        }

        return text[..(end is 0 ? completeLimit : end)];
    }

    /// <summary>Binds and steps the INSERT statement once per document, inside the caller's transaction.</summary>
    /// <param name="db">Open database handle.</param>
    /// <param name="documents">Documents in insertion order.</param>
    /// <param name="indexFullBody">When true the whole body text is stored; when false only a short leading excerpt.</param>
    /// <param name="excludePrefixes">UTF-8 root-relative URL prefixes to exclude.</param>
    internal static void InsertAll(sqlite3 db, ReadOnlySpan<SearchDocument> documents, bool indexFullBody, ReadOnlySpan<byte[]> excludePrefixes)
    {
        Check(raw.sqlite3_prepare_v2(db, InsertSql, out var stmt), db, "prepare insert");
        try
        {
            var excerptLimit = SqliteOptions.ExcerptByteLimit;
            for (var i = 0; i < documents.Length; i++)
            {
                var doc = documents[i];
                if (!excludePrefixes.IsEmpty && StartsWithAny(doc.RelativeUrl, excludePrefixes))
                {
                    continue;
                }

                BindText(db, stmt, UrlColumn, doc.RelativeUrl);
                BindText(db, stmt, TitleColumn, doc.Title);
                BindText(db, stmt, BodyColumn, indexFullBody ? doc.Text : Excerpt(doc.Text, excerptLimit));
                if (raw.sqlite3_step(stmt) != raw.SQLITE_DONE)
                {
                    throw Fail(db, "insert step");
                }

                _ = raw.sqlite3_reset(stmt);
                _ = raw.sqlite3_clear_bindings(stmt);
            }
        }
        finally
        {
            _ = raw.sqlite3_finalize(stmt);
        }
    }

    /// <summary>Tests whether the relative URL starts with an excluded prefix.</summary>
    /// <param name="url">Root-relative URL bytes.</param>
    /// <param name="prefixes">UTF-8 prefixes written without a leading slash.</param>
    /// <returns>True when a prefix matches.</returns>
    private static bool StartsWithAny(ReadOnlySpan<byte> url, ReadOnlySpan<byte[]> prefixes)
    {
        var relativeUrl = url is [(byte)'/', ..] ? url[1..] : url;
        for (var i = 0; i < prefixes.Length; i++)
        {
            if (relativeUrl.StartsWith(prefixes[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Binds <paramref name="value"/> as UTF-8 text to bind index <paramref name="index"/> of <paramref name="stmt"/>.</summary>
    /// <param name="db">Open database handle, used to read the error message.</param>
    /// <param name="stmt">Prepared statement.</param>
    /// <param name="index">One-based bind index.</param>
    /// <param name="value">UTF-8 bytes to bind.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void BindText(sqlite3 db, sqlite3_stmt stmt, int index, ReadOnlySpan<byte> value) =>
        Check(raw.sqlite3_bind_text(stmt, index, value), db, "bind text");

    /// <summary>Runs a single SQL statement, throwing on a non-success result code.</summary>
    /// <param name="db">Open database handle.</param>
    /// <param name="sql">SQL text.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Run(sqlite3 db, ApiCompatString sql) => Check(raw.sqlite3_exec(db, sql), db, sql);

    /// <summary>Throws an <see cref="InvalidOperationException"/> when <paramref name="rc"/> is not a success code.</summary>
    /// <param name="rc">Result code returned by a SQLite call.</param>
    /// <param name="db">Open database handle, used to read the error message.</param>
    /// <param name="what">Short label of the operation, included in the thrown message.</param>
    private static void Check(int rc, sqlite3 db, ApiCompatString what)
    {
        if (rc is raw.SQLITE_OK)
        {
            return;
        }

        throw Fail(db, what);
    }

    /// <summary>Builds the exception for a failed SQLite call.</summary>
    /// <param name="db">Open database handle, used to read the error message.</param>
    /// <param name="what">Short label of the operation that failed.</param>
    /// <returns>The exception to throw.</returns>
    private static InvalidOperationException Fail(sqlite3 db, ApiCompatString what) =>
        new(StringCompose.Concat("SQLite error during '", what, "': ", raw.sqlite3_errmsg(db).utf8_to_string()));
}
