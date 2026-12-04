// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using NuStreamDocs.Common;

namespace NuStreamDocs.Search.Lunr.Refresh;

/// <summary>
/// Downloads <c>lunr.min.js</c> from upstream (jsDelivr against the npm registry)
/// and drops it into <c>NuStreamDocs.Search.Lunr/Assets/</c> so the package can
/// embed it as a managed resource.
/// </summary>
/// <remarks>
/// <para>
/// Mirrors the Pagefind refresh tool. Run after every Lunr release bump:
/// </para>
/// <c>
/// dotnet run --project src/tools/NuStreamDocs.Search.Lunr.Refresh -- --version 2.3.9
/// </c>
/// <para>
/// Lunr.js doesn't publish stand-alone GitHub release assets — the canonical
/// distribution channel is npm. jsDelivr serves immutable, content-addressed
/// copies straight from the registry, which is plenty for our vendoring needs.
/// After running, bump <c>LunrAssets.PinnedVersion</c> in the package to match.
/// </para>
/// </remarks>
public static class Program
{
    /// <summary>Default Lunr release tag (npm version).</summary>
    private const string DefaultVersion = "2.3.9";

    /// <summary>Default HTTP user-agent.</summary>
    private const string UserAgent = "NuStreamDocs.Search.Lunr.Refresh/1.0";

    /// <summary>How many directory levels to walk up from <c>AppContext.BaseDirectory</c> looking for the <c>src/</c> root.</summary>
    private const int SrcRootProbeDepth = 8;

    /// <summary>Extension required of the output file.</summary>
    private const string RequiredOutputExtension = ".js";

    /// <summary>Maximum duration of an asset download in minutes.</summary>
    private const int DownloadTimeoutMinutes = 2;

    /// <summary>Maximum bytes held in the transfer buffer at a time.</summary>
    private const int TransferBufferSize = 32 * 1024;

    /// <summary>Upstream asset URL template; <c>{0}</c> = version.</summary>
    private static readonly CompositeFormat AssetUrlTemplate =
        CompositeFormat.Parse("https://cdn.jsdelivr.net/npm/lunr@{0}/lunr.min.js");

    /// <summary>Entry point.</summary>
    /// <param name="args">CLI args.</param>
    /// <returns>Process exit code.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Task<int> Main(string[] args) =>
        RunAsync(args, AppContext.BaseDirectory, GetDefaultClient, Console.Out, Console.Error, CancellationToken.None);

