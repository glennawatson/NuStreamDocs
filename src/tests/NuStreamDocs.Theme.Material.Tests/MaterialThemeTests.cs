// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Templating;

namespace NuStreamDocs.Theme.Material.Tests;

/// <summary>End-to-end tests for the Material theme assembly.</summary>
public class MaterialThemeTests
{
    /// <summary>The rendered head and published assets honor CSS and script registrations, source bytes, and script kind.</summary>
    /// <param name="themeFirst">Whether the theme is registered before the asset provider.</param>
    /// <param name="cancellationToken">Cancels asset writes and the build.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task GeneratedExtraAssetsMatchTheRenderedHead(bool themeFirst, CancellationToken cancellationToken)
    {
        const int Samples = 24;
        const int MaxLength = 16;
        const int VersionHashHexLength = 8;
        const string AssetDirectory = "assets/extra";
        return Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaxLength], Gen.Bool).SampleAsync(
            async (word, module) =>
            {
                using var fixture = TempBuildTree.Create();
                var cssName = $"theme-{word}.css";
                var jsName = $"script-{word}.js";
                var file = Path.Combine(fixture.Root, cssName);
                var css = $".{word} {{color:red}}";
                var script = $"window.test = '{word}';";
                await File.WriteAllTextAsync(file, css, cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "index.md"), "# Home", cancellationToken);
                var builder = new DocBuilder().WithInput(fixture.Docs).WithOutput(fixture.Site);
                if (themeFirst)
                {
                    _ = builder.UseMaterialTheme();
                }

                _ = builder.AddExtraCss(file).AddExtraCssLink($"https://example.test/{word}.css?q=a&b=c");
                var cssBytes = Encoding.UTF8.GetBytes(css);
                var scriptBytes = Encoding.UTF8.GetBytes(script);
                _ = module ? builder.AddExtraJsModuleInline(jsName, scriptBytes) : builder.AddExtraJsInline(jsName, scriptBytes);
                _ = builder.UsePlugin(new PluginStylesheetProvider());
                if (!themeFirst)
                {
                    _ = builder.UseMaterialTheme();
                }

                await builder.BuildAsync(cancellationToken);

                var directory = Path.Combine(fixture.Site, AssetDirectory);
                var html = await File.ReadAllTextAsync(Path.Combine(fixture.Site, "index.html"), cancellationToken);
                var publishedCss = await File.ReadAllTextAsync(Path.Combine(directory, cssName), cancellationToken);
                var publishedScript = await File.ReadAllTextAsync(Path.Combine(directory, jsName), cancellationToken);
                var cssHash = Convert.ToHexStringLower(SHA256.HashData(cssBytes))[..VersionHashHexLength];
                var jsHash = Convert.ToHexStringLower(SHA256.HashData(scriptBytes))[..VersionHashHexLength];
                const string PluginTag = "<link rel=\"stylesheet\" href=\"assets/extensions/plugin.css\">";
                var localTag = $"<link rel=\"stylesheet\" href=\"{AssetDirectory}/{cssName}?v={cssHash}\">";
                var remoteTag = $"<link rel=\"stylesheet\" href=\"https://example.test/{word}.css?q=a&amp;b=c\">";
                var scriptTarget = $"src=\"{AssetDirectory}/{jsName}?v={jsHash}\" {(module ? "type=\"module\"" : "defer")}></script>";
                var pluginAt = html.IndexOf(PluginTag, StringComparison.Ordinal);
                var stylesheetAt = html.IndexOf(localTag + remoteTag, StringComparison.Ordinal);
                return pluginAt >= 0 && stylesheetAt > pluginAt && html.IndexOf(scriptTarget, StringComparison.Ordinal) > stylesheetAt
                    && publishedCss == css && publishedScript == script && Directory.GetFiles(directory).Length == 2;
            },
            seed: "0000007mYRGG",
            iter: Samples,
            threads: 1);
    }

    /// <summary>Loading the theme should compile every shipped template and asset.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LoadCompilesAllTemplatesAndAssets()
    {
        var theme = MaterialTheme.Load();

        await Assert.That(theme.Page.InstructionCount).IsGreaterThan(0);
        await Assert.That(theme.Partials.GetAlternateLookup<ReadOnlySpan<byte>>().ContainsKey("header"u8)).IsTrue();
        await Assert.That(theme.Partials.GetAlternateLookup<ReadOnlySpan<byte>>().ContainsKey("sidebar"u8)).IsTrue();
        await Assert.That(theme.StaticAssets.ContainsKey("assets/stylesheets/material.min.css")).IsTrue();
    }

    /// <summary>Rendering the page template against a small data scope should produce a Material shell.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PageTemplateRendersMaterialShell()
    {
        var theme = MaterialTheme.Load();
        Dictionary<byte[], ReadOnlyMemory<byte>> scalars = [with(ByteArrayComparer.Instance)];
        scalars[[.. "language"u8]] = (byte[])[.. "en"u8];
        scalars[[.. "site_name"u8]] = (byte[])[.. "Test Site"u8];
        scalars[[.. "site_root"u8]] = (byte[])[.. "/"u8];
        scalars[[.. "page_title"u8]] = (byte[])[.. "Hi"u8];
        scalars[[.. "body"u8]] = (byte[])[.. "<h1>Hello</h1>"u8];
        scalars[[.. "asset_root"u8]] = (byte[])[.. "/assets"u8];
        scalars[[.. "copyright"u8]] = ReadOnlyMemory<byte>.Empty;
        TemplateData data = new(scalars, null);

        ArrayBufferWriter<byte> writer = new();
        theme.Page.Render(data, theme.Partials, writer);
        var html = Encoding.UTF8.GetString(writer.WrittenSpan);

        await Assert.That(html).Contains("<!doctype html>");
        await Assert.That(html).Contains("Test Site");
        await Assert.That(html).Contains("<h1>Hello</h1>");
        await Assert.That(html).Contains("/assets/stylesheets/material.min.css");
    }

    /// <summary>Embedded mode should write the bundle and wrap pages in the Material shell.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task EmbeddedModeWritesAssetsAndWrapsPages()
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "intro.md"), "# Intro\n\nbody");

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseMaterialTheme(static opts => opts.WithSiteName("Hi"))
            .BuildAsync();

        var cssPath = Path.Combine(fixture.Site, "assets", "stylesheets", "material.min.css");
        await Assert.That(File.Exists(cssPath)).IsTrue();
        var extrasPath = Path.Combine(Path.GetDirectoryName(cssPath)!, "extras.css");
        await Assert.That(File.Exists(extrasPath)).IsTrue();

        var pagePath = Path.Combine(fixture.Site, "intro.html");
        var html = await File.ReadAllTextAsync(pagePath);
        await Assert.That(html).Contains("<!doctype html>");
        await Assert.That(html).Contains("Hi");
        await Assert.That(html).Contains("<h1>");
        await Assert.That(html).Contains("href=\"assets/stylesheets/material.min.css\"");
        await Assert.That(html).Contains("href=\"assets/stylesheets/extras.css\"");
    }

    /// <summary>CDN mode should skip the asset write and point the page template at the CDN URL.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CdnModeSkipsAssetsAndPointsAtCdn()
    {
        using var fixture = TempBuildTree.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Docs, "page.md"), "# Page");

        await new DocBuilder()
            .WithInput(fixture.Docs)
            .WithOutput(fixture.Site)
            .UseMaterialTheme(static opts => opts.WithCdnRoot("https://example.test/material") with
            {
                AssetSource = MaterialAssetSource.Cdn
            })
            .BuildAsync();

        var cssPath = Path.Combine(fixture.Site, "assets", "stylesheets", "material.min.css");
        await Assert.That(File.Exists(cssPath)).IsFalse();

        var pagePath = Path.Combine(fixture.Site, "page.html");
        var html = await File.ReadAllTextAsync(pagePath);
        await Assert.That(html).Contains("https://example.test/material/stylesheets/material.min.css");
    }

    /// <summary>Test head provider simulating an extension stylesheet registered after caller extra assets.</summary>
    private sealed class PluginStylesheetProvider : IPlugin, IHeadExtraProvider
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "plugin-stylesheet-test"u8;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void WriteHeadExtra(IBufferWriter<byte> writer) =>
            writer.Write("<link rel=\"stylesheet\" href=\"/assets/extensions/plugin.css\">"u8);
    }
}
