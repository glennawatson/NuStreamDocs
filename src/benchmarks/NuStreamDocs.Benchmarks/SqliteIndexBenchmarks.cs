// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Search;
using NuStreamDocs.Search.Sqlite;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures building an on-disk SQLite search index with full bodies or excerpts.</summary>
[DebuggerDisplay("SqliteIndexBenchmarks: DocumentCount={DocumentCount}, FullBody={FullBody}")]
[ShortRunJob]
[MemoryDiagnoser]
public class SqliteIndexBenchmarks
{
    /// <summary>Number of documents in the small input.</summary>
    private const int SmallDocumentCount = 32;

    /// <summary>Number of documents in the large input.</summary>
    private const int LargeDocumentCount = 512;

    /// <summary>Repeats the sample sentence to make a body longer than the excerpt limit.</summary>
    private const int BodyRepetitions = 256;

    /// <summary>Documents already encoded as UTF-8.</summary>
    private SearchDocument[] _documents = [];

    /// <summary>Index engine configured for the selected options.</summary>
    private SqliteEngine _engine = null!;

    /// <summary>Private output directory for this benchmark case.</summary>
    private DirectoryPath _output;

    /// <summary>Gets or sets the number of input documents.</summary>
    [Params(SmallDocumentCount, LargeDocumentCount)]
    public int DocumentCount { get; set; }

    /// <summary>Gets or sets whether to store full document bodies.</summary>
    [Params(false, true)]
    public bool FullBody { get; set; }

    /// <summary>Gets or sets whether to exclude documents under the API prefix.</summary>
    [Params(false, true)]
    public bool ExcludeApi { get; set; }

    /// <summary>Builds the fixture and creates an empty output directory.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _output = Path.Combine(Path.GetTempPath(), StringCompose.Concat("nustreamdocs-sqlite-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)));
        _ = Directory.CreateDirectory(_output);
        _engine = new(ExcludeApi ? ["api/"u8.ToArray()] : [], FullBody);

        var sentence = "The searchable guide describes indexing, filtering, and document excerpts.\n"u8;
        var body = new byte[sentence.Length * BodyRepetitions];
        for (var offset = 0; offset < body.Length; offset += sentence.Length)
        {
            sentence.CopyTo(body.AsSpan(offset));
        }

        var title = "Searchable reference"u8.ToArray();
        _documents = new SearchDocument[DocumentCount];
        for (var i = 0; i < _documents.Length; i++)
        {
            var prefix = (i & 1) is 0 ? "/guide/page-" : "/api/page-";
            var url = Encoding.UTF8.GetBytes(StringCompose.ConcatInt(prefix, i, ".html"));
            _documents[i] = new(url, title, body);
        }
    }

    /// <summary>Deletes the benchmark's output directory and built index.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => Directory.Delete(_output, true);

    /// <summary>Writes the FTS5 database through the search engine.</summary>
    /// <returns>Path to the written search index.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public FilePath Write() => _engine.Write(_output, _documents);
}