    /// <summary>Validates the command and refreshes the vendored Lunr asset.</summary>
    /// <param name="args">Command-line arguments.</param>
    /// <param name="applicationDirectory">Directory from which to locate the source root.</param>
    /// <param name="getClient">Supplies the HTTP client for an accepted download request.</param>
    /// <param name="output">Progress and usage destination.</param>
    /// <param name="errors">Diagnostic destination.</param>
    /// <param name="cancellationToken">Cancellation for the download and writes.</param>
    /// <returns>The command's exit code.</returns>
    internal static async Task<int> RunAsync(
        string[] args,
        DirectoryPath applicationDirectory,
        Func<HttpClient> getClient,
        TextWriter output,
        TextWriter errors,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (HasFlag(args, "--help") || HasFlag(args, "-h"))
        {
            PrintUsage(output);
            return 0;
        }

        ApiCompatString version = ValueOf(args, "--version") ?? DefaultVersion;
        if (!IsVersion(version.Value.AsSpan()))
        {
            await errors.WriteLineAsync($"  error: --version '{version}' must hold only letters, digits, '.' and '-'.".AsMemory(), cancellationToken).ConfigureAwait(false);
            return 1;
        }

        var srcRoot = FindSrcRoot(applicationDirectory);
        ApiCompatString requestedOutput = ValueOf(args, "--output");
        FilePath outputPath = requestedOutput.Value is null ? DefaultOutputPath(srcRoot) : Path.GetFullPath(requestedOutput.Value);
        if (!IsAllowedOutput(outputPath, srcRoot))
        {
            await errors.WriteLineAsync($"  error: --output '{outputPath}' must be a '{RequiredOutputExtension}' file under '{srcRoot}'.".AsMemory(), cancellationToken).ConfigureAwait(false);
            return 1;
        }

        ApiCompatString assetUrl = string.Format(CultureInfo.InvariantCulture, AssetUrlTemplate, version.Value);
        Uri assetUri = new(assetUrl);

        var http = getClient();

        await output.WriteLineAsync($"Lunr {version} → {outputPath}".AsMemory(), cancellationToken).ConfigureAwait(false);
        try
        {
            await output.WriteLineAsync($"  fetching {assetUrl}".AsMemory(), cancellationToken).ConfigureAwait(false);
            var (length, sha) = await DownloadAssetAsync(http, assetUri, outputPath, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"    {length:N0} bytes".AsMemory(), cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"    SHA-256: {sha}".AsMemory(), cancellationToken).ConfigureAwait(false);

            await output.WriteLineAsync($"    → {outputPath}".AsMemory(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            await errors.WriteLineAsync($"  error: {ex.Message}".AsMemory(), cancellationToken).ConfigureAwait(false);
            return 1;
        }

        await output.WriteLineAsync("\nDone. Remember to bump LunrAssets.PinnedVersion if the version changed.".AsMemory(), cancellationToken)
            .ConfigureAwait(false);
        return 0;
    }

    /// <summary>Gets the shared client used by the executable.</summary>
    /// <returns>The configured CDN client.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static HttpClient GetDefaultClient() => DefaultTransport.Client;

    /// <summary>Creates a CDN client that owns the supplied transport.</summary>
    /// <param name="handler">HTTP transport.</param>
    /// <returns>The configured client.</returns>
    internal static HttpClient CreateClient(HttpMessageHandler handler)
    {
        HttpClient client = new(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.Timeout = TimeSpan.FromMinutes(DownloadTimeoutMinutes);
        return client;
    }

    /// <summary>Creates the transport used to download the asset from the package CDN.</summary>
    /// <returns>A handler configured for the CDN connection.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static HttpClientHandler CreateHandler() => new() { AutomaticDecompression = DecompressionMethods.All, CheckCertificateRevocationList = true };

    /// <summary>Finds the repository's <c>src/</c> folder by walking up from the tool's output folder.</summary>
    /// <param name="applicationDirectory">Directory from which to start searching.</param>
    /// <returns>Absolute path of <c>src/</c>, without a trailing separator.</returns>
    internal static DirectoryPath FindSrcRoot(DirectoryPath applicationDirectory)
    {
        var srcRoot = Path.TrimEndingDirectorySeparator(applicationDirectory.Value);
        for (var hops = 0; hops < SrcRootProbeDepth && !Path.GetFileName(srcRoot.AsSpan()).SequenceEqual("src".AsSpan()); hops++)
        {
            var parent = Path.GetDirectoryName(srcRoot);
            if (parent is null)
            {
                break;
            }

            srcRoot = parent;
        }

        return Path.GetFullPath(srcRoot);
    }

    /// <summary>Downloads and hashes the asset before replacing the destination.</summary>
    /// <param name="http">Client configured for the CDN.</param>
    /// <param name="uri">Asset request URI.</param>
    /// <param name="destination">Vendored asset path.</param>
    /// <param name="cancellationToken">Cancellation for the download and replacement.</param>
    /// <returns>The written byte count and SHA-256 digest.</returns>
    private static async Task<(long Length, ApiCompatString Digest)> DownloadAssetAsync(
        HttpClient http,
        Uri uri,
        FilePath destination,
        CancellationToken cancellationToken)
    {
        // ResponseHeadersRead applies the client timeout only until the headers arrive.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(http.Timeout);
        var downloadToken = timeout.Token;

        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, downloadToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStreamAsync(downloadToken).ConfigureAwait(false);
        var directory = destination.Directory;
        _ = directory.Create();

        // Stage beside the destination so replacing it never needs to copy across volumes.
        var staged = directory.File(Path.GetRandomFileName());
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var handle = File.OpenHandle(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.Asynchronous);
        try
        {
            long length = 0;
            using (handle)
            {
                var rental = ArrayPool<byte>.Shared.Rent(TransferBufferSize);
                try
                {
                    var buffer = rental.AsMemory(0, TransferBufferSize);
                    int count;
                    while ((count = await body.ReadAsync(buffer, downloadToken).ConfigureAwait(false)) > 0)
                    {
                        var chunk = buffer[..count];
                        hash.AppendData(chunk.Span);
                        await RandomAccess.WriteAsync(handle, chunk, length, cancellationToken).ConfigureAwait(false);
                        length += count;
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rental);
                }
            }

            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            _ = hash.GetHashAndReset(digest);
            ApiCompatString hex = Convert.ToHexStringLower(digest);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(staged, destination, overwrite: true);
            return (length, hex);
        }
        catch
        {
            staged.Delete();
            throw;
        }
    }

    /// <summary>Returns the package's <c>Assets/lunr.min.js</c> path.</summary>
    /// <param name="srcRoot">Absolute path of <c>src/</c>.</param>
    /// <returns>Absolute path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FilePath DefaultOutputPath(in DirectoryPath srcRoot) =>
        (srcRoot / "NuStreamDocs.Search.Lunr" / "Assets").File("lunr.min.js");

    /// <summary>Returns true when <paramref name="outputPath"/> is a <c>.js</c> file inside <paramref name="srcRoot"/>.</summary>
    /// <param name="outputPath">Absolute output path.</param>
    /// <param name="srcRoot">Absolute path of <c>src/</c>.</param>
    /// <returns>True when the tool may write there.</returns>
    /// <remarks>The path comes from the command line and decides where a downloaded file is written, so it is kept inside the repository.</remarks>
    private static bool IsAllowedOutput(in FilePath outputPath, in DirectoryPath srcRoot) =>
        outputPath.Value.StartsWith($"{srcRoot.Value}{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        && outputPath.Value.EndsWith(RequiredOutputExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns true when <paramref name="version"/> is a plain npm version such as <c>2.3.9</c> or <c>3.0.0-beta.1</c>.</summary>
    /// <param name="version">Version from the command line.</param>
    /// <returns>True when it holds only letters, digits, dots and hyphens and does not start with a dot.</returns>
    /// <remarks>The version is placed in the download URL, so path characters such as <c>/</c> must not get through.</remarks>
    private static bool IsVersion(ReadOnlySpan<char> version)
    {
        if (version.Length is 0 || version[0] is '.')
        {
            return false;
        }

        for (var i = 0; i < version.Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(version[i]) && version[i] is not ('.' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns the value following <paramref name="flag"/> in <paramref name="args"/>, or null.</summary>
    /// <param name="args">Argument list.</param>
    /// <param name="flag">Flag name.</param>
    /// <returns>Following value, or null when missing or last.</returns>
    private static string? ValueOf(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    /// <summary>True when <paramref name="flag"/> appears as a standalone arg.</summary>
    /// <param name="args">Argument list.</param>
    /// <param name="flag">Flag name.</param>
    /// <returns>Presence indicator.</returns>
    private static bool HasFlag(string[] args, string flag)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Writes CLI usage to the requested output.</summary>
    /// <param name="output">Destination for the help text.</param>
    private static void PrintUsage(TextWriter output)
    {
        var help = new StringBuilder()
            .AppendLine("NuStreamDocs.Search.Lunr.Refresh")
            .AppendLine()
            .AppendLine("Downloads lunr.min.js from jsDelivr and writes it to")
            .AppendLine("NuStreamDocs.Search.Lunr/Assets/lunr.min.js.")
            .AppendLine()
            .AppendLine("Usage:")
            .AppendLine("  dotnet run --project src/tools/NuStreamDocs.Search.Lunr.Refresh")
            .AppendLine("    [--version <v>]                Lunr npm version (e.g. 2.3.9).")
            .AppendLine(CultureInfo.InvariantCulture, $"                                   Default: {DefaultVersion}.")
            .AppendLine("    [--output <path>]              Override the lunr.min.js destination.")
            .AppendLine("    [--help] [-h]                  Print this message.")
            .ToString();
        output.Write(help);
    }

    /// <summary>Holds the default HTTP client, initialized on the first download.</summary>
    private static class DefaultTransport
    {
        /// <summary>Client used by the executable to get the asset from the CDN.</summary>
        internal static readonly HttpClient Client = CreateClient(CreateHandler());
    }
}
