// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using NuStreamDocs.Plugins;
using NuStreamDocs.Theme.Common;
using NuStreamDocs.Theme.Material3.IconShortcode;

namespace NuStreamDocs.Theme.Material3.Tests;

/// <summary>Models Material 3 routing, shell options, and icon rendering without external assets.</summary>
public sealed class Material3ThemeModelFuzzTests
{
    /// <summary>Fixed seed for generated shell and Markdown inputs.</summary>
    private const string Seed = "0000007mYRGG";

    /// <summary>Examples per property.</summary>
    private const int Samples = 128;

    /// <summary>Maximum directory nesting of a generated page.</summary>
    private const int MaxDepth = 5;

    /// <summary>Maximum generated size of either logo dimension.</summary>
    private const int MaxPixels = 1024;

    /// <summary>Maximum route and shortcode name length.</summary>
    private const int MaxWordLength = 20;

    /// <summary>Generated stable site URL prefix.</summary>
    private const string BaseUrl = "https://docs.example.test/manual/";

    /// <summary>Alternate asset origin used in CDN mode.</summary>
    private const string CdnRoot = "https://static.example.test/material3";

    /// <summary>Gets generated lowercase path and shortcode names.</summary>
    private static Gen<string> Labels => Gen.String[Gen.Char.AlphaNumeric, 1, MaxWordLength].Select(static name => name.ToLowerInvariant());

