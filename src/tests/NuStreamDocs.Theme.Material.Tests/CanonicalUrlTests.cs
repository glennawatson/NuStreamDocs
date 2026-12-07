// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;
using NuStreamDocs.Building;

namespace NuStreamDocs.Theme.Material.Tests;

/// <summary>End-to-end coverage for <c>SiteUrl</c> driving canonical / og:url emission.</summary>
public class CanonicalUrlTests
{
    /// <summary>Value for the source path of the introduction page.</summary>
    private const string IntroSourcePath = "intro.md";

    /// <summary>Default emitted file for a directory URL.</summary>
    private const string DirectoryOutputName = "index.html";

    /// <summary>Site URL without a trailing separator.</summary>
    private const string SiteUrl = "https://example.test";

    /// <summary>Canonical and Open Graph URLs name the emitted page for generated deployment prefixes, filename shapes, and route modes.</summary>
    /// <param name="cancellationToken">Cancels generated builds and reads.</param>
    /// <returns>The verification task.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task GeneratedRoutesAgreeWithCanonicalMetadata(CancellationToken cancellationToken)
    {
        const int Samples = 32;
        const int MaxSegmentLength = 12;
        const string IndexName = "index";
        var segment = Gen.String[Gen.Char['a', 'z'], 1, MaxSegmentLength];
        return Gen.Select(segment, segment, Gen.OneOf(IndexName, "reindex", "café"), Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            async (prefix, folder, name, directoryUrls, trailingSlash, configured) =>
            {
                using var fixture = TempBuildTree.Create();
                var sub = Directory.CreateDirectory(Path.Combine(fixture.Docs, folder));
                await File.WriteAllTextAsync(Path.Combine(sub.FullName, $"{name}.md"), "# Topic", cancellationToken);
                var site = $"{SiteUrl}/{prefix}";
                var baseUrl = configured ? site + (trailingSlash ? "/" : string.Empty) : string.Empty;
                await new DocBuilder()
                    .WithInput(fixture.Docs)
                    .WithOutput(fixture.Site)
                    .UseDirectoryUrls(directoryUrls)
                    .UseMaterialTheme(options => options.WithSiteUrl(baseUrl))
                    .BuildAsync(cancellationToken);

                var slug = directoryUrls && name != IndexName ? $"{folder}/{name}" : folder;
                var page = directoryUrls ? $"{slug}/{DirectoryOutputName}" : $"{folder}/{name}.html";
                var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, page), cancellationToken);
                var expected = directoryUrls || name == IndexName ? $"{site}/{slug}/" : $"{site}/{page}";
                return configured
                    ? html.Contains($"rel=\"canonical\" href=\"{expected}\"", StringComparison.Ordinal)
                        && html.Contains($"property=\"og:url\" content=\"{expected}\"", StringComparison.Ordinal)
                    : !html.Contains("rel=\"canonical\"", StringComparison.Ordinal)
                        && !html.Contains("property=\"og:url\"", StringComparison.Ordinal);
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>Pretty URLs map <c>foo/bar.md</c> to a directory-slug canonical URL.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PrettyUrlsEmitDirectoryCanonical()
    {
        using var fixture = TempBuildTree.Create();
        var sub = Path.Combine(fixture.Docs, "guide");
        _ = Directory.CreateDirectory(sub);
        await File.WriteAllTextAsync(Path.Combine(sub, IntroSourcePath), "# Sub");

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseDirectoryUrls()
            .UseMaterialTheme(static opts => opts.WithSiteName("Site").WithSiteUrl("https://example.test/"))
            .BuildAsync();

        var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, "guide", "intro", DirectoryOutputName));
        await Assert.That(html).Contains("rel=\"canonical\" href=\"https://example.test/guide/intro/\"");
        await Assert.That(html).Contains("property=\"og:url\" content=\"https://example.test/guide/intro/\"");
        await Assert.That(html).Contains("property=\"og:site_name\" content=\"Site\"");
    }

    /// <summary>Flat URLs map <c>foo/bar.md</c> to <c>foo/bar.html</c> in the canonical URL.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FlatUrlsEmitHtmlCanonical()
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, IntroSourcePath), "# Page");

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseMaterialTheme(static opts => opts.WithSiteUrl(SiteUrl))
            .BuildAsync();

        var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, "intro.html"));
        await Assert.That(html).Contains("rel=\"canonical\" href=\"https://example.test/intro.html\"");
    }

    /// <summary>Empty <c>SiteUrl</c> suppresses the canonical and og:url tags entirely.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptySiteUrlOmitsCanonical()
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, IntroSourcePath), "# Page");

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseMaterialTheme(static opts => opts.WithSiteName("Hi"))
            .BuildAsync();

        var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, "intro.html"));
        await Assert.That(html).DoesNotContain("rel=\"canonical\"");
        await Assert.That(html).DoesNotContain("property=\"og:url\"");
    }

    /// <summary>An <c>index.md</c> at the root maps to the bare site URL with a trailing slash.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RootIndexMapsToBareSiteUrl()
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "index.md"), "# Home");

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseDirectoryUrls()
            .UseMaterialTheme(static opts => opts.WithSiteUrl(SiteUrl))
            .BuildAsync();

        var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, DirectoryOutputName));
        await Assert.That(html).Contains("rel=\"canonical\" href=\"https://example.test/\"");
    }

    /// <summary>Only a file named index collapses to its parent, and names retain their UTF-8 text.</summary>
    /// <param name="name">Non-index page name.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments("reindex")]
    [Arguments("café")]
    public async Task CanonicalUsesTheActualDirectoryPageName(string name)
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, $"{name}.md"), "# Topic", CancellationToken.None);

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseDirectoryUrls()
            .UseMaterialTheme(static opts => opts.WithSiteUrl(SiteUrl).WithRepoUrl("https://git.example.test/owner/repo").WithEditUri("edit"))
            .BuildAsync();

        var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, name, DirectoryOutputName), CancellationToken.None);
        await Assert.That(html).Contains($"rel=\"canonical\" href=\"https://example.test/{name}/\"");
        await Assert.That(html).Contains($"https://git.example.test/owner/repo/edit/{name}.md");
    }
}
