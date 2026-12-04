// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using NuStreamDocs.Common;

namespace NuStreamDocs.Search.Lunr;

/// <summary>Lunr-format <see cref="ISearchEngine"/> implementation.</summary>
/// <param name="language">UTF-8 Lunr language code.</param>
/// <param name="extraStopwords">UTF-8 stopwords surfaced to the runtime.</param>
[System.Diagnostics.DebuggerDisplay("LunrEngine: {FormatName}")]
public sealed class LunrEngine(byte[] language, byte[][] extraStopwords) : ISearchSpanEngine
{
    /// <summary>UTF-8 Lunr language code emitted into the <c>config</c> block.</summary>
    private readonly byte[] _language = language;

    /// <summary>Extra stopwords emitted into the <c>config</c> block.</summary>
    private readonly byte[][] _extraStopwords = extraStopwords;

    /// <inheritdoc/>
    public ReadOnlySpan<byte> FormatName => "lunr"u8;

    /// <inheritdoc/>
    public ReadOnlySpan<byte> ManifestFileName => "/search_index.json"u8;

    /// <inheritdoc/>
    public FilePath Write(DirectoryPath searchRoot, SearchDocument[] documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        return WriteIndex(searchRoot, documents);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    FilePath ISearchSpanEngine.Write(DirectoryPath searchRoot, ReadOnlySpan<SearchDocument> documents) => WriteIndex(searchRoot, documents);

    /// <summary>Writes the supplied documents to the Lunr manifest.</summary>
    /// <param name="searchRoot">Index directory.</param>
    /// <param name="documents">Documents in index order.</param>
    /// <returns>The manifest path.</returns>
    private FilePath WriteIndex(DirectoryPath searchRoot, ReadOnlySpan<SearchDocument> documents)
    {
        var path = searchRoot.File("search_index.json");
        LunrIndexWriter.WriteIndex(path, _language, documents, _extraStopwords);
        return path;
    }
}
