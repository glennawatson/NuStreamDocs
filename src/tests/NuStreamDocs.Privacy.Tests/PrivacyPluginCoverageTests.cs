// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using System.Text.Json;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Privacy.Tests;

/// <summary>Coverage for PrivacyPlugin.Name and AuditedUrls.</summary>
public class PrivacyPluginCoverageTests
{
    /// <summary>Relative path for the page under test.</summary>
    private const string PagePath = "page.md";

    /// <summary>Gets an external image used to verify option behavior.</summary>
    private static ReadOnlySpan<byte> ImageHtml => "<img src='https://cdn.test/x.png'>"u8;

    /// <summary>Name returns "privacy".</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameAccessor()
    {
        PrivacyPlugin plugin = new();
        await Assert.That(plugin.Name.SequenceEqual("privacy"u8)).IsTrue();
    }

    /// <summary>AuditedUrls is empty before any pages are scanned.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task AuditedUrlsEmpty()
    {
        PrivacyPlugin plugin = new();
        await Assert.That(plugin.AuditedUrls.Length).IsEqualTo(0);
    }

    /// <summary>Verifies ordering keeps privacy finalization after normal plugins.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Priorities_RunConfigurationNormallyAndFinalizeLate()
    {
        PrivacyPlugin plugin = new();

        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.FinalizePriority.Band).IsEqualTo(PluginBand.Late);
    }

    /// <summary>Verifies disabled privacy never opts into a page with external references.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NeedsRewrite_DisabledPlugin_DeclinesExternalImage()
    {
        PrivacyPlugin plugin = new(PrivacyOptions.Default with { Enabled = false });

        await Assert.That(plugin.NeedsRewrite(ImageHtml)).IsFalse();
    }

    /// <summary>Verifies the default directory is used when no directory is configured.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_EmptyAssetDirectory_UsesDefaultAndExposesUrlSnapshot()
    {
        PrivacyPlugin plugin = new(PrivacyOptions.Default with { AssetDirectory = [] });
        ArrayBufferWriter<byte> sink = new();

        plugin.PostRender(new(PagePath, default, ImageHtml, sink));

        await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).StartsWith("<img src='/assets/external/");
        var urls = plugin.AuditedUrlsAsStrings();
        await Assert.That(urls).HasSingleItem();
        await Assert.That(urls[0].ToStringValue()).IsEqualTo("https://cdn.test/x.png");
    }

    /// <summary>Verifies the stages upgrade, harden and localize without losing earlier edits.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_ThreeStagesChangePage_KeepsAllEdits()
    {
        var options = PrivacyOptions.Default with { UpgradeMixedContent = true, AddRelNoOpener = true, AddTargetBlank = true };
        PrivacyPlugin plugin = new(options);
        ArrayBufferWriter<byte> sink = new();

        plugin.PostRender(new(PagePath, default, "<a href='http://example.test/'>Link</a><img src='http://cdn.test/x.png'>"u8, sink));

        var output = Encoding.UTF8.GetString(sink.WrittenSpan);
        await Assert.That(output).Contains("<a href='https://example.test/'");
        await Assert.That(output).Contains("rel=\"noopener noreferrer\"");
        await Assert.That(output).Contains("target=\"_blank\"");
        await Assert.That(output).Contains("<img src='/assets/external/");
        await Assert.That(Encoding.UTF8.GetString(plugin.AuditedUrls[0])).IsEqualTo("https://cdn.test/x.png");
    }

    /// <summary>Verifies a declined URL passes through when no rewrite stage changed its page.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostRender_WithOnlySkippedHost_PreservesSource()
    {
        var options = PrivacyOptions.Default
            .WithHostsToSkip("cdn.test") with { AddRelNoOpener = false, AddTargetBlank = true };
        PrivacyPlugin plugin = new(options);
        ArrayBufferWriter<byte> sink = new();
        var html = ImageHtml;

        plugin.PostRender(new(PagePath, default, html, sink));

        await Assert.That(sink.WrittenSpan.SequenceEqual(html)).IsTrue();
        await Assert.That(plugin.AuditedUrls).IsEmpty();
    }

    /// <summary>Verifies script-only pages need CSP collection even when both manifest paths are unset.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Finalize_MissingManifestPaths_WritesNoFiles(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var options = PrivacyOptions.Default with
            {
                AuditOnly = true,
                AuditManifestPath = [],
                GenerateCspManifest = true,
                CspManifestPath = [],
            };
            PrivacyPlugin plugin = new(options);
            ArrayBufferWriter<byte> sink = new();
            const string Expected = "<script>var x = 3;</script>";
            var html = "<script>var x = 3;</script>"u8;

            var needed = plugin.NeedsRewrite(html);
            plugin.PostRender(new(PagePath, default, html, sink));
            await plugin.FinalizeAsync(new(directory.FullName, []), cancellationToken);

            await Assert.That(needed).IsTrue();
            await Assert.That(Encoding.UTF8.GetString(sink.WrittenSpan)).IsEqualTo(Expected);
            await Assert.That(Directory.GetFiles(directory.FullName)).IsEmpty();
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Verifies finalization returns before writing a manifest when no output root exists.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Finalize_EmptyRoot_CompletesWithoutCreatingManifest(CancellationToken cancellationToken)
    {
        var options = PrivacyOptions.Default with { AuditOnly = true };
        PrivacyPlugin plugin = new(options);

        await Assert.That(async () => await plugin.FinalizeAsync(new(default, []), cancellationToken)).ThrowsNothing();
    }

    /// <summary>Does not write manifests for disabled privacy even with a valid output directory.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Finalize_DisabledPlugin_DoesNotWriteManifest(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var options = PrivacyOptions.Default.WithAuditManifestPath("report.json") with { Enabled = false, AuditOnly = true };
            PrivacyPlugin plugin = new(options);

            await plugin.FinalizeAsync(new(directory.FullName, []), cancellationToken);

            await Assert.That(Directory.GetFiles(directory.FullName)).IsEmpty();
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Audit manifests support paths on either side of the stack-buffer limit.</summary>
    /// <param name="length">Relative manifest path length in characters.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments(255)]
    [Arguments(256)]
    [Arguments(257)]
    public async Task FinalizeWritesLongAuditManifestPath(int length)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var segment = new string('a', length - "nested//audit.json".Length);
            var relativePath = $"nested/{segment}/audit.json";
            var options = PrivacyOptions.Default with
            {
                AuditOnly = true,
                AuditManifestPath = Encoding.UTF8.GetBytes(relativePath),
            };
            var plugin = new PrivacyPlugin(options);
            await plugin.FinalizeAsync(new(directory.FullName, []), CancellationToken.None);

            var contents = await File.ReadAllTextAsync(Path.Combine(directory.FullName, relativePath));
            using var manifest = JsonDocument.Parse(contents);
            await Assert.That(manifest.RootElement.GetProperty("auditOnly").GetBoolean()).IsTrue();
            await Assert.That(manifest.RootElement.GetProperty("urls").GetArrayLength()).IsEqualTo(0);
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
