// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Building;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Autorefs.Tests;

/// <summary>Lifecycle method coverage for <c>AutorefsPlugin</c>.</summary>
public class AutorefsPluginLifecycleTests
{
    /// <summary>Relative path of the page containing references during lifecycle tests.</summary>
    private const string SourcePage = "reference.md";

    /// <summary>Gets the anchor whose target changes while rendered bytes are written.</summary>
    private static ReadOnlySpan<byte> EntryId => "entry"u8;

    /// <summary>Each unresolved reference is reported against its actual page while successful references retain the published route.</summary>
    /// <param name="cancellationToken">Cancels the site build.</param>
    /// <returns>The asynchronous property checks.</returns>
    [Test]
    public async Task GeneratedMissingReferencesIdentifyTheReferencingPage(CancellationToken cancellationToken)
    {
        const int Samples = 20;
        const int MaximumName = 18;
        await Gen.Select(Gen.String[Gen.Char['a', 'z'], 1, MaximumName], Gen.Bool).SampleAsync(
            async (word, pretty) =>
            {
                using TempDir temp = new();
                var docs = Directory.CreateDirectory(Path.Combine(temp.Root, "docs")).FullName;
                var site = Path.Combine(temp.Root, "site");
                var logger = new RecordingLogger();
                var found = $"found-{word}";
                var missing = $"missing-{word}";
                var markdown = $"<h1 id=\"{found}\">Target</h1>\n\n[Found][{found}] and [Missing][{missing}]";
                await File.WriteAllTextAsync(Path.Combine(docs, SourcePage), markdown, cancellationToken);
                var builder = new DocBuilder().WithInput(docs).WithOutput(site).UseDirectoryUrls(pretty).UseAutorefs(new(), logger);
                _ = await builder.BuildAsync(cancellationToken);
                var filename = pretty ? Path.Combine(site, "reference", "index.html") : Path.Combine(site, "reference.html");
                var html = await File.ReadAllTextAsync(filename, cancellationToken);
                var route = pretty ? "/reference/" : "/reference.html";
                await Assert.That(html).Contains($"href=\"{route}#{found}\">Found</a>");
                await Assert.That(html).Contains("href=\"#\">Missing</a>");
                await Assert.That(logger.Messages).Contains($"Autorefs could not resolve {missing} on page {SourcePage}");
                await Assert.That(logger.Messages).Contains("Autorefs resolution complete: 1 resolved, 1 missing");
            },
            iter: Samples,
            threads: 1);
    }

    /// <summary>ConfigureAsync registers the autoref cross-page marker and clears prior state.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ConfigureAsync()
    {
        AutorefsPlugin plugin = new();
        CrossPageMarkerRegistry markers = new();
        await plugin.ConfigureAsync(new("/in", "/out", [], markers), CancellationToken.None);
        await Assert.That(markers.Markers.Count).IsGreaterThan(0);
    }

    /// <summary>Scan publishes heading IDs into the registry from the post-render HTML.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ScanRegistersHeadings()
    {
        AutorefsPlugin plugin = new();
        ScanHtml(plugin, "<h1 id=\"hello\">Hello</h1>"u8);
        await Assert.That(plugin.Registry.Count).IsGreaterThanOrEqualTo(1);
    }

    /// <summary>FinalizeAsync runs even when the registry is empty.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FinalizeAsyncEmpty()
    {
        using TempDir temp = new();
        await new AutorefsPlugin().FinalizeAsync(new(temp.Root, []), CancellationToken.None);
    }

