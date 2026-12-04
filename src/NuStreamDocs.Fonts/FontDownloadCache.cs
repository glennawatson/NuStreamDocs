// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Fonts;

/// <summary>A content-addressed on-disk cache for downloaded font files and stylesheets, so a second build (or warm CI) needs no network.</summary>
[System.Diagnostics.DebuggerDisplay("FontDownloadCache: {_cacheDirectory}")]
public sealed class FontDownloadCache
{
    /// <summary>Number of hash bytes used in a cache filename (16 bytes → 32 hex chars).</summary>
    private const int FilenameHashBytes = 16;

    /// <summary>
    /// Name of the environment variable that overrides the default cache root — lets parallel builds
    /// (or concurrent test processes) keep separate cache directories instead of contending on one.
    /// </summary>
    private const string CacheDirectoryEnvironmentVariable = "NUSTREAMDOCS_FONTS_CACHE";

    /// <summary>Shared HTTP client; a desktop User-Agent makes the Google <c>css2</c> API return woff2.</summary>
    private static readonly HttpClient Client = CreateClient();

    /// <summary>Deletes the temporary download left by a failed cache publication.</summary>
    private static readonly Action<FilePath> DeleteFile = static path => File.Delete(path);

    /// <summary>Cache root directory.</summary>
    private readonly DirectoryPath _cacheDirectory;

    /// <summary>When true, a cache miss is an error instead of a download.</summary>
    private readonly bool _offline;

    /// <summary>HTTP client used to download resources on a cache miss.</summary>
    private readonly HttpClient _httpClient;

    /// <summary>Initializes a new instance of the <see cref="FontDownloadCache"/> class.</summary>
    /// <param name="cacheDirectory">Cache root; when empty, the <c>NUSTREAMDOCS_FONTS_CACHE</c> environment variable is used, falling back to a directory under the temp path.</param>
    /// <param name="offline">When true, a cache miss throws instead of downloading.</param>
    public FontDownloadCache(in DirectoryPath cacheDirectory, bool offline)
        : this(cacheDirectory, offline, Client)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="FontDownloadCache"/> class with a caller-owned HTTP client.</summary>
    /// <param name="cacheDirectory">Cache root, or empty to use the default location.</param>
    /// <param name="offline">Whether downloads are disabled.</param>
    /// <param name="httpClient">Client to use on misses.</param>
    internal FontDownloadCache(in DirectoryPath cacheDirectory, bool offline, HttpClient httpClient)
    {
        _cacheDirectory = cacheDirectory.IsEmpty ? ResolveDefaultDirectory() : cacheDirectory;
        _offline = offline;
        _httpClient = httpClient;
    }

    /// <summary>Returns the bytes at <paramref name="url"/>, fetching and caching them on a miss.</summary>
    /// <param name="url">Absolute URL.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resource bytes.</returns>
    /// <exception cref="FontDownloadException">On an offline-mode miss or a network/HTTP failure.</exception>
    public async Task<byte[]> GetAsync(ApiCompatString url, CancellationToken cancellationToken)
    {
        var path = CacheFilePath(url);
        var cached = await TryReadCachedAsync(path, static (file, token) => File.ReadAllBytesAsync(file, token), cancellationToken)
            .ConfigureAwait(false);
        if (cached is not null)
        {
            return cached;
        }

        if (_offline)
        {
            throw new FontDownloadException(
                StringCompose.Concat(
                    "Font resource not in the cache and offline mode is enabled: ",
                    url,
                    " — run once online to populate the cache."));
        }

        byte[] bytes;
        try
        {
            using var response = await _httpClient
                .GetAsync(new Uri(url.ToStringValue(), UriKind.Absolute), cancellationToken)
                .ConfigureAwait(false);
            _ = response.EnsureSuccessStatusCode();
            bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new FontDownloadException(StringCompose.Concat("Failed to download font resource: ", url), ex);
        }

        await PersistAsync(_cacheDirectory, path, bytes, static (source, destination) => File.Move(source, destination), cancellationToken)
            .ConfigureAwait(false);
        return bytes;
    }

