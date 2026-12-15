// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Plugins.ExtraAssets;

namespace NuStreamDocs.Tests;

/// <summary>Behavior tests for <c>ExtraAssetsPlugin</c>.</summary>
public class ExtraAssetsTests
{
    /// <summary>Hex character count in a <c>?v=</c> asset hash token.</summary>
    private const int VersionHashHexLength = 8;

    /// <summary>Sample CSS body used across file-based tests.</summary>
    private const string RedBodyCss = "body { color: red; }";

    /// <summary>Repeated <c>AddExtraCss</c> calls fold onto a single plugin instance.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FoldsRepeatedAddCallsOntoOnePlugin()
    {
        var fixture = TempDir.Create();
        try
        {
            var builder = new DocBuilder()
                .WithInput(fixture.Root)
                .WithOutput(fixture.Output)
                .AddExtraCssInline("one.css", [.. "a { color: red }"u8])
                .AddExtraCssInline("two.css", [.. "b { color: blue }"u8]);

            // Trigger configure so head fragment + asset list materialize.
            await builder.BuildAsync();

            var plugin = ExtractPlugin(builder);
            var assets = plugin.StaticAssets;
            var assetPaths = new FilePath[assets.Length];
            for (var i = 0; i < assets.Length; i++)
            {
                assetPaths[i] = assets[i].Path;
            }

            await Assert.That(assetPaths).Contains("assets/extra/one.css");
            await Assert.That(assetPaths).Contains("assets/extra/two.css");
        }
        finally
        {
            fixture.Dispose();
        }
    }

    /// <summary>Inline CSS sources ship as static assets under <c>assets/extra/</c>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InlineCssIsExposedAsStaticAsset()
    {
        ExtraAssetsPlugin plugin = new();
        plugin.AddCss(ExtraAssetSource.Inline("brand.css", [.. "body{}"u8]));
        BuildConfigureContext context = new("/in", "/out", [], new());
        await plugin.ConfigureAsync(context, CancellationToken.None);

        var assets = plugin.StaticAssets;
        await Assert.That(assets).HasSingleItem();
        await Assert.That(assets[0].Path).IsEqualTo("assets/extra/brand.css");
    }

    /// <summary>Head fragments are emitted in registration order: CSS first, then JS.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task HeadFragmentEmitsLinkAndScript()
    {
        ExtraAssetsPlugin plugin = new();
        plugin.AddCss(ExtraAssetSource.Inline("a.css", [.. "x"u8]));
        plugin.AddJs(ExtraAssetSource.External("https://cdn.example/x.js"));
        BuildConfigureContext context = new("/in", "/out", [], new());
        await plugin.ConfigureAsync(context, CancellationToken.None);

        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var head = Encoding.UTF8.GetString(sink.WrittenSpan);

        var cssHash = VersionHash("x"u8);
        await Assert.That(head).Contains($"<link rel=\"stylesheet\" href=\"/assets/extra/a.css?v={cssHash}\">");
        await Assert.That(head).Contains("<script src=\"https://cdn.example/x.js\" defer></script>");
        var linkIndex = head.IndexOf("<link", StringComparison.Ordinal);
        var scriptIndex = head.IndexOf("<script", StringComparison.Ordinal);
        await Assert.That(linkIndex).IsLessThan(scriptIndex);
    }

    /// <summary>Raw URL query separators and filename quotes remain data inside their HTML attributes.</summary>
    /// <param name="cancellationToken">Cancellation for asset configuration.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task HeadAttributesEscapeRawUrlsAndAssetNames(CancellationToken cancellationToken)
    {
        ExtraAssetsPlugin plugin = new();
        plugin.AddCss(ExtraAssetSource.External("https://cdn.example/theme.css?color=blue&size=large"));
        const string OutputName = "site&amp;\"日本語\".js";
        plugin.AddJs(ExtraAssetSource.Inline(OutputName, [.. "export {};"u8]).AsModule());
        await plugin.ConfigureAsync(default, cancellationToken);

        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var jsHash = VersionHash("export {};"u8);
        var expected = "<link rel=\"stylesheet\" href=\"https://cdn.example/theme.css?color=blue&amp;size=large\">"
            + $"<script src=\"/assets/extra/site&amp;amp;&quot;日本語&quot;.js?v={jsHash}\" type=\"module\"></script>";
        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(expected);
        await Assert.That(plugin.StaticAssets[0].Path.Value).IsEqualTo($"assets/extra/{OutputName}");
    }

    /// <summary>External URL sources emit a tag without shipping any asset.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExternalUrlShipsNoAsset()
    {
        ExtraAssetsPlugin plugin = new();
        plugin.AddCss(ExtraAssetSource.External("https://cdn.example/x.css"));
        BuildConfigureContext context = new("/in", "/out", [], new());
        await plugin.ConfigureAsync(context, CancellationToken.None);

        await Assert.That(plugin.StaticAssets).IsEmpty();
    }

    /// <summary>WriteHeadExtra is a no-op when no sources are registered.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyHeadFragmentIsNoOp()
    {
        ExtraAssetsPlugin plugin = new();
        await plugin.ConfigureAsync(default, CancellationToken.None);
        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        await Assert.That(sink.WrittenCount).IsEqualTo(0);
    }

