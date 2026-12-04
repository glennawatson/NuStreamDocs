// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Fonts.Tests;

/// <summary>End-to-end coverage for <see cref="FontsPlugin"/> using the local provider (offline).</summary>
public class FontsPluginTests
{
    /// <summary>Directory holding the fixture fonts.</summary>
    private const string FontDirectory = "fonts";

    /// <summary>Expected units per em in the fixture.</summary>
    private const int UnitsPerEm = 2048;

    /// <summary>Expected ascender in the fixture.</summary>
    private const int Ascender = 1900;

    /// <summary>Expected descender in the fixture.</summary>
    private const int Descender = -500;

    /// <summary>Height of the fixture's lowercase x.</summary>
    private const int XHeight = 1082;

    /// <summary>Expected cap height in the fixture.</summary>
    private const int CapHeight = 1462;

    /// <summary>Expected normal weight in the fixture.</summary>
    private const int NormalWeight = 400;

    /// <summary>Expected number of generated assets.</summary>
    private const int ExpectedCount = 2;

    /// <summary>Filename of the fallback local font fixture.</summary>
    private const string LocalFont = "local.woff2";

    /// <summary>First unrecognized font payload.</summary>
    private static readonly byte[] FirstPayload = [1];

    /// <summary>Second unrecognized font payload.</summary>
    private static readonly byte[] SecondPayload = [2];

    /// <summary>Subset stylesheets expected for automatic Fontsource resolution.</summary>
    private static readonly string[] DefaultSubsetNames = ["latin", "latin-ext"];

