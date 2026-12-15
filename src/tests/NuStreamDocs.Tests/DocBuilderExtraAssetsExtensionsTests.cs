// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Plugins.ExtraAssets;

namespace NuStreamDocs.Tests;

/// <summary>Tests for <c>DocBuilderExtraAssetsExtensions</c>.</summary>
public class DocBuilderExtraAssetsExtensionsTests
{
    /// <summary>Hex character count in a <c>?v=</c> asset hash token.</summary>
    private const int VersionHashHexLength = 8;

    /// <summary>Gets a minimal valid ES module payload.</summary>
    private static ReadOnlySpan<byte> EmptyModuleUtf8 => "export {};"u8;

    /// <summary>AddExtraCss(file) registers a single source.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExtraCssFileRegisters()
    {
        DocBuilder builder = new();
        var result = builder.AddExtraCss("style.css");
        var plugin = builder.GetOrAddPlugin<ExtraAssetsPlugin>();
        await Assert.That(plugin.StaticAssets).IsNotNull();
        await Assert.That(result).IsSameReferenceAs(builder);
    }

    /// <summary>AddExtraCss(params) registers multiple sources.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExtraCssParamsRegisters()
    {
        DocBuilder builder = new();
        var result = builder.AddExtraCss("a.css", "b.css", "c.css");
        var plugin = builder.GetOrAddPlugin<ExtraAssetsPlugin>();
        await Assert.That(plugin.StaticAssets).IsNotNull();
        await Assert.That(result).IsSameReferenceAs(builder);
    }

    /// <summary>AddExtraCssInline accepts an inline payload.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExtraCssInline()
    {
        DocBuilder builder = new();
        var result = builder.AddExtraCssInline("inline.css", [.. "body{}"u8]);
        await Assert.That(result).IsSameReferenceAs(builder);
    }

    /// <summary>AddExtraCssEmbedded registers an embedded resource.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExtraCssEmbedded()
    {
        DocBuilder builder = new();
        var result = builder.AddExtraCssEmbedded(
            typeof(DocBuilderExtraAssetsExtensionsTests).Assembly,
            "missing.resource",
            "x.css");
        await Assert.That(result).IsSameReferenceAs(builder);
    }

    /// <summary>AddExtraCssLink(url) registers an external link.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExtraCssLink()
    {
        DocBuilder builder = new();
        var result = builder.AddExtraCssLink("https://x.test/a.css");
        await Assert.That(result).IsSameReferenceAs(builder);
    }

    /// <summary>AddExtraCssLink(params) registers multiple external hrefs.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExtraCssLinkParams()
    {
        DocBuilder builder = new();
        var result = builder.AddExtraCssLink("https://x.test/a.css", "https://x.test/b.css");
        await Assert.That(result).IsSameReferenceAs(builder);
    }

    /// <summary>AddExtraJs covers the full surface.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AddExtraJsAllShapes()
    {
        DocBuilder builder = new();
        await Assert.That(builder.AddExtraJs("x.js")).IsSameReferenceAs(builder);
        await Assert.That(builder.AddExtraJs("a.js", "b.js")).IsSameReferenceAs(builder);
        await Assert.That(builder.AddExtraJsInline("inline.js", [.. "var x;"u8])).IsSameReferenceAs(builder);
        await Assert
            .That(
                builder.AddExtraJsEmbedded(
                    typeof(DocBuilderExtraAssetsExtensionsTests).Assembly,
                    "missing.js",
                    "embed.js")).IsSameReferenceAs(builder);
        await Assert.That(builder.AddExtraJsLink("https://x.test/a.js")).IsSameReferenceAs(builder);
        await Assert.That(builder.AddExtraJsLink("https://x.test/a.js", "https://x.test/b.js"))
            .IsSameReferenceAs(builder);
    }

    /// <summary>Local, inline, embedded, and remote modules emit in registration order.</summary>
    /// <param name="cancellationToken">Cancellation for fixture I/O.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ModuleRegistrationShipsTheExpectedAssets(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        var css = Path.Join(fixture.Input, "extra.css");
        var script = Path.Join(fixture.Input, "plain.js");
        var moduleA = Path.Join(fixture.Input, "first.js");
        var moduleB = Path.Join(fixture.Input, "second.js");
        await File.WriteAllTextAsync(css, "body{}", cancellationToken);
        await File.WriteAllTextAsync(script, "plain();", cancellationToken);
        await File.WriteAllTextAsync(moduleA, "export const first = 1;", cancellationToken);
        await File.WriteAllTextAsync(moduleB, "export const second = 2;", cancellationToken);
        var builder = new DocBuilder()
            .AddExtraCss((FilePath)css)
            .AddExtraJs((FilePath)script)
            .AddExtraJsModule((FilePath)moduleA)
            .AddExtraJsModule([moduleB])
            .AddExtraJsModuleInline("inline.js", [.. EmptyModuleUtf8])
            .AddExtraJsModuleEmbedded(typeof(DocBuilderExtraAssetsExtensionsTests).Assembly, "NuStreamDocs.Tests.sample.txt", "resource.js")
            .AddExtraJsModuleLink("https://example.test/remote.js");
        var plugin = builder.GetOrAddPlugin<ExtraAssetsPlugin>();

