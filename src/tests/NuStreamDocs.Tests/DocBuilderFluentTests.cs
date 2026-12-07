// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using NuStreamDocs.Plugins.ExtraAssets;

namespace NuStreamDocs.Tests;

/// <summary>Surface tests for <c>DocBuilder</c>'s fluent setters + filter assembly.</summary>
public class DocBuilderFluentTests
{
    /// <summary>UseDirectoryUrls() flips the flag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseDirectoryUrlsTrue() =>
        await Assert.That(new DocBuilder().UseDirectoryUrls().UseDirectoryUrlsEnabled).IsTrue();

    /// <summary>UseDirectoryUrls(false) keeps the flag off.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task UseDirectoryUrlsFalse() =>
        await Assert.That(new DocBuilder().UseDirectoryUrls(false).UseDirectoryUrlsEnabled).IsFalse();

    /// <summary>IncludeDrafts() flips the flag.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IncludeDraftsTrue() =>
        await Assert.That(new DocBuilder().IncludeDrafts().IncludeDraftsEnabled).IsTrue();

    /// <summary>IncludeDrafts(false) keeps the flag off.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IncludeDraftsFalse() =>
        await Assert.That(new DocBuilder().IncludeDrafts(false).IncludeDraftsEnabled).IsFalse();

    /// <summary>WithLogger chains.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithLoggerChains()
    {
        DocBuilder builder = new();
        await Assert.That(builder.WithLogger(NullLogger.Instance)).IsSameReferenceAs(builder);
    }

