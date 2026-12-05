// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using CsCheck;
using NuStreamDocs.Common;

namespace NuStreamDocs.Fonts.Tests;

/// <summary>Coverage for <see cref="FontDownloadCache"/> (no live network).</summary>
public class FontDownloadCacheTests
{
    /// <summary>Resource location used only with a fake HTTP handler.</summary>
    private const string FontUrl = "https://example.test/font.woff2";

    /// <summary>Environment variable selecting the default font cache.</summary>
    private const string CacheVariable = "NUSTREAMDOCS_FONTS_CACHE";

    /// <summary>Distinct remote faces retain their exact original payload across independent offline cache instances.</summary>
    /// <param name="cancellationToken">Cancels cache reads and writes.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedRemoteFacesRemainAvailableOffline(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaximumBytes = 96;
        await Gen.Select(Gen.Byte.Array[1, MaximumBytes], Gen.Byte.Array[1, MaximumBytes]).SampleAsync(
            async (first, second) =>
            {
                using TempDir dir = new();
                const string OtherUrl = $"{FontUrl}?variant=bold";
                var requests = 0;
                using FontHttpFixture http = new((request, _) =>
                {
                    requests++;
                    var data = request.RequestUri!.AbsoluteUri == FontUrl ? first : second;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
                });
                var online = new FontDownloadCache(dir.Root, false, http.Client);
                _ = await online.GetAsync(FontUrl, cancellationToken);
                _ = await online.GetAsync(OtherUrl, cancellationToken);
                var offline = new FontDownloadCache(dir.Root, true, http.Client);
                var secondRead = await offline.GetAsync(OtherUrl, cancellationToken);
                var firstRead = await offline.GetAsync(FontUrl, cancellationToken);
                const int DistinctFaces = 2;
                return requests == DistinctFaces && firstRead.AsSpan().SequenceEqual(first) && secondRead.AsSpan().SequenceEqual(second);
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>A pre-populated cache file is returned without any network access.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReturnsCachedBytes()
    {
        using TempDir dir = new();
        var cache = new FontDownloadCache(dir.Root, true);
        byte[] payload = [1, 2, 3, 4, 5];
        await File.WriteAllBytesAsync(cache.CacheFilePath("https://example.test/font.woff2"), payload);
        var got = await cache.GetAsync("https://example.test/font.woff2", CancellationToken.None);
        await Assert.That(got.SequenceEqual(payload)).IsTrue();
    }

    /// <summary>An offline-mode miss throws <see cref="FontDownloadException"/>.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OfflineMissThrows()
    {
        using TempDir dir = new();
        var cache = new FontDownloadCache(dir.Root, true);
        var threw = false;
        try
        {
            _ = await cache.GetAsync("https://example.test/missing.woff2", CancellationToken.None);
        }
        catch (FontDownloadException)
        {
            threw = true;
        }

        await Assert.That(threw).IsTrue();
    }

    /// <summary>Only the first request hits HTTP and its bytes become available offline.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DownloadPersistsBytesForAnOfflineBuild(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        byte[] payload = [7, 8, 9];
        var requests = 0;
        using FontHttpFixture http = new((request, _) =>
        {
            AssertFontRequest(request);
            requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
        });
        var online = new FontDownloadCache(dir.Root, false, http.Client);
        var offline = new FontDownloadCache(dir.Root, true);

        var onlineBytes = await online.GetAsync(FontUrl, cancellationToken);
        var offlineBytes = await offline.GetAsync(FontUrl, cancellationToken);
        await Assert.That(onlineBytes.SequenceEqual(payload)).IsTrue();
        await Assert.That(offlineBytes.SequenceEqual(payload)).IsTrue();
        await Assert.That(requests).IsEqualTo(1);
        await Assert.That(Directory.GetFiles(dir.Root).SequenceEqual([online.CacheFilePath(FontUrl)])).IsTrue();
    }

    /// <summary>HTTP failures keep their cause and leave no partial file.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task FailedResponseLeavesCacheEmpty(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        using FontHttpFixture http = new(static (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        var cache = new FontDownloadCache(dir.Root, false, http.Client);
        var error = await Assert.That(() => cache.GetAsync(FontUrl, cancellationToken)).Throws<FontDownloadException>();
        await Assert.That(error!.InnerException).IsTypeOf<HttpRequestException>();
        await Assert.That(Directory.GetFileSystemEntries(dir.Root)).IsEmpty();
    }