        await plugin.ConfigureAsync(new(fixture.Input, fixture.Output, [plugin], new()), cancellationToken);

        ArrayBufferWriter<byte> head = new();
        plugin.WriteHeadExtra(head);
        var assets = plugin.StaticAssets;
        string[] expected =
        [
            $"<link rel=\"stylesheet\" href=\"/assets/extra/extra.css?v={VersionHash(assets[0].Bytes)}\">",
            $"<script src=\"/assets/extra/plain.js?v={VersionHash(assets[1].Bytes)}\" defer></script>",
            $"<script src=\"/assets/extra/first.js?v={VersionHash(assets[2].Bytes)}\" type=\"module\"></script>",
            $"<script src=\"/assets/extra/second.js?v={VersionHash(assets[3].Bytes)}\" type=\"module\"></script>",
            $"<script src=\"/assets/extra/inline.js?v={VersionHash(assets[4].Bytes)}\" type=\"module\"></script>",
            $"<script src=\"/assets/extra/resource.js?v={VersionHash(assets[5].Bytes)}\" type=\"module\"></script>",
            "<script src=\"https://example.test/remote.js\" type=\"module\"></script>",
        ];
        await Assert.That(Encoding.UTF8.GetString(head.WrittenSpan)).IsEqualTo(string.Concat(expected));
        await Assert.That(assets.Length).IsEqualTo(expected.Length - 1);
    }

    /// <summary>Reconfiguring a reusable builder replaces the previous file bytes without adding duplicate paths.</summary>
    /// <param name="cancellationToken">Cancellation for fixture I/O.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ReconfigureReplacesPublishedAssetBytes(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        var path = Path.Join(fixture.Input, "extra.js");
        var builder = new DocBuilder().AddExtraJsModule((FilePath)path);
        var plugin = builder.GetOrAddPlugin<ExtraAssetsPlugin>();
        var context = new BuildConfigureContext(fixture.Input, fixture.Output, [plugin], new());
        await File.WriteAllTextAsync(path, "old();", cancellationToken);
        await plugin.ConfigureAsync(context, cancellationToken);
        var initialAssets = plugin.StaticAssets;
        await File.WriteAllTextAsync(path, "newer();", cancellationToken);

        await plugin.ConfigureAsync(context, cancellationToken);

        var assets = plugin.StaticAssets;
        await Assert.That(assets.Length).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(assets[0].Bytes)).IsEqualTo("newer();");
        await Assert.That(Encoding.UTF8.GetString(initialAssets[0].Bytes)).IsEqualTo("old();");
    }

    /// <summary>A missing file during reconfiguration leaves the previously published assets and tags intact.</summary>
    /// <param name="cancellationToken">Cancellation for loading the configured assets.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FailedReconfigureDoesNotPublishPartialAssets(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        var builder = new DocBuilder().AddExtraJsModuleInline("first.js", [.. EmptyModuleUtf8]);
        var plugin = builder.GetOrAddPlugin<ExtraAssetsPlugin>();
        var context = new BuildConfigureContext(fixture.Input, fixture.Output, [plugin], new());
        await plugin.ConfigureAsync(context, cancellationToken);
        _ = builder.AddExtraJsModule((FilePath)Path.Join(fixture.Input, "missing.js"));

        await Assert.That(() => plugin.ConfigureAsync(context, cancellationToken).AsTask()).Throws<FileNotFoundException>();

        ArrayBufferWriter<byte> head = new();
        plugin.WriteHeadExtra(head);
        await Assert.That(plugin.StaticAssets.Length).IsEqualTo(1);
        var firstHash = VersionHash(EmptyModuleUtf8);
        await Assert.That(Encoding.UTF8.GetString(head.WrittenSpan)).IsEqualTo($"<script src=\"/assets/extra/first.js?v={firstHash}\" type=\"module\"></script>");
    }

    /// <summary>Computes the expected 8-character lowercase SHA-256 prefix for <paramref name="bytes"/>.</summary>
    /// <param name="bytes">Asset UTF-8 bytes.</param>
    /// <returns>Eight lowercase hex characters.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string VersionHash(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes))[..VersionHashHexLength];
}
