// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.GitInfo;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the Git metadata parser without including subprocess startup or disk I/O.</summary>
[DebuggerDisplay("GitLogBenchmarks: CommitCount={CommitCount}")]
[ShortRunJob]
[MemoryDiagnoser]
public class GitLogBenchmarks
{
    /// <summary>Small captured-history size.</summary>
    private const int SmallHistory = 8;

    /// <summary>Larger history size.</summary>
    private const int LargeHistory = 128;

    /// <summary>Estimated bytes per commit in the generated log.</summary>
    private const int BytesPerCommit = 88;

    /// <summary>Destination for one annotated article at a time.</summary>
    private readonly ArrayBufferWriter<byte> _page = new();

    /// <summary>Git log bytes in the format used by the production provider.</summary>
    private byte[] _history = [];

    /// <summary>Revision and contributor data for the distinct pages in the history.</summary>
    private GitPageMetadata[] _metadata = [];

    /// <summary>Gets or sets the number of commits touching both shared and distinct files.</summary>
    [Params(SmallHistory, LargeHistory)]
    public int CommitCount { get; set; }

    /// <summary>Generates the machine-readable log before measurement.</summary>
    /// <exception cref="InvalidDataException">History did not yield the configured dates and contributor footer.</exception>
    [GlobalSetup]
    public void Setup()
    {
        StringBuilder history = new(CommitCount * BytesPerCommit);
        for (var i = 0; i < CommitCount; i++)
        {
            var author = (i & 1) is 0 ? "Contributor A" : "Contributor B";
            _ = history.Append("\u001e2026-01-08\u001f").Append(author).Append("\n\ndocs/index.md\ndocs/section-").Append(i).Append(".md\n");
        }

        _history = Encoding.UTF8.GetBytes(history.ToString());
        _metadata = [.. GitLogParser.ParseLog(_history, GitInfoOptions.DefaultMaxContributors).Values];
        _ = RenderHistory();
        if (_metadata.Length != CommitCount + 1 || _page.WrittenSpan.IndexOf("dcterms.modified\" content=\"2026-01-08"u8) < 0
            || _page.WrittenSpan.IndexOf("Contributor "u8) < 0)
        {
            throw new InvalidDataException("Git history did not enrich the published pages.");
        }
    }

    /// <summary>Builds the per-file date and contributor lookup.</summary>
    /// <returns>Number of known file paths.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Parse() => GitLogParser.ParseLog(_history, GitInfoOptions.DefaultMaxContributors).Count;

    /// <summary>Emits the revision meta tag and contributor footer for each distinct page.</summary>
    /// <returns>Combined size of the annotated articles.</returns>
    [Benchmark]
    public int RenderHistory()
    {
        var total = 0;
        foreach (var metadata in _metadata)
        {
            _page.ResetWrittenCount();
            GitInfoHtmlRewriter.RewritePage("<html><head></head><body><article>Guide</article></body></html>"u8, metadata, GitInfoOptions.Default, _page);
            total += _page.WrittenCount;
        }

        return total;
    }
}