    /// <summary>Reads a cached entry, tolerating a concurrent writer (returns null so the caller re-fetches).</summary>
    /// <param name="path">Cache file path.</param>
    /// <param name="read">Reads the cache entry.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The cached bytes, or null on a miss or a transient read failure.</returns>
    internal static async Task<byte[]?> TryReadCachedAsync(
        FilePath path,
        Func<FilePath, CancellationToken, Task<byte[]>> read,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return await read(path, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // Another build is mid-write to this content-addressed entry — fall back to re-fetching.
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // Same, surfaced as an access denial on Windows when the entry is being replaced.
            return null;
        }
    }

    /// <summary>Deletes <paramref name="path"/> if it exists, ignoring I/O errors.</summary>
    /// <param name="path">File to delete.</param>
    /// <param name="delete">Removes the file.</param>
    internal static void DeleteQuietly(FilePath path, Action<FilePath> delete)
    {
        try
        {
            delete(path);
        }
        catch (IOException)
        {
            // Best-effort cleanup of a temporary file.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of a temporary file.
        }
    }

    /// <summary>
    /// Writes <paramref name="bytes"/> to the cache via a unique temp file then a rename. The entry
    /// is content-addressed, so an existing target already holds identical bytes — we never overwrite
    /// it; a rename onto an existing (or open) target simply fails and is treated as "lost the race".
    /// </summary>
    /// <param name="directory">Directory that owns the cache entry.</param>
    /// <param name="path">Cache file path.</param>
    /// <param name="bytes">Resource bytes.</param>
    /// <param name="publish">Moves the completed temporary file to the cache path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the entry is persisted (or the attempt was abandoned).</returns>
    internal static async Task PersistAsync(
        DirectoryPath directory,
        FilePath path,
        byte[] bytes,
        Action<FilePath, FilePath> publish,
        CancellationToken cancellationToken)
    {
        if (File.Exists(path))
        {
            // A concurrent build already populated this content-addressed entry.
            return;
        }

        _ = Directory.CreateDirectory(directory.Value);
        FilePath temp = StringCompose.Concat(path.Value, ".", Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
            publish(temp, path);
        }
        catch (IOException)
        {
            // Lost a race with another build writing the same bytes; the cache entry is still valid.
            DeleteQuietly(temp, DeleteFile);
        }
        catch (UnauthorizedAccessException)
        {
            // Windows surfaces the same race as an access denial when the target is open; same handling.
            DeleteQuietly(temp, DeleteFile);
        }
    }

    /// <summary>Returns the cache file path for <paramref name="url"/>.</summary>
    /// <param name="url">Absolute URL.</param>
    /// <returns>The absolute cache file path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal FilePath CacheFilePath(ApiCompatString url) =>
        _cacheDirectory.File(HashFileName(url.ToStringValue()));

    /// <summary>Builds an HTTP client with a desktop User-Agent.</summary>
    /// <returns>The configured client.</returns>
    private static HttpClient CreateClient()
    {
        var client = new HttpClient();
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        return client;
    }

    /// <summary>Hashes a URL into a hex filename.</summary>
    /// <param name="url">The URL.</param>
    /// <returns>A <c>&lt;hex&gt;.bin</c> filename.</returns>
    private static string HashFileName(string url)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        return StringCompose.Concat(Convert.ToHexStringLower(hash.AsSpan(0, FilenameHashBytes)), ".bin");
    }

    /// <summary>Resolves the default cache root — the <c>NUSTREAMDOCS_FONTS_CACHE</c> environment variable when set, otherwise a directory under the temp path.</summary>
    /// <returns>The default cache root.</returns>
    private static DirectoryPath ResolveDefaultDirectory()
    {
        var configured = Environment.GetEnvironmentVariable(CacheDirectoryEnvironmentVariable);
        return string.IsNullOrEmpty(configured)
            ? new(Path.Combine(Path.GetTempPath(), "nustreamdocs-fonts-cache"))
            : new DirectoryPath(configured);
    }
}
