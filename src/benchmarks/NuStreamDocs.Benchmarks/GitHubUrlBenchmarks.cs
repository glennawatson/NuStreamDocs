// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.ContentLoader.GitHub;

namespace NuStreamDocs.Benchmarks;

/// <summary>
/// Cost of assembling a GitHub REST / raw-content URL — byte fragments into an
/// <c>ArrayBufferWriter&lt;byte&gt;</c> then materialised as a <c>UrlPath</c>. Called once per repo
/// (the tree API) and once per pulled Markdown file (raw content), so it scales with the file count.
/// </summary>
[ShortRunJob]
[MemoryDiagnoser]
[DebuggerDisplay("GitHubUrlBenchmarks: RawUrlBytes={_rawUrlWriter.WrittenCount}")]
public class GitHubUrlBenchmarks
{
    /// <summary>A representative repository reference.</summary>
    private static readonly GitHubRepoRef Repo = new([.. "acme"u8], [.. "widgets"u8], [.. "main"u8]);

    /// <summary>Reusable URL scratch buffer, as used by the tree reader.</summary>
    private readonly ArrayBufferWriter<byte> _rawUrlWriter = new();

    /// <summary>Gets a representative deep blob path.</summary>
    private static ReadOnlySpan<byte> BlobPath => "docs/guide/getting-started/installation.md"u8;

    /// <summary>Builds the recursive git-tree API URL.</summary>
    /// <returns>The URL length.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int TreeApiUrl() => GitHubUrls.TreeApiUrl(in Repo).Value.Length;

    /// <summary>Builds a raw-content URL for a blob path.</summary>
    /// <returns>The URL length.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Benchmark]
    public int RawFileUrl() => GitHubUrls.RawFileUrl(in Repo, BlobPath, _rawUrlWriter).Value.Length;
}
