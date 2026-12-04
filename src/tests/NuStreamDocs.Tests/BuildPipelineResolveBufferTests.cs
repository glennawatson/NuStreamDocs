// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using NuStreamDocs.Building;
using NuStreamDocs.Caching;
using NuStreamDocs.Common;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Tests;

/// <summary>Checks page buffer ownership when the build cannot finish normally.</summary>
[NotInParallel]
public class BuildPipelineResolveBufferTests
{
    /// <summary>Source-relative path for direct page method fixtures.</summary>
    private const string TestPage = "page.md";

    /// <summary>The barrier sees only early output and each matching page is rewritten after it.</summary>
    /// <param name="registerMarkers">Whether to skip buffering pages without a marker.</param>
    /// <param name="cancellationToken">Cancellation for the fixture build.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ResolveDrainsMatchingPagesAndKeepsTheRest(bool registerMarkers, CancellationToken cancellationToken)
    {
        const int PageCount = 2;
        using var fixture = TempBuildFixture.Create();
        await File.WriteAllTextAsync(Path.Join(fixture.Input, "marked.md"), "# pending-marker", cancellationToken);
        await File.WriteAllTextAsync(Path.Join(fixture.Input, "plain.md"), "# Plain", cancellationToken);
        var plugin = new ResolveProbe(registerMarkers);

        var processed = await BuildPipeline.RunAsync(fixture.Input, fixture.Output, [plugin], cancellationToken);

        await Assert.That(processed).IsEqualTo(PageCount);
        await Assert.That(plugin.PlainPageWasWritten).IsEqualTo(registerMarkers);
        await Assert.That(plugin.MarkedPageWasWritten).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Join(fixture.Output, "marked.html"), cancellationToken)).IsEqualTo("<h1>Resolved</h1>\n");
        await Assert.That(await File.ReadAllTextAsync(Path.Join(fixture.Output, "plain.html"), cancellationToken)).Contains("Plain");
    }

    /// <summary>A cache hit scans the saved HTML again without rerendering the source.</summary>
    /// <param name="cancellationToken">Cancellation for both builds.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CachedNotFoundPageIsScannedWithoutRendering(CancellationToken cancellationToken)
    {
        const int ExpectedScanCount = 2;
        using var fixture = TempBuildFixture.Create();
        await File.WriteAllTextAsync(Path.Join(fixture.Input, "404.md"), "# Missing", cancellationToken);
        var plugin = new ScanProbe();
        var options = BuildPipelineOptions.Default with { UseDirectoryUrls = true };

        _ = await BuildPipeline.RunAsync(fixture.Input, fixture.Output, [plugin], options, cancellationToken);
        _ = await BuildPipeline.RunAsync(fixture.Input, fixture.Output, [plugin], options, cancellationToken);

        await Assert.That(plugin.Renders).IsEqualTo(1);
        await Assert.That(plugin.Scans).IsEqualTo(ExpectedScanCount);
        await Assert.That(File.Exists(Path.Join(fixture.Output, "404.html"))).IsTrue();
    }

    /// <summary>A failed rewrite returns the scratch writer in either phase.</summary>
    /// <param name="resolve">Whether the test fails in post-resolve rather than post-render.</param>
    /// <param name="cancellationToken">Cancellation for the page work.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FailedRewriteReturnsItsScratchWriter(bool resolve, CancellationToken cancellationToken)
    {
        var plugin = new FailingRewrite();
        var phases = resolve ? new PluginPhases { PostResolves = [plugin] } : new PluginPhases { PostRenders = [plugin] };
        ConcurrentQueue<BufferedPage> buffered = new();
        var shell = CreateShell();
        var dispatch = new PerPageDispatch(phases, BuildManifest.Empty(), shell.PluginTiming, buffered, []);
        PageWorkItem item = new(default, TestPage, PageFlags.None) { InMemorySource = [.. "# Page"u8] };

        if (resolve)
        {
            _ = await BuildPipelinePageProcessor.ProcessOnePageAsync(item, shell.OutputRoot, false, dispatch, cancellationToken);
            await Assert.That(() => BuildPipelinePageProcessor.DrainBufferedPagesAsync(buffered, phases.PostResolves, new(), shell, cancellationToken))
                .Throws<InvalidOperationException>();
        }
        else
        {
            await Assert.That(() => BuildPipelinePageProcessor.ProcessOnePageAsync(item, shell.OutputRoot, false, dispatch, cancellationToken).AsTask())
                .Throws<InvalidOperationException>();
        }

        await Assert.That(plugin.ScratchBytesWritten).IsEqualTo(0);
    }

    /// <summary>A failed second preprocessor returns both scratch buffers.</summary>
    /// <param name="cancellationToken">Cancellation for the page work.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FailedSecondPreRenderReturnsBothScratchWriters(CancellationToken cancellationToken)
    {
        var first = new RewriteProbe(false);
        var second = new RewriteProbe(true);
        var phases = new PluginPhases { PreRenders = [first, second] };
        var shell = CreateShell();
        var dispatch = new PerPageDispatch(phases, BuildManifest.Empty(), shell.PluginTiming, new(), []);
        PageWorkItem item = new(default, TestPage, PageFlags.None) { InMemorySource = [.. "# Page"u8] };

        await Assert.That(() => BuildPipelinePageProcessor.ProcessOnePageAsync(item, shell.OutputRoot, false, dispatch, cancellationToken).AsTask())
            .Throws<InvalidOperationException>();

        await Assert.That(first.ScratchBytesWritten).IsEqualTo(0);
        await Assert.That(second.ScratchBytesWritten).IsEqualTo(0);
    }

    /// <summary>Standalone rendering also returns the buffer handed to a failed rewrite.</summary>
    /// <param name="cancellationToken">Cancellation for the page render.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FailedStandaloneRewriteReturnsItsScratchWriter(CancellationToken cancellationToken)
    {
        var plugin = new FailingRewrite();
        var builder = new DocBuilder().UsePlugin(plugin);
        ArrayBufferWriter<byte> html = new();

        await Assert.That(() => builder.RenderPageAsync(TestPage, new([.. "# Test"u8]), html, cancellationToken))
            .Throws<InvalidOperationException>();

        await Assert.That(plugin.ScratchBytesWritten).IsEqualTo(0);
    }

    /// <summary>Standalone rendering checks cancellation before writing to the caller's buffer.</summary>
    /// <param name="cancellationToken">Cancellation for preparing the fixture.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task StandaloneRenderDoesNotWriteAfterCancellation(CancellationToken cancellationToken)
    {
        var builder = new DocBuilder();
        ArrayBufferWriter<byte> html = new();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();

        await Assert.That(() => builder.RenderPageAsync(TestPage, new([.. "# Test"u8]), html, canceled.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(html.WrittenCount).IsEqualTo(0);
    }

    /// <summary>Cancellation releases the pages still waiting for post-resolve processing.</summary>
    /// <param name="cancellationToken">Cancellation for fixture preparation.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task CanceledDrainReturnsUnprocessedBuffers(CancellationToken cancellationToken)
    {
        var shell = CreateShell();
        ConcurrentQueue<BufferedPage> pages = new();
        var held = PageBuilderPool.Rent();
        held.Writer.Write("unfinished"u8);
        pages.Enqueue(new(TestPage, Path.Join(shell.OutputRoot, "page.html"), held, []));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();

        try
        {
            await Assert.That(() => BuildPipelinePageProcessor.DrainBufferedPagesAsync(pages, [], new(), shell, canceled.Token))
                .Throws<OperationCanceledException>();

            await Assert.That(pages.IsEmpty).IsTrue();
            await Assert.That(held.Writer.WrittenCount).IsEqualTo(0);
        }
        finally
        {
            while (pages.TryDequeue(out var unfinished))
            {
                unfinished.Rental.Dispose();
            }
        }
    }

    /// <summary>A barrier failure releases the rendered pages that never reach the drain.</summary>
    /// <param name="cancellationToken">Cancellation for the build.</param>
    /// <returns>Async test.</returns>
    [Test]
    public async Task FailedBarrierReturnsAllWaitingBuffers(CancellationToken cancellationToken)
    {
        using var fixture = TempBuildFixture.Create();
        await File.WriteAllTextAsync(Path.Join(fixture.Input, TestPage), "# Page waiting for the barrier", cancellationToken);
        var plugin = new FailingBarrier();

        await Assert.That(() => BuildPipeline.RunAsync(fixture.Input, fixture.Output, [plugin], cancellationToken))
            .Throws<InvalidOperationException>();

        await Assert.That(plugin.PendingBytes).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Join(fixture.Output, "page.html"))).IsFalse();
    }

    /// <summary>Creates pipeline state for a page that is not expected to reach the filesystem.</summary>
    /// <returns>Fixture build state.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static BuildPhaseShell CreateShell() =>
        new(Path.GetTempPath(), Path.GetTempPath(), BuildPipelineOptions.Default, new(), NullLogger.Instance);

    /// <summary>Records what is visible at the barrier and resolves a marked page.</summary>
    /// <param name="registerMarkers">Whether to register the marker for selective buffering.</param>
    private sealed class ResolveProbe(bool registerMarkers) : IBuildConfigurePlugin, IBuildResolvePlugin, IPagePostResolvePlugin
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "resolve-probe"u8;

        /// <inheritdoc/>
        public PluginPriority ConfigurePriority => PluginPriority.Normal;

        /// <inheritdoc/>
        public PluginPriority ResolvePriority => PluginPriority.Normal;

        /// <inheritdoc/>
        public PluginPriority PostResolvePriority => PluginPriority.Normal;

        /// <summary>Gets whether the unmarked page was visible during resolve.</summary>
        public bool PlainPageWasWritten { get; private set; }

        /// <summary>Gets whether the marked page was visible during resolve.</summary>
        public bool MarkedPageWasWritten { get; private set; }

        /// <inheritdoc/>
        public ValueTask ConfigureAsync(BuildConfigureContext context, CancellationToken cancellationToken)
        {
            if (registerMarkers)
            {
                context.CrossPageMarkers.Register([.. "absent-marker"u8]);
                context.CrossPageMarkers.Register([.. "pending-marker"u8]);
            }

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        public ValueTask ResolveAsync(BuildResolveContext context, CancellationToken cancellationToken)
        {
            PlainPageWasWritten = File.Exists(Path.Join(context.OutputRoot.Value, "plain.html"));
            MarkedPageWasWritten = File.Exists(Path.Join(context.OutputRoot.Value, "marked.html"));
            return ValueTask.CompletedTask;
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NeedsRewrite(ReadOnlySpan<byte> html) => html.IndexOf("pending-marker"u8) >= 0;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Rewrite(in PagePostResolveContext context) => context.Output.Write("<h1>Resolved</h1>\n"u8);
    }

    /// <summary>Counts rendering and scans of the same source and output.</summary>
    private sealed class ScanProbe : IPagePostRenderPlugin, IPageScanPlugin
    {
        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "scan-probe"u8;

        /// <inheritdoc/>
        public PluginPriority ScanPriority => PluginPriority.Normal;

        /// <inheritdoc/>
        public PluginPriority PostRenderPriority => PluginPriority.Normal;

        /// <summary>Gets the number of times the page was rendered.</summary>
        public int Renders { get; private set; }

        /// <summary>Gets the number of scans that observed the expected page bytes.</summary>
        public int Scans { get; private set; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NeedsRewrite(ReadOnlySpan<byte> html) => true;

        /// <inheritdoc/>
        public void PostRender(in PagePostRenderContext context)
        {
            Renders++;
            context.Output.Write(context.Html);
        }

        /// <inheritdoc/>
        public void Scan(in PageScanContext context)
        {
            if (context.Source.SequenceEqual("# Missing"u8) && context.Html.IndexOf("<h1>Missing</h1>"u8) >= 0)
            {
                Scans++;
            }
        }
    }

    /// <summary>Holds an observable output writer and fails before buffered pages can be written.</summary>
    private sealed class FailingBarrier : IPagePostRenderPlugin, IBuildResolvePlugin
    {
        /// <summary>Rendered writer transferred into the barrier queue.</summary>
        private ArrayBufferWriter<byte>? _pending;

        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "failing-barrier"u8;

        /// <inheritdoc/>
        public PluginPriority ResolvePriority => PluginPriority.Normal;

        /// <inheritdoc/>
        public PluginPriority PostRenderPriority => PluginPriority.Normal;

        /// <summary>Gets the writer length, or -1 if the page never rendered.</summary>
        public int PendingBytes => _pending?.WrittenCount ?? -1;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NeedsRewrite(ReadOnlySpan<byte> html) => true;

        /// <inheritdoc/>
        public void PostRender(in PagePostRenderContext context)
        {
            _pending = (ArrayBufferWriter<byte>)context.Output;
            context.Output.Write(context.Html);
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ValueTask ResolveAsync(BuildResolveContext context, CancellationToken cancellationToken) =>
            ValueTask.FromException(new InvalidOperationException("The fixture cannot complete the resolve phase."));
    }

    /// <summary>Writes bytes to the scratch buffer before simulating a plugin error.</summary>
    private sealed class FailingRewrite : IPagePostRenderPlugin, IPagePostResolvePlugin
    {
        /// <summary>The scratch buffer passed to the failed hook.</summary>
        private ArrayBufferWriter<byte>? _scratch;

        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "failing-rewrite"u8;

        /// <inheritdoc/>
        public PluginPriority PostRenderPriority => PluginPriority.Normal;

        /// <inheritdoc/>
        public PluginPriority PostResolvePriority => PluginPriority.Normal;

        /// <summary>Gets the count in the writer after the hook returns control to the pipeline.</summary>
        public int ScratchBytesWritten => _scratch?.WrittenCount ?? -1;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NeedsRewrite(ReadOnlySpan<byte> html) => true;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void PostRender(in PagePostRenderContext context) => Fail(context.Output);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Rewrite(in PagePostResolveContext context) => Fail(context.Output);

        /// <summary>Records partial output and fails.</summary>
        /// <param name="writer">Destination supplied by the pipeline.</param>
        /// <exception cref="InvalidOperationException">Always thrown after writing the partial output.</exception>
        private void Fail(IBufferWriter<byte> writer)
        {
            _scratch = (ArrayBufferWriter<byte>)writer;
            writer.Write("partial"u8);
            throw new InvalidOperationException("The fixture cannot complete the rewrite.");
        }
    }

    /// <summary>Records the pre-render buffer and optionally throws after writing.</summary>
    /// <param name="fails">Whether to throw after writing.</param>
    private sealed class RewriteProbe(bool fails) : IPagePreRenderPlugin
    {
        /// <summary>The buffer supplied by the pipeline.</summary>
        private ArrayBufferWriter<byte>? _scratch;

        /// <inheritdoc/>
        public ReadOnlySpan<byte> Name => "rewrite-probe"u8;

        /// <inheritdoc/>
        public PluginPriority PreRenderPriority => PluginPriority.Normal;

        /// <summary>Gets the count in the writer after the hook returns control to the pipeline.</summary>
        public int ScratchBytesWritten => _scratch?.WrittenCount ?? -1;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NeedsRewrite(ReadOnlySpan<byte> source) => true;

        /// <inheritdoc/>
        public void PreRender(in PagePreRenderContext context)
        {
            _scratch = (ArrayBufferWriter<byte>)context.Output;
            context.Output.Write(context.Source);
            if (fails)
            {
                throw new InvalidOperationException("The fixture cannot complete the rewrite.");
            }
        }
    }
}
