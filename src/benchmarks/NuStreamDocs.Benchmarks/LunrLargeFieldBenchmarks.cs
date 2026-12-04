// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using NuStreamDocs.Search;
using NuStreamDocs.Search.Lunr;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures writing one large Lunr article with and without JSON escaping.</summary>
[DebuggerDisplay("LunrLargeFieldBenchmarks: {BodyBytes}, Escaped={Escaped}")]
[ShortRunJob]
[MemoryDiagnoser]
public class LunrLargeFieldBenchmarks
{
    /// <summary>Page size above the typical JSON write batch.</summary>
    private const int MediumBodyBytes = 128 * 1024;

    /// <summary>Page size representative of a long reference document.</summary>
    private const int LargeBodyBytes = 512 * 1024;

    /// <summary>Directory removed after the benchmark.</summary>
    private DirectoryPath _tempRoot;

    /// <summary>Index output reused for each invocation.</summary>
    private FilePath _path;

    /// <summary>Documents prepared outside the measured call.</summary>
    private SearchDocument[] _documents = [];

    /// <summary>Gets or sets the document's UTF-8 text length.</summary>
    [Params(MediumBodyBytes, LargeBodyBytes)]
    public int BodyBytes { get; set; }

    /// <summary>Gets or sets whether the text contains characters requiring JSON escapes.</summary>
    [Params(false, true)]
    public bool Escaped { get; set; }

    /// <summary>Prepares the input without measuring fixture allocation.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), StringCompose.Concat("smkd-lunr-large-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)));
        _ = Directory.CreateDirectory(_tempRoot);
        _path = _tempRoot.File("search_index.json");
        var pattern = Escaped ? "An API has <tags>, \"examples\", and \u00e9.\n"u8 : "An API has tags, examples, and details. "u8;
        var body = new byte[BodyBytes];
        for (var offset = 0; offset < body.Length; offset += pattern.Length)
        {
            pattern[..Math.Min(pattern.Length, body.Length - offset)].CopyTo(body.AsSpan(offset));
        }

        _documents = [new([.. "/reference.html"u8], [.. "Reference"u8], body)];
    }

    /// <summary>Removes the temporary index and its directory.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Cleanup() => Directory.Delete(_tempRoot, true);

    /// <summary>Writes the selected document through the public index writer.</summary>
    /// <returns>Path to the generated index.</returns>
    [Benchmark]
    public FilePath Write()
    {
        LunrIndexWriter.Write(_path, "en"u8, _documents);
        return _path;
    }
}
