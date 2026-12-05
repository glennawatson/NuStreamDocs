// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Fonts;

namespace NuStreamDocs.Theme.Material3.Tests;

/// <summary>Checks deployed favicon URLs against the files selected by the theme.</summary>
public sealed class ThemeFaviconDeploymentTests
{
    /// <summary>Number of generated sites per favicon source.</summary>
    private const int Samples = 12;

    /// <summary>Maximum number of letters in a generated site name.</summary>
    private const int MaxNameLength = 16;

    /// <summary>Location of a discovered source favicon.</summary>
    private const string DiscoveredIcon = "images/favicons/favicon.svg";

    /// <summary>Favicon selected for a generated site.</summary>
    public enum IconSource
    {
        /// <summary>The bundled theme fallback.</summary>
        Embedded = 0,

        /// <summary>A conventional file in the site's sources.</summary>
        Discovered = 1,

        /// <summary>A user-supplied remote icon.</summary>
        External = 2,
    }

    /// <summary>Both root and nested pages resolve the chosen local icon within the deployment or preserve the explicit remote URL.</summary>
    /// <param name="source">Kind of icon to select.</param>
    /// <param name="cancellationToken">Cancels the generated builds and reads.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [Arguments(IconSource.Embedded)]
    [Arguments(IconSource.Discovered)]
    [Arguments(IconSource.External)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedFaviconsResolveToTheirPublishedFiles(IconSource source, CancellationToken cancellationToken) =>
        Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxNameLength], Gen.Bool).SampleAsync(
            async (label, directoryUrls) =>
            {
                using var tree = TempBuildTree.Create();
                var deployment = new Uri($"https://example.test/project-{label}/");
                var external = new Uri($"https://icons.example.test/{label}.svg");
                var guide = Directory.CreateDirectory(Path.Combine(tree.Docs, "guide"));
                await File.WriteAllTextAsync(Path.Combine(tree.Docs, "index.md"), "# Home", cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(guide.FullName, "read.md"), "# Read", cancellationToken);
                if (source != IconSource.Embedded)
                {
                    var path = Path.Combine(tree.Docs, DiscoveredIcon);
                    _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    await File.WriteAllTextAsync(path, $"<svg><title>{label}</title></svg>", cancellationToken);
                }

                await new DocBuilder().WithInput(tree.Docs).WithOutput(tree.Site).UseDirectoryUrls(directoryUrls)
                    .UseMaterial3Theme(o => source == IconSource.External ? o.WithFavicon(Encoding.UTF8.GetBytes(external.AbsoluteUri)) : o)
                    .UseFonts(FontsOptions.Default.WithOffline(true)).BuildAsync(cancellationToken);

                var local = source == IconSource.Embedded ? "assets/images/favicon.svg" : DiscoveredIcon;
                var expected = source == IconSource.External ? external : new Uri(deployment, local);
                if (source != IconSource.External && !File.Exists(Path.Combine(tree.Site, local)))
                {
                    return false;
                }

                var nestedPage = directoryUrls ? "guide/read/" : "guide/read.html";
                foreach (var route in new[] { "index.html", nestedPage })
                {
                    var file = route.EndsWith('/') ? $"{route}index.html" : route;
                    var html = await File.ReadAllTextAsync(Path.Combine(tree.Site, file), cancellationToken);
                    const string IconLink = "<link rel=\"icon\" href=\"";
                    var start = html.IndexOf(IconLink, StringComparison.Ordinal);
                    if (start < 0)
                    {
                        return false;
                    }

                    start += IconLink.Length;
                    var end = html.IndexOf('"', start);
                    if (new Uri(new Uri(deployment, route), html[start..end]) != expected)
                    {
                        return false;
                    }
                }

                return true;
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
}