    /// <summary>A second writer cannot overwrite a font that another build publishes while HTTP is in progress.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ExistingEntryWinsWhileAnotherDownloadIsInFlight(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        byte[] downloaded = [1];
        byte[] cached = [2];
        var cacheFile = new FontDownloadCache(dir.Root, true).CacheFilePath(FontUrl);
        using FontHttpFixture http = new(async (_, token) =>
        {
            await File.WriteAllBytesAsync(cacheFile, cached, token);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(downloaded) };
        });
        var cache = new FontDownloadCache(dir.Root, false, http.Client);
        var downloadedBytes = await cache.GetAsync(FontUrl, cancellationToken);
        var cachedBytes = await File.ReadAllBytesAsync(cacheFile, cancellationToken);
        await Assert.That(downloadedBytes.SequenceEqual(downloaded)).IsTrue();
        await Assert.That(cachedBytes.SequenceEqual(cached)).IsTrue();
        await Assert.That(Directory.GetFiles(dir.Root).SequenceEqual([cacheFile])).IsTrue();
    }

    /// <summary>A collision during publication leaves no temporary font file behind.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ABlockedPublicationStillReturnsContent(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        byte[] bytes = [1, 4];
        using FontHttpFixture http = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }));
        var cache = new FontDownloadCache(dir.Root, false, http.Client);
        var cachePath = cache.CacheFilePath(FontUrl);
        _ = Directory.CreateDirectory(cachePath);

        var downloaded = await cache.GetAsync(FontUrl, cancellationToken);
        await Assert.That(downloaded.SequenceEqual(bytes)).IsTrue();
        await Assert.That(Directory.Exists(cachePath)).IsTrue();
        await Assert.That(Directory.GetFiles(dir.Root)).IsEmpty();
    }

    /// <summary>A temporarily locked cache entry is an offline miss, not a successful partial read.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task LockedCacheEntryIsTreatedAsAMiss(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var cache = new FontDownloadCache(dir.Root, true);
        await using var locked = File.Open(cache.CacheFilePath(FontUrl), FileMode.Create, FileAccess.Write, FileShare.None);
        await Assert.That(() => cache.GetAsync(FontUrl, cancellationToken)).Throws<FontDownloadException>();
    }

    /// <summary>A configured cache root takes precedence over the shared temporary directory.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [NotInParallel]
    public async Task DefaultLocationHonorsTheEnvironment()
    {
        using TempDir dir = new();
        var previous = Environment.GetEnvironmentVariable(CacheVariable);
        try
        {
            Environment.SetEnvironmentVariable(CacheVariable, dir.Root);
            var configured = new FontDownloadCache(default, true).CacheFilePath(FontUrl);
            await Assert.That(Path.GetDirectoryName(configured.Value)).IsEqualTo(dir.Root);

            Environment.SetEnvironmentVariable(CacheVariable, null);
            var defaultPath = new FontDownloadCache(default, true).CacheFilePath(FontUrl);
            await Assert.That(Path.GetDirectoryName(defaultPath.Value)).IsEqualTo(Path.Combine(Path.GetTempPath(), "nustreamdocs-fonts-cache"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(CacheVariable, previous);
        }
    }

    /// <summary>The parameterless exception can be used without wrapping an HTTP failure.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task DefaultFontFailureHasNoCause()
    {
        FontDownloadException failure = new();
        await Assert.That(failure.InnerException).IsNull();
    }

    /// <summary>A reader denied access to a real cache entry reports a miss.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task ReadAccessDenialLeavesTheEntryAlone(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var path = new FontDownloadCache(dir.Root, true).CacheFilePath(FontUrl);
        await File.WriteAllTextAsync(path, "cached font", cancellationToken);
        var missing = await FontDownloadCache.TryReadCachedAsync(
            path,
            static (_, _) => Task.FromException<byte[]>(new UnauthorizedAccessException()),
            cancellationToken);
        await Assert.That(missing).IsNull();
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("cached font");
    }

    /// <summary>A denied rename cleans up the exact temporary file written by the cache.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task PublicationAccessDenialCleansUpTheTemporaryFile(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var path = new FontDownloadCache(dir.Root, true).CacheFilePath(FontUrl);
        var temporaryFileWasWritten = false;
        await FontDownloadCache.PersistAsync(
            dir.Root,
            path,
            [1],
            (temporaryPath, destination) =>
            {
                temporaryFileWasWritten = File.Exists(temporaryPath) && path == destination;
                throw new UnauthorizedAccessException();
            },
            cancellationToken);

        await Assert.That(temporaryFileWasWritten).IsTrue();
        await Assert.That(Directory.GetFileSystemEntries(dir.Root)).IsEmpty();
    }

    /// <summary>Best-effort cleanup cannot hide the original cache operation result.</summary>
    /// <param name="accessDenied">Whether the deletion fails due to access denial rather than an I/O error.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FailedTemporaryDeletionIsTolerated(bool accessDenied)
    {
        using TempDir dir = new();
        var path = new FontDownloadCache(dir.Root, true).CacheFilePath(FontUrl);
        FilePath attempted = default;
        FontDownloadCache.DeleteQuietly(path, file =>
        {
            attempted = file;
            throw accessDenied ? new UnauthorizedAccessException() : new IOException();
        });

        await Assert.That(attempted).IsEqualTo(path);
    }

    /// <summary>Checks the request target without contacting a live host.</summary>
    /// <param name="request">Intercepted request.</param>
    /// <exception cref="InvalidOperationException">The target was not the expected URL.</exception>
    private static void AssertFontRequest(HttpRequestMessage request)
    {
        if (request.RequestUri?.AbsoluteUri != FontUrl)
        {
            throw new InvalidOperationException("The cache requested an unexpected URL.");
        }
    }

    /// <summary>Owns a client that returns synthetic HTTP responses without opening a connection.</summary>
    /// <param name="respond">Factory for one response.</param>
    private sealed class FontHttpFixture(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : IDisposable
    {
        /// <summary>Gets the caller-owned client.</summary>
        public HttpClient Client { get; } = new(new ResponseHandler(respond));

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => Client.Dispose();

        /// <summary>Handles requests using only the response supplied by the test.</summary>
        /// <param name="respond">Factory for one response.</param>
        private sealed class ResponseHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
        {
            /// <inheritdoc />
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return respond(request, cancellationToken);
            }
        }
    }
}
