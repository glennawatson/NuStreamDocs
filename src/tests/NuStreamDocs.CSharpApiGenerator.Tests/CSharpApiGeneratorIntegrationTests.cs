// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Building;
using NuStreamDocs.Common;
using NuStreamDocs.Links;
using NuStreamDocs.Plugins;
using SourceDocParser;
using SourceDocParser.Model;
using SourceDocParser.Zensical.Options;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Exercises metadata extraction and Markdown emission against a compiled local assembly.</summary>
public sealed class CSharpApiGeneratorIntegrationTests
{
    /// <summary>Relative path of the optional synthetic API landing page.</summary>
    private const string IndexPath = "api/index.md";

    /// <summary>File name of a rendered directory index.</summary>
    private const string IndexFile = "index.html";

    /// <summary>Namespace landing page emitted for the local assembly fixture.</summary>
    private const string NamespaceIndexPath = "IntegrationFixture/Fixture/index.md";

    /// <summary>Type supplied by the fixture and expected in its API reference.</summary>
    private const string WidgetType = "Fixture.Widget";

    /// <summary>Expected non-obsolete type count in the layout fixture.</summary>
    private const int NonObsoleteFixtureTypeCount = 2;

    /// <summary>Assembly name used for the layout fixture.</summary>
    private const string LayoutFixtureAssembly = "LayoutFixture";

    /// <summary>Routed package folder name used for the layout fixture.</summary>
    private const string RoutedPackageFolder = "RoutedPkg";

    /// <summary>C# source for the layout and obsoletion fixture.</summary>
    private const string LayoutFixtureSource = """
        using System;

        namespace Sample.Core;

        /// <summary>Base widget.</summary>
        public class BaseWidget;

        /// <summary>Derived widget with members.</summary>
        public sealed class DerivedWidget : BaseWidget
        {
            /// <summary>Gets the label.</summary>
            public string Label => "ok";

            /// <summary>Formats a value.</summary>
            public Guid Format(int count) => Guid.Empty;

            /// <summary>Legacy member.</summary>
            [Obsolete("Deprecated")]
            public void Legacy() { }
        }

        /// <summary>Legacy type.</summary>
        [Obsolete("Deprecated")]
        public sealed class ObsoleteWidget;
        """;

    /// <summary>Namespace pages ordered by display name, then by package route.</summary>
    private static readonly (string Name, string Route, string TypeName)[] ExpectedNamespacePages =
    [
        ("Alpha.Nested", "ZetaPackage/Alpha/Nested", "NestedApi"),
        ("Shared", "AlphaPackage/Shared", "AlphaApi"),
        ("Shared", "ZetaPackage/Shared", "ZetaApi"),
        ("Zulu", "AlphaPackage/Zulu", "LastApi")
    ];

