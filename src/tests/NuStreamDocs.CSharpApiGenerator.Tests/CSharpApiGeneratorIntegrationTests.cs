// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;
using SourceDocParser;

namespace NuStreamDocs.CSharpApiGenerator.Tests;

/// <summary>Exercises metadata extraction and Markdown emission against a compiled local assembly.</summary>
public sealed class CSharpApiGeneratorIntegrationTests
{
    /// <summary>Relative path of the optional synthetic API landing page.</summary>
    private const string IndexPath = "api/index.md";

    /// <summary>Type supplied by the fixture and expected in its API reference.</summary>
    private const string WidgetType = "Fixture.Widget";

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
    private static async Task<CSharpApiGeneratorOptions> CompileLocalAssemblyAsync(DirectoryPath directory, bool hasNamespace, CancellationToken cancellationToken)
    {
        var assemblyPath = directory.File("IntegrationFixture.dll");
        DirectoryPath runtimeDirectory = new(RuntimeEnvironment.GetRuntimeDirectory());
        var sourceNamespace = hasNamespace ? "namespace Fixture;\n" : string.Empty;
        var syntax = CSharpSyntaxTree.ParseText(
            sourceNamespace + """
            /// <summary>A documented type for the generator integration test.</summary>
            public sealed class Widget
            {
                /// <summary>Returns the supplied value.</summary>
                public int Echo(int value) => value;
            }
            """,
            cancellationToken: cancellationToken);
        var compilation = CSharpCompilation.Create(
            "IntegrationFixture",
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
}
