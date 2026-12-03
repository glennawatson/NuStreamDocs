// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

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

    /// <summary>Upstream asset URL template; <c>{0}</c> = version.</summary>
    private static readonly CompositeFormat AssetUrlTemplate =
        CompositeFormat.Parse("https://cdn.jsdelivr.net/npm/lunr@{0}/lunr.min.js");

    /// <summary>Entry point.</summary>
    /// <param name="args">CLI args.</param>
    /// <returns>Process exit code.</returns>
    public static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (HasFlag(args, "--help") || HasFlag(args, "-h"))
        {
            PrintUsage(Console.Out);
            return 0;
        }

        var version = ValueOf(args, "--version") ?? DefaultVersion;
        if (!IsVersion(version))
        {
            await Console.Error.WriteLineAsync($"  error: --version '{version}' must hold only letters, digits, '.' and '-'.").ConfigureAwait(false);
            return 1;
        }

        var srcRoot = FindSrcRoot();
        var requestedOutput = ValueOf(args, "--output");
        var outputPath = requestedOutput is null ? DefaultOutputPath(srcRoot) : Path.GetFullPath(requestedOutput);
        if (!IsAllowedOutput(outputPath, srcRoot))
        {
            await Console.Error.WriteLineAsync($"  error: --output '{outputPath}' must be a '{RequiredOutputExtension}' file under '{srcRoot}'.").ConfigureAwait(false);
            return 1;
        }

        var stdout = Console.Out;

        var assetUrl = string.Format(CultureInfo.InvariantCulture, AssetUrlTemplate, version);
        Uri assetUri = new(assetUrl);

        using HttpClientHandler handler = new();
        handler.AutomaticDecompression = DecompressionMethods.All;
        handler.CheckCertificateRevocationList = true;
        using HttpClient http = new(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        http.Timeout = TimeSpan.FromMinutes(DownloadTimeoutMinutes);

        await stdout.WriteLineAsync($"Lunr {version} → {outputPath}").ConfigureAwait(false);
        try
        {
            await stdout.WriteLineAsync($"  fetching {assetUrl}").ConfigureAwait(false);
            var bytes = await http.GetByteArrayAsync(assetUri).ConfigureAwait(false);
            await stdout.WriteLineAsync($"    {bytes.Length:N0} bytes").ConfigureAwait(false);

            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            await stdout.WriteLineAsync($"    SHA-256: {sha}").ConfigureAwait(false);

            var dir = Path.GetDirectoryName(outputPath)!;
            _ = Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(outputPath, bytes).ConfigureAwait(false);
            await stdout.WriteLineAsync($"    → {outputPath}").ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            await Console.Error.WriteLineAsync($"  error: {ex.Message}").ConfigureAwait(false);
            return 1;
        }

        await stdout.WriteLineAsync("\nDone. Remember to bump LunrAssets.PinnedVersion if the version changed.")
            .ConfigureAwait(false);
        return 0;
    }

    /// <summary>Finds the repository's <c>src/</c> folder by walking up from the tool's output folder.</summary>
    /// <returns>Absolute path of <c>src/</c>, without a trailing separator.</returns>
    private static string FindSrcRoot()
    {
        var srcRoot = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        for (var hops = 0; hops < SrcRootProbeDepth && Path.GetFileName(srcRoot) != "src"; hops++)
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

    /// <summary>Returns the package's <c>Assets/lunr.min.js</c> path.</summary>
    /// <param name="srcRoot">Absolute path of <c>src/</c>.</param>
    /// <returns>Absolute path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string DefaultOutputPath(string srcRoot) =>
        Path.Combine(srcRoot, "NuStreamDocs.Search.Lunr", "Assets", "lunr.min.js");

    /// <summary>Returns true when <paramref name="outputPath"/> is a <c>.js</c> file inside <paramref name="srcRoot"/>.</summary>
    /// <param name="outputPath">Absolute output path.</param>
    /// <param name="srcRoot">Absolute path of <c>src/</c>.</param>
    /// <returns>True when the tool may write there.</returns>
    /// <remarks>The path comes from the command line and decides where a downloaded file is written, so it is kept inside the repository.</remarks>
    private static bool IsAllowedOutput(string outputPath, string srcRoot) =>
        outputPath.StartsWith(srcRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        && outputPath.EndsWith(RequiredOutputExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns true when <paramref name="version"/> is a plain npm version such as <c>2.3.9</c> or <c>3.0.0-beta.1</c>.</summary>
    /// <param name="version">Version from the command line.</param>
    /// <returns>True when it holds only letters, digits, dots and hyphens and does not start with a dot.</returns>
    /// <remarks>The version is placed in the download URL, so path characters such as <c>/</c> must not get through.</remarks>
    private static bool IsVersion(string version)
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
}
