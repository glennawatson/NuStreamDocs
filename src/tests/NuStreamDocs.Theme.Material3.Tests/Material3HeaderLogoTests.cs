// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using NuStreamDocs.Building;

namespace NuStreamDocs.Theme.Material3.Tests;

/// <summary>End-to-end tests for the logo image in the Material 3 header.</summary>
public class Material3HeaderLogoTests
{
    /// <summary>Value for the page output path.</summary>
    private const string PageOutputPath = "page.html";

    /// <summary>Value for the page content.</summary>
    private const string PageMarkdown = "# Page";

    /// <summary>Value for the page source path.</summary>
    private const string PageSourcePath = "page.md";

    /// <summary>Logo width used by the size tests.</summary>
    private const int LogoWidth = 120;

    /// <summary>Logo height used by the size tests.</summary>
    private const int LogoHeight = 48;

    /// <summary>A logo with a configured size renders with matching width and height attributes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WithLogoSize_RendersWidthAndHeight()
    {
        var html = await BuildPageAsync(static opts => opts.WithLogo("logo.png"u8).WithLogoSize(LogoWidth, LogoHeight));

        await Assert.That(html).Contains("<img src=\"logo.png\" alt=\"Site\" width=\"120\" height=\"48\">");
    }

    /// <summary>A logo without a configured size renders without width and height attributes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WithoutLogoSize_RendersNoSizeAttributes()
    {
        var html = await BuildPageAsync(static opts => opts.WithLogo("logo.png"u8));

        await Assert.That(html).Contains("<img src=\"logo.png\" alt=\"Site\">");
    }

    /// <summary>A width or height that is not positive is rejected.</summary>
    /// <param name="width">Logo width under test.</param>
    /// <param name="height">Logo height under test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(0, 48)]
    [Arguments(120, 0)]
    [Arguments(-1, 48)]
    public async Task WithLogoSize_NonPositive_Throws(int width, int height) =>
        await Assert.That(() => Material3ThemeOptions.Default.WithLogoSize(width, height)).Throws<ArgumentOutOfRangeException>();

    /// <summary>Builds a one-page site with the supplied theme options and returns the page HTML.</summary>
    /// <param name="configure">Theme option changes on top of the site name.</param>
    /// <returns>The rendered page HTML.</returns>
    private static async Task<string> BuildPageAsync(Func<Material3ThemeOptions, Material3ThemeOptions> configure)
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, PageSourcePath), PageMarkdown);

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseMaterial3Theme(opts => configure(opts.WithSiteName("Site"u8)))
            .BuildAsync();

        return await File.ReadAllTextAsync(Path.Combine(fixture.Site, PageOutputPath));
    }
}