    /// <summary>The plugin registers ordinary phase priorities except for scanning, which runs after rendering changes.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task PhasePriorities_ScanLate()
    {
        var plugin = new AutorefsPlugin();

        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.PreRenderPriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.ScanPriority.Band).IsEqualTo(PluginBand.Late);
        await Assert.That(plugin.ResolvePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.PostResolvePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.FinalizePriority).IsEqualTo(PluginPriority.Normal);
    }

    /// <summary>Runs real Markdown through pre-render, scan, resolve, and finalization while checking output and diagnostics.</summary>
    /// <param name="cancellationToken">Cancellation for build callbacks.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task ResolvesDirectoryUrlsThroughLifecycleAndLogsMissingReferences(CancellationToken cancellationToken)
    {
        var logger = new RecordingLogger();
        var plugin = new AutorefsPlugin(new(), logger);
        using TempDir temp = new();
        await plugin.ConfigureAsync(new(temp.Root, temp.Root, [], new()) { UseDirectoryUrls = true }, cancellationToken);
        ScanHtml(plugin, "<h1 id=\"hello\">Hello</h1>"u8);
        await plugin.ResolveAsync(new(temp.Root, []), cancellationToken);

        var source = "[Hello][hello] and [Not found][gone]"u8;
        var needsPreRender = plugin.NeedsRewrite(source);
        var markdown = new ArrayBufferWriter<byte>();
        PagePreRenderContext preRender = new(SourcePage, source, markdown);
        plugin.PreRender(in preRender);

        var html = new ArrayBufferWriter<byte>();
        MarkdownRenderer.Render(markdown.WrittenSpan, html);
        IPagePostResolvePlugin resolver = plugin;
        var needsResolve = resolver.NeedsRewrite(html.WrittenSpan);
        var output = new ArrayBufferWriter<byte>();
        PagePostResolveContext postResolve = new(SourcePage, html.WrittenSpan, output);
        resolver.Rewrite(in postResolve);
        await plugin.FinalizeAsync(new(temp.Root, []), cancellationToken);

        await Assert.That(needsPreRender).IsTrue();
        await Assert.That(needsResolve).IsTrue();
        await Assert.That(resolver.NeedsRewrite(output.WrittenSpan)).IsFalse();
        await Assert.That(Encoding.UTF8.GetString(output.WrittenSpan)).Contains("<a href=\"/p/#hello\">Hello</a> and <a href=\"#\">Not found</a>");
        await Assert.That(logger.Messages).Contains("Autorefs resolution pass starting (1 registered ID(s))");
        await Assert.That(logger.Messages).Contains("Autorefs resolved hello -> /p/#hello");
        await Assert.That(logger.Messages).Contains($"Autorefs could not resolve gone on page {SourcePage}");
        await Assert.That(logger.Messages).Contains("Autorefs resolution complete: 1 resolved, 1 missing");
    }

    /// <summary>A registry update while output is being written cannot make the debug diagnostic describe a different URL.</summary>
    /// <param name="malformed">Whether the target has a fragment and malformed UTF-8.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Rewrite_RegistryChangesDuringOutput_LogsTheWrittenTarget(bool malformed)
    {
        var registry = new AutorefsRegistry();
        byte[] pageUrl = malformed ? [.. "/first.html/"u8, 0xE2] : [.. "/first.html"u8];
        byte[] fragment = malformed ? [.. "part"u8, 0xFF] : [];
        var expectedUrl = malformed ? [.. pageUrl, (byte)'#', .. fragment] : pageUrl;
        var expectedTarget = malformed ? "/first.html/\uFFFD#part\uFFFD" : "/first.html";
        registry.Register(EntryId, pageUrl, fragment);
        var output = new UpdatingWriter(registry);
        var outputLengthAtLog = 0;
        var logger = new RecordingLogger { OnResolved = () => outputLengthAtLog = output.Written.Length };

        var totals = AutorefsRewriter.RewriteSpan("@autoref:entry"u8, registry, output, logger, SourcePage);

        await Assert.That(totals).IsEqualTo(new(Resolved: 1, Missing: 0));
        await Assert.That(output.Written.Span.SequenceEqual(expectedUrl)).IsTrue();
        await Assert.That(outputLengthAtLog).IsEqualTo(expectedUrl.Length);
        await Assert.That(logger.Messages).Contains($"Autorefs resolved entry -> {expectedTarget}");
        await Assert.That(logger.ResolvedFields).Contains(new KeyValuePair<string, object?>("TargetPath", expectedTarget));
        await Assert.That(registry.TryResolve(EntryId, out var current)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(current)).IsEqualTo("/second.html");
    }

    /// <summary>Drives one Scan call against the plugin.</summary>
    /// <param name="plugin">Plugin under test.</param>
    /// <param name="html">Rendered HTML bytes.</param>
    private static void ScanHtml(AutorefsPlugin plugin, ReadOnlySpan<byte> html)
    {
        PageScanContext ctx = new("p.md", default, html);
        plugin.Scan(in ctx);
    }

    /// <summary>Captures diagnostics during one build.</summary>
    private sealed class RecordingLogger : ILogger
    {
        /// <summary>Gets the formatted diagnostics in emission order.</summary>
        public List<string> Messages { get; } = [];

        /// <summary>Gets the structured fields on the latest resolved-reference diagnostic.</summary>
        public IReadOnlyList<KeyValuePair<string, object?>> ResolvedFields { get; private set; } = [];

        /// <summary>Gets an observer invoked when a resolved-reference diagnostic is emitted.</summary>
        public Action? OnResolved { get; init; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            if (logLevel is not LogLevel.Debug || state is not IReadOnlyList<KeyValuePair<string, object?>> fields)
            {
                return;
            }

            ResolvedFields = fields;
            OnResolved?.Invoke();
        }
    }

    /// <summary>Models another page publishing a new target as the link is written.</summary>
    /// <param name="registry">Registry to update after receiving the first bytes.</param>
    private sealed class UpdatingWriter(AutorefsRegistry registry) : IBufferWriter<byte>
    {
        /// <summary>Destination for bytes.</summary>
        private readonly ArrayBufferWriter<byte> _output = new();

        /// <summary>Gets the bytes emitted by the rewriter.</summary>
        public ReadOnlyMemory<byte> Written => _output.WrittenMemory;

        /// <inheritdoc/>
        public void Advance(int count)
        {
            var isFirstWrite = _output.WrittenCount is 0 && count > 0;
            _output.Advance(count);
            if (isFirstWrite)
            {
                registry.Register(EntryId, [.. "/second.html"u8], default);
            }
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Memory<byte> GetMemory(int sizeHint) => _output.GetMemory(sizeHint);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Span<byte> GetSpan(int sizeHint) => _output.GetSpan(sizeHint);
    }

    /// <summary>Disposable scratch directory.</summary>
    private sealed class TempDir : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="TempDir"/> class.</summary>
        public TempDir()
        {
            Root = Path.Combine(Path.GetTempPath(), $"smkd-ar-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(Root);
        }

        /// <summary>Gets the absolute path of the scratch directory.</summary>
        public string Root { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (DirectoryNotFoundException)
            {
                // already gone
            }
        }
    }
}