    /// <summary>With no declared faces, the plugin contributes nothing.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NoFacesContributesNothing()
    {
        var plugin = new FontsPlugin();
        using TempDir dir = new();
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [], new()), CancellationToken.None);
        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(0);
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        await Assert.That(sink.WrittenCount).IsEqualTo(0);
        await Assert.That(plugin.Name.SequenceEqual("fonts"u8)).IsTrue();
    }

    /// <summary>A local face produces a hashed woff2 asset, a fonts.css that defines the face, the fallback face, and the theme variable, plus a preload + stylesheet link in the head.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task LocalFaceEmitsAssetsCssAndHeadLinks()
    {
        using TempDir dir = new();
        _ = Directory.CreateDirectory(Path.Combine(dir.Root, FontDirectory));
        var woff2 = StubFont.BuildWoff2(UnitsPerEm, Ascender, Descender, 0, XHeight, CapHeight);
        await File.WriteAllBytesAsync(Path.Combine(dir.Root, FontDirectory, "MyFont-Regular.woff2"), woff2);

        var face = new FontFace(
            [.. "myfont"u8],
            [.. "MyFont"u8],
            FontProviderKind.Local,
            [NormalWeight],
            [FontStyle.Normal],
            [],
            FontDisplay.Swap,
            true,
            GenericFontFamily.SansSerif,
            ["fonts/MyFont-*.woff2"],
            [[.. "--md-text-font"u8]]);
        var plugin = new FontsPlugin(FontsOptions.Default.AddFace(face));
        await plugin.ConfigureAsync(new(dir.Root, Path.Combine(dir.Root, "site"), [], new()), CancellationToken.None);

        var assets = plugin.StaticAssets;
        await Assert.That(assets.Length).IsEqualTo(ExpectedCount);
        byte[]? cssBytes = null;
        var hasWoff2 = false;
        for (var i = 0; i < assets.Length; i++)
        {
            if (assets[i].Path.Value == "assets/fonts/fonts.css")
            {
                cssBytes = assets[i].Bytes;
            }
            else if (assets[i].Path.Value.StartsWith("assets/fonts/", StringComparison.Ordinal)
                     && assets[i].Path.Value.EndsWith(".woff2", StringComparison.Ordinal))
            {
                hasWoff2 = true;
                await Assert.That(assets[i].Bytes.SequenceEqual(woff2)).IsTrue();
            }
        }

        await Assert.That(hasWoff2).IsTrue();
        await Assert.That(cssBytes).IsNotNull();
        var css = Encoding.UTF8.GetString(cssBytes!);
        await Assert.That(css).Contains("@font-face{font-family:\"MyFont\";");
        await Assert.That(css).Contains("@font-face{font-family:\"MyFont fallback\"");
        await Assert.That(css).Contains("--md-text-font:var(--nstd-font-myfont);");

        ArrayBufferWriter<byte> head = new();
        plugin.WriteHeadExtra(head);
        var headHtml = Encoding.UTF8.GetString(head.WrittenSpan);
        await Assert.That(headHtml).Contains("rel=\"preload\"");
        await Assert.That(headHtml).Contains("as=\"font\"");
        await Assert.That(headHtml).Contains("<link rel=\"stylesheet\" href=\"/assets/fonts/fonts.css\">");
    }

    /// <summary>Only the latest font configuration emits assets and keeps previously published CSS intact.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task LastRegistrationOwnsTheGeneratedAssets(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var fontPath = Path.Combine(dir.Root, LocalFont);
        await File.WriteAllBytesAsync(fontPath, FirstPayload, cancellationToken);
        var original = FontsOptions.Default.AddLocalFont("First"u8, LocalFont).WithOffline(true);
        var replacement = original.ClearFaces().AddLocalFont("Latest"u8, LocalFont).WithoutPreload()
            .WithOutputSubdirectory("assets/écriture");
        FontsRecordingLogger logger = new();
        FontsPlugin skipped = new(original);
        FontsPlugin active = new(replacement, logger);
        IPlugin[] registration = [skipped, active, new UnrelatedPlugin()];
        var context = new BuildConfigureContext(dir.Root, dir.Root, registration, new());
        await skipped.ConfigureAsync(context, cancellationToken);
        await active.ConfigureAsync(context, cancellationToken);
        var priorCss = active.StaticAssets[^1].Bytes;
        var priorSnapshot = priorCss.AsSpan().ToArray();
        await File.WriteAllBytesAsync(fontPath, SecondPayload, cancellationToken);
        await active.ConfigureAsync(context, cancellationToken);

        ArrayBufferWriter<byte> head = new();
        active.WriteHeadExtra(head);
        await Assert.That(skipped.StaticAssets).IsEmpty();
        await Assert.That(active.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(priorCss.SequenceEqual(priorSnapshot)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(active.StaticAssets[^1].Bytes)).Contains("font-family:\"Latest\"");
        await Assert.That(Encoding.UTF8.GetString(head.WrittenSpan)).IsEqualTo("<link rel=\"stylesheet\" href=\"/assets/écriture/fonts.css\">\n");
        await Assert.That(logger.Events).Contains(LogLevel.Warning);
        await Assert.That(logger.Events).Contains(LogLevel.Information);
    }

    /// <summary>Automatic Google subsets are selected from Markdown content without fetching unused resources.</summary>
    /// <param name="rootKind">Whether the input directory exists and contains text.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments("document")]
    [Arguments("empty-path")]
    [Arguments("missing-directory")]
    public async Task AutoSubsetsRespectTheBuildInput(string rootKind, CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var options = FontsOptions.Default.AddGoogleFont("Fixture Family"u8).WithSubsets("auto"u8.ToArray())
            .WithOffline(true).WithCacheDirectory(dir.Root);
        var cache = new FontDownloadCache(dir.Root, true);
        var cssUrl = GoogleFontProvider.BuildStylesheetUrl(options.Faces[0]);
        const string Latin = "https://example.test/latin.woff2";
        const string Cyrillic = "https://example.test/cyrillic.woff2";
        const string Greek = "https://example.test/greek.woff2";
        const string Css = $$"""
                   /* latin */
                   @font-face { src:url({{Latin}}); unicode-range:U+0000-00FF; }
                   /* cyrillic */
                   @font-face { src:url({{Cyrillic}}); unicode-range:U+0400-04FF; }
                   /* greek */
                   @font-face { src:url({{Greek}}); unicode-range:U+0370-03FF; }
                   """;
        await File.WriteAllTextAsync(cache.CacheFilePath(cssUrl), Css, cancellationToken);
        await File.WriteAllBytesAsync(cache.CacheFilePath(Latin), FirstPayload, cancellationToken);
        var hasDocument = rootKind == "document";
        DirectoryPath input = rootKind switch
        {
            "document" => dir.Root,
            "empty-path" => default,
            _ => Path.Combine(dir.Root, "absent")
        };
        if (hasDocument)
        {
            await File.WriteAllTextAsync(Path.Combine(dir.Root, "first.md"), "Привет", cancellationToken);
            await File.WriteAllBytesAsync(cache.CacheFilePath(Cyrillic), SecondPayload, cancellationToken);
        }

        FontsPlugin plugin = new(options);
        await plugin.ConfigureAsync(new(input, dir.Root, [plugin], new()), cancellationToken);
        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(hasDocument ? ExpectedCount + 1 : ExpectedCount);
        var published = Encoding.UTF8.GetString(plugin.StaticAssets[^1].Bytes);
        await Assert.That(published.Contains("U+0400-04FF", StringComparison.Ordinal)).IsEqualTo(hasDocument);
        await Assert.That(published).DoesNotContain("U+0370-03FF");
    }

    /// <summary>An automatic Fontsource face falls back to the two default subsets.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task FontsourceAutoUsesDefaultSubsets(CancellationToken cancellationToken)
    {
        using TempDir dir = new();
        var options = FontsOptions.Default.AddFontsourceFont("Fixture Family"u8).WithSubsets("auto"u8.ToArray())
            .WithOffline(true).WithCacheDirectory(dir.Root);
        var cache = new FontDownloadCache(dir.Root, true);
        foreach (var subset in DefaultSubsetNames)
        {
            var stylesheet = FontsourceProvider.BuildStylesheetUrl("fixture-family", "latest", subset, NormalWeight, FontStyle.Normal);
            await File.WriteAllTextAsync(cache.CacheFilePath(stylesheet), "/* No published face. */", cancellationToken);
        }

        FontsPlugin plugin = new(options);
        await plugin.ConfigureAsync(new(dir.Root, dir.Root, [plugin], new()), cancellationToken);
        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(1);
        var css = Encoding.UTF8.GetString(plugin.StaticAssets[0].Bytes);
        await Assert.That(css).Contains("--nstd-font-fixture-family");
        await Assert.That(css).DoesNotContain("@font-face");
    }

    /// <summary>Records the diagnostic levels produced by the font plugin.</summary>
    private sealed class FontsRecordingLogger : ILogger
    {
        /// <summary>Gets the levels emitted by the plugin.</summary>
        public List<LogLevel> Events { get; } = [];

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Events.Add(logLevel);
    }

    /// <summary>Represents a later registration that does not configure fonts.</summary>
    private sealed class UnrelatedPlugin : IPlugin
    {
        /// <inheritdoc />
        public ReadOnlySpan<byte> Name => "unrelated"u8;
    }
}
