// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Search.Sqlite;

/// <summary>SQLite/FTS5 <see cref="ISearchEngine"/> implementation — writes a single <c>search.db</c>.</summary>
/// <param name="excludePathPrefixes">UTF-8 root-relative URL prefixes whose pages are dropped from the index; empty indexes every page.</param>
/// <param name="indexFullBody">When true the full body text is stored; when false only a short leading excerpt.</param>
[System.Diagnostics.DebuggerDisplay("SqliteEngine: {FormatName}")]
public sealed class SqliteEngine(byte[][] excludePathPrefixes, bool indexFullBody) : ISearchSpanEngine
{
    /// <summary>UTF-8 root-relative URL prefixes whose pages are dropped from the index.</summary>
    private readonly byte[][] _excludePathPrefixes = excludePathPrefixes;

    /// <summary>Whether the full body text is stored in the index.</summary>
    private readonly bool _indexFullBody = indexFullBody;

    /// <inheritdoc/>
    public ReadOnlySpan<byte> FormatName => "sqlite"u8;

    /// <inheritdoc/>
    public ReadOnlySpan<byte> ManifestFileName => "/search.db"u8;

    /// <inheritdoc/>
    public FilePath Write(DirectoryPath searchRoot, SearchDocument[] documents)
    {
        var path = searchRoot.File("search.db");
        SqliteIndexWriter.Write(path, documents, _indexFullBody, _excludePathPrefixes);
        return path;
    }

    /// <inheritdoc/>
    FilePath ISearchSpanEngine.Write(DirectoryPath searchRoot, ReadOnlySpan<SearchDocument> documents)
    {
        var path = searchRoot.File("search.db");
        SqliteIndexWriter.WriteIndex(path, documents, _indexFullBody, _excludePathPrefixes);
        return path;
    }
}
