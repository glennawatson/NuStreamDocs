// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Fonts;
using NuStreamDocs.Search.Pagefind;

namespace NuStreamDocs.Theme.Material3.Tests;

/// <summary>Checks Pagefind's emitted markers and runtime URLs under a project-site deployment.</summary>
public sealed class PagefindDeploymentModelTests
{
    /// <summary>Number of generated site configurations.</summary>
    private const int Samples = 16;

    /// <summary>Maximum generated project folder length.</summary>
    private const int MaxLabelLength = 16;

    /// <summary>One generated section is excluded while its sibling remains searchable under either URL policy.</summary>
    /// <param name="cancellationToken">Cancels the generated site builds.</param>
    /// <returns>The asynchronous checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedPagefindBuildUsesTheSelectedPagesAndDeploymentRoot(CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxLabelLength], Gen.Bool, Gen.Bool).SampleAsync(
            async (label, directoryUrls, excludeGuides) =>
            {
                using var fixture = TempBuildTree.Create();
                var deployment = new Uri($"https://example.test/project-{label}/");
                var excluded = excludeGuides ? "guides/" : "api/";
                foreach (var folder in new[] { "guides", "api" })
                {
                    var directory = Directory.CreateDirectory(Path.Combine(fixture.Docs, folder));
                    await File.WriteAllTextAsync(Path.Combine(directory.FullName, "start.md"), $"# {folder} {label}", cancellationToken);
                }

                await new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site).WithSiteUrl(deployment.AbsoluteUri).UseDirectoryUrls(directoryUrls)
                    .UseMaterial3Theme().UseFonts(FontsOptions.Default.WithOffline(true))
                    .UsePagefindSearch(options => options.WithRunCli(false).WithExcludePathPrefixes(excluded)).BuildAsync(cancellationToken);

                foreach (var folder in new[] { "guides", "api" })
                {
                    var route = directoryUrls ? $"{folder}/start/" : $"{folder}/start.html";
                    var file = Path.Combine(fixture.Site, directoryUrls ? $"{route}index.html" : route);
                    var html = await File.ReadAllTextAsync(file, cancellationToken);
                    var page = new Uri(deployment, route);
                    var scriptAt = html.IndexOf("pagefind-bind.js", StringComparison.Ordinal);
                    if (scriptAt < 0)
                    {
                        return false;
                    }

                    var start = html.LastIndexOf("<script ", scriptAt, StringComparison.Ordinal);
                    var tag = html[start..html.IndexOf('>', scriptAt)];
                    var script = ResolveMarkupUrl(tag, "src=\"", page);
                    if (html.Contains("<body data-pagefind-ignore", StringComparison.Ordinal) != ($"{folder}/" == excluded)
                        || script != new Uri(deployment, "assets/javascripts/pagefind-bind.js")
                        || ResolveMarkupUrl(tag, "data-pagefind-runtime=\"", script) != new Uri(deployment, "pagefind/pagefind.js"))
                    {
                        return false;
                    }
                }

                return File.Exists(Path.Combine(fixture.Site, "assets", "javascripts", "pagefind-bind.js"));
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);

    /// <summary>Resolves a quoted URL against the public page location.</summary>
    /// <param name="html">Published HTML.</param>
    /// <param name="marker">Marker immediately preceding the quoted value.</param>
    /// <param name="page">Absolute URL of the page.</param>
    /// <returns>The absolute URL, or null if the element is absent.</returns>
    private static Uri? ResolveMarkupUrl(string html, string marker, Uri page)
    {
        var start = html.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        start += marker.Length;
        var end = html.IndexOf('"', start);
        return new(page, html[start..end]);
    }
}