    /// <summary>WithInput rejects empty.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithInputRejectsEmpty()
    {
        var ex = Assert.Throws<ArgumentException>(static () => new DocBuilder().WithInput(string.Empty));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>WithOutput rejects empty.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithOutputRejectsEmpty()
    {
        var ex = Assert.Throws<ArgumentException>(static () => new DocBuilder().WithOutput(string.Empty));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>WithInput/WithOutput chain.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task WithInputOutputChain()
    {
        DocBuilder builder = new();
        await Assert.That(builder.WithInput("/in")).IsSameReferenceAs(builder);
        await Assert.That(builder.WithOutput("/out")).IsSameReferenceAs(builder);
        await Assert.That(builder.InputRoot).IsEqualTo((DirectoryPath)"/in");
        await Assert.That(builder.OutputRoot).IsEqualTo((DirectoryPath)"/out");
    }

    /// <summary>Include rejects empty.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IncludeRejectsEmpty()
    {
        var ex = Assert.Throws<ArgumentException>(static () => new DocBuilder().Include(string.Empty));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>Include(params) rejects empty entries.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task IncludeParamsRejectsEmpty()
    {
        var ex = Assert.Throws<ArgumentException>(static () => new DocBuilder().Include("ok", string.Empty));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>Exclude rejects empty.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExcludeRejectsEmpty()
    {
        var ex = Assert.Throws<ArgumentException>(static () => new DocBuilder().Exclude(string.Empty));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>Exclude(params) rejects empty entries.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ExcludeParamsRejectsEmpty()
    {
        var ex = Assert.Throws<ArgumentException>(static () => new DocBuilder().Exclude("ok", string.Empty));
        await Assert.That(ex).IsNotNull();
    }

    /// <summary>BuildPathFilter returns Empty when nothing was registered.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildPathFilterEmptyDefault() =>
        await Assert.That(new DocBuilder().BuildPathFilter()).IsSameReferenceAs(PathFilter.Empty);

    /// <summary>Empty batches do not create any include or exclude rules.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyGlobBatchesKeepTheDefaultFilter()
    {
        var builder = new DocBuilder().Include(ReadOnlySpan<GlobPattern>.Empty).Exclude(ReadOnlySpan<GlobPattern>.Empty);

        await Assert.That(builder.BuildPathFilter()).IsSameReferenceAs(PathFilter.Empty);
    }

    /// <summary>BuildPathFilter returns a real filter when includes/excludes were registered.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task BuildPathFilterReturnsConfigured()
    {
        var filter = new DocBuilder().Include("**/*.md").Exclude("drafts/**").BuildPathFilter();
        await Assert.That(filter).IsNotSameReferenceAs(PathFilter.Empty);
        await Assert.That(filter.HasRules).IsTrue();
    }

    /// <summary>Single and batch rules produce independent filter snapshots with the same path decisions.</summary>
    /// <param name="cancellationToken">Cancellation for generated configurations.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void FilterSnapshotsKeepTheirIncludeAndExcludeRules(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, 7], Gen.Int[0, 7], Gen.Bool).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (includes, excludes, batch) = sample;
                GlobPattern[] patterns = ["guide.md", "api.md", "news.md"];
                DocBuilder builder = new();
                for (var i = 0; i < patterns.Length; i++)
                {
                    if ((includes & (1 << i)) != 0)
                    {
                        _ = batch ? builder.Include(patterns.AsSpan(i, 1)) : builder.Include(patterns[i]);
                    }

                    if ((excludes & (1 << i)) != 0)
                    {
                        _ = batch ? builder.Exclude(patterns.AsSpan(i, 1)) : builder.Exclude(patterns[i]);
                    }
                }

                var snapshot = builder.BuildPathFilter();
                _ = builder.Include("extra.md").Exclude("guide.md");
                for (var i = 0; i < patterns.Length; i++)
                {
                    var bit = 1 << i;
                    var expected = (includes == 0 || (includes & bit) != 0) && (excludes & bit) == 0;
                    if (snapshot.Matches(patterns[i].Value) != expected)
                    {
                        return false;
                    }
                }

                return true;
            },
            iter: 256);

    /// <summary>GetOrAddPlugin returns the same instance on repeat calls.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GetOrAddPluginIdempotent()
    {
        DocBuilder builder = new();
        var first = builder.GetOrAddPlugin<RecordingPlugin>();
        var second = builder.GetOrAddPlugin<RecordingPlugin>();
        await Assert.That(first).IsSameReferenceAs(second);
    }

    /// <summary>Looking up a registered plugin skips other plugin types.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task GetOrAddPluginFindsAnExistingPluginAfterAnUnrelatedOne()
    {
        RecordingPlugin expected = new();
        var builder = new DocBuilder().UsePlugin<ExtraAssetsPlugin>().UsePlugin(expected);

        await Assert.That(builder.GetOrAddPlugin<RecordingPlugin>()).IsSameReferenceAs(expected);
    }

    /// <summary>Each value-type registration has its own identity across plugin snapshots.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    public async Task RepeatedValuePluginRegistrationsRetainDistinctInstances()
    {
        var builder = new DocBuilder().UsePlugin<ValuePlugin>().UsePlugin<ValuePlugin>();
        var first = builder.BuildPluginArray();
        var second = builder.BuildPluginArray();
        await Assert.That(first[0].Name.SequenceEqual("value"u8)).IsTrue();
        await Assert.That(first[1].Name.SequenceEqual(first[0].Name)).IsTrue();
        await Assert.That(ReferenceEquals(first[0], first[1])).IsFalse();
        await Assert.That(first[0]).IsSameReferenceAs(second[0]);
        await Assert.That(first[1]).IsSameReferenceAs(second[1]);
    }

    /// <summary>Metadata supports UTF-8 arrays and clearing values with empty spans or missing text.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MetadataOverloadsSetAndClearValues()
    {
        byte[] name = [.. "Référence"u8];
        byte[] url = [.. "https://example.test/"u8];
        byte[] author = [.. "Éditeur"u8];
        var builder = new DocBuilder().WithSiteName(name).WithSiteUrl(url).WithSiteAuthor(author);

        await Assert.That(builder.SiteName().SequenceEqual("Référence"u8)).IsTrue();
        await Assert.That(builder.SiteUrl().SequenceEqual("https://example.test/"u8)).IsTrue();
        await Assert.That(builder.SiteAuthor().SequenceEqual("Éditeur"u8)).IsTrue();

        _ = builder.WithSiteName(ReadOnlySpan<byte>.Empty).WithSiteUrl(ReadOnlySpan<byte>.Empty).WithSiteAuthor(ReadOnlySpan<byte>.Empty);
        await Assert.That(builder.SiteName().IsEmpty && builder.SiteUrl().IsEmpty && builder.SiteAuthor().IsEmpty).IsTrue();

        _ = builder.WithSiteName((string?)null).WithSiteUrl((string?)null).WithSiteAuthor((string?)null);
        await Assert.That(builder.SiteName().IsEmpty && builder.SiteUrl().IsEmpty && builder.SiteAuthor().IsEmpty).IsTrue();
    }

    /// <summary>Text setter overloads encode Unicode and nonempty spans keep an independent copy.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MetadataTextAndSpanSettersUseUtf8()
    {
        var builder = new DocBuilder().WithSiteName("資料").WithSiteUrl("https://例.example/").WithSiteAuthor("李");
        await Assert.That(builder.SiteName().SequenceEqual("資料"u8)).IsTrue();
        await Assert.That(builder.SiteUrl().SequenceEqual("https://例.example/"u8)).IsTrue();
        await Assert.That(builder.SiteAuthor().SequenceEqual("李"u8)).IsTrue();

        byte[] source = [.. "new metadata"u8];
        _ = builder.WithSiteName(source.AsSpan()).WithSiteUrl(source.AsSpan()).WithSiteAuthor(source.AsSpan());
        source.AsSpan().Clear();

        await Assert.That(builder.SiteName().SequenceEqual("new metadata"u8)).IsTrue();
        await Assert.That(builder.SiteName().SequenceEqual(builder.SiteUrl())).IsTrue();
        await Assert.That(builder.SiteName().SequenceEqual(builder.SiteAuthor())).IsTrue();
    }

    /// <summary>Standalone rendering reuses the phase snapshot until another plugin is registered.</summary>
    /// <param name="cancellationToken">Cancellation for rendering the sample page.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task RenderUpdatesSnapshotWhenPluginsAreRegistered(CancellationToken cancellationToken)
    {
        byte[] source = [.. "# Page"u8];
        byte[] first = [.. "[first]"u8];
        FilePath path = "page.md";
        ArrayBufferWriter<byte> html = new();
        var builder = new DocBuilder().UsePlugin(new MarkerAppendPlugin(first, new(PluginBand.Earliest)));

        await builder.RenderPageAsync(path, source, html, cancellationToken);
        await Assert.That(html.WrittenSpan.EndsWith(first)).IsTrue();
        html.ResetWrittenCount();
        await builder.RenderPageAsync(path, source, html, cancellationToken);
        await Assert.That(html.WrittenSpan.EndsWith(first)).IsTrue();

        _ = builder.UsePlugin(new MarkerAppendPlugin([.. "[last]"u8], new(PluginBand.Latest)));
        html.ResetWrittenCount();
        await builder.RenderPageAsync(path, source, html, cancellationToken);
        await Assert.That(html.WrittenSpan.EndsWith("[first][last]"u8)).IsTrue();
    }

    /// <summary>Phase partitions keep exactly the registered participants, ordered by their own priority.</summary>
    /// <param name="cancellationToken">Cancellation for generating the registration sequences.</param>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PartitionOrdersOnlyRegisteredParticipants(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, 64], Gen.Bool, Gen.Bool).Sample(
            sample =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (count, ascending, evenFirst) = sample;
                var unrelated = new ExtraAssetsPlugin();
                var plugins = new IPlugin[count];
                List<IPagePostRenderPlugin> expected = [with(count)];
                for (var i = 0; i < count; i++)
                {
                    var participates = ((i & 1) is 0) == evenFirst;
                    if (!participates)
                    {
                        plugins[i] = unrelated;
                        continue;
                    }

                    var plugin = new MarkerAppendPlugin([], new(PluginBand.Normal, ascending ? i : -i));
                    plugins[i] = plugin;
                    expected.Add(plugin);
                }

                if (!ascending)
                {
                    expected.Reverse();
                }

                return PluginPhases.Partition(plugins).PostRenders.SequenceEqual(expected);
            },
            iter: 256);

    /// <summary>Value-type plugin accepted by the generic registration API.</summary>
    private readonly record struct ValuePlugin : IPlugin
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "value"u8;
    }
}
