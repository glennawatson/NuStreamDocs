// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using NuStreamDocs.Plugins;
using NuStreamDocs.Tests;

namespace NuStreamDocs.Redirects.Tests;

/// <summary>End-to-end coverage for <see cref="RedirectsPlugin"/> (drives configure → scan → finalize directly).</summary>
public class RedirectsPluginTests
{
    /// <summary>Hosting-provider redirect configuration filename.</summary>
    private const string RedirectsFileName = "_redirects";

    /// <summary>Hosting-provider headers configuration filename.</summary>
    private const string HeadersFileName = "_headers";

    /// <summary>Default page filename for directory URLs.</summary>
    private const string IndexFileName = "index.html";

    /// <summary>Gets the shared target for redirects without a corresponding source page.</summary>
    private static ReadOnlySpan<byte> NewTarget => "/new/"u8;

    /// <summary>Configured headers follow the requested defaults, independent of mutations to public default rules.</summary>
    /// <param name="useDefaults">Whether to prepend the built-in rules.</param>
    /// <param name="cancellationToken">Cancellation for the file operations.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AuthorHeadersFollowIndependentDefaults(bool useDefaults, CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var options = RedirectsOptions.Default.AddHeaders("/custom"u8, ["X-First: one"u8.ToArray(), "X-Second: two"u8.ToArray()]);
        var expected = new ArrayBufferWriter<byte>();
        if (useDefaults)
        {
            HeadersFileWriter.WriteHeadersFile(HeadersFileWriter.DefaultRules(), expected);
        }