    /// <summary>Assets and canonical URLs agree with the page layout and selected asset source.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ShellResolvesAssetsAndCanonicalRoutes(CancellationToken cancellationToken) =>
        Gen.Select(Labels, Gen.Int[0, MaxDepth], Gen.Bool, Gen.Bool, Gen.Bool).SampleAsync(
            (label, depth, directoryUrls, index, useCdn) => VerifyRoutesAsync(label, depth, directoryUrls, index, useCdn, cancellationToken),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Configured logo sizes, footer text and runtime options are reflected in markup.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ShellRendersTheConfiguredChrome(CancellationToken cancellationToken) =>
        Gen.Select(Labels, Gen.Int[1, MaxPixels], Gen.Int[1, MaxPixels], Gen.Bool, Gen.Bool).SampleAsync(
            (label, width, height, rawFooter, scrollToTop) => VerifyChromeAsync(label, width, height, rawFooter, scrollToTop, cancellationToken),
            seed: Seed,
            iter: Samples,
            threads: 1);

    /// <summary>Ordinary icons resolve or fall back; the same shortcode inside code stays literal.</summary>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void IconsOnlyRewriteOutsideCode() =>
        Gen.Select(Labels, Gen.Bool).Sample(VerifyIcons, seed: Seed, iter: Samples, threads: 1);

    /// <summary>Compares the shell links with an independent path model.</summary>
    /// <param name="label">Unique page name.</param>
    /// <param name="depth">Source directory depth.</param>
    /// <param name="directoryUrls">Whether ordinary pages are served as directories.</param>
    /// <param name="index">Whether this is already an index page.</param>
    /// <param name="useCdn">Whether the theme loads from an external origin.</param>
    /// <param name="token">Test cancellation token.</param>
    /// <returns>True when the route and asset links match.</returns>
    private static async Task<bool> VerifyRoutesAsync(string label, int depth, bool directoryUrls, bool index, bool useCdn, CancellationToken token)
    {
        var directory = string.Concat(Enumerable.Repeat($"{label}/", depth));
        var stem = index ? "index" : $"page-{label}";
        var source = $"{directory}{stem}.md";
        var prefix = string.Concat(Enumerable.Repeat("../", depth + ServedDirectoryAdjustment(directoryUrls, index)));
        var expectedAssetRoot = useCdn ? CdnRoot : $"{prefix}assets";
        var nonIndexRoute = $"{directory}{stem}{(directoryUrls ? "/" : ".html")}";
        var route = index ? directory : nonIndexRoute;
        var options = Material3ThemeOptions.Default with
        {
            SiteUrl = [.. "https://docs.example.test/manual/"u8],
            CdnRoot = [.. "https://static.example.test/material3"u8],
            AssetSource = useCdn ? Material3AssetSource.Cdn : Material3AssetSource.Embedded,
        };
        var html = await RenderAsync(options, source, directoryUrls, token);
        return options.WriteEmbeddedAssets != useCdn
            && html.Contains($"href=\"{expectedAssetRoot}/stylesheets/material3.css\"", StringComparison.Ordinal)
            && html.Contains($"rel=\"canonical\" href=\"{BaseUrl}{route}\"", StringComparison.Ordinal)
            && html.Contains("<section>rendered body</section>", StringComparison.Ordinal);
    }

    /// <summary>Counts the additional route directory used when a page is not itself an index.</summary>
    /// <param name="directoryUrls">Whether the page is served as a directory.</param>
    /// <param name="index">Whether the page is already an index.</param>
    /// <returns>One additional directory or zero.</returns>
    private static int ServedDirectoryAdjustment(bool directoryUrls, bool index) => directoryUrls && !index ? 1 : 0;

    /// <summary>Checks controls and the distinction between raw and plain-text footer content.</summary>
    /// <param name="label">Unique label for generated chrome.</param>
    /// <param name="width">Logo width.</param>
    /// <param name="height">Logo height.</param>
    /// <param name="rawFooter">Whether to supply explicit footer HTML.</param>
    /// <param name="scrollToTop">Whether to include the scroll control.</param>
    /// <param name="token">Test cancellation token.</param>
    /// <returns>True when configured options match the generated HTML.</returns>
    private static async Task<bool> VerifyChromeAsync(string label, int width, int height, bool rawFooter, bool scrollToTop, CancellationToken token)
    {
        var raw = $"<small>Raw {label}</small>";
        var options = Material3ThemeOptions.Default.WithSiteName(Encoding.UTF8.GetBytes($"Café {label}")).WithLogo("brand.svg"u8).WithLogoSize(width, height) with
        {
            Language = [.. "fr-CA"u8],
            Copyright = Encoding.UTF8.GetBytes($"Copyright {label} & contributors"),
            CopyrightHtml = rawFooter ? Encoding.UTF8.GetBytes(raw) : [],
            EnableScrollToTop = scrollToTop,
        };
        var html = await RenderAsync(options, "page.md", false, token);
        var expectedLogo = string.Create(CultureInfo.InvariantCulture, $"<img src=\"brand.svg\" alt=\"Café {label}\" width=\"{width}\" height=\"{height}\">");
        return html.Contains("""<html lang="fr-CA" class="md3" data-md-color-scheme="default">""", StringComparison.Ordinal)
            && html.Contains(expectedLogo, StringComparison.Ordinal)
            && html.Contains(raw, StringComparison.Ordinal) == rawFooter
            && html.Contains($"Copyright {label} &amp; contributors", StringComparison.Ordinal) != rawFooter
            && html.Contains("""data-md-component="top" """, StringComparison.Ordinal) == scrollToTop;
    }

    /// <summary>Configures the plugin directly so no CDN requests are made while rendering.</summary>
    /// <param name="options">Theme options.</param>
    /// <param name="path">Page's source-relative path.</param>
    /// <param name="directoryUrls">Whether pages are served as directories.</param>
    /// <param name="token">Test cancellation token.</param>
    /// <returns>Themed HTML.</returns>
    private static async Task<string> RenderAsync(Material3ThemeOptions options, string path, bool directoryUrls, CancellationToken token)
    {
        var plugin = new Material3ThemePlugin(options);
        var configuration = new BuildConfigureContext(default, default, [plugin], new()) { UseDirectoryUrls = directoryUrls };
        await plugin.ConfigureAsync(configuration, token);
        ArrayBufferWriter<byte> output = new();
        PagePostRenderContext context = new(path, "# Model page"u8, "<section>rendered body</section>"u8, output);
        plugin.PostRender(in context);
        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    /// <summary>Checks markup in ordinary text and the exact source retained under a code span.</summary>
    /// <param name="label">Known icon name.</param>
    /// <param name="custom">Whether to supply an inline resolver.</param>
    /// <returns>True when the right icon is emitted exactly once.</returns>
    private static bool VerifyIcons(string label, bool custom)
    {
        var marker = $":material-{label}:";
        var code = $"`{marker}`";
        var source = $"Before {marker} after {code}";
        var plugin = new IconShortcodePlugin(custom ? new TestIconResolver() : null);
        ArrayBufferWriter<byte> output = new();
        PagePreRenderContext context = new("page.md", Encoding.UTF8.GetBytes(source), output);
        plugin.PreRender(in context);
        var result = Encoding.UTF8.GetString(output.WrittenSpan);
        return result.StartsWith("Before ", StringComparison.Ordinal)
            && result.EndsWith($" after {code}", StringComparison.Ordinal)
            && result.Contains(custom ? $"<svg>{label}</svg>" : $"material-symbols-outlined\">{label}", StringComparison.Ordinal)
            && !result.Contains($"Before {marker}", StringComparison.Ordinal);
    }

    /// <summary>Inline resolver returning the exact requested name for comparison.</summary>
    private sealed class TestIconResolver : IIconResolver
    {
        /// <inheritdoc/>
        public bool TryResolve(ReadOnlySpan<byte> iconName, IBufferWriter<byte> writer)
        {
            writer.Write("<svg>"u8);
            writer.Write(iconName);
            writer.Write("</svg>"u8);
            return true;
        }
    }
}