    /// <summary>External URL CSS / JS sources do not contribute to StaticAssets but appear in head.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExternalUrlSkipsStaticAssetEmit()
    {
        ExtraAssetsPlugin plugin = new();
        plugin.AddCss(ExtraAssetSource.External("https://cdn.test/x.css"));
        plugin.AddJs(ExtraAssetSource.External("https://cdn.test/x.js"));
        await plugin.ConfigureAsync(default, CancellationToken.None);

        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(0);

        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var head = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(head).Contains("https://cdn.test/x.css");
        await Assert.That(head).Contains("https://cdn.test/x.js");
    }

    /// <summary>File-kind CSS sources read disk bytes and ship as static assets.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FileKindReadsBytesAndShips()
    {
        using var dir = TempDir.Create();
        var path = Path.Combine(dir.Root, "extra.css");
        await File.WriteAllTextAsync(path, RedBodyCss);

        ExtraAssetsPlugin plugin = new();
        plugin.AddCss(ExtraAssetSource.File(path));
        await plugin.ConfigureAsync(default, CancellationToken.None);

        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(plugin.StaticAssets[0].Bytes)).Contains("color: red");
    }

    /// <summary>Inline-kind sources ship their bytes verbatim and head emits a defer-script tag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task InlineKindShipsBytesAndEmitsScript()
    {
        ExtraAssetsPlugin plugin = new();
        plugin.AddJs(ExtraAssetSource.Inline("inline.js", [.. "console.log('hi')"u8]));
        await plugin.ConfigureAsync(default, CancellationToken.None);

        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(1);
        await Assert.That(plugin.StaticAssets[0].Path).IsEqualTo("assets/extra/inline.js");

        ArrayBufferWriter<byte> sink = new();
        plugin.WriteHeadExtra(sink);
        var head = Encoding.UTF8.GetString(sink.WrittenSpan);
        var inlineHash = VersionHash("console.log('hi')"u8);
        await Assert.That(head).Contains($"/assets/extra/inline.js?v={inlineHash}");
        await Assert.That(head).Contains("defer");
    }

    /// <summary>Changing a local asset's content changes its <c>?v=</c> cache-busting query token.</summary>
    /// <param name="cancellationToken">Cancellation for fixture I/O.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReconfigureUpdatesContentHashQueryWhenBytesChange(CancellationToken cancellationToken)
    {
        using var dir = TempDir.Create();
        var path = Path.Combine(dir.Root, "extra.css");
        await File.WriteAllTextAsync(path, RedBodyCss, cancellationToken);

        ExtraAssetsPlugin plugin = new();
        plugin.AddCss(ExtraAssetSource.File(path));
        await plugin.ConfigureAsync(default, cancellationToken);
        ArrayBufferWriter<byte> firstSink = new();
        plugin.WriteHeadExtra(firstSink);
        var firstHead = Encoding.UTF8.GetString(firstSink.WrittenSpan);

        await File.WriteAllTextAsync(path, "body { color: blue; }", cancellationToken);
        await plugin.ConfigureAsync(default, cancellationToken);
        ArrayBufferWriter<byte> secondSink = new();
        plugin.WriteHeadExtra(secondSink);
        var secondHead = Encoding.UTF8.GetString(secondSink.WrittenSpan);

        await Assert.That(firstHead).Contains($"?v={VersionHash("body { color: red; }"u8)}");
        await Assert.That(secondHead).Contains($"?v={VersionHash("body { color: blue; }"u8)}");
        await Assert.That(secondHead).IsNotEqualTo(firstHead);
    }

    /// <summary>Computes the expected 8-character lowercase SHA-256 prefix for <paramref name="bytes"/>.</summary>
    /// <param name="bytes">Asset UTF-8 bytes.</param>
    /// <returns>Eight lowercase hex characters.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string VersionHash(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes))[..VersionHashHexLength];

    /// <summary>Pulls the singleton <c>ExtraAssetsPlugin</c> back out of the builder via the public extension.</summary>
    /// <param name="builder">Builder.</param>
    /// <returns>The folded plugin instance.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ExtraAssetsPlugin ExtractPlugin(DocBuilder builder) =>
        builder.GetOrAddPlugin<ExtraAssetsPlugin>();

    /// <summary>Disposable temp directory fixture used by the build-driving tests in this file.</summary>
    private sealed class TempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TempDir"/> class.</summary>
        /// <param name="root">Absolute path to the temp root.</param>
        private TempDir(string root)
        {
            Root = root;
            Output = Path.Combine(root, "_site");
        }

        /// <summary>Gets the absolute path to the temp root.</summary>
        public string Root { get; }

        /// <summary>Gets the absolute path to the output directory.</summary>
        public string Output { get; }

        /// <summary>Creates a fresh temp directory under <c>Path.GetTempPath</c>.</summary>
        /// <returns>A new fixture; caller must dispose.</returns>
        public static TempDir Create()
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                $"smkd-extras-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}");
            _ = Directory.CreateDirectory(root);
            return new(root);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }
}