    /// <summary>Generated discovery options control the catalog, page paths, and index metadata.</summary>
    /// <param name="cancellationToken">Cancels compilation and discovery.</param>
    /// <returns>The generated discovery checks.</returns>
    [Test]
    public async Task DiscoverAsync_GeneratedOptions_MatchesReferenceModel(CancellationToken cancellationToken)
    {
        const int Samples = 48;
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var options = await CompileLocalAssemblyAsync(directory.FullName, cancellationToken);
            var pathSegments = Gen.OneOf("api", "référence", "backend-v2", "公開").Array[1, 3];
            var modes = Gen.OneOf(CSharpApiGeneratorMode.Direct, CSharpApiGeneratorMode.EmitMarkdown);
            var orders = Gen.Select(Gen.Bool, Gen.Int).Select(static (hasOrder, order) => hasOrder ? (int?)order : null);

            await Gen.Select(pathSegments, modes, Gen.Bool, Gen.Bool, Gen.Bool, orders).SampleAsync(
                async (segments, mode, emitIndex, hasTitle, hasIntro, order) =>
                {
                    var subdirectory = string.Join('/', segments);
                    var generatedOptions = options with
                    {
                        Mode = mode,
                        OutputMarkdownSubdirectory = subdirectory,
                        EmitIndexPage = emitIndex,
                        IndexTitle = hasTitle ? Encoding.UTF8.GetBytes($"Référence {segments[^1]}") : null,
                        IndexIntroduction = hasIntro ? Encoding.UTF8.GetBytes($"Types de {segments[0]}") : null,
                        IndexOrder = order
                    };
                    CSharpApiGeneratorPlugin plugin = new(generatedOptions);
                    BuildDiscoverContext context = new(directory.FullName, directory.FullName, [], new());
                    await plugin.DiscoverAsync(context, cancellationToken);

                    var pages = new Dictionary<string, string>(StringComparer.Ordinal);
                    await foreach (var page in context.SyntheticPages.DrainAsync(cancellationToken))
                    {
                        pages.Add(page.RelativePath.Value, Encoding.UTF8.GetString(page.MarkdownBytes));
                    }

                    if (mode is CSharpApiGeneratorMode.Direct)
                    {
                        var extraction = await Assert.That(plugin.LastExtraction).IsNotNull();
                        await Assert.That(extraction.CanonicalTypes).HasSingleItem();
                        await Assert.That(extraction.CanonicalTypes[0].FullName).IsEqualTo(WidgetType);
                        await Assert.That(pages).IsEmpty();
                        await Assert.That(plugin.SyntheticNavEntries).IsEmpty();
                        return;
                    }

                    await CheckEmittedPagesAsync(plugin, generatedOptions, pages, cancellationToken);
                },
                seed: "0000007mYRGG",
                iter: Samples,
                threads: 1);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>A forced direct registration does not change the behavior of an ordinary registration sharing its options.</summary>
    /// <param name="cancellationToken">Cancels compilation and both builds.</param>
    /// <returns>The generated registration checks.</returns>
    [Test]
    public async Task GeneratedSharedRegistrationsKeepTheirOwnBuildMode(CancellationToken cancellationToken)
    {
        const int Samples = 16;
        const int MaximumName = 18;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var source = await CompileLocalAssemblyAsync(root.FullName, cancellationToken);
            await Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaximumName], Gen.Bool, Gen.Bool).SampleAsync(
                async (name, emit, directFirst) =>
                {
                    var fixture = root.CreateSubdirectory(Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
                    var docs = fixture.CreateSubdirectory("docs").FullName;
                    var direct = Path.Combine(fixture.FullName, "direct");
                    var normal = Path.Combine(fixture.FullName, "ordinary");
                    var mode = emit ? CSharpApiGeneratorMode.EmitMarkdown : CSharpApiGeneratorMode.Direct;
                    var options = source with { Mode = mode, OutputMarkdownSubdirectory = name, EmitIndexPage = true };
                    var forced = new DocBuilder().WithInput(docs).WithOutput(direct).UseCSharpApiGeneratorDirect(options);
                    var ordinary = new DocBuilder().WithInput(docs).WithOutput(normal).UseCSharpApiGenerator(options);
                    var first = directFirst ? forced : ordinary;
                    var second = directFirst ? ordinary : forced;
                    _ = await first.BuildAsync(cancellationToken);
                    _ = await second.BuildAsync(cancellationToken);
                    await Assert.That(options.Mode).IsEqualTo(mode);
                    await Assert.That(Directory.Exists(Path.Combine(direct, name))).IsFalse();
                    await Assert.That(File.Exists(Path.Combine(normal, name, IndexFile))).IsEqualTo(emit);
                },
                iter: Samples,
                threads: 1);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>A forced direct registration does not change the behavior of an ordinary registration sharing its options.</summary>
    /// <param name="mode">Mode selected by the caller.</param>
    /// <param name="cancellationToken">Cancels compilation and discovery.</param>
    /// <returns>The registration and output checks.</returns>
    [Test]
    [Arguments(CSharpApiGeneratorMode.EmitMarkdown)]
    [Arguments(CSharpApiGeneratorMode.Direct)]
    public async Task DirectRegistrationPreservesCallerMode(CSharpApiGeneratorMode mode, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var source = await CompileLocalAssemblyAsync(directory.FullName, cancellationToken);
            var options = source with { Mode = mode };
            var input = directory.CreateSubdirectory("docs").FullName;
            var direct = Path.Combine(directory.FullName, "direct");
            var ordinary = Path.Combine(directory.FullName, "ordinary");
            var logger = new InformationLogger();
            var forced = new DocBuilder().WithInput(input).WithOutput(direct).UseCSharpApiGeneratorDirect(options);
            var normal = new DocBuilder().WithInput(input).WithOutput(ordinary).UseCSharpApiGenerator(options, logger);
            _ = await forced.BuildAsync(cancellationToken);
            _ = await normal.BuildAsync(cancellationToken);

            await Assert.That(options.Mode).IsEqualTo(mode);
            await Assert.That(Directory.Exists(Path.Combine(direct, "api"))).IsFalse();
            await Assert.That(File.Exists(Path.Combine(ordinary, "api", IndexFile))).IsEqualTo(mode is CSharpApiGeneratorMode.EmitMarkdown);
            var expectedLog = mode is CSharpApiGeneratorMode.Direct ? "direct-extract starting" : "ApiGenerator starting";
            await Assert.That(string.Join('\n', logger.Messages)).Contains(expectedLog);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>A public type can be extracted and rendered through the installed parser packages.</summary>
    /// <param name="cancellationToken">Cancellation token supplied by the test runner.</param>
    /// <returns>The asynchronous integration test.</returns>
    [Test]
    public async Task ExtractAndGenerateLocalAssembly(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var options = await CompileLocalAssemblyAsync(directory.FullName, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "Native.dll"), "native payload", cancellationToken);

            var extraction = await CSharpApiGenerator.ExtractAsync(options, null, cancellationToken);
            await Assert.That(extraction.CanonicalTypes).HasSingleItem();
            await Assert.That(extraction.CanonicalTypes[0].FullName).IsEqualTo(WidgetType);

            var pages = new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
            var sink = new CallbackPageSink((path, bytes) => pages[path] = bytes);
            var generated = await CSharpApiGenerator.GenerateAsync(options, sink, null, cancellationToken);
            await Assert.That(generated.CanonicalTypes).IsEqualTo(1);
            await Assert.That(generated.PagesEmitted).IsGreaterThan(0);
            await Assert.That(pages).IsNotEmpty();
            var containsType = false;
            foreach (var (_, page) in pages)
            {
                containsType |= Encoding.UTF8.GetString(page).Contains("Widget", StringComparison.Ordinal);
            }

            await Assert.That(containsType).IsTrue();
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Discovery exposes API pages and optionally emits a landing page for either type layout.</summary>
    /// <param name="emitIndex">Whether to publish the API landing page.</param>
    /// <param name="hasNamespace">Whether the fixture type is declared in a namespace.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(true, true)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task DiscoverAsync_LocalAssembly_RegistersGeneratedPages(bool emitIndex, bool hasNamespace, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var options = await CompileLocalAssemblyAsync(directory.FullName, hasNamespace, cancellationToken);
            var logger = new InformationLogger();
            CSharpApiGeneratorPlugin plugin = new(options with { EmitIndexPage = emitIndex }, logger);
            BuildDiscoverContext context = new(directory.FullName, directory.FullName, [], new());

            await plugin.DiscoverAsync(context, cancellationToken);

            string? indexPage = null;
            var hasWidgetPage = false;
            var expectedType = hasNamespace ? WidgetType : "Widget";
            await foreach (var page in context.SyntheticPages.DrainAsync(cancellationToken))
            {
                var text = Encoding.UTF8.GetString(page.MarkdownBytes);
                if (page.RelativePath.Value == IndexPath)
                {
                    indexPage = text;
                }

                hasWidgetPage |= text.Contains(expectedType, StringComparison.Ordinal);
            }

            var hasIndexNav = false;
            for (var i = 0; i < plugin.SyntheticNavEntries.Count; i++)
            {
                hasIndexNav |= plugin.SyntheticNavEntries[i].RelativePath.Value == IndexPath;
            }

            await Assert.That(plugin.DiscoverPriority.Band).IsEqualTo(PluginBand.Earliest);
            await Assert.That(plugin.LastExtraction).IsNull();
            await Assert.That(indexPage is not null).IsEqualTo(emitIndex);
            await Assert.That(hasWidgetPage).IsTrue();
            await Assert.That(hasIndexNav).IsEqualTo(emitIndex);
            await Assert.That(string.Join('\n', logger.Messages)).Contains("ApiGenerator starting: root=assemblies:1@");
            if (emitIndex)
            {
                await Assert.That(indexPage).Contains("API Reference");
                await Assert.That(indexPage).Contains("Fixture");
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Direct discovery keeps the catalog without publishing Markdown nav entries.</summary>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoverAsync_DirectLocalAssembly_StoresTheCatalog(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var options = await CompileLocalAssemblyAsync(directory.FullName, cancellationToken);
            var logger = new InformationLogger();
            CSharpApiGeneratorPlugin plugin = new(options with { Mode = CSharpApiGeneratorMode.Direct }, logger);
            BuildDiscoverContext context = new(directory.FullName, directory.FullName, [], new());

            await plugin.DiscoverAsync(context, cancellationToken);

            var extraction = await Assert.That(plugin.LastExtraction).IsNotNull();
            await Assert.That(extraction.CanonicalTypes).HasSingleItem();
            await Assert.That(extraction.CanonicalTypes[0].FullName).IsEqualTo(WidgetType);
            await Assert.That(plugin.SyntheticNavEntries).IsEmpty();
            await Assert.That(string.Join('\n', logger.Messages)).Contains("CSharpApiGenerator direct-extract starting: root=assemblies:1@");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Every Zensical page layout, inline style, search flag, and routing rule produces valid Markdown and index links.</summary>
    /// <param name="layout">Configured page-splitting layout.</param>
    /// <param name="cancellationToken">Cancels compilation and discovery.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(ZensicalPageLayout.MemberPages)]
    [Arguments(ZensicalPageLayout.MemberKindPages)]
    [Arguments(ZensicalPageLayout.TypePages)]
    [Arguments(ZensicalPageLayout.NamespacePages)]
    [Arguments(ZensicalPageLayout.PackagePages)]
    public async Task DiscoverAsync_PageLayoutsAndEmitterSettings_ProduceValidReferenceAndIndex(
        ZensicalPageLayout layout,
        CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var baseOptions = await CompileLocalAssemblyAsync(directory.FullName, LayoutFixtureAssembly, LayoutFixtureSource, cancellationToken);
            var configured = baseOptions with
            {
                Layout = layout,
                InlineMemberStyle = ZensicalInlineMemberStyle.Collapsible,
                MinimumMembersForSeparatePages = 1,
                ExcludeObsolete = true,
                IncludeHierarchyDiagrams = false,
                IncludeInSearch = false,
                MicrosoftLearnBaseUrl = "https://learn.example.test/dotnet/api/",
                PackageRouting = [new(RoutedPackageFolder, LayoutFixtureAssembly)],
            };

            CSharpApiGeneratorPlugin plugin = new(configured);
            BuildDiscoverContext context = new(directory.FullName, directory.FullName, [], new());
            await plugin.DiscoverAsync(context, cancellationToken);

            Dictionary<string, string> pages = [with(StringComparer.Ordinal)];
            await foreach (var page in context.SyntheticPages.DrainAsync(cancellationToken))
            {
                pages.Add(page.RelativePath.Value, Encoding.UTF8.GetString(page.MarkdownBytes));
            }

            var expectedTarget = layout is ZensicalPageLayout.PackagePages ? "RoutedPkg/index.md#ns-sample-core" : "RoutedPkg/Sample/Core/index.md";
            await Assert.That(pages[IndexPath]).Contains($"- [`Sample.Core`]({expectedTarget})");

            var combined = string.Join('\n', pages.Values);
            await Assert.That(combined).Contains("DerivedWidget");
            await Assert.That(combined).DoesNotContain("ObsoleteWidget");
            await Assert.That(combined).DoesNotContain("Legacy");
            await Assert.That(combined).DoesNotContain("```mermaid");
            await Assert.That(combined).Contains($"search:{Environment.NewLine}  exclude: true");
            await Assert.That(combined).Contains("https://learn.example.test/dotnet/api/system.guid");
            if (layout is not ZensicalPageLayout.MemberPages)
            {
                await Assert.That(combined).Contains("??? info");
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Grouped extraction applies obsoletion filtering, logs diagnostics, and disposes owned sources.</summary>
    /// <param name="cancellationToken">Cancels compilation and extraction.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExtractGroupedAsync_FiltersObsoleteAndDisposesSource(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var baseOptions = await CompileLocalAssemblyAsync(directory.FullName, LayoutFixtureAssembly, LayoutFixtureSource, cancellationToken);
            var configured = baseOptions with { ExcludeObsolete = true, PackageRouting = [new(RoutedPackageFolder, LayoutFixtureAssembly)] };

            var (grouped, loadFailures) = await CSharpApiGenerator.ExtractGroupedAsync(configured, null, cancellationToken);
            await Assert.That(loadFailures).IsEqualTo(0);
            await Assert.That(grouped.IncludedTypes.Length).IsEqualTo(NonObsoleteFixtureTypeCount);

            var localInput = (LocalAssembliesInput)baseOptions.Inputs[0];
            using DisposableDelegateSource disposableSource = new(new LocalAssemblySource(localInput.Tfm, localInput.AssemblyPaths, localInput.FallbackSearchPaths));
            var logger = new InformationLogger();
            var (disposableGrouped, _) = await CSharpApiGenerator.ExtractGroupedAsync(
                CSharpApiGeneratorOptions.FromSource(disposableSource) with { ExcludeObsolete = true },
                logger,
                cancellationToken);
            await Assert.That(disposableGrouped.IncludedTypes.Length).IsEqualTo(NonObsoleteFixtureTypeCount);
            await Assert.That(disposableSource.IsDisposed).IsTrue();
            await Assert.That(string.Join('\n', logger.Messages)).Contains("CSharpApiGenerator direct-extract complete");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Setting <c>MaxPages</c> steps the layout down so total emitted pages stay within the configured ceiling.</summary>
    /// <param name="cancellationToken">Cancels compilation and discovery.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task DiscoverAsync_MaxPagesBudget_StepsDownToPackageLayout(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var baseOptions = await CompileLocalAssemblyAsync(directory.FullName, cancellationToken);
            var budgeted = baseOptions with { Layout = ZensicalPageLayout.MemberPages, MaxPages = 1, EmitIndexPage = false };
            CSharpApiGeneratorPlugin plugin = new(budgeted);
            BuildDiscoverContext context = new(directory.FullName, directory.FullName, [], new());

            await plugin.DiscoverAsync(context, cancellationToken);

            List<string> paths = [];
            await foreach (var page in context.SyntheticPages.DrainAsync(cancellationToken))
            {
                paths.Add(page.RelativePath.Value);
            }

            await Assert.That(paths).HasSingleItem();
            await Assert.That(paths[0]).IsEqualTo("api/IntegrationFixture/index.md");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>A separate consumer can stop early or cancel without changing the discovery token.</summary>
    /// <param name="cancelDrain">Whether the consumer cancels before reading its first page.</param>
    /// <param name="cancellationToken">Token that cancels the test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiscoverAsync_PartialPageDrain_DisposesTheStream(bool cancelDrain, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var options = await CompileLocalAssemblyAsync(directory.FullName, cancellationToken);
            CSharpApiGeneratorPlugin plugin = new(options);
            BuildDiscoverContext context = new(directory.FullName, directory.FullName, [], new());
            using var discovery = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var enumeration = new CancellationTokenSource();
            await plugin.DiscoverAsync(context, discovery.Token);

            if (cancelDrain)
            {
                await enumeration.CancelAsync();
            }

            await using var pages = context.SyntheticPages.DrainAsync(enumeration.Token).GetAsyncEnumerator(enumeration.Token);
            if (cancelDrain)
            {
                await Assert.That(async () => await pages.MoveNextAsync()).Throws<OperationCanceledException>();
                return;
            }

            await Assert.That(await pages.MoveNextAsync()).IsTrue();
            await Assert.That(pages.Current.MarkdownBytes).IsNotEmpty();
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>The API index sorts namespace links and preserves distinct packages with the same namespace.</summary>
    /// <param name="directoryUrls">Whether links address directories or HTML files.</param>
    /// <param name="cancellationToken">Cancels compilation, rendering, and output reads.</param>
    /// <returns>The rendered index and destination checks.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BuildAsync_SharedNamespaces_LinksEachPackageInOrder(bool directoryUrls, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var alpha = await CompileLocalAssemblyAsync(
                directory.FullName,
                "AlphaPackage",
                """
                namespace Zulu { public sealed class LastApi { } }
                namespace Shared { public sealed class AlphaApi { } }
                """,
                cancellationToken);
            var zeta = await CompileLocalAssemblyAsync(
                directory.FullName,
                "ZetaPackage",
                """
                namespace Shared { public sealed class ZetaApi { } }
                namespace Alpha.Nested { public sealed class NestedApi { } }
                """,
                cancellationToken);
            var options = CSharpApiGeneratorOptions.From(zeta.Inputs[0], alpha.Inputs[0]);
            var input = Directory.CreateDirectory(Path.Combine(directory.FullName, "docs")).FullName;
            var output = Path.Combine(directory.FullName, "site");
            _ = await new DocBuilder().WithInput(input).WithOutput(output)
                .UseDirectoryUrls(directoryUrls).UseMarkdownLinks().UseCSharpApiGenerator(options)
                .BuildAsync(cancellationToken);

            var html = await File.ReadAllTextAsync(Path.Combine(output, "api", IndexFile), cancellationToken);
            var previousLink = -1;
            foreach (var (name, route, typeName) in ExpectedNamespacePages)
            {
                var href = directoryUrls ? $"{route}/" : $"{route}/index.html";
                var link = html.IndexOf($"<a href=\"{href}\"><code>{name}</code></a>", StringComparison.Ordinal);
                await Assert.That(link).IsGreaterThan(previousLink).Because($"{name} must link to {href} in namespace order");
                previousLink = link;
                var destination = await File.ReadAllTextAsync(Path.Combine(output, "api", route, IndexFile), cancellationToken);
                await Assert.That(destination).Contains($"{name} namespace");
                await Assert.That(destination).Contains(typeName);
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Checks that emitted reference pages and their navigation agree with the fixture and options.</summary>
    /// <param name="plugin">Plugin that published the navigation entries.</param>
    /// <param name="options">Generated output settings.</param>
    /// <param name="pages">Markdown by relative page path.</param>
    /// <param name="cancellationToken">Cancels validation of the emitted pages.</param>
    /// <returns>The page and navigation checks.</returns>
    private static async Task CheckEmittedPagesAsync(
        CSharpApiGeneratorPlugin plugin,
        CSharpApiGeneratorOptions options,
        Dictionary<string, string> pages,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Assert.That(plugin.LastExtraction).IsNull();
        var prefix = $"{options.OutputMarkdownSubdirectory.Value}/";
        var hasWidgetPage = false;
        foreach (var (path, markdown) in pages)
        {
            await Assert.That(path).StartsWith(prefix);
            await Assert.That(path.Contains('\\')).IsFalse();
            hasWidgetPage |= markdown.Contains(WidgetType, StringComparison.Ordinal)
                && markdown.Contains("Returns the supplied value.", StringComparison.Ordinal);
        }

        await Assert.That(hasWidgetPage).IsTrue();
        await Assert.That(pages.ContainsKey($"{prefix}{NamespaceIndexPath}")).IsTrue().Because(string.Join(", ", pages.Keys));
        var title = options.IndexTitle is { } titleBytes ? Encoding.UTF8.GetString(titleBytes) : "API Reference";
        var indexPath = $"{prefix}index.md";
        var unmatchedPages = new HashSet<string>(pages.Keys, StringComparer.Ordinal);
        foreach (var entry in plugin.SyntheticNavEntries)
        {
            var path = entry.RelativePath.Value;
            await Assert.That(unmatchedPages.Remove(path)).IsTrue().Because($"each navigation entry must match one page: {path}");
            if (path != indexPath)
            {
                continue;
            }

            await Assert.That(Encoding.UTF8.GetString(entry.Title ?? [])).IsEqualTo(title);
            await Assert.That(entry.Order).IsEqualTo(options.IndexOrder);
            await Assert.That(entry.Hidden).IsFalse();
        }

        await Assert.That(unmatchedPages).IsEmpty();
        await Assert.That(pages.ContainsKey(indexPath)).IsEqualTo(options.EmitIndexPage);
        if (!options.EmitIndexPage)
        {
            return;
        }

        var frontmatter = options.IndexOrder is { } order ? string.Create(CultureInfo.InvariantCulture, $"---\nOrder: {order}\n---\n\n") : string.Empty;
        var intro = options.IndexIntroduction is { } introBytes ? $"{Encoding.UTF8.GetString(introBytes)}\n\n" : string.Empty;
        await Assert.That(pages[indexPath]).IsEqualTo($"{frontmatter}# {title}\n\n{intro}## Namespaces\n\n- [`Fixture`]({NamespaceIndexPath})\n");
    }

    /// <summary>Compiles a public type and its XML documentation without SourceLink data.</summary>
    /// <param name="directory">Directory to receive the assembly and documentation.</param>
    /// <param name="cancellationToken">Token that cancels compilation.</param>
    /// <returns>Options pointing to the compiled local assembly.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<CSharpApiGeneratorOptions> CompileLocalAssemblyAsync(DirectoryPath directory, CancellationToken cancellationToken) =>
        CompileLocalAssemblyAsync(directory, true, cancellationToken);

    /// <summary>Compiles a public type and its XML documentation, optionally placing it in a namespace.</summary>
    /// <param name="directory">Directory to receive the assembly and documentation.</param>
    /// <param name="hasNamespace">Whether the fixture type is declared in a namespace.</param>
    /// <param name="cancellationToken">Token that cancels compilation.</param>
    /// <returns>Options pointing to the compiled local assembly.</returns>
    private static Task<CSharpApiGeneratorOptions> CompileLocalAssemblyAsync(DirectoryPath directory, bool hasNamespace, CancellationToken cancellationToken)
    {
        var sourceNamespace = hasNamespace ? "namespace Fixture;\n" : string.Empty;
        return CompileLocalAssemblyAsync(
            directory,
            "IntegrationFixture",
            sourceNamespace + """
                /// <summary>A documented type for the generator integration test.</summary>
                public sealed class Widget
                {
                    /// <summary>Returns the supplied value.</summary>
                    public int Echo(int value) => value;
                }
                """,
            cancellationToken);
    }

    /// <summary>Compiles source into an assembly and accompanying XML documentation.</summary>
    /// <param name="directory">Directory to receive the compiled inputs.</param>
    /// <param name="assemblyName">Assembly identity and filename stem.</param>
    /// <param name="source">C# text declaring the fixture types.</param>
    /// <param name="cancellationToken">Cancels compilation.</param>
    /// <returns>Options pointing to the compiled local assembly.</returns>
    private static async Task<CSharpApiGeneratorOptions> CompileLocalAssemblyAsync(
        DirectoryPath directory,
        string assemblyName,
        string source,
        CancellationToken cancellationToken)
    {
        var assemblyPath = directory.File($"{assemblyName}.dll");
        DirectoryPath runtimeDirectory = new(RuntimeEnvironment.GetRuntimeDirectory());
        var syntax = CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken);
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [syntax],
            [MetadataReference.CreateFromFile(runtimeDirectory.File("System.Private.CoreLib.dll"))],
            new(OutputKind.DynamicallyLinkedLibrary));
        await using var assembly = File.Create(assemblyPath);
        await using var documentation = File.Create(assemblyPath.WithExtension(".xml"));
        var emitted = compilation.Emit(assembly, xmlDocumentationStream: documentation, cancellationToken: cancellationToken);
        await Assert.That(emitted.Success).IsTrue().Because(string.Join(Environment.NewLine, emitted.Diagnostics));
        return CSharpApiGeneratorOptions.From(new LocalAssembliesInput($"net{Environment.Version.Major}.0", [assemblyPath], [runtimeDirectory]));
    }

    /// <summary>Captures generator messages from all participating workers.</summary>
    private sealed class InformationLogger : ILogger
    {
        /// <summary>Gets the messages emitted by the generator.</summary>
        public ConcurrentQueue<string> Messages { get; } = [];

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => logLevel is LogLevel.Information;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception));
    }

    /// <summary>Forwards discovery to an inner source and tracks disposal.</summary>
    /// <param name="inner">Inner assembly source.</param>
    private sealed class DisposableDelegateSource(IAssemblySource inner) : IAssemblySource, IDisposable
    {
        /// <summary>Gets a value indicating whether this source has been disposed.</summary>
        public bool IsDisposed { get; private set; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IAsyncEnumerable<AssemblyGroup> DiscoverAsync() => inner.DiscoverAsync();

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IAsyncEnumerable<AssemblyGroup> DiscoverAsync(CancellationToken cancellationToken) => inner.DiscoverAsync(cancellationToken);

        /// <inheritdoc/>
        public void Dispose() => IsDisposed = true;
    }
}
