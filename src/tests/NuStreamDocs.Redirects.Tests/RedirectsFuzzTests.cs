// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Redirects.Tests;

/// <summary>Checks redirect and header models through the file writers and plugin hooks.</summary>
public class RedirectsFuzzTests
{
    /// <summary>Number of generated writer cases.</summary>
    private const int WriterSamples = 128;

    /// <summary>Number of generated local build cases.</summary>
    private const int BuildSamples = 24;

    /// <summary>Maximum generated route component length.</summary>
    private const int RouteLength = 20;

    /// <summary>Fixed seed for matching cases across target frameworks.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Canonical name of the provider rules file.</summary>
    private const string RedirectsFile = "_redirects";

    /// <summary>Default page file name for a directory URL.</summary>
    private const string IndexFile = "index.html";

    /// <summary>Generated rules keep their HTTP status and their intended target regardless of input ordering.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RulesPreserveOrderSemanticsAndOptions() =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, RouteLength], Gen.Bool)
            .Sample(
                static sample =>
                {
                    var (segment, permanent) = sample;
                    var route = $"/current/{segment}/";
                    var options = RedirectsOptions.Default.WithoutDefaultCacheHeaders()
                        .Add(Encoding.UTF8.GetBytes($"/z-{segment}"), Encoding.UTF8.GetBytes(route), permanent);
                    var other = options
                        .Add(Encoding.UTF8.GetBytes($"/a-{segment}"), Encoding.UTF8.GetBytes(route), !permanent)
                        .AddHeaders(Encoding.UTF8.GetBytes($"/current/{segment}/*"), [Encoding.UTF8.GetBytes($"X-Route: {segment}")]);
                    var rules = new ArrayBufferWriter<byte>();
                    var headers = new ArrayBufferWriter<byte>();
                    RedirectFileWriter.WriteRedirectsFile(other.Redirects, rules);
                    HeadersFileWriter.WriteHeadersFile(other.Headers, headers);
                    var firstStatus = permanent ? "302" : "301";
                    var lastStatus = permanent ? "301" : "302";
                    return options.Redirects is [_]
                        && options.Headers is []
                        && !other.DefaultCacheHeaders
                        && Encoding.UTF8.GetString(rules.WrittenSpan) == $"/a-{segment}  {route}  {firstStatus}\n/z-{segment}  {route}  {lastStatus}\n"
                        && Encoding.UTF8.GetString(headers.WrittenSpan) == $"/current/{segment}/*\n  X-Route: {segment}\n\n";
                },
                seed: Seed,
                iter: WriterSamples,
                threads: 1);

    /// <summary>Configured routes take precedence over duplicate aliases; remaining aliases target the page's served URL.</summary>
    /// <param name="cancellationToken">Cancellation for generated local builds.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task FrontmatterAliasesMapToExpectedRoutes(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char.AlphaNumeric, 1, RouteLength], Gen.Bool, Gen.Bool)
            .SampleAsync(
                sample => CheckAliasBuildAsync(sample, cancellationToken),
                seed: Seed,
                iter: BuildSamples,
                threads: 1);

    /// <summary>Builds and verifies local files for one generated alias set.</summary>
    /// <param name="sample">Route segment and output options.</param>
    /// <param name="cancellationToken">Cancellation for local I/O.</param>
    /// <returns>The asynchronous verification.</returns>
    private static async Task<bool> CheckAliasBuildAsync(
        (string Segment, bool DirectoryUrls, bool Fallback) sample,
        CancellationToken cancellationToken)
    {
        var (segment, directoryUrls, fallback) = sample;
        using var directory = new TempDir();
        var duplicateName = $"old-{segment}";
        var duplicate = $"/{duplicateName}";
        var alias = $"saved-{segment}";
        var aliasRoute = $"/{alias}/";
        var expectedTarget = directoryUrls ? $"/guide/page-{segment}/" : $"/guide/page-{segment}.html";
        var configuredTarget = $"/elsewhere/{segment}?label=%C3%A9&copy;";
        var options = RedirectsOptions.Default
            .WithoutHeadersFile()
            .WithFrontmatterKey("old_routes"u8)
            .Add(Encoding.UTF8.GetBytes(duplicate), Encoding.UTF8.GetBytes(configuredTarget), false);
        var plugin = new RedirectsPlugin(fallback ? options : options.WithoutMetaRefreshPages());
        var siteDirectory = directory.Root;
        await plugin.ConfigureAsync(new(siteDirectory, siteDirectory, [], new()) { UseDirectoryUrls = directoryUrls }, cancellationToken);
        ScanAliases(
            plugin,
            $"guide/page-{segment}.md",
            Encoding.UTF8.GetBytes($"---\nold_routes: ['{duplicate}', \"{aliasRoute}\"]\nredirect_from: /ignored-{segment}/\n---\nbody"));
        await plugin.FinalizeAsync(new(siteDirectory, []), cancellationToken);
        var rules = await File.ReadAllTextAsync(Path.Combine(siteDirectory, RedirectsFile), cancellationToken);
        var fallbackPath = Path.Combine(siteDirectory, alias, IndexFile);
        if (rules != $"{duplicate}  {configuredTarget}  302\n{aliasRoute}  {expectedTarget}  301\n" || File.Exists(fallbackPath) != fallback)
        {
            return false;
        }

        if (!fallback)
        {
            return true;
        }

        var configuredFallback = directoryUrls ? Path.Combine(duplicateName, IndexFile) : $"{duplicateName}.html";
        var configuredPage = await File.ReadAllTextAsync(Path.Combine(siteDirectory, configuredFallback), cancellationToken);
        var escapedTarget = $"/elsewhere/{segment}?label=%C3%A9&amp;copy;";
        return configuredPage.Contains($"content=\"0; url={escapedTarget}\"", StringComparison.Ordinal)
            && configuredPage.Contains($"rel=\"canonical\" href=\"{escapedTarget}\"", StringComparison.Ordinal)
            && configuredPage.Contains($"href=\"{escapedTarget}\">{escapedTarget}</a>", StringComparison.Ordinal)
            && (await File.ReadAllTextAsync(fallbackPath, cancellationToken))
                .Contains($"content=\"0; url={expectedTarget}\"", StringComparison.Ordinal);
    }

    /// <summary>Sends one page's metadata through the public scan hook.</summary>
    /// <param name="plugin">The configured plugin.</param>
    /// <param name="relativePath">The input Markdown path.</param>
    /// <param name="source">Markdown bytes containing the aliases.</param>
    private static void ScanAliases(RedirectsPlugin plugin, string relativePath, byte[] source)
    {
        var context = new PageScanContext(relativePath, source, ""u8);
        IPageScanPlugin scanner = plugin;
        scanner.Scan(in context);
    }
}
