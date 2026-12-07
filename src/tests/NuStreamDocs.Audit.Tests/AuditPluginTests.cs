// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using NuStreamDocs.Plugins;

namespace NuStreamDocs.Audit.Tests;

/// <summary>Coverage for <see cref="AuditPlugin"/> against an on-disk output tree.</summary>
public class AuditPluginTests
{
    /// <summary>The plugin name is stable.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NameIsStable() =>
        await Assert.That(new AuditPlugin().Name.SequenceEqual("audit"u8)).IsTrue();

    /// <summary>Running over a tree with a flawed page surfaces findings ordered by page then rule.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>Async test.</returns>
    [Test]
    [Timeout(30_000)]
    public async Task RunAsyncCollectsAndOrdersFindings(CancellationToken cancellationToken)
    {
        var dir = Directory.CreateTempSubdirectory("nstd-audit-");
        try
        {
            const string GoodHtml = "<html lang=\"en\"><head><title>t</title>"
                                    + "<meta name=\"viewport\" content=\"x\"></head><body><h1>h</h1></body></html>";
            const string BadHtml = "<html><head><title>t</title></head>"
                                   + "<body><h1>a</h1><h3>b</h3><img src=\"x.png\"></body></html>";
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "good.html"), GoodHtml, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "bad.html"), BadHtml, cancellationToken);
            var nestedDirectory = Directory.CreateDirectory(Path.Combine(dir.FullName, "nested"));
            await File.WriteAllTextAsync(Path.Combine(nestedDirectory.FullName, "index.html"), BadHtml, cancellationToken);

            var plugin = new AuditPlugin();
            var diagnostics = await plugin.RunAsync(new(dir.FullName), cancellationToken);

            string[] expectedPages = ["bad.html", "nested/index.html"];
            AuditRule[] expectedRules =
            [
                AuditRule.ImageMissingAlt,
                AuditRule.ImageMissingDimensions,
                AuditRule.HeadingLevelSkipped,
                AuditRule.HtmlMissingLang,
                AuditRule.DocumentMissingViewport,
            ];
            await Assert.That(diagnostics.Length).IsEqualTo(expectedPages.Length * expectedRules.Length);
            var index = 0;
            foreach (var page in expectedPages)
            {
                foreach (var rule in expectedRules)
                {
                    var diagnostic = diagnostics[index];
                    await Assert.That(diagnostic.Page.Value).IsEqualTo(page);
                    await Assert.That(diagnostic.Rule).IsEqualTo(rule);
                    index++;
                }
            }
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>A missing output directory yields no findings.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task MissingOutputRootIsEmpty()
    {
        var plugin = new AuditPlugin();
        var diagnostics =
            await plugin.RunAsync(
                new(Path.Combine(Path.GetTempPath(), $"nstd-audit-does-not-exist-{Guid.NewGuid():N}")),
                CancellationToken.None);
        await Assert.That(diagnostics).IsEmpty();
    }

    /// <summary>An empty output root passes <see cref="ArgumentException"/> through.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task EmptyOutputRootThrows()
    {
        var plugin = new AuditPlugin();
        await Assert.That(async () => _ = await plugin.RunAsync(default, CancellationToken.None))
            .Throws<ArgumentException>();
    }

    /// <summary>A null options argument is rejected.</summary>
    /// <returns>Async test.</returns>
    [Test]
    public async Task NullOptionsThrows() =>
        await Assert.That(static () => new AuditPlugin(null!)).Throws<ArgumentNullException>();

    /// <summary>Skips auditing when finalization does not have an output root.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Timeout(30_000)]
    public async Task FinalizeAsync_WithoutOutputRoot_SkipsAudit(CancellationToken cancellationToken)
    {
        var plugin = new AuditPlugin();

        await plugin.FinalizeAsync(default, cancellationToken);

        await Assert.That(plugin.LastDiagnostics).IsEmpty();
        await Assert.That(plugin.ConfigurePriority).IsEqualTo(PluginPriority.Normal);
        await Assert.That(plugin.FinalizePriority).IsEqualTo(new(PluginBand.Late));
    }

    /// <summary>Completes a strict audit without findings when the output directory could not be found.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Timeout(30_000)]
    public async Task FinalizeAsync_MissingDirectory_ReportsZeroPages(CancellationToken cancellationToken)
    {
        var logger = new RecordingLogger();
        var plugin = new AuditPlugin(AuditOptions.Default.WithStrict(), logger);
        var output = Path.Combine(Path.GetTempPath(), $"nstd-audit-missing-output-{Guid.NewGuid():N}");

        await plugin.FinalizeAsync(new(output, []), cancellationToken);

        await Assert.That(plugin.LastDiagnostics).IsEmpty();
        await Assert.That(logger.Messages[^1]).Contains("across 0 page(s)");
        await Assert.That(logger.Fields[^1]["PageCount"]).IsEqualTo(0);
        await Assert.That(logger.Fields[^1]["FindingCount"]).IsEqualTo(0);
    }

    /// <summary>Publishes diagnostics from the finalized output and clears them before the next build.</summary>
    /// <param name="strict">Whether the audit is configured to fail on a finding.</param>
    /// <param name="hasFinding">Whether the output contains an image missing alternative text.</param>
    /// <param name="failsBuild">Whether the audit should set the failure exit code.</param>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [NotInParallel]
    [Timeout(30_000)]
    [Arguments(false, true, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, true)]
    public async Task FinalizeAsync_RenderedOutput_EnforcesStrictModeAndReportsFindings(
        bool strict,
        bool hasFinding,
        bool failsBuild,
        CancellationToken cancellationToken)
    {
        var previousExitCode = Environment.ExitCode;
        var dir = Directory.CreateTempSubdirectory("nstd-finalize-audit-");
        try
        {
            Environment.ExitCode = 0;
            const string PageName = "index.html";
            const int AuditFailureExitCode = 2;
            var html = hasFinding ? "<img width='10' height='10'>" : "<img alt='' width='10' height='10'>";
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, PageName), html, cancellationToken);
            var logger = new RecordingLogger();
            var plugin = new AuditPlugin(AuditOptions.Default with { Strict = strict }, logger);

            await plugin.FinalizeAsync(new(dir.FullName, []), cancellationToken);

            await Assert.That(Environment.ExitCode).IsEqualTo(failsBuild ? AuditFailureExitCode : 0);
            await Assert.That(plugin.LastDiagnostics.Length).IsEqualTo(hasFinding ? 1 : 0);
            await Assert.That(logger.Messages[0]).Contains("audit starting");
            await Assert.That(logger.Messages[^1]).Contains("across 1 page(s)");
            await Assert.That(logger.Fields[^1]["PageCount"]).IsEqualTo(1);
            await Assert.That(logger.Fields[^1]["FindingCount"]).IsEqualTo(hasFinding ? 1 : 0);
            if (hasFinding)
            {
                await Assert.That(plugin.LastDiagnostics[0].Page.Value).IsEqualTo(PageName);
                await Assert.That(plugin.LastDiagnostics[0].Rule).IsEqualTo(AuditRule.ImageMissingAlt);
                await Assert.That(logger.Messages[1]).Contains("index.html: ImageMissingAlt");
            }

            await plugin.ConfigureAsync(default, cancellationToken);

            await Assert.That(plugin.LastDiagnostics).IsEmpty();
        }
        finally
        {
            Environment.ExitCode = previousExitCode;
            dir.Delete(true);
        }
    }

    /// <summary>Collects audit messages from the build finalizer.</summary>
    private sealed class RecordingLogger : ILogger
    {
        /// <summary>Gets the formatted messages.</summary>
        public List<string> Messages { get; } = [];

        /// <summary>Gets the structured fields for each diagnostic.</summary>
        public List<Dictionary<string, object?>> Fields { get; } = [];

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            var fields = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
            var captured = new Dictionary<string, object?>(fields.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> field in (System.Collections.IEnumerable)fields)
            {
                captured.Add(field.Key, field.Value);
            }

            Fields.Add(captured);
        }
    }
}