        HeadersFileWriter.WriteHeadersFile(options.Headers, expected);
        var mutable = HeadersFileWriter.DefaultRules();
        mutable[0].PathPattern[0] = (byte)'!';
        mutable[0].HeaderLines[0][0] = (byte)'!';
        var plugin = new RedirectsPlugin(options with { DefaultCacheHeaders = useDefaults });
        await plugin.FinalizeAsync(new(dir.Root, []), cancellationToken);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(dir.Root, HeadersFileName), cancellationToken);
        await Assert.That(bytes.AsSpan().SequenceEqual(expected.WrittenSpan)).IsTrue();
    }

    /// <summary>Config and frontmatter redirects both land in <c>_redirects</c>; a meta-refresh page is written for each; <c>_headers</c> has the default cache rules.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmitsRedirectsHeadersAndMetaPages()
    {
        using TempDir dir = new();
        var plugin = new RedirectsPlugin(RedirectsOptions.Default.Add("/old/section/"u8, "/new/section/"u8));
        await plugin.ConfigureAsync(
            new(dir.Root, dir.Root, [], new()) { UseDirectoryUrls = true },
            CancellationToken.None);
        ScanPage(plugin, "guide/intro.md", "---\nredirect_from: /legacy-intro/\n---\nbody"u8);
        ScanPage(plugin, "ref/api.md", "---\nredirect_from:\n  - /old-api/\n  - /older-api/\n---\nbody"u8);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);

        var redirects = await File.ReadAllTextAsync(Path.Combine(dir.Root, RedirectsFileName));
        await Assert.That(redirects).Contains("/old/section/  /new/section/  301");
        await Assert.That(redirects).Contains("/legacy-intro/  /guide/intro/  301");
        await Assert.That(redirects).Contains("/old-api/  /ref/api/  301");
        await Assert.That(redirects).Contains("/older-api/  /ref/api/  301");

        var headers = await File.ReadAllTextAsync(Path.Combine(dir.Root, HeadersFileName));
        await Assert.That(headers).Contains("/assets/fonts/*");
        await Assert.That(headers).Contains("immutable");

        var legacyPage = await File.ReadAllTextAsync(Path.Combine(dir.Root, "legacy-intro", IndexFileName));
        await Assert.That(legacyPage).Contains("<meta http-equiv=\"refresh\" content=\"0; url=/guide/intro/\">");
    }

    /// <summary>A redirect whose source is already a rendered page keeps the <c>_redirects</c> entry but doesn't overwrite the page.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DoesNotClobberAnExistingPage()
    {
        const string existingDirectory = "existing";
        using TempDir dir = new();
        _ = Directory.CreateDirectory(Path.Combine(dir.Root, existingDirectory));
        await File.WriteAllTextAsync(Path.Combine(dir.Root, existingDirectory, IndexFileName), "<html>real page</html>");

        RecordingDiagnosticLogger logger = new();
        var plugin = new RedirectsPlugin(RedirectsOptions.Default.Add("/existing/"u8, NewTarget), logger);
        await plugin.ConfigureAsync(
            new(dir.Root, dir.Root, [], new()) { UseDirectoryUrls = true },
            CancellationToken.None);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);

        await Assert.That(await File.ReadAllTextAsync(Path.Combine(dir.Root, existingDirectory, IndexFileName)))
            .IsEqualTo("<html>real page</html>");
        await Assert.That(logger.Messages[0]).Contains("is already a rendered page");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(dir.Root, RedirectsFileName)))
            .Contains("/existing/  /new/  301");
    }

    /// <summary>With everything disabled, no files are written.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NothingWhenDisabled()
    {
        using TempDir dir = new();
        var options = RedirectsOptions.Default
            .Add("/old/"u8, NewTarget)
            .WithoutRedirectsFile()
            .WithoutHeadersFile()
            .WithoutMetaRefreshPages()
            .WithoutDefaultCacheHeaders();
        var plugin = new RedirectsPlugin(options);
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [], new()), CancellationToken.None);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);
        await Assert.That(File.Exists(Path.Combine(dir.Root, RedirectsFileName))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(dir.Root, HeadersFileName))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(dir.Root, "old", IndexFileName))).IsFalse();
        await Assert.That(plugin.Name.SequenceEqual("redirects"u8)).IsTrue();
    }

    /// <summary>Maps root, directory and explicit file sources to their expected output paths.</summary>
    /// <param name="useDirectoryUrls">Whether extensionless paths use directory URLs.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MapsMetaRefreshOutputPaths(bool useDirectoryUrls)
    {
        using TempDir dir = new();
        var options = RedirectsOptions.Default
            .Add("/"u8, NewTarget)
            .Add("docs/"u8, NewTarget)
            .Add("manual.HTM"u8, NewTarget)
            .Add("/help.HTML"u8, NewTarget)
            .Add("/legacy"u8, NewTarget);
        var plugin = new RedirectsPlugin(options);
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [], new()) { UseDirectoryUrls = useDirectoryUrls }, CancellationToken.None);
        ScanPage(plugin, "guide/intro.md", "---\nredirect_from: /previous/\n---\nbody"u8);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);

        string[] paths = [IndexFileName, Path.Combine("docs", IndexFileName), "manual.HTM", "help.HTML",
            useDirectoryUrls ? Path.Combine("legacy", IndexFileName) : "legacy.html"];
        for (var index = 0; index < paths.Length; index++)
        {
            var page = await File.ReadAllTextAsync(Path.Combine(dir.Root, paths[index]));
            await Assert.That(page).Contains("content=\"0; url=/new/\"");
        }

        var redirect = await File.ReadAllTextAsync(Path.Combine(dir.Root, "previous", IndexFileName));
        await Assert.That(redirect).Contains(useDirectoryUrls ? "url=/guide/intro/" : "url=/guide/intro.html");
    }

    /// <summary>Does not emit empty rule files or rules from disabled frontmatter.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task OmitsEmptyRuleFiles()
    {
        using TempDir dir = new();
        var plugin = new RedirectsPlugin(RedirectsOptions.Default.WithoutDefaultCacheHeaders().WithoutFrontmatterRedirects());
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [], new()), CancellationToken.None);
        ScanPage(plugin, "index.md", "---\nredirect_from: /ignored/\n---\nbody"u8);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);

        await Assert.That(Directory.GetFileSystemEntries(dir.Root)).IsEmpty();
    }

    /// <summary>Does not write fallback pages for incomplete rules or finalize without an output root.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task SkipsIncompleteRulesAndEmptyOutputRoot()
    {
        using TempDir dir = new();
        var options = RedirectsOptions.Default.WithoutRedirectsFile().WithoutDefaultCacheHeaders() with
        {
            Redirects = [default, new([], NewTarget.ToArray(), true), new("/old/"u8.ToArray(), [], true),
                new("/missing-target/"u8.ToArray(), null!, true)],
        };
        var plugin = new RedirectsPlugin(options);
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [], new()), CancellationToken.None);
        ScanPage(plugin, "index.md", "---\ntitle: Home\n---\n# Home"u8);
        await plugin.FinalizeAsync(new(default, []), CancellationToken.None);
        await plugin.FinalizeAsync(new(dir.Root, []), CancellationToken.None);

        await Assert.That(Directory.GetFileSystemEntries(dir.Root)).IsEmpty();
        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.ScanPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.FinalizePriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>A reused plugin emits only aliases found in the current build.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task DoesNotCarryScannedAliasesIntoTheNextBuild()
    {
        using TempDir first = new();
        using TempDir second = new();
        var plugin = new RedirectsPlugin();
        await plugin.ConfigureAsync(new(first.Root, first.Root, [], new()), CancellationToken.None);
        ScanPage(plugin, "first.md", "---\nredirect_from: /old-first/\n---\nbody"u8);
        await plugin.FinalizeAsync(new(first.Root, []), CancellationToken.None);

        await plugin.ConfigureAsync(new(second.Root, second.Root, [], new()), CancellationToken.None);
        ScanPage(plugin, "second.md", "---\nredirect_from: /old-second/\n---\nbody"u8);
        await plugin.FinalizeAsync(new(second.Root, []), CancellationToken.None);

        var firstRedirects = await File.ReadAllTextAsync(Path.Combine(first.Root, RedirectsFileName));
        var secondRedirects = await File.ReadAllTextAsync(Path.Combine(second.Root, RedirectsFileName));
        await Assert.That(firstRedirects).Contains("/old-first/");
        await Assert.That(secondRedirects).Contains("/old-second/");
        await Assert.That(secondRedirects).DoesNotContain("/old-first/");
    }

    /// <summary>Drives one Scan call against the plugin.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="relativePath">Source-relative markdown path.</param>
    /// <param name="source">Markdown bytes (frontmatter + body).</param>
    private static void ScanPage(RedirectsPlugin plugin, string relativePath, ReadOnlySpan<byte> source)
    {
        PageScanContext ctx = new(relativePath, source, "<html></html>"u8);
        plugin.Scan(in ctx);
    }
}
