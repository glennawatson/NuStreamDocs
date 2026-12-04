// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Common;

namespace NuStreamDocs.Search;

/// <summary>A search index engine that can write from a borrowed document batch.</summary>
public interface ISearchSpanEngine : ISearchEngine
{
    /// <summary>Writes the engine-specific index files from sorted, filtered documents.</summary>
    /// <param name="searchRoot">Absolute path to the index directory.</param>
    /// <param name="documents">Documents to read during this call.</param>
    /// <returns>The primary manifest path, or an empty path when there is no manifest.</returns>
    FilePath Write(DirectoryPath searchRoot, ReadOnlySpan<SearchDocument> documents);
}
