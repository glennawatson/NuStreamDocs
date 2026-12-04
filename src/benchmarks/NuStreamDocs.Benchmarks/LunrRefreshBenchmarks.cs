// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using NuStreamDocs.Common;
using RefreshCommand = NuStreamDocs.Search.Lunr.Refresh.Program;

namespace NuStreamDocs.Benchmarks;

/// <summary>Measures the Lunr refresh command against an offline package response.</summary>
[DebuggerDisplay("Lunr refresh fixture: {_sourceRoot}")]
[ShortRunJob]
[MemoryDiagnoser]
public class LunrRefreshBenchmarks
{
    /// <summary>Size of the supplied JavaScript payload.</summary>
    private const int AssetSize = 32_768;

    /// <summary>Version read by the command's option parser.</summary>
    private const string Version = "3.0.0-beta.1";

    /// <summary>Workspace holding a temporary source tree.</summary>
    private DirectoryPath _workspace;

    /// <summary>Source directory from which the command resolves its output.</summary>
    private DirectoryPath _sourceRoot;

    /// <summary>Arguments for writing the vendored asset.</summary>
    private string[] _arguments = [];

    /// <summary>Client configured by the real command with the fixture transport.</summary>
    private HttpClient? _client;

    /// <summary>Gets the configured client for the command without a delegate allocation per refresh.</summary>
    private Func<HttpClient>? _getClient;

    /// <summary>Creates an offline response and verifies that the command writes it unchanged.</summary>
    /// <returns>A task representing fixture setup.</returns>
    /// <exception cref="InvalidOperationException">The command failed or did not preserve the fixture payload.</exception>
    [GlobalSetup]
    public async Task GlobalSetup()
    {
        _workspace = Directory.CreateTempSubdirectory("nustreamdocs-lunr-benchmark-").FullName;
        _sourceRoot = _workspace / "src";
        var asset = new byte[AssetSize];
        asset.AsSpan().Fill((byte)' ');
        "var lunr = {};"u8.CopyTo(asset);
        try
        {
            _ = _sourceRoot.Create();
            var destination = _sourceRoot.File("lunr.min.js");
            _arguments = ["--version", Version, "--output", destination];
            var client = RefreshCommand.CreateClient(new OfflineTransport(asset));
            _client = client;
            _getClient = () => client;

            if (await RefreshAsset().ConfigureAwait(false) != 0
                || !(await File.ReadAllBytesAsync(destination, CancellationToken.None).ConfigureAwait(false)).AsSpan().SequenceEqual(asset))
            {
                throw new InvalidOperationException("The Lunr command did not write the original fixture payload.");
            }
        }
        catch
        {
            GlobalCleanup();
            throw;
        }
    }

    /// <summary>Disposes the fixture transport and removes the written asset.</summary>
    [GlobalCleanup]
    public void GlobalCleanup()
    {
        _client?.Dispose();
        if (Directory.Exists(_workspace))
        {
            Directory.Delete(_workspace, recursive: true);
        }
    }

    /// <summary>Downloads the fixture through HttpClient, hashes it, and writes it to disk.</summary>
    /// <returns>The command exit code.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<int> RefreshAsset() =>
        RefreshCommand.RunAsync(_arguments, _sourceRoot, _getClient!, TextWriter.Null, TextWriter.Null, CancellationToken.None);

    /// <summary>Responds to the pinned package request without opening a connection.</summary>
    /// <param name="asset">Response payload.</param>
    private sealed class OfflineTransport(byte[] asset) : HttpMessageHandler
    {
        /// <summary>Expected request URI for the fixture version.</summary>
        private static readonly Uri AssetUri = new($"https://cdn.jsdelivr.net/npm/lunr@{Version}/lunr.min.js");

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request.Method != HttpMethod.Get || request.RequestUri != AssetUri)
            {
                throw new InvalidOperationException($"Unexpected Lunr fixture request: {request.RequestUri}");
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(asset) });
        }
    }
}
