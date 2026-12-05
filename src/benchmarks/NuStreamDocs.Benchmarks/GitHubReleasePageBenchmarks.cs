// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.ContentLoader.GitHub;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures request construction, release decoding and changelog page materialization without network latency.</summary>
[DebuggerDisplay("GitHubReleasePageBenchmarks")]
[ShortRunJob]
[MemoryDiagnoser]
public class GitHubReleasePageBenchmarks : IDisposable
{
    /// <summary>Caller-owned transport that serves the captured release response.</summary>
    private readonly HttpClient _client = new(new ReleaseResponseHandler());

    /// <summary>Production release loader configured to use the captured response.</summary>
    private readonly GitHubReleasesContentLoader _loader;

    /// <summary>Initializes a new instance of the <see cref="GitHubReleasePageBenchmarks"/> class.</summary>
    public GitHubReleasePageBenchmarks() =>
        _loader = new([.. "example"u8], [.. "library"u8], "changes", [], () => _client, NullLogger.Instance);

    /// <summary>Verifies that mapped routes and notes come from the API response.</summary>
    /// <returns>The asynchronous setup.</returns>
    /// <exception cref="InvalidDataException">The releases did not become the expected changelog pages.</exception>
    [GlobalSetup]
    public async Task ValidateAsync()
    {
        var pages = await LoadReleases().ConfigureAwait(false);
        if (pages is not [var stable, var preview] || stable.RelativePath.Value != "changes/v1.0.md" || preview.RelativePath.Value != "changes/v2-beta.md"
            || stable.MarkdownBytes.AsSpan().IndexOf("Stable notes."u8) < 0 || preview.MarkdownBytes.AsSpan().IndexOf("Preview notes."u8) < 0)
        {
            throw new InvalidDataException("The release notes did not produce the expected changelog pages.");
        }
    }

    /// <summary>Releases the fixture-owned HTTP client.</summary>
    [GlobalCleanup]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Maps both a stable release and a prerelease into routed Markdown pages.</summary>
    /// <returns>The pages including release frontmatter and authored notes.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask<SyntheticPage[]> LoadReleases() => _loader.LoadAsync(default, CancellationToken.None);

    /// <summary>Releases the transport owned by this benchmark.</summary>
    /// <param name="disposing">Whether to release managed resources.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _client.Dispose();
        }
    }

    /// <summary>Returns a fixed GitHub Releases API response.</summary>
    private sealed class ReleaseResponseHandler : HttpMessageHandler
    {
        /// <summary>Encoded release response returned from each request.</summary>
        private static readonly byte[] Releases =
        [
            .. """
               [{"tag_name":"v1.0","name":"Stable","prerelease":false,"body":"Stable notes."},
                {"tag_name":"v2-beta","name":"Preview","prerelease":true,"body":"Preview notes."}]
               """u8
        ];

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = request.RequestUri?.AbsolutePath == "/repos/example/library/releases" ? HttpStatusCode.OK : HttpStatusCode.NotFound;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(Releases) });
        }
    }
}
