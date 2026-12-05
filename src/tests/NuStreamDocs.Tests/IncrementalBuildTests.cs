// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using CsCheck;
using NuStreamDocs.Building;
using NuStreamDocs.Caching;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>End-to-end tests for the content-hash incremental manifest.</summary>
public class IncrementalBuildTests
{
    /// <summary>Stable Page Name used by the test cases.</summary>
    private const string StablePageName = "stable.md";

    /// <summary>Initial Page Count used by the test cases.</summary>
    private const int InitialPageCount = 2;

    /// <summary>Total Render Count used by the test cases.</summary>
    private const int TotalRenderCount = 3;

    /// <summary>After edits and deletions the saved manifest contains exactly the surviving pages, their source hashes and rendered lengths.</summary>
    /// <param name="cancellationToken">Cancellation for builds and file operations.</param>
    /// <returns>The generated builds and assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RebuildPersistsCompletedPages(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Bool, Gen.Bool).Array[1, 8].SampleAsync(
            async actions =>
            {
                using var fixture = TempBuildFixture.Create();
                var builder = new DocBuilder().WithInput(fixture.Input).WithOutput(fixture.Output);
                for (var i = 0; i < actions.Length; i++)
                {
                    await File.WriteAllTextAsync(Path.Combine(fixture.Input, $"page-{i}.md"), $"# Original {i}", cancellationToken);
                }

                await builder.BuildAsync(cancellationToken);
                var expectedCount = actions.Length;
                for (var i = 0; i < actions.Length; i++)
                {
                    var source = Path.Combine(fixture.Input, $"page-{i}.md");
                    var (keep, edit) = actions[i];
                    if (!keep)
                    {
                        File.Delete(source);
                        expectedCount--;
                    }
                    else if (edit)
                    {
                        await File.WriteAllTextAsync(source, $"# Updated {i}", cancellationToken);
                    }
                }

                await Assert.That(await builder.BuildAsync(cancellationToken)).IsEqualTo(expectedCount);
                var manifest = await BuildManifest.LoadAsync(fixture.Output, cancellationToken);
                var data = await File.ReadAllBytesAsync(Path.Combine(fixture.Output, BuildManifest.FileName), cancellationToken);
                using var json = JsonDocument.Parse(data);
                await Assert.That(json.RootElement.GetProperty("entries"u8).GetArrayLength()).IsEqualTo(expectedCount);
                await Assert.That(manifest.Count).IsEqualTo(expectedCount);
                for (var i = 0; i < actions.Length; i++)
                {
                    var relative = $"page-{i}.md";
                    var (exists, _) = actions[i];
                    var html = Path.Combine(fixture.Output, $"page-{i}.html");
                    await Assert.That(File.Exists(html)).IsEqualTo(exists);
                    await Assert.That(manifest.TryGet(relative, out var entry)).IsEqualTo(exists);
                    if (!exists)
                    {
                        continue;
                    }

                    var hash = await ContentHasher.HashFileAsync(Path.Combine(fixture.Input, relative), cancellationToken);
                    await Assert.That(CryptographicOperations.FixedTimeEquals(entry.ContentHash, hash)).IsTrue();
                    await Assert.That(entry.OutputLengthBytes).IsEqualTo(new FileInfo(html).Length);
                }
            },
            seed: "0000007mYRGG",
            iter: 32,
            threads: 1);

    /// <summary>An unchanged page should be skipped on the second build (no plugin hook firing).</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SkipsUnchangedPageOnRebuild()
    {
        using var fixture = TempBuildFixture.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Input, StablePageName), "# Hi");

        CountingPlugin counter = new();
        var builder = new DocBuilder()
            .WithInput(fixture.Input)
            .WithOutput(fixture.Output)
            .UsePlugin(counter);

        await builder.BuildAsync();
        await Assert.That(counter.PageHits).IsEqualTo(1);

        await builder.BuildAsync();
        await Assert.That(counter.PageHits).IsEqualTo(1);
    }

    /// <summary>An edited page should be re-rendered, while the unchanged sibling is skipped.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReRendersOnlyChangedPages()
    {
        using var fixture = TempBuildFixture.Create();
        var stablePath = Path.Combine(fixture.Input, StablePageName);
        var changingPath = Path.Combine(fixture.Input, "changing.md");
        await File.WriteAllTextAsync(stablePath, "# Stable");
        await File.WriteAllTextAsync(changingPath, "# Original");

        CountingPlugin counter = new();
        var builder = new DocBuilder()
            .WithInput(fixture.Input)
            .WithOutput(fixture.Output)
            .UsePlugin(counter);

        await builder.BuildAsync();
        await Assert.That(counter.PageHits).IsEqualTo(InitialPageCount);

        await File.WriteAllTextAsync(changingPath, "# Updated");

        await builder.BuildAsync();
        await Assert.That(counter.PageHits).IsEqualTo(TotalRenderCount);
    }

    /// <summary>The manifest file should be written under the output root after a successful build.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WritesManifestFile()
    {
        using var fixture = TempBuildFixture.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Input, "page.md"), "# Page");

        await new DocBuilder()
            .WithInput(fixture.Input)
            .WithOutput(fixture.Output)
            .BuildAsync();

        var manifestPath = Path.Combine(fixture.Output, BuildManifest.FileName);
        await Assert.That(File.Exists(manifestPath)).IsTrue();
    }

    /// <summary>An unchanged page is re-rendered when the plugin pipeline changes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RebuildsWhenPluginFingerprintChanges()
    {
        using var fixture = TempBuildFixture.Create();
        await File.WriteAllTextAsync(Path.Combine(fixture.Input, StablePageName), "# Hi");

        var builder = new DocBuilder()
            .WithInput(fixture.Input)
            .WithOutput(fixture.Output);
        await builder.BuildAsync();

        var withPlugin = new DocBuilder()
            .WithInput(fixture.Input)
            .WithOutput(fixture.Output)
            .UsePlugin(new AppendCommentPlugin());
        await withPlugin.BuildAsync();

        var html = await File.ReadAllTextAsync(Path.Combine(fixture.Output, "stable.html"));
        await Assert.That(html).Contains("pipeline-changed");
    }

    /// <summary>Simple post-render plugin used to prove the fingerprint invalidates stale output.</summary>
    private sealed class AppendCommentPlugin : IPagePostRenderPlugin
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "append-comment"u8;

        /// <inheritdoc/>
        public PluginPriority PostRenderPriority => PluginPriority.Normal;

        /// <summary>Gets the comment appended to rendered pages.</summary>
        private static ReadOnlySpan<byte> PipelineMarker => "<!--pipeline-changed-->"u8;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NeedsRewrite(ReadOnlySpan<byte> html) => true;

        /// <inheritdoc/>
        public void PostRender(in PagePostRenderContext context)
        {
            context.Output.Write(context.Html);
            PipelineMarker.CopyTo(context.Output.GetSpan(PipelineMarker.Length));
            context.Output.Advance(PipelineMarker.Length);
        }
    }
}
